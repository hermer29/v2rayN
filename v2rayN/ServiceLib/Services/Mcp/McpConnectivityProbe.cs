namespace ServiceLib.Services.Mcp;

public sealed record McpProbeResult(bool Reached, int? HttpStatus, long Milliseconds, string? Error);

public sealed record McpConnectivityResult(string Target, McpProbeResult SystemPath, McpProbeResult SocksPath);

public static class McpConnectivityProbe
{
    private static readonly Uri Target = new("https://chatgpt.com/");

    public static Task<McpProbeResult> CheckSystemAsync(CancellationToken cancellationToken) =>
        ProbeAsync(null, cancellationToken);

    public static async Task<McpConnectivityResult> CheckAsync(int socksPort, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(socksPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(socksPort, 65535);
        var system = ProbeAsync(null, cancellationToken);
        var socks = ProbeAsync(new WebProxy($"socks5://127.0.0.1:{socksPort}"), cancellationToken);
        await Task.WhenAll(system, socks);
        return new(Target.AbsoluteUri, await system, await socks);
    }

    private static async Task<McpProbeResult> ProbeAsync(IWebProxy? proxy, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        using var handler = new SocketsHttpHandler
        {
            UseProxy = proxy != null,
            Proxy = proxy,
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(7) };
        using var request = new HttpRequestMessage(HttpMethod.Head, Target);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return new(true, (int)response.StatusCode, timer.ElapsedMilliseconds, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(false, null, timer.ElapsedMilliseconds, "timeout");
        }
        catch (HttpRequestException ex)
        {
            return new(false, null, timer.ElapsedMilliseconds, ex.HttpRequestError.ToString());
        }
    }
}
