using System.Globalization;
using ServiceLib.Services.Mcp;
using ServiceLib.Services.Zapret;

namespace ServiceLib.ViewModels;

public partial class MainWindowViewModel : MyReactiveObject
{
    public Interaction<RxVoid, string?> ReadTextFromClipboardInteraction { get; } = new();
    public Interaction<RxVoid, byte[]?> ScanScreenInteraction { get; } = new();
    public Interaction<RxVoid, string?> BrowseImageFileInteraction { get; } = new();
    public Interaction<bool?, RxVoid> ShowHideWindowInteraction { get; } = new();

    public bool DesignMode { get; set; }

    public ProfilesViewModel ProfilesViewModel { get; } = new();
    public MsgViewModel MsgViewModel { get; } = new();
    public ClashProxiesViewModel ClashProxiesViewModel { get; } = new();
    public ClashConnectionsViewModel ClashConnectionsViewModel { get; } = new();
    public CheckUpdateViewModel CheckUpdateViewModel { get; } = new();
    public BackupAndRestoreViewModel BackupAndRestoreViewModel { get; } = new();
    public SubscriptionWorkflowViewModel SubscriptionWorkflowViewModel { get; }
    public StatusBarViewModel StatusBarViewModel { get; } = StatusBarViewModel.Instance;
    public ReactiveCommand<RxVoid, RxVoid> ToggleVpnCmd { get; }
    [Reactive] public partial string ToggleVpnLabel { get; set; }

    #region Menu

    //servers
    public ReactiveCommand<RxVoid, RxVoid> AddVmessServerCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> AddVlessServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddShadowsocksServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddSocksServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddHttpServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddTrojanServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddHysteria2ServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddTuicServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddWireguardServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddAnytlsServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddNaiveServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddMasqueServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddCustomServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddCustomOutboundServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddPolicyGroupServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddProxyChainServerCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaClipboardCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> AddServerViaImageCmd { get; }

    //Subscription
    public ReactiveCommand<RxVoid, RxVoid> SubSettingCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> SubUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubUpdateViaProxyCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubGroupUpdateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SubGroupUpdateViaProxyCmd { get; }

    [Reactive] public partial string SubscriptionUpdateStatus { get; set; }
    [Reactive] public partial bool HasSubscriptionUpdateStatus { get; set; }
    [Reactive] public partial bool IsSubscriptionUpdateRunning { get; set; }

    private readonly Dictionary<Guid, string> _activeSubscriptionUpdates = new();

    //Setting
    public ReactiveCommand<RxVoid, RxVoid> OptionSettingCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RoutingSettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> DNSSettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> FullConfigTemplateCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> GlobalHotkeySettingCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RebootAsAdminCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearServerStatisticsCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenTheFileLocationCmd { get; }

    //Presets
    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetDefaultCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetRussiaCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> RegionalPresetIranCmd { get; }

    public ReactiveCommand<RxVoid, RxVoid> ReloadCmd { get; }

    [Reactive]
    public partial bool BlReloadEnabled { get; set; }

    [Reactive]
    public partial bool ShowClashUI { get; set; }

    [Reactive]
    public partial int TabMainSelectedIndex { get; set; }

    [Reactive] public partial bool BlIsWindows { get; set; }

    [Reactive] public partial bool BlNewUpdate { get; set; }

    [Reactive] public partial EGirdOrientation MainGirdOrientation { get; set; }

    #endregion Menu

    #region Init

