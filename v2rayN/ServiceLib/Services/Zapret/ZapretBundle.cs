namespace ServiceLib.Services.Zapret;

internal static partial class ZapretBundle
{
    public const int MaxListSize = 1024 * 1024;
    private static readonly Dictionary<string, string> _userListDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ipset-exclude-user.txt"] = "203.0.113.113/32\n",
        ["list-general-user.txt"] = "example.invalid\n",
        ["list-exclude-user.txt"] = "example.invalid\n",
    };

    public static bool IsListName(string name) =>
        ListName().IsMatch(name) && string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal);

    public static string[] GetPresets(string bundlePath) =>
        Directory.GetFiles(bundlePath, "general*.bat", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName).OfType<string>().Where(name => PresetName().IsMatch(name))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public static string[] GetLists(string bundlePath) =>
        Directory.GetFiles(Path.Combine(bundlePath, "lists"), "*.txt", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName).OfType<string>().Where(IsListName)
            .Concat(_userListDefaults.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public static string? DefaultUserList(string name) => _userListDefaults.GetValueOrDefault(name);

    public static string? ReadInstalledRelease(string bundlePath)
    {
        var path = Path.Combine(bundlePath, "service.bat");
        return File.Exists(path)
            ? File.ReadLines(path).Take(20).Select(line => ReleaseLine().Match(line))
                .FirstOrDefault(match => match.Success)?.Groups[1].Value
            : null;
    }

    public static string[] GetYoutubeWsModes(string bundlePath) =>
        ["disabled", .. ReadYoutubeWsModes(bundlePath).Keys.Where(mode => mode != "disabled")];

    private static Dictionary<string, YoutubeWsMode> ReadYoutubeWsModes(string bundlePath)
    {
        var path = Path.Combine(bundlePath, "service.bat");
        return File.Exists(path)
            ? ReadYoutubeWsModes(File.ReadLines(path))
            : new(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, YoutubeWsMode> ReadYoutubeWsModes(IEnumerable<string> lines)
    {
        var modes = new Dictionary<string, YoutubeWsMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var match = YoutubeWsModeLine().Match(line);
            if (match.Success)
            {
                modes.TryAdd(match.Groups["mode"].Value,
                    new YoutubeWsMode(match.Groups["actions"].Value, match.Groups["extra"].Value));
            }
        }
        return modes;
    }

    private static (string[] Options, string[] Profile) ReadYoutubeWsProfile(string bundlePath, string mode)
    {
        if (string.Equals(mode, "disabled", StringComparison.OrdinalIgnoreCase))
        {
            return ([], []);
        }

        var path = Path.Combine(bundlePath, "service.bat");
        if (!File.Exists(path))
        {
            throw new InvalidDataException("The selected Zapret bundle does not provide YouTube WS settings.");
        }
        var lines = File.ReadAllLines(path);
        if (!ReadYoutubeWsModes(lines).TryGetValue(mode, out var selected))
        {
            throw new InvalidDataException("Select a YouTube WS mode from the managed Zapret package.");
        }

        string ReadAssignment(string name)
        {
            var prefix = $"set \"{name}=";
            return lines.Select(line => line.Trim())
                .FirstOrDefault(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && line.EndsWith('"') && line.Length > prefix.Length + 1)?[prefix.Length..^1]
                ?? throw new InvalidDataException($"The Zapret bundle is missing the {name} assignment.");
        }

        var profile = ReadAssignment("YoutubeWSProfile");
        if (!profile.Contains("%YoutubeWSActions%", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The Zapret bundle uses an unsupported YouTube WS profile format.");
        }
        return (
            Tokenize($"{ReadAssignment("YoutubeWSOptions")} {selected.Extra}"),
            Tokenize(profile.Replace("%YoutubeWSActions%", selected.Actions, StringComparison.Ordinal)));
    }

    private static string[] Tokenize(string arguments) =>
        ArgumentToken().Matches(arguments).Select(match => match.Value.Replace("\"", "")).ToArray();

    public static string ReadList(string bundlePath, string name)
    {
        if (!IsListName(name))
        {
            throw new InvalidDataException("Invalid Zapret list name.");
        }

        var path = Path.Combine(bundlePath, "lists", name);
        var item = new FileInfo(path);
        if (!item.Exists && DefaultUserList(name) is { } initialContent)
        {
            return initialContent;
        }
        if (item.LinkTarget != null || item.Length > MaxListSize)
        {
            throw new InvalidDataException("The Zapret list must be a local text file of at most 1 MiB.");
        }
        return File.ReadAllText(path);
    }

    public static void Validate(ZapretSettings settings)
    {
        if (!Enum.IsDefined(settings.GameMode)
            || !YoutubeWsModeName().IsMatch(settings.YoutubeWsMode)
            || settings.ProtectedNetworks.Any(network => !TryNetwork(network, out _))
            || settings.Lists.Any(pair => !IsListName(pair.Key) || Encoding.UTF8.GetByteCount(pair.Value) > MaxListSize))
        {
            throw new InvalidDataException("Check the Zapret game mode, list names and protected IP addresses or CIDRs.");
        }

        if (!settings.Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.BundlePath) || !Path.IsPathFullyQualified(settings.BundlePath)
            || !File.Exists(Path.Combine(settings.BundlePath, "bin", "winws2.exe"))
            || !GetPresets(settings.BundlePath).Contains(settings.Preset, StringComparer.OrdinalIgnoreCase)
            || !Directory.Exists(Path.Combine(settings.BundlePath, "lists")))
        {
            throw new InvalidDataException("Install the managed Zapret package and select an available preset.");
        }
    }

    public static bool TryNetwork(string text, out System.Net.IPNetwork network)
    {
        if (IPAddress.TryParse(text, out var address) && address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
        {
            network = new(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
            return true;
        }
        return System.Net.IPNetwork.TryParse(text, out network);
    }

    public static string[] BuildArguments(ZapretSettings settings, string listsDirectory, string networkFilter)
    {
        var preset = File.ReadAllLines(Path.Combine(settings.BundlePath, settings.Preset));
        var start = Array.FindIndex(preset, line => LaunchLine().IsMatch(line));
        if (start < 0)
        {
            throw new InvalidDataException("This preset does not contain a supported winws2 launch command.");
        }

        var command = new StringBuilder();
        var line = LaunchLine().Replace(preset[start], "").TrimEnd();
        for (var index = start; ; )
        {
            if (!line.EndsWith('^'))
            {
                command.Append(line);
                break;
            }

            command.Append(line.AsSpan(0, line.Length - 1)).Append(' ');
            do
            {
                if (++index >= preset.Length)
                {
                    throw new InvalidDataException("Incomplete winws2 command in the preset.");
                }
                line = preset[index].Trim();
            }
            while (line.Length == 0);
            if (!line.StartsWith("--", StringComparison.Ordinal) && !line.StartsWith('%'))
            {
                throw new InvalidDataException("Unsupported continuation in the winws2 preset.");
            }
        }

        // Read the Flowseal preset as data. Only the winws2 argument vector is imported.
        // Batch helpers and user-supplied shell commands are never launched.
        var enableTcp = settings.GameMode is ZapretGameMode.Tcp or ZapretGameMode.Both;
        var enableUdp = settings.GameMode is ZapretGameMode.Udp or ZapretGameMode.Both;
        var presetTokens = Tokenize(command.ToString());
        var youtube = presetTokens.Any(token => token is "%YoutubeWSOptions%" or "%YoutubeWSProfile%")
            ? ReadYoutubeWsProfile(settings.BundlePath, settings.YoutubeWsMode)
            : (Options: Array.Empty<string>(), Profile: Array.Empty<string>());
        var tokens = presetTokens.SelectMany(token => token switch
        {
            "%YoutubeWSOptions%" => youtube.Options,
            "%YoutubeWSProfile%" => youtube.Profile,
            _ => new[] { token },
        }).ToList();
        var result = new List<string>();
        var skipProfile = false;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--new" && index + 1 < tokens.Count)
            {
                var name = tokens[index + 1];
                skipProfile = (name == "--name=GameFilter TCP" && !enableTcp)
                    || (name == "--name=GameFilter UDP" && !enableUdp);
            }

            if (skipProfile)
            {
                continue;
            }

            token = token.Replace("%BIN%", Path.Combine(settings.BundlePath, "bin") + Path.DirectorySeparatorChar)
                .Replace("%LISTS%", listsDirectory + Path.DirectorySeparatorChar)
                .Replace("%LUA%", Path.Combine(settings.BundlePath, "lua") + Path.DirectorySeparatorChar)
                .Replace("%GameFilterTCP%", enableTcp ? "1024-65535" : "")
                .Replace("%GameFilterUDP%", enableUdp ? "1024-65535" : "")
                .TrimEnd(',');
            if (!token.StartsWith("--", StringComparison.Ordinal) || token.Contains('%')
                || token.StartsWith("--wf-raw", StringComparison.Ordinal)
                || token.StartsWith("--wf-filter-lan", StringComparison.Ordinal)
                || token.StartsWith("--wf-filter-loopback", StringComparison.Ordinal)
                || token.StartsWith("--wf-save", StringComparison.Ordinal))
            {
                throw new InvalidDataException("The preset has unsupported arguments or overrides protected packet filters.");
            }
            result.Add(token);
        }

        result.Add("--wf-raw-filter=" + networkFilter);
        return [.. result];
    }

    [GeneratedRegex(@"^(?:ipset|list)-[A-Za-z0-9_-]+\.txt$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ListName();

    [GeneratedRegex(@"^general(?: \([A-Za-z0-9 ]+\))?\.bat$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PresetName();

    [GeneratedRegex("^\\s*start\\s+\"[^\"]*\"\\s+/min\\s+\"%BIN%winws2\\.exe\"\\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaunchLine();

    [GeneratedRegex(@"(?:[^\s""]|""[^""]*"")+", RegexOptions.CultureInvariant)]
    private static partial Regex ArgumentToken();

    [GeneratedRegex(@"^set\s+""LOCAL_VERSION=([vV]?[0-9]+(?:\.[0-9]+){1,3})""\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseLine();

    [GeneratedRegex(@"^[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex YoutubeWsModeName();

    [GeneratedRegex(@"^\s*call\s+:youtube_ws_mode\s+(?<mode>[a-z][a-z0-9-]*)(?:\s+""(?<actions>[^""]*)"")?(?:\s+""(?<extra>[^""]*)"")?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex YoutubeWsModeLine();

    private sealed record YoutubeWsMode(string Actions, string Extra);
}
