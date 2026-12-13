using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MediaDownloader.Core;

public interface IToolRunner
{
    Task Run(string tool, IEnumerable<string> args, string directory, Action<string> output, CancellationToken token);
}

public sealed class ToolRunner(string tools) : IToolRunner
{
    public async Task Run(string tool, IEnumerable<string> args, string directory, Action<string> output, CancellationToken token)
    {
        var name = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
        var binary = Path.Combine(tools, name);
        if (!File.Exists(binary)) throw new FileNotFoundException($"В папке tools отсутствует {name}.");
        var start = new ProcessStartInfo(binary)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        token.ThrowIfCancellationRequested();
        process.Start();
        using var stop = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException) { }
        });

        var errors = new Queue<string>();
        async Task Drain(StreamReader stream, Action<string> consume)
        {
            while (await stream.ReadLineAsync().ConfigureAwait(false) is { } line)
                consume(line);
        }
        Exception? parseError = null;
        var stdout = Drain(process.StandardOutput, line =>
        {
            try { output(line); }
            catch (Exception ex) { parseError ??= ex; }
        });
        var stderr = Drain(process.StandardError, line =>
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (errors.Count == 3) errors.Dequeue();
            errors.Enqueue(line[..Math.Min(500, line.Length)]);
        });
        await Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{name} ({process.ExitCode})\n{string.Join("\n", errors)}");
        if (parseError != null) throw new InvalidDataException("Ошибка чтения данных от " + name, parseError);
    }
}
