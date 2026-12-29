namespace ServiceLib.Services.Mcp;

internal sealed class McpTunTrial(
    Config config,
    Func<Task<bool>> reload,
    Func<Func<bool>, Action, Task<int>> save,
    Func<CancellationToken, Task<bool>> checkConnectivity,
    Func<int> getSocksPort,
    TimeSpan? confirmationWindow = null)
{
    private readonly TimeSpan _confirmationWindow = confirmationWindow ?? TimeSpan.FromSeconds(90);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private Trial? _active;
    private string? _lastOutcome;
    public bool HasPendingChange => Volatile.Read(ref _active) != null;

    public Config GetRuntimeConfig()
    {
        var trial = Volatile.Read(ref _active);
        if (trial == null || !MatchesCurrentSettings(trial))
        {
            return config;
        }

        var candidate = JsonUtils.DeepCopy(config) ?? throw new InvalidOperationException("Unable to copy the Desktop configuration.");
        Apply(candidate, trial.Candidate);
        return candidate;
    }

    public void Stop() => _shutdown.Cancel();

    public async Task<McpDesktopReply> ExecuteAsync(McpDesktopRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            if (_shutdown.IsCancellationRequested)
            {
                return new("unavailable", "Desktop is shutting down.");
            }

            if (_active is { } current && IsExpired(current))
            {
                await RollBackAsync("Confirmation window expired.");
            }

            return request.Operation switch
            {
                "status" => Status(),
                "begin" or "begin_proxy_domains" => await BeginAsync(request),
                "confirm" => await ConfirmAsync(request),
                "rollback" when _active is { } trial && request.ChangeId == trial.Id =>
                    await RollBackAsync("Rollback requested."),
                "rollback" => new("invalid_change", "No pending change matches this ID."),
                _ => new("invalid_request", "Unknown Desktop operation."),
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    private McpDesktopReply Status()
    {
        var saved = Snapshot();
        return new(_active == null ? "ready" : "pending", _lastOutcome, ExpiresAt: _active?.ExpiresAt,
            SocksPort: getSocksPort(), TunEnabled: config.TunModeItem.EnableTun,
            ExcludeAddresses: saved.ExcludeAddresses, StrictRoute: saved.StrictRoute, ProxyDomains: saved.ProxyDomains);
    }

    private async Task<McpDesktopReply> BeginAsync(McpDesktopRequest request)
    {
        if (_active != null)
        {
            return new("busy", "Another change is awaiting confirmation.", ExpiresAt: _active.ExpiresAt);
        }

        if (!config.TunModeItem.EnableTun)
        {
            return new("invalid_request", "Enable TUN in Desktop before testing changes to its settings.");
        }

        if (request.ExcludeAddresses?.Any(address => !System.Net.IPNetwork.TryParse(address, out _)) == true)
        {
            return new("invalid_request", "Every route exclusion must be a network in CIDR notation.");
        }
        if (request.Operation == "begin_proxy_domains"
            && (request.ProxyDomains is not { Length: > 0 } || request.ProxyDomains.Any(domain => !IsDomain(domain))))
        {
            return new("invalid_request", "Provide DNS domain names without URL schemes, paths or wildcards.");
        }

        var baseline = Snapshot();
        var candidate = new Settings(request.StrictRoute ?? baseline.StrictRoute,
            request.ExcludeAddresses?.Distinct(StringComparer.Ordinal).ToArray() ?? baseline.ExcludeAddresses,
            request.Operation == "begin_proxy_domains"
                ? baseline.ProxyDomains.Concat(request.ProxyDomains!).Select(domain => domain.ToLowerInvariant())
                    .Distinct(StringComparer.Ordinal).ToArray()
                : baseline.ProxyDomains);
        if (SameSettings(baseline, candidate))
        {
            return new("unchanged", "The requested settings already match Desktop.");
        }

        var trial = new Trial(Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow + _confirmationWindow,
            config.IndexId, baseline, candidate);
        Volatile.Write(ref _active, trial);
        _lastOutcome = null;
        _ = ExpireAsync(trial);

        try
        {
            if (await reload() && await checkConnectivity(_shutdown.Token)
                && !IsExpired(trial) && MatchesCurrentSettings(trial) && !_shutdown.IsCancellationRequested)
            {
                return new("pending", "Both paths responded. Explicit OK is required to save this change.",
                    trial.Id, trial.ExpiresAt, getSocksPort(), true, candidate.ExcludeAddresses,
                    candidate.StrictRoute, ProxyDomains: candidate.ProxyDomains);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpTunTrial), ex);
        }

        return await RollBackAsync("The trial did not complete successfully within its confirmation window.");
    }

    private async Task<McpDesktopReply> ConfirmAsync(McpDesktopRequest request)
    {
        if (_active is not { } trial || request.ChangeId != trial.Id)
        {
            return new("invalid_change", "No pending change matches this ID.");
        }

        if (!string.Equals(request.Confirmation, "OK", StringComparison.Ordinal))
        {
            return new("confirmation_required", "Send the exact text OK with the change ID.", ExpiresAt: trial.ExpiresAt);
        }

        try
        {
            if (!MatchesCurrentSettings(trial) || !await checkConnectivity(_shutdown.Token))
            {
                return await RollBackAsync("Connectivity or the Desktop settings changed.");
            }

            if (await save(() =>
                {
                    if (IsExpired(trial) || !MatchesCurrentSettings(trial) || _shutdown.IsCancellationRequested)
                    {
                        return false;
                    }

                    Apply(config, trial.Candidate);
                    return true;
                },
                () =>
                {
                    if (SameSettings(Snapshot(), trial.Candidate))
                    {
                        Apply(config, trial.Baseline);
                    }
                }) == 0)
            {
                Volatile.Write(ref _active, null);
                _lastOutcome = "Change confirmed and saved.";
                return new("committed", _lastOutcome, trial.Id);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpTunTrial), ex);
        }

        return await RollBackAsync("Desktop could not save the change within its confirmation window.");
    }

    private async Task ExpireAsync(Trial trial)
    {
        try
        {
            await Task.Delay(_confirmationWindow, _shutdown.Token);
            await _gate.WaitAsync(_shutdown.Token);
            try
            {
                if (_active == trial && !_shutdown.IsCancellationRequested)
                {
                    await RollBackAsync("Confirmation window expired.");
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
    }

    private async Task<McpDesktopReply> RollBackAsync(string reason)
    {
        Volatile.Write(ref _active, null);
        if (!_shutdown.IsCancellationRequested)
        {
            try
            {
                if (await reload())
                {
                    _lastOutcome = $"{reason} Desktop reloaded the saved settings.";
                    Logging.SaveLog(_lastOutcome);
                    return new("rolled_back", _lastOutcome);
                }
            }
            catch (Exception ex)
            {
                Logging.SaveLog(nameof(McpTunTrial), ex);
            }
        }

        _lastOutcome = $"{reason} The trial is inactive, but Desktop did not verify a reload of the saved settings.";
        Logging.SaveLog(_lastOutcome);
        return new("rollback_unverified", _lastOutcome);
    }

    private bool IsExpired(Trial trial) => Stopwatch.GetElapsedTime(trial.Started) >= _confirmationWindow;

    private bool MatchesCurrentSettings(Trial trial) =>
        config.TunModeItem.EnableTun && config.IndexId == trial.ProfileId && SameSettings(Snapshot(), trial.Baseline);

    private Settings Snapshot() =>
        new(config.TunModeItem.StrictRoute, config.TunModeItem.RouteExcludeAddress?.ToArray() ?? [],
            config.RoutingBasicItem?.ProxyDomainOverrides?.ToArray() ?? []);

    private static bool SameSettings(Settings left, Settings right) =>
        left.StrictRoute == right.StrictRoute && left.ExcludeAddresses.SequenceEqual(right.ExcludeAddresses)
        && left.ProxyDomains.SequenceEqual(right.ProxyDomains);

    private static bool IsDomain(string? value) =>
        value is { Length: > 0 and <= 253 } && value.Contains('.') && Uri.CheckHostName(value) == UriHostNameType.Dns
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-');

    private static void Apply(Config target, Settings settings)
    {
        target.TunModeItem.StrictRoute = settings.StrictRoute;
        target.TunModeItem.RouteExcludeAddress = [.. settings.ExcludeAddresses];
        if (target.RoutingBasicItem?.ProxyDomainOverrides != null || settings.ProxyDomains.Length > 0)
        {
            target.RoutingBasicItem ??= new();
            target.RoutingBasicItem.ProxyDomainOverrides = [.. settings.ProxyDomains];
        }
    }

    private sealed record Settings(bool StrictRoute, string[] ExcludeAddresses, string[] ProxyDomains);

    private sealed record Trial(Guid Id, long Started, DateTimeOffset ExpiresAt, string? ProfileId,
        Settings Baseline, Settings Candidate);
}
