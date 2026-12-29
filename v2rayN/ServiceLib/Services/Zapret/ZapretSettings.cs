namespace ServiceLib.Services.Zapret;

public enum ZapretGameMode
{
    Off,
    Tcp,
    Udp,
    Both,
}

public sealed record ZapretSettings
{
    private string? _youtubeWsMode;
    public bool Enabled { get; init; }
    public string? PackageId { get; init; }
    [JsonIgnore]
    public string BundlePath { get; init; } = "";
    public string Preset { get; init; } = "general.bat";
    public ZapretGameMode GameMode { get; init; }
    public string YoutubeWsMode
    {
        get => _youtubeWsMode ?? "ws-disorder";
        init => _youtubeWsMode = value;
    }
    public string[] ProtectedNetworks { get; init; } = [];
    public Dictionary<string, string> Lists { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record ZapretStatus(bool Running, string Message, string? LatestRelease = null, string? InstalledRelease = null)
{
    internal bool RetryableDnsFailure { get; init; }
    public bool UpdateAvailable => Version.TryParse(InstalledRelease?.TrimStart('v', 'V'), out var installed)
        && Version.TryParse(LatestRelease?.TrimStart('v', 'V'), out var latest)
        && latest > installed;
}

[JsonSerializable(typeof(ZapretSettings))]
internal partial class ZapretJsonContext : JsonSerializerContext
{
}
