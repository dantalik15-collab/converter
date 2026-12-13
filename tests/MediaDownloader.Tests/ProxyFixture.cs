using System.Net;
using System.Net.Sockets;
using System.Text;
using MediaDownloader.Core;

// Respond only with a generated clip. No network forwarding.
sealed class ProxyFixture : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Task serving;
    private int requests;
    public int Requests => Volatile.Read(ref requests);
    public YouTubeProxy Proxy { get; }

    public ProxyFixture(byte[] media)
    {
        listener.Start();
        Proxy = YouTubeProxy.Parse($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}")!;
        serving = Serve(media, stop.Token);
    }

    private async Task Serve(byte[] media, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            try
            {
                string? request = await reader.ReadLineAsync(token);
                if (request == null || !request.Contains(" http://fixture.invalid/clip.mp4 ")) continue;
                while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
                Interlocked.Increment(ref requests);
                var header = $"HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: {media.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header), token);
                if (request.StartsWith("GET ")) await stream.WriteAsync(media, token);
            }
            catch (IOException) { /* The probe can close as soon as it sees the response headers. */ }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { serving.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        finally { listener.Stop(); stop.Dispose(); }
    }
}
