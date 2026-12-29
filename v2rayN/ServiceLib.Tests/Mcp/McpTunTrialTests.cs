using ServiceLib.Services.Mcp;

namespace ServiceLib.Tests.Mcp;

public class McpTunTrialTests
{
    [Test]
    public async Task ProxyDomainTrialPrependsProxyRuleAndSavesOnlyAfterOk()
    {
        using var session = new Session();
        var result = await session.Trial.ExecuteAsync(new("begin_proxy_domains", ProxyDomains: ["ClickUp.com", "clickup.com"]));
        await result.State.Should().BeEqualTo("pending");
        await (session.Config.RoutingBasicItem?.ProxyDomainOverrides).Should().BeNull();
        var candidate = session.Trial.GetRuntimeConfig().RoutingBasicItem.ProxyDomainOverrides;
        var original = new RoutingItem
        {
            RuleSet = JsonUtils.Serialize<List<RulesItem>>([new() { Id = "ordinary", OutboundTag = Global.DirectTag, Network = "tcp,udp" }]),
        };
        var merged = CoreConfigContextBuilder.WithProxyDomainOverrides(original, candidate);
        var rules = JsonUtils.Deserialize<List<RulesItem>>(merged!.RuleSet)!;
        await rules.First().Domain!.Single().Should().BeEqualTo("domain:clickup.com");
        await rules.First().OutboundTag.Should().BeEqualTo(Global.ProxyTag);
        await rules.Last().Id.Should().BeEqualTo("ordinary");

        var confirmed = await session.Trial.ExecuteAsync(new("confirm", ChangeId: result.ChangeId, Confirmation: "OK"));
        await confirmed.State.Should().BeEqualTo("committed");
        await session.Config.RoutingBasicItem.ProxyDomainOverrides!.Should().Contain("clickup.com");
    }

    [Test]
    public async Task TimeoutReloadsBaselineWithoutAClientRequest()
    {
        using var session = new Session(TimeSpan.FromSeconds(1));

        var result = await session.Begin();
        await result.State.Should().BeEqualTo("pending");
        await session.Config.TunModeItem.StrictRoute.Should().BeTrue();
        await session.Trial.GetRuntimeConfig().TunModeItem.StrictRoute.Should().BeFalse();

        await session.BaselineReloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await session.Trial.GetRuntimeConfig().TunModeItem.StrictRoute.Should().BeTrue();
        await session.SaveCount.Should().BeEqualTo(0);
        var late = await session.Trial.ExecuteAsync(new("confirm", ChangeId: result.ChangeId, Confirmation: "OK"));
        await late.State.Should().BeEqualTo("invalid_change");
    }

    [Test]
    public async Task ClosingThePipeDoesNotStopDesktopFromRollingBack()
    {
        using var session = new Session(TimeSpan.FromSeconds(1));
        using var stop = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var variable = McpDesktopProtocol.PipeEnvironmentVariable;
        var previous = Environment.GetEnvironmentVariable(variable);
        var name = $"v2rayn-mcp-test-{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(variable, name);
        var bridge = McpDesktopBridge.ListenAsync(name, session.Trial.ExecuteAsync, stop.Token);
        try
        {
            var pending = await McpDesktopProtocol.SendAsync(new("begin", ["192.0.2.1/32"], StrictRoute: false), timeout.Token);
            await pending.State.Should().BeEqualTo("pending");
            await session.BaselineReloaded.Task.WaitAsync(timeout.Token);
            var status = await McpDesktopProtocol.SendAsync(new("status"), timeout.Token);

            await status.State.Should().BeEqualTo("ready");
            await status.StrictRoute.Should().BeEqualTo(true);
            await session.SaveCount.Should().BeEqualTo(0);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            stop.Cancel();
            await bridge.WaitAsync(timeout.Token);
        }
    }

    [Test]
    public async Task OnlyExactOkForThePendingIdSavesTheTrial()
    {
        using var session = new Session();
        var result = await session.Begin();
        var wrongId = await session.Trial.ExecuteAsync(new("confirm", ChangeId: Guid.NewGuid(), Confirmation: "OK"));
        var wrongText = await session.Trial.ExecuteAsync(new("confirm", ChangeId: result.ChangeId, Confirmation: "ok"));
        await wrongId.State.Should().BeEqualTo("invalid_change");
        await wrongText.State.Should().BeEqualTo("confirmation_required");
        await session.SaveCount.Should().BeEqualTo(0);

        var confirmed = await session.Trial.ExecuteAsync(new("confirm", ChangeId: result.ChangeId, Confirmation: "OK"));

        await confirmed.State.Should().BeEqualTo("committed");
        await session.Config.TunModeItem.StrictRoute.Should().BeFalse();
        await session.Config.TunModeItem.RouteExcludeAddress!.Should().Contain("192.0.2.1/32");
        await session.SaveCount.Should().BeEqualTo(1);
    }

    [Test]
    public async Task FailedProbeReloadsBaselineAndDoesNotSave()
    {
        using var session = new Session { Connectivity = false };
        var result = await session.Begin();

        await result.State.Should().BeEqualTo("rolled_back");
        await session.BaselineReloaded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await session.SaveCount.Should().BeEqualTo(0);
    }

    [Test]
    public async Task OkAfterConnectivityRegressesRollsBack()
    {
        using var session = new Session();
        var result = await session.Begin();
        session.Connectivity = false;
        var confirmed = await session.Trial.ExecuteAsync(new("confirm", ChangeId: result.ChangeId, Confirmation: "OK"));

        await confirmed.State.Should().BeEqualTo("rolled_back");
        await session.Config.TunModeItem.StrictRoute.Should().BeTrue();
        await session.SaveCount.Should().BeEqualTo(0);
    }

    private sealed class Session : IDisposable
    {
        public Config Config { get; } = new()
        {
            IndexId = "profile",
            TunModeItem = new() { EnableTun = true, StrictRoute = true },
        };
        public McpTunTrial Trial { get; }
        public TaskCompletionSource BaselineReloaded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Connectivity { get; set; } = true;
        public int SaveCount { get; private set; }

        public Session(TimeSpan? confirmationWindow = null)
        {
            Trial = new(Config, Reload, Save, _ => Task.FromResult(Connectivity), () => 10808,
                confirmationWindow: confirmationWindow);
        }

        public Task<McpDesktopReply> Begin() => Trial.ExecuteAsync(new("begin", ["192.0.2.1/32"], StrictRoute: false));

        public void Dispose() => Trial.Stop();

        private Task<bool> Reload()
        {
            if (Trial.GetRuntimeConfig().TunModeItem.StrictRoute)
            {
                BaselineReloaded.TrySetResult();
            }
            return Task.FromResult(true);
        }

        private Task<int> Save(Func<bool> apply, Action undo)
        {
            if (!apply())
            {
                return Task.FromResult(-1);
            }

            SaveCount++;
            return Task.FromResult(0);
        }
    }
}
