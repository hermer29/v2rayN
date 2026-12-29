using ServiceLib.Services.Zapret;

namespace ServiceLib.Tests.Zapret;

public class ZapretBundleTests
{
    [Test]
    [Arguments(ZapretGameMode.Off, false, false)]
    [Arguments(ZapretGameMode.Tcp, true, false)]
    [Arguments(ZapretGameMode.Udp, false, true)]
    [Arguments(ZapretGameMode.Both, true, true)]
    public async Task ImportsOnlyTheNativeArgumentsAndMakesGameProfilesOptional(ZapretGameMode mode, bool tcp, bool udp)
    {
        const string preset = """
            @echo off
            call service.bat load_game_filter
            start "zapret: %~n0" /min "%BIN%winws2.exe" --wf-tcp-out=80,%GameFilterTCP% --wf-udp-out=443,%GameFilterUDP% ^

            --name="Normal" --hostlist="%LISTS%list-main.txt" ^

            --new --name="GameFilter TCP" --filter-tcp=%GameFilterTCP% ^
            --new --name="GameFilter UDP" --filter-udp=%GameFilterUDP%
            call untrusted-script.bat
            """;
        using var fixture = new PresetFixture(preset);

        var args = ZapretBundle.BuildArguments(fixture.Settings with { GameMode = mode }, fixture.ListsPath, "(ifIdx == 17)");

        await args.Should().Contain("--hostlist=" + Path.Combine(fixture.ListsPath, "list-main.txt"));
        await args.Should().Contain("--wf-tcp-out=" + (tcp ? "80,1024-65535" : "80"));
        await args.Should().Contain("--wf-udp-out=" + (udp ? "443,1024-65535" : "443"));
        await args.Contains("--name=GameFilter TCP").Should().BeEqualTo(tcp);
        await args.Contains("--name=GameFilter UDP").Should().BeEqualTo(udp);
        await args.Any(arg => arg.Contains(".bat", StringComparison.Ordinal)).Should().BeFalse();
        await args.Last().Should().BeEqualTo("--wf-raw-filter=(ifIdx == 17)");
    }

    [Test]
    public async Task PacketFilterKeepsUpstreamsAndRdpOutOfPhysicalCapture()
    {
        var filter = ZapretNetworkFilter.Build([17, 26], ["198.51.100.50", "192.0.2.0/24", "2001:db8::1"]);

        await filter.EndsWith("? false : (ifIdx == 17 or ifIdx == 26))", StringComparison.Ordinal).Should().BeTrue();
        await filter.Contains("tcp.DstPort == 3389", StringComparison.Ordinal).Should().BeTrue();
        await filter.Contains("ip.DstAddr == 198.51.100.50", StringComparison.Ordinal).Should().BeTrue();
        await filter.Contains("ip.SrcAddr >= 192.0.2.0 and ip.SrcAddr <= 192.0.2.255", StringComparison.Ordinal).Should().BeTrue();
        await filter.Contains("ipv6.DstAddr == 2001:db8::1", StringComparison.Ordinal).Should().BeTrue();
        await ZapretBundle.IsListName(@"..\list-main.txt").Should().BeFalse();
    }

