# v2rayN.Mcp

The local MCP server uses standard input and output. It does not expose an HTTP endpoint.
Build it with the stable .NET 10 SDK from the repository root.

```powershell
dotnet build v2rayN/v2rayN.Mcp/v2rayN.Mcp.csproj
dotnet ./v2rayN/v2rayN.Mcp/bin/Debug/net10.0/v2rayN.Mcp.dll
```

Configure the MCP client to launch the built DLL with `dotnet`. From the repository root, an example for Codex is:

```powershell
$mcpDll = (Resolve-Path './v2rayN/v2rayN.Mcp/bin/Debug/net10.0/v2rayN.Mcp.dll').Path
codex mcp add v2rayn --env V2RAYN_MCP_PIPE=v2rayn-mcp-local -- dotnet $mcpDll
```

For Desktop control, launch a Windows or Desktop build from this source with
`V2RAYN_MCP_PIPE=v2rayn-mcp-local` in its process environment. In PowerShell, set
`$env:V2RAYN_MCP_PIPE = 'v2rayn-mcp-local'` before launching it. The name must match the
MCP client configuration. Setting it opts in to control from processes running as your
local account, including a non-elevated MCP client talking to elevated Desktop on Windows.
With the bridge disabled, `test_connectivity` works independently and defaults to port
`10808`.

## Test and confirm a change

1. Call `desktop_status` to read the saved TUN settings and local SOCKS port. Call
   `test_connectivity` for a baseline if needed.
2. With TUN active, call `begin_tun_change` with the full CIDR exclusion list, a new value for
   Strict Route, or both. Omitted values keep their current setting. An empty list clears
   exclusions. Desktop starts a 90-second deadline, reloads the core with the candidate and
   checks HTTPS to `chatgpt.com` over the Windows/system route and explicit localhost SOCKS5.
3. If both paths respond, the tool returns a change ID and deadline. To save, call
   `confirm_tun_change` with that ID and the exact text `OK` before the deadline. Desktop
   checks both paths again. To revert immediately, call `rollback_tun_change` with the ID.

The candidate stays out of the saved settings while the trial is pending. Desktop owns
the timer and reloads the saved settings if a check fails or the deadline expires,
even if the MCP client disconnects. The trial is discarded on Desktop restart.

An HTTPS response, including a 403, verifies that the endpoint answered. The system-path
probe can still traverse TUN, and the SOCKS probe explicitly connects through the local
proxy. Neither probe checks ChatGPT authentication, streaming, OpenVPN or RDP.

## Routing presets

Use `routing_list` to read every saved preset, its status and all rule fields. To edit,
send the current revision and the full preset list to `begin_routing_edit`. Keep IDs
for existing rows, supply unique IDs for new entries and leave exactly one active
preset. Presets use their `sort` field, and rules run in the order of the `rules` array.
Omitting a preset or rule deletes it. A disabled active preset uses the core's
default routing. The Desktop routing editor shows the saved rows.

A change to live routing uses the same 90-second deadline and both HTTPS checks.
Use `confirm_routing_edit` with the returned ID and `OK`, or use
`rollback_routing_edit` to restore the saved rules immediately. Other edits are saved
directly. If the revision changed, read the presets again before editing.

## Managed Zapret on Windows

Open **Настройки → Настройки Zapret** and choose **Установить Zapret**. Enabling
management and applying it for the first time also installs the package. v2rayN fetches
the official Flowseal Windows ZIP from GitHub Releases, verifies its published SHA-256
and installs it under `%ProgramFiles%\v2rayN-Zapret`. The app needs administrator rights
to install and run winws2. You can then choose a `general*.bat` preset. v2rayN imports the
native `winws2.exe` arguments and owns the process. The batch files are read as preset data.
Game mode can be configured independently for TCP and UDP. The YouTube WS picker uses
the modes defined by the installed Flowseal package, with its standard mode selected by
default. The editor saves list
overrides in v2rayN's configuration folder; the distributed bundle remains the base.
Use **Включить VPN / Выключить VPN** next to **Выход** to start or stop the v2rayN
proxy core while keeping configured Zapret management active.

- Zapret captures on active physical interfaces. The managed filter excludes RDP,
  default OpenVPN port 1194, TUN route exclusions and explicitly protected IPs or CIDRs.
  With the VPN on, it also resolves known endpoints from the active JSON core config and
  excludes both directions of those addresses. Add nonstandard external VPN endpoints
  to the protected networks or the TUN route exclusions.
- Only traffic matched by the selected Zapret preset is processed. Excluded endpoints,
  tunneled interfaces and traffic that does not match the preset are outside its scope.
  A core config without identifiable JSON upstreams, an external winws instance, or a
  missing usable physical interface prevents the managed process from starting.
- v2rayN checks HTTPS reachability before and after starting winws2 and stops its child
  if a working path fails. While active, it stops that child after two consecutive
  failures on a path that worked at startup. This check uses the same HTTPS endpoint as
  the MCP probe and measures reachability rather than in-session RDP health.
- The application checks Flowseal's latest GitHub release on startup and hourly when a
  package is installed. Use **Обновить Zapret** to prepare and apply the new package
  from v2rayN. An update keeps the existing list overrides and checks the new runtime
  before saving the version. On failure it restores the prior runtime.

Use `zapret_status` and `read_zapret_list` to inspect the configuration. Send
`begin_zapret_change` to try a preset, game or YouTube WS mode, enable flag, protected network list or
a host/IP-list override. A pending change requires `confirm_zapret_change` with its ID
and `OK` within 90 seconds, or Desktop restores the saved settings. Use
`rollback_zapret_change` to revert immediately. Installing and updating the executable
package is a local action in the settings window.
