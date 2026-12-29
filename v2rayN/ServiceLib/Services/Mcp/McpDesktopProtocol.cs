using System.Buffers.Binary;
using System.IO.Pipes;
using ServiceLib.Services.Zapret;

namespace ServiceLib.Services.Mcp;

public sealed record McpDesktopRequest(
    string Operation, string[]? ExcludeAddresses = null, bool? StrictRoute = null,
    Guid? ChangeId = null, string? Confirmation = null, McpZapretPatch? Zapret = null,
    string? ListName = null, string[]? ProxyDomains = null, McpRoutingEdit? Routing = null);

public sealed record McpRoutingPreset(
    string Id, string? Remarks, string? Url, int RuleNum, int RuleVersion, bool Enabled,
    string? CustomIcon, string? CustomRulesetPath4Singbox, string? DomainStrategy,
    string? DomainStrategy4Singbox, string? FinalOutboundTag, int Sort, bool IsActive, JsonElement Rules);

public sealed record McpRoutingEdit(string Revision, McpRoutingPreset[] Presets, bool RemoveLegacyProxyDomains = false);

public sealed record McpRoutingDocument(string Revision, McpRoutingPreset[] Presets, string[] LegacyProxyDomains);

public sealed record McpZapretPatch(bool? Enabled = null, string? Preset = null, ZapretGameMode? GameMode = null,
    string[]? ProtectedNetworks = null, string? ListName = null, string? ListContent = null,
    string? YoutubeWsMode = null);

public sealed record McpZapretInfo(bool Enabled, bool Running, string Message, string BundlePath,
    string Preset, ZapretGameMode GameMode, string[] ProtectedNetworks, string[] Presets,
    string[] Lists, string? LatestRelease, string? InstalledRelease, bool UpdateAvailable,
    string YoutubeWsMode, string[] YoutubeWsModes);

public sealed record McpDesktopReply(
    string State, string? Detail = null, Guid? ChangeId = null,
    DateTimeOffset? ExpiresAt = null, int? SocksPort = null, bool? TunEnabled = null,
    string[]? ExcludeAddresses = null, bool? StrictRoute = null, McpZapretInfo? Zapret = null,
    string? ListContent = null, string[]? ProxyDomains = null, McpRoutingDocument? Routing = null);

[JsonSerializable(typeof(McpDesktopRequest))]
[JsonSerializable(typeof(McpDesktopReply))]
[JsonSerializable(typeof(RoutingItem[]))]
internal partial class McpDesktopJsonContext : JsonSerializerContext
{
}

public static class McpDesktopProtocol
{
    public const string PipeEnvironmentVariable = "V2RAYN_MCP_PIPE";
    private const int MaxFrameLength = 8 * 1024 * 1024;

    public static string? GetPipeName()
    {
        var value = Environment.GetEnvironmentVariable(PipeEnvironmentVariable);
        if (value == null && OperatingSystem.IsWindows())
        {
            value = Environment.GetEnvironmentVariable(PipeEnvironmentVariable, EnvironmentVariableTarget.User);
        }
        return value is { Length: > 0 and <= 80 }
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? value
            : null;
    }

    public static async Task<McpDesktopReply> SendAsync(McpDesktopRequest request, CancellationToken cancellationToken)
    {
        if (GetPipeName() is not { } name)
        {
            return new("unavailable", $"Set {PipeEnvironmentVariable} to the same pipe name in Desktop and the MCP server.");
        }

        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous,
            System.Security.Principal.TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(2000, cancellationToken);
            await WriteFrameAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(request, McpDesktopJsonContext.Default.McpDesktopRequest), cancellationToken);
            var data = await ReadFrameAsync(pipe, cancellationToken);
            return JsonSerializer.Deserialize(data, McpDesktopJsonContext.Default.McpDesktopReply)
                ?? throw new InvalidDataException("Desktop returned an empty reply.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException or JsonException)
        {
            return new("unavailable", "The Desktop bridge did not complete the request. Check Desktop status before retrying.");
        }
    }

    internal static async Task<McpDesktopRequest> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        var data = await ReadFrameAsync(stream, cancellationToken);
        return JsonSerializer.Deserialize(data, McpDesktopJsonContext.Default.McpDesktopRequest)
            ?? throw new InvalidDataException("Missing Desktop request.");
    }

    internal static Task WriteReplyAsync(Stream stream, McpDesktopReply reply, CancellationToken cancellationToken) =>
        WriteFrameAsync(stream, JsonSerializer.SerializeToUtf8Bytes(reply, McpDesktopJsonContext.Default.McpDesktopReply), cancellationToken);

    private static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 1 or > MaxFrameLength)
        {
            throw new InvalidDataException("Invalid Desktop bridge frame length.");
        }

        var data = new byte[length];
        await stream.ReadExactlyAsync(data, cancellationToken);
        return data;
    }

    private static async Task WriteFrameAsync(Stream stream, byte[] data, CancellationToken cancellationToken)
    {
        if (data.Length > MaxFrameLength)
        {
            throw new InvalidDataException("Desktop bridge frame is too large.");
        }

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(data, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }
}
