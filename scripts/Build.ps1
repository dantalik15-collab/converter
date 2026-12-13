# PowerShell 7
#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Set-Location (Split-Path -Parent $PSScriptRoot)
$toolsPath = (New-Item -ItemType Directory -Force tools).FullName
$cache = (New-Item -ItemType Directory -Force artifacts/cache).FullName

function Get-VerifiedFile($Url, $Name, $Digest) {
    $filePath = Join-Path $cache $Name
    if (!(Test-Path $filePath) -or (Get-FileHash $filePath).Hash -ne $Digest) {
        Invoke-WebRequest $Url -OutFile $filePath -MaximumRetryCount 2
    }
    if ((Get-FileHash $filePath).Hash -ne $Digest) { throw "SHA-256 mismatch for $Name" }
    return $filePath
}

function Copy-Executables($Archive, $Names) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($name in $Names) {
            $entries = @($zip.Entries | Where-Object Name -eq $name)
            if ($entries.Count -ne 1) { throw "Missing or ambiguous entry $name" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], (Join-Path $toolsPath $name), $true)
        }
    } finally { $zip.Dispose() }
}

$yt = Get-VerifiedFile 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe' 'yt-dlp.exe' '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'
$ff = Get-VerifiedFile 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip' 'ffmpeg.zip' 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
$deno = Get-VerifiedFile 'https://github.com/denoland/deno/releases/download/v2.9.9/deno-x86_64-pc-windows-msvc.zip' 'deno.zip' 'efdeb5d780faba02b4af2dddaaae6b360c188f97f0e43774df56e0240b7aeade'
Copy-Item $yt $toolsPath -Force
Copy-Executables $ff @('ffmpeg.exe','ffprobe.exe')
Copy-Executables $deno @('deno.exe')

dotnet build MediaDownloader.sln -c Release
if ($LASTEXITCODE) { throw "Build failed" }
dotnet run --project tests/MediaDownloader.Tests -c Release --no-build -- $toolsPath
if ($LASTEXITCODE) { throw "Tests failed" }

$stage = Join-Path $PWD "artifacts/publish-$([guid]::NewGuid().ToString('N'))"
dotnet publish src/MediaDownloader -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=None
if ($LASTEXITCODE) { throw "Publish failed" }
Copy-Item Licenses,README.md $stage -Recurse
$archive = Join-Path $PWD 'artifacts/MediaDownloader-win-x64.zip'
Compress-Archive -Path "$stage/*" -DestinationPath $archive -Force
Get-FileHash $archive
