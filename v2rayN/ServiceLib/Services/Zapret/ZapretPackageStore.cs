using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ServiceLib.Services.Zapret;

internal sealed record ZapretRelease(string Version, int Size, string Digest, Uri Download)
{
    public string PackageId => $"{Version}-{Digest}";
}

internal static partial class ZapretPackageStore
{
    private const string Repository = "Flowseal/zapret-discord-youtube";
    private const string AssetPrefix = "zapret-discord-youtube-";
    private const int MaxDownloadSize = 32 * 1024 * 1024;
    private const int MaxExtractedSize = 96 * 1024 * 1024;
    private static readonly SemaphoreSlim _stageGate = new(1, 1);

    public static string? VersionOf(string? packageId) =>
        packageId != null && PackageIdPattern().Match(packageId) is { Success: true } match
            ? match.Groups["version"].Value
            : null;

    public static string Resolve(string? packageId)
    {
        if (!OperatingSystem.IsWindows() || VersionOf(packageId) == null)
        {
            return "";
        }

        var root = GetRoot(create: false);
        var package = new DirectoryInfo(Path.Combine(root, packageId!));
        if (!package.Exists)
        {
            return "";
        }
        RejectReparsePoint(package);
        return package.FullName;
    }

    public static async Task<ZapretRelease> ReadLatestAsync(CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        return ParseRelease(json.RootElement);
    }

    internal static ZapretRelease ParseRelease(JsonElement json)
    {
        var tag = json.GetProperty("tag_name").GetString();
        var version = tag?.TrimStart('v');
        if (tag == null || version == null || !Version.TryParse(version, out var parsedVersion)
            || parsedVersion.ToString() != version || (tag != version && tag != $"v{version}"))
        {
            throw new InvalidDataException("This Zapret release tag has an unsupported format.");
        }

        var name = $"{AssetPrefix}{version}.zip";
        var expectedUrl = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
        foreach (var asset in json.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name)
            {
                continue;
            }

            var size = asset.GetProperty("size").GetInt32();
            var digest = asset.GetProperty("digest").GetString();
            if (size is < 1 or > MaxDownloadSize || digest is not { Length: 71 }
                || !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest.AsSpan(7).ToString().All(Uri.IsHexDigit)
                || asset.GetProperty("browser_download_url").GetString() != expectedUrl)
            {
                throw new InvalidDataException("The ZIP release asset is missing a valid SHA-256 digest or source URL.");
            }

            return new(version, size, digest[7..].ToLowerInvariant(), new Uri(expectedUrl));
        }