    [Test]
    public async Task PresetCannotReplaceTheManagedFilter()
    {
        using var fixture = new PresetFixture("""
            start "zapret" /min "%BIN%winws2.exe" --wf-raw=outbound
            """);

        var rejected = false;
        try
        {
            ZapretBundle.BuildArguments(fixture.Settings, fixture.ListsPath, "(ifIdx == 17)");
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        await rejected.Should().BeTrue();
    }

    [Test]
    public async Task ReadsInstalledReleaseWithoutExecutingServiceScript()
    {
        using var fixture = new PresetFixture("");
        File.WriteAllText(Path.Combine(fixture.Settings.BundlePath, "service.bat"), """
            @echo off
            set "LOCAL_VERSION=2.0.0"
            call potentially-interactive-script.bat
            """);

        var installed = ZapretBundle.ReadInstalledRelease(fixture.Settings.BundlePath);
        await installed.Should().BeEqualTo("2.0.0");
        await new ZapretStatus(false, "", "2.0.1", installed).UpdateAvailable.Should().BeTrue();
        await new ZapretStatus(false, "", "2.0.0", installed).UpdateAvailable.Should().BeFalse();
    }

    [Test]
    public async Task FreshArchiveProvidesTheUserListsNormallyCreatedByTheLauncher()
    {
        using var fixture = new PresetFixture("");
        Directory.CreateDirectory(fixture.ListsPath);
        var names = ZapretBundle.GetLists(fixture.Settings.BundlePath);

        await names.Should().HaveCount(3);
        await ZapretBundle.ReadList(fixture.Settings.BundlePath, "list-general-user.txt").Should().BeEqualTo("example.invalid\n");
        await ZapretBundle.ReadList(fixture.Settings.BundlePath, "list-exclude-user.txt").Should().BeEqualTo("example.invalid\n");
        await ZapretBundle.ReadList(fixture.Settings.BundlePath, "ipset-exclude-user.txt").Should().BeEqualTo("203.0.113.113/32\n");
        File.WriteAllText(Path.Combine(fixture.ListsPath, "list-general-user.txt"), "test.example");
        await ZapretBundle.ReadList(fixture.Settings.BundlePath, "list-general-user.txt").Should().BeEqualTo("test.example");
    }

    [Test]
    public async Task EnablesThePackagedYoutubeWsProfileByDefaultAndCanDisableIt()
    {
        using var fixture = new PresetFixture("""
            start "zapret" /min "%BIN%winws2.exe" --wf-tcp-out=443 %YoutubeWSOptions% ^

            %YoutubeWSProfile% ^
            --name=General
            """);
        File.WriteAllText(Path.Combine(fixture.Settings.BundlePath, "service.bat"), """
            set "YoutubeWSOptions="
            set "YoutubeWSProfile="
            call :youtube_ws_mode disabled
            call :youtube_ws_mode ws-disorder "--comment=Packaged" "--wf-tcp-empty=1"
            set "YoutubeWSOptions=--ipcache-hostname=1"
            set "YoutubeWSProfile=--name=VideoWS %YoutubeWSActions% --new"
            """);

        var standard = ZapretBundle.BuildArguments(fixture.Settings, fixture.ListsPath, "(ifIdx == 17)");
        var disabled = ZapretBundle.BuildArguments(fixture.Settings with { YoutubeWsMode = "disabled" },
            fixture.ListsPath, "(ifIdx == 17)");

        await standard.Should().Contain("--ipcache-hostname=1");
        await standard.Should().Contain("--wf-tcp-empty=1");
        await standard.Should().Contain("--name=VideoWS");
        await standard.Should().Contain("--comment=Packaged");
        await disabled.Contains("--name=VideoWS").Should().BeFalse();
        await disabled.Should().Contain("--name=General");
    }

    [Test]
    [Arguments("""{"Enabled":true}""")]
    [Arguments("""{"Enabled":true,"YoutubeWsMode":null}""")]
    public async Task OldSettingsGetTheStockYoutubeMode(string json)
    {
        var saved = JsonSerializer.Deserialize(json, ZapretJsonContext.Default.ZapretSettings);

        await saved!.YoutubeWsMode.Should().BeEqualTo("ws-disorder");
    }

    [Test]
    public async Task OnlyUsesCloudflareFallbackWhenTheCoreAlreadyConfiguresIt()
    {
        using var configured = JsonDocument.Parse("""
            {"dns":{"servers":["localhost",{"address":"https://1.1.1.1/dns-query","skipFallback":true}]}}
            """);
        using var other = JsonDocument.Parse("""
            {"dns":{"servers":["https://resolver.example/dns-query"]}}
            """);

        await ZapretNetworkFilter.GetConfiguredCloudflareResolver(configured.RootElement)!.Host.Should().BeEqualTo("1.1.1.1");
        await ZapretNetworkFilter.GetConfiguredCloudflareResolver(other.RootElement).Should().BeNull();
    }

    private sealed class PresetFixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("v2rayn-zapret-tests-");
        public ZapretSettings Settings { get; }
        public string ListsPath => Path.Combine(_root.FullName, "lists");

        public PresetFixture(string script)
        {
            File.WriteAllText(Path.Combine(_root.FullName, "general.bat"), script);
            Settings = new() { BundlePath = _root.FullName };
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
