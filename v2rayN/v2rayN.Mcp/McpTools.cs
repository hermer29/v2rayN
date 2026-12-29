using System.ComponentModel;
using ModelContextProtocol.Server;
using ServiceLib.Services.Mcp;
using ServiceLib.Services.Zapret;

namespace v2rayN.Mcp;

[McpServerToolType]
public sealed class McpTools
{
    [McpServerTool(Name = "desktop_status", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read the Desktop bridge status and saved TUN settings, including any pending confirmation deadline.")]
    public static Task<McpDesktopReply> DesktopStatus(CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("status"), cancellationToken);

    [McpServerTool(Name = "test_connectivity", ReadOnly = true, UseStructuredContent = true)]
    [Description("Check HTTPS to chatgpt.com over the system route and explicitly through local SOCKS5. An HTTP response confirms transport, not an authenticated ChatGPT session.")]
    public static async Task<McpConnectivityResult> TestConnectivity(
        CancellationToken cancellationToken,
        [Description("Local SOCKS5 port. Defaults to the Desktop bridge port or 10808 if unavailable.")] int? socksPort = null)
    {
        var port = socksPort
            ?? (await McpDesktopProtocol.SendAsync(new("status"), cancellationToken)).SocksPort
            ?? 10808;
        return await McpConnectivityProbe.CheckAsync(port, cancellationToken);
    }

    [McpServerTool(Name = "begin_tun_change", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Temporarily apply TUN settings and verify HTTPS on both paths. Desktop reverts locally unless confirm_tun_change receives OK with the returned ID before the deadline.")]
    public static Task<McpDesktopReply> BeginTunChange(
        CancellationToken cancellationToken,
        [Description("Full list of CIDR exclusions. Omit to keep the current list or use an empty array to clear it.")] string[]? excludeAddresses = null,
        [Description("New Strict Route setting. Omit to keep the current value.")] bool? strictRoute = null) =>
        McpDesktopProtocol.SendAsync(new("begin", excludeAddresses, strictRoute), cancellationToken);

    [McpServerTool(Name = "confirm_tun_change", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Save a pending TUN change after verifying its effect. Supply the returned change ID and the exact text OK. Desktop rechecks both HTTPS paths.")]
    public static Task<McpDesktopReply> ConfirmTunChange(
        Guid changeId, string confirmation, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("confirm", ChangeId: changeId, Confirmation: confirmation), cancellationToken);

    [McpServerTool(Name = "rollback_tun_change", Idempotent = true, UseStructuredContent = true)]
    [Description("Revert a pending TUN change immediately using its change ID.")]
    public static Task<McpDesktopReply> RollbackTunChange(Guid changeId, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("rollback", ChangeId: changeId), cancellationToken);

    [McpServerTool(Name = "routing_list", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read every saved routing preset and its ordered rules, including enabled and active flags, rule IDs and conditions, the revision and any legacy proxy domains.")]
    public static Task<McpDesktopReply> RoutingList(CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("routing_list"), cancellationToken);

    [McpServerTool(Name = "begin_routing_edit", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Replace the saved presets using the revision from routing_list. Use Sort to order presets, and array order for rules. Live changes are temporary until confirmed with OK.")]
    public static Task<McpDesktopReply> BeginRoutingEdit(string revision,
        [Description("The complete preset list from routing_list with your edits. Omitted presets are deleted. For new presets and rules, supply unique IDs. Rule objects use Desktop field names, such as Id, Enabled, Domain, and OutboundTag.")]
        McpRoutingPreset[] presets, CancellationToken cancellationToken,
        [Description("Clear legacy proxy domains once all have been moved to the first enabled proxy rule of the active preset.")] bool removeLegacyProxyDomains = false) =>
        McpDesktopProtocol.SendAsync(new("routing_begin", Routing: new(revision, presets, removeLegacyProxyDomains)), cancellationToken);

    [McpServerTool(Name = "confirm_routing_edit", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Persist the live routing trial after rechecking connectivity. Send its change ID and the exact text OK.")]
    public static Task<McpDesktopReply> ConfirmRoutingEdit(Guid changeId, string confirmation, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("routing_confirm", ChangeId: changeId, Confirmation: confirmation), cancellationToken);

    [McpServerTool(Name = "rollback_routing_edit", Idempotent = true, UseStructuredContent = true)]
    [Description("Discard the routing trial immediately and reload the saved presets.")]
    public static Task<McpDesktopReply> RollbackRoutingEdit(Guid changeId, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("routing_rollback", ChangeId: changeId), cancellationToken);

    [McpServerTool(Name = "zapret_status", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read managed Zapret status, presets, lists, game and YouTube WS modes, protected networks and latest upstream release.")]
    public static Task<McpDesktopReply> ZapretStatus(CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("zapret_status"), cancellationToken);

    [McpServerTool(Name = "read_zapret_list", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read an effective Zapret host or IP text list by its file name.")]
    public static Task<McpDesktopReply> ReadZapretList(string name, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("zapret_list", ListName: name), cancellationToken);

    [McpServerTool(Name = "begin_zapret_change", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Test changed Zapret settings or one text-list override. Confirm with OK and the returned ID before the deadline.")]
    public static Task<McpDesktopReply> BeginZapretChange(CancellationToken cancellationToken,
        bool? enabled = null, string? preset = null, ZapretGameMode? gameMode = null,
        string[]? protectedNetworks = null, string? listName = null, string? listContent = null, string? youtubeWsMode = null) =>
        McpDesktopProtocol.SendAsync(new("zapret_begin",
            Zapret: new(enabled, preset, gameMode, protectedNetworks, listName, listContent, youtubeWsMode)), cancellationToken);

    [McpServerTool(Name = "confirm_zapret_change", Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Save the pending Zapret settings after rechecking connectivity. Send the exact text OK with the change ID.")]
    public static Task<McpDesktopReply> ConfirmZapretChange(Guid changeId, string confirmation, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("zapret_confirm", ChangeId: changeId, Confirmation: confirmation), cancellationToken);

    [McpServerTool(Name = "rollback_zapret_change", Idempotent = true, UseStructuredContent = true)]
    [Description("Discard a pending Zapret change and reload the saved rules.")]
    public static Task<McpDesktopReply> RollbackZapretChange(Guid changeId, CancellationToken cancellationToken) =>
        McpDesktopProtocol.SendAsync(new("zapret_rollback", ChangeId: changeId), cancellationToken);
}
