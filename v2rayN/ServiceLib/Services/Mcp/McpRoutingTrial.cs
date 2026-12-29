namespace ServiceLib.Services.Mcp;

internal sealed class McpRoutingTrial(Config config, Func<Task<bool>> reload,
    Func<CancellationToken, Task<bool>> connectivity, Action refreshMenu)
{
    private static readonly TimeSpan ConfirmationWindow = TimeSpan.FromSeconds(90);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Trial? _active;
    private volatile bool _rollingBack;
    private string? _lastOutcome;

    public bool HasPendingChange => _rollingBack || Volatile.Read(ref _active) != null;

    public (Config Config, RoutingItem? Routing) GetRuntimeContext(Config savedConfig)
    {
        var trial = Volatile.Read(ref _active);
        if (trial?.RemoveLegacyProxyDomains != true)
        {
            return (savedConfig, trial?.Routing);
        }

        var candidate = JsonUtils.DeepCopy(savedConfig)
            ?? throw new InvalidOperationException("Unable to copy the Desktop configuration.");
        candidate.RoutingBasicItem.ProxyDomainOverrides = null;
        return (candidate, trial.Routing);
    }

    public void Stop() => _stop.Cancel();

    public async Task<McpDesktopReply> ExecuteAsync(McpDesktopRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            if (_stop.IsCancellationRequested)
            {
                return new("unavailable", "Desktop is shutting down.");
            }
            if (_active is { } expiring && IsExpired(expiring))
            {
                await RollBackAsync("Routing confirmation window expired.");
            }

            return request.Operation switch
            {
                "routing_list" => await ListAsync(),
                "routing_begin" when request.Routing is { } edit => await BeginAsync(edit),
                "routing_confirm" => await ConfirmAsync(request),
                "routing_rollback" when _active is { } pending && request.ChangeId == pending.Id =>
                    await RollBackAsync("Routing rollback requested."),
                _ => new("invalid_request", "Unknown routing operation or change ID."),
            };
        }
        catch (InvalidDataException ex)
        {
            return new("invalid_request", ex.Message);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpRoutingTrial), ex);
            return new("failed", "Unable to read or save routing presets. See the Desktop log.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<McpDesktopReply> ListAsync()
    {
        var saved = await ConfigDbQuery.RoutingItems() ?? [];
        return new(_active == null ? "ready" : "pending", _lastOutcome, _active?.Id, _active?.ExpiresAt,
            Routing: new(McpRoutingStore.Revision(saved), saved.Select(McpRoutingStore.Describe).ToArray(), GetLegacyDomains()));
    }

    private async Task<McpDesktopReply> BeginAsync(McpRoutingEdit edit)
    {
        if (_active != null)
        {
            return new("busy", "Another routing change is pending.", _active.Id, _active.ExpiresAt);
        }

        var baseline = (await ConfigDbQuery.RoutingItems() ?? []).ToArray();
        if (McpRoutingStore.Revision(baseline) != edit.Revision)
        {
            return new("conflict", "Routing presets changed. Read routing_list again before editing.");
        }
        var candidate = McpRoutingStore.Prepare(edit.Presets, baseline);
        var legacy = GetLegacyDomains();
        var removeLegacy = edit.RemoveLegacyProxyDomains && legacy.Length > 0;
        var routing = candidate.Single(preset => preset.IsActive);
        if (removeLegacy && !McpRoutingStore.ReplacesLegacyDomains(routing, legacy))
        {
            return new("invalid_request", "The first enabled rule in the active preset must be an unrestricted proxy rule for all legacy domains.");
        }

        if (!config.VpnEnabled || (!removeLegacy && McpRoutingStore.SameRuntime(baseline.FirstOrDefault(preset => preset.IsActive), routing)))
        {
            if (removeLegacy)
            {
                return new("unavailable", "Enable the VPN to test migration of the legacy proxy domains.");
            }
            return await McpRoutingStore.ReplaceAsync(edit.Revision, candidate)
                ? Saved(null)
                : new("conflict", "Routing presets changed. Read routing_list again before editing.");
        }

        var trial = new Trial(Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow + ConfirmationWindow,
            edit.Revision, baseline, candidate, routing, legacy, removeLegacy);
        Volatile.Write(ref _active, trial);
        _lastOutcome = null;
        _ = ExpireAsync(trial);
        try
        {
            if (!await reload())
            {
                return await RollBackAsync("Unable to reload the core with the candidate routing.");
            }
            // TUN routes and the local SOCKS listener can settle after the core starts.
            for (var attempt = 0; attempt < 4 && !IsExpired(trial); attempt++)
            {
                if (await connectivity(_stop.Token) && !IsExpired(trial))
                {
                    return new("pending", "Routing trial is active. Send OK with the change ID to save.", trial.Id, trial.ExpiresAt);
                }
                if (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), _stop.Token);
                }
            }
            return await RollBackAsync("System HTTPS or SOCKS did not recover during the routing trial.");
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpRoutingTrial), ex);
            return await RollBackAsync("The routing trial was interrupted.");
        }
    }

    private async Task<McpDesktopReply> ConfirmAsync(McpDesktopRequest request)
    {
        if (_active is not { } pending || pending.Id != request.ChangeId)
        {
            return new("invalid_change", "No pending routing change matches this ID.");
        }
        if (request.Confirmation != "OK")
        {
            return new("confirmation_required", "Send the exact text OK with the change ID.", pending.Id, pending.ExpiresAt);
        }

        try
        {
            if (!GetLegacyDomains().SequenceEqual(pending.LegacyProxyDomains)
                || !await connectivity(_stop.Token) || IsExpired(pending))
            {
                return await RollBackAsync("Legacy settings or connectivity changed before confirmation.");
            }
            if (!await McpRoutingStore.ReplaceAsync(pending.Revision, pending.Candidate))
            {
                return await RollBackAsync("Routing presets changed in Desktop before confirmation.");
            }
            if (pending.RemoveLegacyProxyDomains && !await ClearLegacyDomainsAsync(pending))
            {
                return await RollBackAsync("Unable to clear the legacy proxy domains.");
            }
            Volatile.Write(ref _active, null);
            return Saved(pending.Id);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpRoutingTrial), ex);
            return await RollBackAsync("Unable to save the routing trial.");
        }
    }

    private async Task<bool> ClearLegacyDomainsAsync(Trial pending)
    {
        var previous = config.RoutingBasicItem.ProxyDomainOverrides;
        var saved = false;
        try
        {
            saved = await ConfigTextHandler.SaveConfigWithUpdate(
                () =>
                {
                    if (!GetLegacyDomains().SequenceEqual(pending.LegacyProxyDomains))
                    {
                        return false;
                    }
                    config.RoutingBasicItem.ProxyDomainOverrides = null;
                    return true;
                },
                () => config.RoutingBasicItem.ProxyDomainOverrides = previous) == 0;
            return saved;
        }
        finally
        {
            if (!saved)
            {
                await McpRoutingStore.ReplaceAsync(McpRoutingStore.Revision(pending.Candidate), pending.Baseline);
            }
        }
    }

    private async Task ExpireAsync(Trial pending)
    {
        try
        {
            await Task.Delay(ConfirmationWindow, _stop.Token);
            await _gate.WaitAsync(_stop.Token);
            try
            {
                if (_active == pending)
                {
                    await RollBackAsync("Routing confirmation window expired.");
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private async Task<McpDesktopReply> RollBackAsync(string reason)
    {
        _rollingBack = true;
        Volatile.Write(ref _active, null);
        try
        {
            if (!_stop.IsCancellationRequested && await reload())
            {
                _lastOutcome = reason + " Reloaded saved routing.";
                return new("rolled_back", _lastOutcome);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpRoutingTrial), ex);
        }
        finally
        {
            _rollingBack = false;
        }
        _lastOutcome = reason + " Unable to verify the reload of saved routing.";
        return new("rollback_unverified", _lastOutcome);
    }

    private McpDesktopReply Saved(Guid? id)
    {
        refreshMenu();
        _lastOutcome = "Routing presets saved.";
        return new("committed", _lastOutcome, id);
    }

    private string[] GetLegacyDomains() => config.RoutingBasicItem.ProxyDomainOverrides?.ToArray() ?? [];

    private static bool IsExpired(Trial trial) => Stopwatch.GetElapsedTime(trial.Started) >= ConfirmationWindow;

    private sealed record Trial(Guid Id, long Started, DateTimeOffset ExpiresAt, string Revision, RoutingItem[] Baseline,
        RoutingItem[] Candidate, RoutingItem Routing, string[] LegacyProxyDomains, bool RemoveLegacyProxyDomains);
}
