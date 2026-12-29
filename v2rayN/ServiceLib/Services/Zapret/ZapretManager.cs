using ServiceLib.Services.Mcp;

namespace ServiceLib.Services.Zapret;

public sealed class ZapretManager
{
    public static ZapretManager Instance { get; } = new();
    private readonly SemaphoreSlim _processGate = new(1, 1);
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private Process? _process;
    private WindowsJobService? _job;
    private CancellationTokenSource? _watchdog;
    private string? _listsDirectory;
    private string _message = "Zapret is disabled.";
    private string? _latestRelease;
    private string? _installedRelease;
    private bool _retryableDnsFailure;

    private ZapretManager()
    {
    }

    private static string SettingsFile => Utils.GetConfigPath("zapret.json");

    public ZapretStatus Status
    {
        get
        {
            try
            {
                var running = Volatile.Read(ref _process) is { HasExited: false };
                return new(running, !running && _message == RunningMessage ? "Managed Zapret exited. See the v2rayN log." : _message,
                    _latestRelease, _installedRelease) { RetryableDnsFailure = _retryableDnsFailure };
            }
            catch (InvalidOperationException)
            {
                return new(false, _message, _latestRelease, _installedRelease);
            }
        }
    }

    private const string RunningMessage = "Managed Zapret is running.";

