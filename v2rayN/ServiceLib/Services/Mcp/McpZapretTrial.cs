using ServiceLib.Services.Zapret;

namespace ServiceLib.Services.Mcp;

internal sealed class McpZapretTrial(Func<ZapretSettings, Task<ZapretStatus>> apply,
    Func<CancellationToken, Task<bool>> connectivity, ZapretManager manager)
{
    private static readonly TimeSpan ConfirmationWindow = TimeSpan.FromSeconds(90);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Trial? _active;
    private string? _lastOutcome;

    public ZapretSettings? Candidate => Volatile.Read(ref _active)?.Candidate;
    public bool HasPendingChange => Candidate != null;

    public void Stop() => _stop.Cancel();

    public async Task<McpDesktopReply> ExecuteAsync(McpDesktopRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            if (!OperatingSystem.IsWindows() || _stop.IsCancellationRequested)
            {
                return new("unavailable", "Managed Zapret requires Windows Desktop.");
            }
            if (_active is { } expiring && IsExpired(expiring))
            {
                await RollBackAsync("Zapret confirmation window expired.");
            }

            var saved = await manager.ReadSettingsAsync();
            return request.Operation switch
            {
                "zapret_status" => Status(saved),
                "zapret_list" when request.ListName is { } name =>
                    new("ready", ListContent: manager.ReadList(saved, name)),
                "zapret_begin" when request.Zapret is { } patch => await BeginAsync(saved, patch),
                "zapret_confirm" => await ConfirmAsync(saved, request),
                "zapret_rollback" when _active is { } pending && request.ChangeId == pending.Id =>
                    await RollBackAsync("Zapret rollback requested."),
                _ => new("invalid_request", "Unknown Zapret operation or change ID."),
            };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            Logging.SaveLog(nameof(McpZapretTrial), ex);
            return new("invalid_request", "Unable to read or apply those Zapret settings. Check the bundle folder, preset and list name.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private McpDesktopReply Status(ZapretSettings saved)
    {
        var status = manager.Status;
        var presets = Directory.Exists(saved.BundlePath) ? manager.GetPresets(saved.BundlePath) : [];
        var youtubeModes = Directory.Exists(saved.BundlePath) ? manager.GetYoutubeWsModes(saved.BundlePath) : [];
        return new(_active == null ? "ready" : "pending", _lastOutcome, ExpiresAt: _active?.ExpiresAt,
            Zapret: new(saved.Enabled, status.Running, status.Message, saved.BundlePath, saved.Preset,
                saved.GameMode, saved.ProtectedNetworks, presets, manager.GetLists(saved), status.LatestRelease,
                status.InstalledRelease, status.UpdateAvailable, saved.YoutubeWsMode, youtubeModes));
    }

    private async Task<McpDesktopReply> BeginAsync(ZapretSettings saved, McpZapretPatch patch)
    {
        if (_active != null)
        {
            return new("busy", "Another Zapret change is pending.", ExpiresAt: _active.ExpiresAt);
        }
        if (string.IsNullOrWhiteSpace(saved.BundlePath))
        {
            return new("invalid_request", "Install managed Zapret from the v2rayN settings first.");
        }
        if ((patch.ListName == null) != (patch.ListContent == null)
            || patch.ListName is { } listName && !ZapretBundle.IsListName(listName))
        {
            return new("invalid_request", "Supply the name and content of a supported Zapret text list.");
        }
        if (patch.Preset != null && !manager.GetPresets(saved.BundlePath).Contains(patch.Preset, StringComparer.OrdinalIgnoreCase))
        {
            return new("invalid_request", "Choose a preset already available in the trusted bundle.");
        }
        if (patch.YoutubeWsMode != null
            && !manager.GetYoutubeWsModes(saved.BundlePath).Contains(patch.YoutubeWsMode, StringComparer.OrdinalIgnoreCase))
        {
            return new("invalid_request", "Choose a YouTube WS mode already available in the trusted bundle.");
        }

        var lists = new Dictionary<string, string>(saved.Lists, StringComparer.OrdinalIgnoreCase);
        if (patch.ListName is { } name && patch.ListContent is { } text)
        {
            lists[name] = text;
        }
        var candidate = saved with
        {
            Enabled = patch.Enabled ?? saved.Enabled,
            Preset = patch.Preset ?? saved.Preset,
            GameMode = patch.GameMode ?? saved.GameMode,
            YoutubeWsMode = patch.YoutubeWsMode ?? saved.YoutubeWsMode,
            ProtectedNetworks = patch.ProtectedNetworks ?? saved.ProtectedNetworks,
            Lists = lists,
        };
        ZapretBundle.Validate(candidate);

        var trial = new Trial(Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow + ConfirmationWindow, saved, candidate);
        Volatile.Write(ref _active, trial);
        _lastOutcome = null;
        _ = ExpireAsync(trial);
        try
        {
            var status = await apply(candidate);
            if (status.Running == candidate.Enabled && await connectivity(_stop.Token) && !IsExpired(trial))
            {
                return new("pending", "Zapret trial is active. Send OK with the change ID to save.", trial.Id, trial.ExpiresAt);
            }
            return await RollBackAsync(status.Running != candidate.Enabled ? status.Message : "The connectivity check failed.");
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpZapretTrial), ex);
            return await RollBackAsync("The Zapret trial was interrupted.");
        }
    }

    private async Task<McpDesktopReply> ConfirmAsync(ZapretSettings saved, McpDesktopRequest request)
    {
        if (_active is not { } pending || pending.Id != request.ChangeId)
        {
            return new("invalid_change", "No pending Zapret change matches this ID.");
        }
        if (!string.Equals(request.Confirmation, "OK", StringComparison.Ordinal))
        {
            return new("confirmation_required", "Send the exact text OK with the change ID.", ExpiresAt: pending.ExpiresAt);
        }

        try
        {
            if (JsonSerializer.Serialize(saved, ZapretJsonContext.Default.ZapretSettings)
                != JsonSerializer.Serialize(pending.Baseline, ZapretJsonContext.Default.ZapretSettings)
                || manager.Status.Running != pending.Candidate.Enabled
                || !await connectivity(_stop.Token) || IsExpired(pending))
            {
                return await RollBackAsync("Saved settings, Zapret status or connectivity changed before confirmation.");
            }
            await manager.SaveSettingsAsync(pending.Candidate);
            Volatile.Write(ref _active, null);
            _lastOutcome = "Zapret change confirmed and saved.";
            return new("committed", _lastOutcome, pending.Id);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpZapretTrial), ex);
            return await RollBackAsync("Could not save the confirmed Zapret settings.");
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
                    await RollBackAsync("Zapret confirmation window expired.");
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
        Volatile.Write(ref _active, null);
        try
        {
            if (!_stop.IsCancellationRequested)
            {
                var saved = await manager.ReadSettingsAsync();
                var status = await apply(saved);
                if (status.Running == saved.Enabled)
                {
                    _lastOutcome = reason + " Restored saved Zapret settings.";
                    return new("rolled_back", _lastOutcome);
                }
                _lastOutcome = reason + " " + status.Message;
                return new("rollback_unverified", _lastOutcome);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpZapretTrial), ex);
        }
        _lastOutcome = reason + " Could not verify the Zapret rollback.";
        return new("rollback_unverified", _lastOutcome);
    }

    private static bool IsExpired(Trial trial) => Stopwatch.GetElapsedTime(trial.Started) >= ConfirmationWindow;

    private sealed record Trial(Guid Id, long Started, DateTimeOffset ExpiresAt, ZapretSettings Baseline, ZapretSettings Candidate);
}