        throw new InvalidDataException("The release does not provide the supported Windows Zapret ZIP.");
    }

    public static async Task<string> StageAsync(ZapretRelease release, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows() || !Utils.IsAdministrator())
        {
            throw new InvalidOperationException("Run v2rayN as administrator to install managed Zapret.");
        }
        if (VersionOf(release.PackageId) == null || release.Size is < 1 or > MaxDownloadSize)
        {
            throw new InvalidDataException("The Zapret package identity or size is invalid.");
        }
        await _stageGate.WaitAsync(cancellationToken);
        try
        {
            var root = GetRoot(create: true);
            if (Resolve(release.PackageId) is { Length: > 0 } installed)
            {
                ValidatePackage(installed, release.Version);
                return installed;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var client = CreateClient();
            using var response = await client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var bytes = new byte[release.Size];
            await stream.ReadExactlyAsync(bytes, timeout.Token);
            if (await stream.ReadAsync(new byte[1], timeout.Token) != 0)
            {
                throw new InvalidDataException("The Zapret ZIP is larger than the published release asset.");
            }
            VerifyDigest(bytes, release.Digest);

            var stage = Path.Combine(root, ".stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                using var archive = new MemoryStream(bytes, writable: false);
                Extract(archive, stage, AssetPrefix + release.Version);
                ValidatePackage(stage, release.Version);
                var target = Path.Combine(root, release.PackageId);
                Directory.Move(stage, target);
                return target;
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    try
                    {
                        Directory.Delete(stage, recursive: true);
                    }
                    catch (IOException ex)
                    {
                        Logging.SaveLog("Clean up staged Zapret package", ex);
                    }
                }
            }
        }
        finally
        {
            _stageGate.Release();
        }
    }

    internal static void VerifyDigest(byte[] bytes, string expectedDigest)
    {
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The downloaded Zapret ZIP does not match the published SHA-256 digest.");
        }
    }

    internal static void Extract(Stream zip, string target, string wrapper)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 1 or > 2048 || archive.Entries.Sum(entry => entry.Length) > MaxExtractedSize)
        {
            throw new InvalidDataException("The Zapret ZIP exceeds the supported package size.");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)) + Path.DirectorySeparatorChar;
        var prefix = wrapper + "/";
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Contains(':')
                || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0
                || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
            {
                throw new InvalidDataException("The Zapret ZIP contains an unsupported file path or link.");
            }
            var relative = name[prefix.Length..];
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                || relative.Split('/').Any(part => part is "." or ".."))
            {
                throw new InvalidDataException("The Zapret ZIP contains a path outside the package.");
            }
            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
    }

    internal static void ValidatePackage(string root, string? version = null)
    {
        var required = new[] { "winws2.exe", "WinDivert.dll", "WinDivert64.sys", "cygwin1.dll" };
        if (required.Any(file => !File.Exists(Path.Combine(root, "bin", file)))
            || !Directory.Exists(Path.Combine(root, "lua")) || !Directory.Exists(Path.Combine(root, "lists")))
        {
            throw new InvalidDataException("The Zapret ZIP is missing files required by winws2.");
        }
        if (version != null && ZapretBundle.ReadInstalledRelease(root) is { } reported
            && !string.Equals(reported.TrimStart('v', 'V'), version, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The version inside the Zapret ZIP differs from the release tag.");
        }
        var settings = new ZapretSettings { Enabled = true, BundlePath = root };
        ZapretBundle.Validate(settings);
        _ = ZapretBundle.BuildArguments(settings, Path.Combine(root, "lists"), "(ifIdx == 1)");
    }

    private static HttpClient CreateClient()
    {
        var client = HttpClientHelper.Instance.GetHttpClient(useProxy: false);
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("v2rayN", "1.0"));
        return client;
    }

    [SupportedOSPlatform("windows")]
    private static string GetRoot(bool create)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!Path.IsPathFullyQualified(programFiles))
        {
            throw new InvalidOperationException("Windows Program Files is unavailable.");
        }

        var root = new DirectoryInfo(Path.Combine(programFiles, "v2rayN-Zapret"));
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        if (!root.Exists && create)
        {
            var rights = new DirectorySecurity();
            rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            rights.SetOwner(admins);
            var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (var identity in new[] { admins, system })
            {
                rights.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                    inheritance, PropagationFlags.None, AccessControlType.Allow));
            }
            foreach (var identity in new[] { new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), new SecurityIdentifier("S-1-3-4") })
            {
                rights.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.ReadAndExecute,
                    inheritance, PropagationFlags.None, AccessControlType.Allow));
            }
            root.Create(rights);
            root.Refresh();
        }
        if (root.Exists)
        {
            RejectReparsePoint(root);
            var permissions = root.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            var owner = permissions.GetOwner(typeof(SecurityIdentifier));
            var writeRights = FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
                | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            if ((!admins.Equals(owner) && !system.Equals(owner))
                || permissions.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>()
                    .Any(rule => rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & writeRights) != 0
                        && !admins.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference)))
            {
                throw new UnauthorizedAccessException("The managed Zapret folder is writable by accounts other than administrators.");
            }
        }
        return root.FullName;
    }

    private static void RejectReparsePoint(FileSystemInfo path)
    {
        if ((path.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new UnauthorizedAccessException("The managed Zapret package folder cannot be a link.");
        }
    }

    [GeneratedRegex(@"^(?<version>[0-9]+(?:\.[0-9]+){1,3})-[a-f0-9]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageIdPattern();
}