    public async Task<ZapretSettings> ReadSettingsAsync()
    {
        var path = SettingsFile;
        if (!File.Exists(path))
        {
            _installedRelease = null;
            return new();
        }
        var saved = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path), ZapretJsonContext.Default.ZapretSettings)
            ?? throw new InvalidDataException("Zapret settings are empty.");
        var settings = WithManagedBundle(saved);
        _installedRelease = settings.BundlePath.Length == 0 ? null : ZapretPackageStore.VersionOf(settings.PackageId);
        return settings;
    }

    public async Task SaveSettingsAsync(ZapretSettings settings)
    {
        settings = WithManagedBundle(settings);
        ZapretBundle.Validate(settings);
        await _settingsGate.WaitAsync();
        var temporary = SettingsFile + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(settings, ZapretJsonContext.Default.ZapretSettings));
            File.Move(temporary, SettingsFile, overwrite: true);
            _installedRelease = settings.BundlePath.Length == 0 ? null : ZapretPackageStore.VersionOf(settings.PackageId);
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    internal async Task<ZapretSettings> PrepareLatestPackageAsync(ZapretSettings current, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows() || !Utils.IsAdministrator())
        {
            throw new InvalidOperationException("Run v2rayN as administrator to install managed Zapret.");
        }

        var release = await ZapretPackageStore.ReadLatestAsync(cancellationToken);
        _latestRelease = release.Version;
        if (current.BundlePath.Length != 0 && Version.TryParse(ZapretPackageStore.VersionOf(current.PackageId), out var installed)
            && installed > Version.Parse(release.Version))
        {
            return current;
        }

        var path = await ZapretPackageStore.StageAsync(release, cancellationToken);
        var presets = GetPresets(path);
        return current with
        {
            PackageId = release.PackageId,
            BundlePath = path,
            Preset = presets.Contains(current.Preset, StringComparer.OrdinalIgnoreCase) ? current.Preset : "general.bat",
        };
    }

    private static ZapretSettings WithManagedBundle(ZapretSettings settings) =>
        settings with { BundlePath = ZapretPackageStore.Resolve(settings.PackageId) };

    public string[] GetPresets(string bundlePath) => ZapretBundle.GetPresets(bundlePath);

    public string[] GetYoutubeWsModes(string bundlePath) => ZapretBundle.GetYoutubeWsModes(bundlePath);

    public string[] GetLists(ZapretSettings settings) =>
        (settings.BundlePath.Length > 0 && Directory.Exists(Path.Combine(settings.BundlePath, "lists"))
            ? ZapretBundle.GetLists(settings.BundlePath) : [])
        .Concat(settings.Lists.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public string ReadList(ZapretSettings settings, string name) =>
        settings.Lists.TryGetValue(name, out var text) ? text
        : settings.BundlePath.Length > 0 ? ZapretBundle.ReadList(settings.BundlePath, name)
        : throw new InvalidDataException("Install managed Zapret before reading its default lists.");

    public async Task<ZapretStatus> ApplyAsync(ZapretSettings settings, bool vpnEnabled, IEnumerable<string> tunExclusions)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new(false, "Zapret integration requires Windows.");
        }

        await _processGate.WaitAsync();
        try
        {
            settings = WithManagedBundle(settings);
            if (!settings.Enabled)
            {
                await StopLockedAsync();
                return SetStatus("Zapret is disabled.");
            }
            if (!Utils.IsAdministrator())
            {
                return SetStatus("Run v2rayN as administrator to start Zapret.");
            }
            ZapretBundle.Validate(settings);
            await StopLockedAsync();
            if (HasExternalInstance())
            {
                return SetStatus("An external winws instance is running. Stop it before using managed Zapret.");
            }

            var networkFilter = await ZapretNetworkFilter.BuildAsync(settings, vpnEnabled, tunExclusions);
            var baseline = await CheckPathsAsync(vpnEnabled, CancellationToken.None);
            _listsDirectory = Path.Combine(Utils.GetConfigPath(), "zapret-runtime-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_listsDirectory);
            foreach (var name in GetLists(settings))
            {
                var text = ReadList(settings, name);
                if (string.IsNullOrWhiteSpace(text) && ZapretBundle.DefaultUserList(name) is { } placeholder)
                {
                    text = placeholder;
                }
                await File.WriteAllTextAsync(Path.Combine(_listsDirectory, name), text);
            }

            var bin = Path.Combine(settings.BundlePath, "bin");
            var start = new ProcessStartInfo(Path.Combine(bin, "winws2.exe"))
            {
                WorkingDirectory = bin,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var argument in ZapretBundle.BuildArguments(settings, _listsDirectory, networkFilter))
            {
                start.ArgumentList.Add(argument);
            }

            _ = SetStatus("Starting managed Zapret.");
            _job = new WindowsJobService();
            _process = Process.Start(start) ?? throw new InvalidOperationException("winws2 did not start.");
            _process.OutputDataReceived += LogOutput;
            _process.ErrorDataReceived += LogOutput;
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            if (!_job.AddProcess(_process.Handle))
            {
                throw new InvalidOperationException("Could not attach winws2 to the v2rayN process job.");
            }
            await Task.Delay(750);
            if (_process.HasExited)
            {
                throw new InvalidOperationException($"winws2 exited during startup with code {_process.ExitCode}. See the v2rayN log.");
            }
            var afterStart = await CheckPathsAsync(vpnEnabled, CancellationToken.None);
            if (Regressed(baseline, afterStart))
            {
                await StopLockedAsync();
                return SetStatus("Zapret stopped because a working network path failed after it started.");
            }

            var watchdog = new CancellationTokenSource();
            _watchdog = watchdog;
            _ = WatchConnectivityAsync(vpnEnabled, afterStart, watchdog.Token);
            return SetStatus(RunningMessage);
        }
        catch (Exception ex)
        {
            await StopLockedAsync();
            Logging.SaveLog(nameof(ZapretManager), ex);
            return SetStatus(ex is InvalidDataException or InvalidOperationException or ZapretDnsResolutionException
                ? ex.Message
                : "Zapret could not start with the protected network filter. See the v2rayN log.", ex is ZapretDnsResolutionException);
        }
        finally
        {
            _processGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _processGate.WaitAsync();
        try
        {
            await StopLockedAsync();
            SetStatus("Zapret is stopped.");
        }
        finally
        {
            _processGate.Release();
        }
    }

    public async Task CheckUpdateAsync()
    {
        try
        {
            var settings = await ReadSettingsAsync();
            if (string.IsNullOrWhiteSpace(settings.BundlePath))
            {
                return;
            }
            var latest = await ZapretPackageStore.ReadLatestAsync();
            var previous = _latestRelease;
            _latestRelease = latest.Version;
            if (Status.UpdateAvailable && _latestRelease != previous)
            {
                NoticeManager.Instance.Enqueue($"Zapret: {_installedRelease} → {_latestRelease}");
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Check Zapret update", ex);
        }
    }

    private ZapretStatus SetStatus(string message, bool retryableDnsFailure = false)
    {
        _message = message;
        _retryableDnsFailure = retryableDnsFailure;
        return Status;
    }

    private async Task StopLockedAsync()
    {
        var watchdog = Interlocked.Exchange(ref _watchdog, null);
        watchdog?.Cancel();
        watchdog?.Dispose();
        var process = Interlocked.Exchange(ref _process, null);
        if (process != null)
        {
            using (process)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
                {
                    Logging.SaveLog("Stop managed Zapret", ex);
                }
            }
        }
        if (OperatingSystem.IsWindows())
        {
            _job?.Dispose();
            _job = null;
        }
        if (_listsDirectory is { } path)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                _listsDirectory = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logging.SaveLog("Clean up managed Zapret lists", ex);
            }
        }
    }

    private static async Task<(bool System, bool Socks)> CheckPathsAsync(bool vpnEnabled, CancellationToken cancellationToken)
    {
        if (!vpnEnabled)
        {
            return ((await McpConnectivityProbe.CheckSystemAsync(cancellationToken)).Reached, false);
        }
        var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var result = await McpConnectivityProbe.CheckAsync(socksPort, cancellationToken);
        return (result.SystemPath.Reached, result.SocksPath.Reached);
    }

    private async Task WatchConnectivityAsync(bool vpnEnabled, (bool System, bool Socks) baseline, CancellationToken cancellationToken)
    {
        if (!baseline.System && !baseline.Socks)
        {
            return;
        }
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            var consecutiveFailures = 0;
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (!Status.Running)
                {
                    return;
                }
                var current = await CheckPathsAsync(vpnEnabled, cancellationToken);
                consecutiveFailures = Regressed(baseline, current) ? consecutiveFailures + 1 : 0;
                if (consecutiveFailures < 2)
                {
                    continue;
                }

                await _processGate.WaitAsync(cancellationToken);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await StopLockedAsync();
                    var message = "Zapret stopped after two failures on a previously working network path.";
                    SetStatus(message);
                    NoticeManager.Instance.Enqueue(message);
                }
                finally
                {
                    _processGate.Release();
                }
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Monitor managed Zapret connectivity", ex);
        }
    }

    private static bool Regressed((bool System, bool Socks) before, (bool System, bool Socks) after) =>
        before.System && !after.System || before.Socks && !after.Socks;

    private static bool HasExternalInstance()
    {
        var processes = Process.GetProcessesByName("winws").Concat(Process.GetProcessesByName("winws2")).ToArray();
        foreach (var process in processes)
        {
            process.Dispose();
        }
        return processes.Length > 0;
    }

    private static void LogOutput(object sender, DataReceivedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Data))
        {
            Logging.SaveLog("Zapret: " + args.Data);
        }
    }
}
