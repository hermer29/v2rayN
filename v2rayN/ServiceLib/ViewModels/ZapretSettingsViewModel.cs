using ServiceLib.Services.Zapret;

namespace ServiceLib.ViewModels;

public partial class ZapretSettingsViewModel : MyReactiveObject
{
    private readonly Dictionary<string, string> _edits;
    private string? _previousList;
    private string _originalListContent = "";
    private ZapretSettings _saved;

    [Reactive] public partial bool Enabled { get; set; }
    [Reactive] public partial string PackageSummary { get; set; }
    [Reactive] public partial string PackageAction { get; set; }
    [Reactive] public partial string[] Presets { get; set; }
    [Reactive] public partial string? Preset { get; set; }
    [Reactive] public partial ZapretGameMode GameMode { get; set; }
    [Reactive] public partial string[] YoutubeWsModes { get; set; }
    [Reactive] public partial string? YoutubeWsMode { get; set; }
    [Reactive] public partial string ProtectedNetworks { get; set; }
    [Reactive] public partial string[] Lists { get; set; }
    [Reactive] public partial string? SelectedList { get; set; }
    [Reactive] public partial string ListContent { get; set; }
    [Reactive] public partial string Status { get; set; }
    public ZapretGameMode[] GameModes { get; } = Enum.GetValues<ZapretGameMode>();
    public ReactiveCommand<RxVoid, RxVoid> InstallPackageCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCmd { get; }

    public ZapretSettingsViewModel(ZapretSettings saved,
        Func<ZapretSettings, Task<(ZapretSettings Settings, ZapretStatus Status)>> save,
        Func<Task<(ZapretSettings Settings, ZapretStatus Status)>> install)
    {
        _saved = saved;
        Enabled = saved.Enabled;
        GameMode = saved.GameMode;
        YoutubeWsMode = saved.YoutubeWsMode;
        ProtectedNetworks = string.Join(Environment.NewLine, saved.ProtectedNetworks);
        _edits = new(saved.Lists, StringComparer.OrdinalIgnoreCase);
        Presets = Lists = YoutubeWsModes = [];
        Status = ListContent = "";
        Preset = saved.Preset;
        PackageSummary = PackageAction = "";
        this.WhenAnyValue(vm => vm.SelectedList).Subscribe(SwitchList);

        InstallPackageCmd = ReactiveCommand.CreateFromTask(() => RunAsync(install, "Проверка и загрузка пакета Zapret…"));
        SaveCmd = ReactiveCommand.CreateFromTask(() => RunAsync(() => save(Draft()), "Применение настроек Zapret…"));
        RefreshPackage(saved, ZapretManager.Instance.Status);
    }

    private async Task RunAsync(Func<Task<(ZapretSettings Settings, ZapretStatus Status)>> action, string pending)
    {
        try
        {
            RememberList();
            Status = pending;
            var result = await action();
            RefreshPackage(result.Settings, result.Status);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("Configure managed Zapret", ex);
            Status = ex.Message;
        }
    }

    private void RefreshPackage(ZapretSettings saved, ZapretStatus status)
    {
        _saved = saved;
        var installed = saved.BundlePath.Length > 0;
        var selected = Preset;
        Presets = installed ? ZapretManager.Instance.GetPresets(saved.BundlePath) : [];
        Preset = Presets.FirstOrDefault(name => name == selected) ?? saved.Preset;
        var videoMode = YoutubeWsMode;
        YoutubeWsModes = installed ? ZapretManager.Instance.GetYoutubeWsModes(saved.BundlePath) : [];
        YoutubeWsMode = YoutubeWsModes.FirstOrDefault(mode => mode == videoMode)
            ?? YoutubeWsModes.FirstOrDefault(mode => mode == saved.YoutubeWsMode) ?? saved.YoutubeWsMode;
        var currentList = SelectedList;
        Lists = ZapretManager.Instance.GetLists(Draft());
        SelectedList = Lists.FirstOrDefault(name => name == currentList) ?? Lists.FirstOrDefault();
        SwitchList(SelectedList);
        var version = ZapretPackageStore.VersionOf(saved.PackageId);
        PackageSummary = installed ? $"Установлен Zapret {version}" : "Пакет Zapret не установлен";
        PackageAction = installed ? "Обновить Zapret" : "Установить Zapret";
        Report(status);
    }

    private void SwitchList(string? name)
    {
        RememberList();
        _previousList = null;
        ListContent = _originalListContent = "";
        if (name == null)
        {
            return;
        }

        try
        {
            ListContent = _originalListContent = ZapretManager.Instance.ReadList(Draft(), name);
            _previousList = name;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    private void RememberList()
    {
        if (_previousList is { } name && ListContent != _originalListContent)
        {
            _edits[name] = ListContent;
        }
    }

    private ZapretSettings Draft() => _saved with
    {
        Enabled = Enabled,
        Preset = Preset ?? "general.bat",
        GameMode = GameMode,
        YoutubeWsMode = YoutubeWsMode ?? _saved.YoutubeWsMode,
        ProtectedNetworks = ProtectedNetworks.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        Lists = new(_edits, StringComparer.OrdinalIgnoreCase),
    };

    private void Report(ZapretStatus status) => Status = status.LatestRelease is { } release
        ? $"{status.Message}  {(status.UpdateAvailable ? "Доступно обновление" : "GitHub")}: {release}"
        : status.Message;
}