    public MainWindowViewModel()
    {
        _config = ConfigTextHandler.Config;
        BlIsWindows = Utils.IsWindows();
        MainGirdOrientation = _config.UiItem.MainGirdOrientation;
        SubscriptionWorkflowViewModel = new SubscriptionWorkflowViewModel(ProfilesViewModel);

        #region WhenAnyValue && ReactiveCommand

        //servers
        AddVmessServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.VMess);
        });
        AddVlessServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.VLESS);
        });
        AddShadowsocksServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Shadowsocks);
        });
        AddSocksServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.SOCKS);
        });
        AddHttpServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.HTTP);
        });
        AddTrojanServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Trojan);
        });
        AddHysteria2ServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Hysteria2);
        });
        AddTuicServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.TUIC);
        });
        AddWireguardServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.WireGuard);
        });
        AddAnytlsServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Anytls);
        });
        AddNaiveServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Naive);
        });
        AddMasqueServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.MASQUE);
        });
        AddCustomServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Custom);
        });
        AddCustomOutboundServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.Outbound);
        });
        AddPolicyGroupServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.PolicyGroup);
        });
        AddProxyChainServerCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerAsync(EConfigType.ProxyChain);
        });
        AddServerViaClipboardCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaClipboardAsync(null);
        });
        AddServerViaScanCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaScanAsync();
        });
        AddServerViaImageCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AddServerViaImageAsync();
        });

        //Subscription
        SubSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await SubSettingAsync();
        });

        SubUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess("", false);
        });
        SubUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess("", true);
        });
        SubGroupUpdateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(_config.SubIndexId, false);
        });
        SubGroupUpdateViaProxyCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await UpdateSubscriptionProcess(_config.SubIndexId, true);
        });

        //Setting
        OptionSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await OptionSettingAsync();
        });
        RoutingSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await RoutingSettingAsync();
        });
        DNSSettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await DNSSettingAsync();
        });
        FullConfigTemplateCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await FullConfigTemplateAsync();
        });
        GlobalHotkeySettingCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            var globalHotkeySettingViewModel = new GlobalHotkeySettingViewModel();
            if (await AppManager.Instance.WindowDialog.ShowDialogAsync(globalHotkeySettingViewModel) == true)
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
            }
        });
        RebootAsAdminCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await AppManager.Instance.RebootAsAdmin();
        });
        ClearServerStatisticsCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ClearServerStatistics();
        });
        OpenTheFileLocationCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await OpenTheFileLocation();
        });

        ReloadCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await Reload();
        });
        ToggleVpnLabel = VpnActionLabel();
        ToggleVpnCmd = ReactiveCommand.CreateFromTask(ToggleVpnAsync);

        RegionalPresetDefaultCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Default);
        });

        RegionalPresetRussiaCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Russia);
        });

        RegionalPresetIranCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await ApplyRegionalPreset(EPresetType.Iran);
        });

        #endregion WhenAnyValue && ReactiveCommand

        #region AppEvents

        AppEvents.AddServerViaClipboardRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaClipboardAsync(null));

        AppEvents.HasUpdateNotified
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(bl => BlNewUpdate = bl);

        AppEvents.SubscriptionUpdateChanged
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(UpdateSubscriptionStatus);

        #endregion AppEvents

        ProfilesViewModel.RefreshServersRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await RefreshServersDispatcherAsync());

        var vmReloadRequestedList = new List<IObservable<RxVoid>>
        {
            ProfilesViewModel.ReloadRequested.AsObservable(),
            StatusBarViewModel.ReloadRequested.AsObservable(),
            CheckUpdateViewModel.ReloadRequested.AsObservable(),
        };

        foreach (var reloadRequested in vmReloadRequestedList)
        {
            reloadRequested
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .SubscribeAsync(async _ => await Reload());
        }

        StatusBarViewModel.AddServerViaScanRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaScanAsync());

        StatusBarViewModel.AddServerViaClipboardRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async _ => await AddServerViaClipboardAsync(null));

        StatusBarViewModel.ShowHideWindowRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async blShow =>
            {
                await ShowHideWindowInteraction.HandleSafe(blShow);
            });

        StatusBarViewModel.SubscriptionsUpdateRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SubscribeAsync(async blProxy => await UpdateSubscriptionProcess("", blProxy));

        _ = Init();
    }

    private async Task Init()
    {
        AppManager.Instance.ShowInTaskbar = true;

        if (DesignMode)
        {
            return;
        }

        //await ConfigHandler.InitBuiltinRouting(_config);
        await ConfigDbHandler.InitBuiltinDNS();
        await ConfigDbHandler.InitBuiltinFullConfigTemplate();
        await ProfileExManager.Instance.Init();
        await CoreManager.Instance.Init(_config, UpdateHandler);
        await CertPemManager.Instance.Init(_config);
        TaskManager.Instance.RegUpdateTask(_config, UpdateTaskHandler);

        if (_config.GuiItem.EnableStatistics || _config.GuiItem.DisplayRealTimeSpeed)
        {
            await StatisticsManager.Instance.Init(_config, UpdateStatisticsHandler);
        }
        await RefreshServersDispatcherAsync();

        AppEvents.AppExitRequested.AsObservable().Subscribe(_ => _stopZapretRetries.Cancel());
        await Reload();
        if (McpDesktopProtocol.GetPipeName() is { } pipeName)
        {
            var stopping = new CancellationTokenSource();
            int GetSocksPort() => AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            var tunTrial = new McpTunTrial(_config, () => ReloadCore(wait: true), ConfigTextHandler.SaveConfigWithUpdate,
                async cancellationToken =>
                {
                    var result = await McpConnectivityProbe.CheckAsync(GetSocksPort(), cancellationToken);
                    return result.SystemPath.Reached && result.SocksPath.Reached;
                }, GetSocksPort);
            _mcpTunTrial = tunTrial;
            var zapretTrial = new McpZapretTrial(ApplyZapretSerialAsync,
                async cancellationToken =>
                {
                    var result = await McpConnectivityProbe.CheckAsync(GetSocksPort(), cancellationToken);
                    return result.SystemPath.Reached && (!_config.VpnEnabled || result.SocksPath.Reached);
                }, ZapretManager.Instance);
            _mcpZapretTrial = zapretTrial;
            var routingTrial = new McpRoutingTrial(_config, () => ReloadCore(wait: true),
                async cancellationToken =>
                {
                    var result = await McpConnectivityProbe.CheckAsync(GetSocksPort(), cancellationToken);
                    return result.SystemPath.Reached && result.SocksPath.Reached;
                }, () => RxSchedulers.MainThreadScheduler.Schedule(async () => await StatusBarViewModel.RefreshRoutingsMenu()));
            _mcpRoutingTrial = routingTrial;
            AppEvents.AppExitRequested.AsObservable().Subscribe(_ =>
            {
                stopping.Cancel();
                tunTrial.Stop();
                zapretTrial.Stop();
                routingTrial.Stop();
            });
            _ = Task.Run(() => McpDesktopBridge.ListenAsync(pipeName, async request =>
            {
                var readsOnly = request.Operation is "status" or "zapret_status" or "zapret_list" or "routing_list";
                if (!readsOnly)
                {
                    await _zapretEditGate.WaitAsync(stopping.Token);
                }
                try
                {
                    if (request.Operation == "begin_proxy_domains")
                    {
                        return new McpDesktopReply("invalid_request", "Use begin_routing_edit to edit rules visible in Desktop.");
                    }
                    if (request.Operation == "begin" && (!_config.VpnEnabled || zapretTrial.HasPendingChange || routingTrial.HasPendingChange)
                        || request.Operation == "zapret_begin" && (tunTrial.HasPendingChange || routingTrial.HasPendingChange)
                        || request.Operation == "routing_begin" && (tunTrial.HasPendingChange || zapretTrial.HasPendingChange))
                    {
                        return new McpDesktopReply("busy", "VPN is off or another network change is pending.");
                    }
                    if (request.Operation.StartsWith("routing_", StringComparison.Ordinal))
                    {
                        return await routingTrial.ExecuteAsync(request);
                    }
                    return request.Operation.StartsWith("zapret_", StringComparison.Ordinal)
                        ? await zapretTrial.ExecuteAsync(request)
                        : await tunTrial.ExecuteAsync(request);
                }
                finally
                {
                    if (!readsOnly)
                    {
                        _zapretEditGate.Release();
                    }
                }
            }, stopping.Token));
        }
    }

    #endregion Init

    #region Actions

    private async Task UpdateHandler(bool notify, string msg)
    {
        NoticeManager.Instance.SendMessage(msg);
        if (notify)
        {
            NoticeManager.Instance.Enqueue(msg);
        }
        await Task.CompletedTask;
    }

    private async Task UpdateTaskHandler(bool success, string msg)
    {
        NoticeManager.Instance.SendMessageEx(msg);
        if (success)
        {
            await RefreshServersDispatcherAsync();

            if (_config.IndexId != _config.PreIndexId)
            {
                await Reload();
            }

            if (_config.UiItem.EnableAutoAdjustMainLvColWidth)
            {
                await ProfilesViewModel.AdjustMainLvColWidth();
            }
        }
    }

    private async Task UpdateStatisticsHandler(ServerSpeedItem update)
    {
        if (!AppManager.Instance.ShowInTaskbar)
        {
            return;
        }
        AppEvents.DispatcherStatisticsRequested.Publish(update);
        await Task.CompletedTask;
    }

    #endregion Actions

    #region Servers && Groups

    private readonly SemaphoreSlim _refreshServersSemaphore = new(1, 1);

    private async Task RefreshServers()
    {
        await ProfilesViewModel.RefreshServersBiz();
        await StatusBarViewModel.RefreshServersBiz();

        // await Task.Delay(200);
    }

    private async Task RefreshServersDispatcherAsync()
    {
        //await Observable.Start(async () => await RefreshServers(), RxSchedulers.MainThreadScheduler);
        await _refreshServersSemaphore.WaitAsync();
        try
        {
            await Signal.FromAsync(async () =>
            {
                await RefreshServers();
                return RxVoid.Default;
            })
                .SubscribeOn(RxSchedulers.MainThreadScheduler)
                .ToTask();
        }
        finally
        {
            _refreshServersSemaphore.Release();
        }
    }

    private async Task RefreshSubscriptions()
    {
        //await Observable.Start(async () => await ProfilesViewModel.RefreshSubscriptions(), RxSchedulers.MainThreadScheduler);
        await Signal.FromAsync(async () =>
            {
                await ProfilesViewModel.RefreshSubscriptions();
                return RxVoid.Default;
            })
            .SubscribeOn(RxSchedulers.MainThreadScheduler)
            .ToTask();
    }

    #endregion Servers && Groups

    #region Add Servers

    public async Task AddServerAsync(EConfigType eConfigType)
    {
        ProfileItem item = new()
        {
            Subid = _config.SubIndexId,
            ConfigType = eConfigType,
            IsSub = false,
        };

        bool? ret = false;
        if (eConfigType is EConfigType.Custom or EConfigType.Outbound)
        {
            var addServer2ViewModel = new AddServer2ViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addServer2ViewModel);
        }
        else if (eConfigType.IsGroupType())
        {
            var addGroupServerViewModel = new AddGroupServerViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addGroupServerViewModel);
        }
        else
        {
            var addServerViewModel = new AddServerViewModel(item);
            ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(addServerViewModel);
        }
        if (ret == true)
        {
            await RefreshServersDispatcherAsync();
            if (item.IndexId == _config.IndexId)
            {
                await Reload();
            }
        }
    }

    public async Task AddServerViaClipboardAsync(string? clipboardData)
    {
        var stringData = clipboardData;
        if (clipboardData == null)
        {
            var result = await ReadTextFromClipboardInteraction.HandleSafe(RxVoid.Default);
            if (result.IsNullOrEmpty())
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
                return;
            }
            stringData = result;
        }
        var ret = await ConfigDbHandler.AddBatchServers(stringData, _config.SubIndexId, false);
        if (ret > 0)
        {
            await RefreshSubscriptions();
            await RefreshServersDispatcherAsync();
            NoticeManager.Instance.Enqueue(string.Format(ResUI.SuccessfullyImportedServerViaClipboard, ret));
        }
        else
        {
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
        }
    }

    public async Task AddServerViaScanAsync()
    {
        var result = await ScanScreenInteraction.HandleSafe(RxVoid.Default);
        await ScanScreenResult(result);
    }

    public async Task ScanScreenResult(byte[]? bytes)
    {
        var result = QRCodeUtils.ParseBarcode(bytes);
        await AddScanResultAsync(result);
    }

    public async Task AddServerViaImageAsync()
    {
        var imageFileName = await BrowseImageFileInteraction.HandleSafe(RxVoid.Default);
        await ScanImageResult(imageFileName);
    }

    public async Task ScanImageResult(string fileName)
    {
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        var result = QRCodeUtils.ParseBarcode(fileName);
        await AddScanResultAsync(result);
    }

    private async Task AddScanResultAsync(string? result)
    {
        if (result.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue(ResUI.NoValidQRcodeFound);
        }
        else
        {
            var ret = await ConfigDbHandler.AddBatchServers(result, _config.SubIndexId, false);
            if (ret > 0)
            {
                await RefreshSubscriptions();
                await RefreshServersDispatcherAsync();
                NoticeManager.Instance.Enqueue(ResUI.SuccessfullyImportedServerViaScan);
            }
            else
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            }
        }
    }

    #endregion Add Servers

    #region Subscription
    private void UpdateSubscriptionStatus(SubscriptionUpdateProgress progress)
    {
        if (progress.IsRunning)
        {
            _activeSubscriptionUpdates[progress.Id] = progress.Message;
            SubscriptionUpdateStatus = progress.Message;
        }
        else
        {
            _activeSubscriptionUpdates.Remove(progress.Id);
            SubscriptionUpdateStatus = _activeSubscriptionUpdates.Values.LastOrDefault() ?? progress.Message;
        }

        IsSubscriptionUpdateRunning = _activeSubscriptionUpdates.Count > 0;
        HasSubscriptionUpdateStatus = true;
    }


    private async Task SubSettingAsync()
    {
        var subSettingViewModel = new SubSettingViewModel();
        if (await AppManager.Instance.WindowDialog.ShowDialogAsync(subSettingViewModel) == true)
        {
            await RefreshSubscriptions();
        }
    }

    public async Task UpdateSubscriptionProcess(string subId, bool blProxy)
    {
        await Task.Run(async () =>
        {
            var handler = new SubscriptionHandler(_config, blProxy, UpdateTaskHandler);
            await handler.UpdateProcess(subId);
        });
    }

    #endregion Subscription

    #region Setting

    private async Task OptionSettingAsync()
    {
        var settingViewModel = new OptionSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(settingViewModel);
        if (ret == true)
        {
            MainGirdOrientation = _config.UiItem.MainGirdOrientation;
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                await StatusBarViewModel.InboundDisplayStatus();
            });
            await Reload();
        }
    }

    private async Task RoutingSettingAsync()
    {
        var routingSettingViewModel = new RoutingSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(routingSettingViewModel);
        if (ret == true)
        {
            await ConfigDbHandler.InitBuiltinRouting();
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                await StatusBarViewModel.RefreshRoutingsMenu();
            });
            await Reload();
        }
    }

    private async Task DNSSettingAsync()
    {
        var dnsSettingViewModel = new DNSSettingViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(dnsSettingViewModel);
        if (ret == true)
        {
            await Reload();
        }
    }

    private async Task FullConfigTemplateAsync()
    {
        var fullConfigTemplateViewModel = new FullConfigTemplateViewModel();
        var ret = await AppManager.Instance.WindowDialog.ShowDialogAsync(fullConfigTemplateViewModel);
        if (ret == true)
        {
            await Reload();
        }
    }

    private async Task ClearServerStatistics()
    {
        await StatisticsManager.Instance.ClearAllServerStatistics();
        await RefreshServersDispatcherAsync();
    }

    private async Task OpenTheFileLocation()
    {
        var path = Utils.StartupPath();
        if (Utils.IsWindows())
        {
            ProcUtils.ProcessStart(path);
        }
        else if (Utils.IsLinux())
        {
            ProcUtils.ProcessStart("xdg-open", path);
        }
        else if (Utils.IsMacOS())
        {
            ProcUtils.ProcessStart("open", path);
        }
        await Task.CompletedTask;
    }

    #endregion Setting

    #region core job

    private bool _hasNextReloadJob = false;
    private readonly SemaphoreSlim _reloadSemaphore = new(1, 1);
    private readonly SemaphoreSlim _zapretEditGate = new(1, 1);
    private readonly CancellationTokenSource _stopZapretRetries = new();
    private int _zapretRetryScheduled;
    private McpTunTrial? _mcpTunTrial;
    private McpRoutingTrial? _mcpRoutingTrial;
    private bool McpChangePending => _mcpTunTrial?.HasPendingChange == true
        || _mcpZapretTrial?.HasPendingChange == true || _mcpRoutingTrial?.HasPendingChange == true;
    private McpZapretTrial? _mcpZapretTrial;

    private string VpnActionLabel() => _config.VpnEnabled
        ? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "Выключить VPN" : "Turn VPN off")
        : (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "Включить VPN" : "Turn VPN on");

    private async Task ToggleVpnAsync()
    {
        if (McpChangePending)
        {
            NoticeManager.Instance.Enqueue("Confirm or roll back the pending MCP change first.");
            return;
        }

        var old = _config.VpnEnabled;
        _config.VpnEnabled = !old;
        try
        {
            if (await ReloadCore(wait: true) && await ConfigTextHandler.SaveConfig() == 0)
            {
                ToggleVpnLabel = VpnActionLabel();
                return;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Toggle VPN", ex);
        }

        _config.VpnEnabled = old;
        try
        {
            await ReloadCore(wait: true);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Restore VPN mode", ex);
            NoticeManager.Instance.Enqueue("Could not restore the previous VPN mode. See the v2rayN log.");
        }
    }

    public async Task<ZapretSettingsViewModel> CreateZapretEditorAsync() =>
        new(await ZapretManager.Instance.ReadSettingsAsync(), settings => ChangeZapretFromUiAsync(settings),
            () => ChangeZapretFromUiAsync(null));

    private async Task<(ZapretSettings Settings, ZapretStatus Status)> ChangeZapretFromUiAsync(ZapretSettings? draft)
    {
        var manager = ZapretManager.Instance;
        await _zapretEditGate.WaitAsync();
        try
        {
            var previous = await manager.ReadSettingsAsync();
            if (McpChangePending)
            {
                return (previous, manager.Status with { Message = "Confirm or roll back the pending MCP change first." });
            }

            var candidate = draft ?? previous;
            candidate = candidate with { PackageId = previous.PackageId, BundlePath = previous.BundlePath };
            if (draft == null || candidate.Enabled && candidate.BundlePath.Length == 0)
            {
                candidate = await manager.PrepareLatestPackageAsync(candidate);
                if (draft == null && previous.PackageId == candidate.PackageId && previous.BundlePath == candidate.BundlePath)
                {
                    return (previous, manager.Status with { Message = "The managed Zapret package is already current." });
                }
            }

            await _reloadSemaphore.WaitAsync();
            try
            {
                var changeRuntime = candidate.Enabled || previous.Enabled;
                if (changeRuntime)
                {
                    var status = await ApplyZapretAsync(candidate);
                    if (candidate.Enabled && !status.Running)
                    {
                        await ApplyZapretAsync(previous);
                        return (previous, status);
                    }
                }

                try
                {
                    await manager.SaveSettingsAsync(candidate);
                }
                catch
                {
                    if (changeRuntime)
                    {
                        await ApplyZapretAsync(previous);
                    }
                    throw;
                }
                return (candidate, manager.Status with
                {
                    Message = draft == null ? "The managed Zapret package is installed." : manager.Status.Message,
                });
            }
            finally
            {
                _reloadSemaphore.Release();
                if (_hasNextReloadJob)
                {
                    _hasNextReloadJob = false;
                    await Reload();
                }
            }
        }
        finally
        {
            _zapretEditGate.Release();
        }
    }

    private async Task<ZapretStatus> ApplyZapretSerialAsync(ZapretSettings settings)
    {
        await _reloadSemaphore.WaitAsync();
        try
        {
            return await ApplyZapretAsync(settings);
        }
        finally
        {
            _reloadSemaphore.Release();
            if (_hasNextReloadJob)
            {
                _hasNextReloadJob = false;
                await Reload();
            }
        }
    }

    private Task<ZapretStatus> ApplyZapretAsync(ZapretSettings settings) =>
        ZapretManager.Instance.ApplyAsync(settings, _config.VpnEnabled,
            (_mcpTunTrial?.GetRuntimeConfig() ?? _config).TunModeItem.RouteExcludeAddress ?? []);

    private async Task RestartZapretAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            var manager = ZapretManager.Instance;
            var settings = _mcpZapretTrial?.Candidate ?? await manager.ReadSettingsAsync();
            var provision = settings.Enabled && settings.BundlePath.Length == 0;
            if (provision)
            {
                settings = await manager.PrepareLatestPackageAsync(settings);
            }
            var status = await ApplyZapretAsync(settings);
            if (settings.Enabled && !status.Running)
            {
                NoticeManager.Instance.Enqueue(status.Message);
                if (!provision && status.RetryableDnsFailure && Interlocked.Exchange(ref _zapretRetryScheduled, 1) == 0)
                {
                    _ = RetryZapretAfterDnsAsync(_stopZapretRetries.Token);
                }
            }
            else if (provision)
            {
                try
                {
                    await manager.SaveSettingsAsync(settings);
                }
                catch
                {
                    await manager.StopAsync();
                    throw;
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Reload managed Zapret", ex);
        }
    }

    private async Task RetryZapretAfterDnsAsync(CancellationToken cancellationToken)
    {
        try
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 10), cancellationToken);
                await _zapretEditGate.WaitAsync(cancellationToken);
                try
                {
                    if (McpChangePending)
                    {
                        continue;
                    }
                    var manager = ZapretManager.Instance;
                    var settings = await manager.ReadSettingsAsync();
                    if (!settings.Enabled || !manager.Status.RetryableDnsFailure)
                    {
                        return;
                    }
                    var status = await ApplyZapretSerialAsync(settings);
                    if (!status.RetryableDnsFailure)
                    {
                        return;
                    }
                }
                finally
                {
                    _zapretEditGate.Release();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Retry managed Zapret after DNS startup", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _zapretRetryScheduled, 0);
        }
    }

    public async Task Reload() => await ReloadCore(wait: false);

    private async Task<bool> ReloadCore(bool wait)
    {
        //If there are unfinished reload job, marked with next job.
        if (!await _reloadSemaphore.WaitAsync(wait ? Timeout.Infinite : 0))
        {
            _hasNextReloadJob = true;
            return false;
        }

        if (DesignMode)
        {
            _reloadSemaphore.Release();
            return false;
        }

        try
        {
            SetReloadEnabled(false);
            if (!_config.VpnEnabled)
            {
                await CoreManager.Instance.CoreStop();
                if (CoreManager.Instance.HasRunningCore || !await SysProxyHandler.UpdateSysProxy(_config, forceDisable: true))
                {
                    NoticeManager.Instance.Enqueue("Could not switch v2rayN to direct mode.");
                    return false;
                }
                await RestartZapretAsync();
                ReloadResult(false);
                return true;
            }

            RxSchedulers.MainThreadScheduler.Schedule(() =>
            {
                if (TabMainSelectedIndex < 0)
                {
                    TabMainSelectedIndex = 0;
                }
            });
            var profileItem = await ConfigTextHandler.GetDefaultServer();
            if (profileItem == null)
            {
                NoticeManager.Instance.Enqueue(ResUI.CheckServerSettings);
                return false;
            }
            var runtimeConfig = _mcpTunTrial?.GetRuntimeConfig() ?? _config;
            var (candidateConfig, candidateRouting) = _mcpRoutingTrial?.GetRuntimeContext(runtimeConfig) ?? (runtimeConfig, null);
            var allResult = await CoreConfigContextBuilder.BuildAll(candidateConfig, profileItem, candidateRouting);
            var notified = NoticeManager.Instance.NotifyValidatorResult(allResult.CombinedValidatorResult);
            if (!allResult.Success && (wait || notified))
            {
                return false;
            }

            var coreLoaded = await Task.Run(async () =>
            {
                if (OperatingSystem.IsWindows())
                {
                    await ZapretManager.Instance.StopAsync();
                }
                var loaded = await CoreManager.Instance.LoadCore(allResult.MainResult.Context, allResult.PreSocksResult?.Context,
                    requireCustomRouting: candidateRouting != null);
                var proxyUpdated = await SysProxyHandler.UpdateSysProxy(_config, false);
                await Task.Delay(1000);
                return loaded && proxyUpdated;
            });
            if (coreLoaded)
            {
                await RestartZapretAsync();
            }
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                var result = await StatusBarViewModel.TestServerAvailability();
                if (result == null || profileItem.IndexId.IsNullOrEmpty())
                {
                    return;
                }

                await ProfilesViewModel.SetSpeedTestResult(new()
                {
                    IndexId = profileItem.IndexId,
                    IpInfo = result.Ip,
                    Delay = result.Time > 0 ? result.Time.ToString() : null
                });
            });

            var showClashUI = AppManager.Instance.IsRunningCore(ECoreType.sing_box);
            if (showClashUI)
            {
                //await Observable.Start(async () =>
                //{
                //    await ClashProxiesViewModel.ProxiesReload();
                //}, RxSchedulers.MainThreadScheduler);
                await Signal.FromAsync(async () =>
                    {
                        await ClashProxiesViewModel.ProxiesReload();
                        return RxVoid.Default;
                    }).SubscribeOn(RxSchedulers.MainThreadScheduler)
                    .ToTask();
            }

            ReloadResult(showClashUI);
            return coreLoaded;
        }
        finally
        {
            SetReloadEnabled(true);
            _reloadSemaphore.Release();
            //If there is a next reload job, execute it.
            if (_hasNextReloadJob)
            {
                _hasNextReloadJob = false;
                await Reload();
            }
        }
    }

    private void ReloadResult(bool showClashUI)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            ShowClashUI = showClashUI;
            if (!showClashUI || TabMainSelectedIndex < 0)
            {
                TabMainSelectedIndex = 0;
            }
        });
    }

    private void SetReloadEnabled(bool enabled)
    {
        RxSchedulers.MainThreadScheduler.Schedule(() => BlReloadEnabled = enabled);
    }

    #endregion core job

    #region Presets

    public async Task ApplyRegionalPreset(EPresetType type)
    {
        await ConfigDbHandler.ApplyRegionalPreset(type);
        await ConfigDbHandler.InitRouting();
        RxSchedulers.MainThreadScheduler.Schedule(async () =>
        {
            await StatusBarViewModel.RefreshRoutingsMenu();
        });

        await ConfigTextHandler.SaveConfig();
        using var downloadService = await DownloadService.CreateDownloadServiceWithCheck();
        await new UpdateService(downloadService, _config, UpdateTaskHandler).UpdateGeoFileAll();
        await Reload();
    }

    #endregion Presets
}
