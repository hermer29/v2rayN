namespace ServiceLib.Services.Zapret;

internal sealed class ZapretDnsResolutionException(string message, Exception? inner = null) : Exception(message, inner)
{
}

internal static class ZapretNetworkFilter
{
    public static async Task<string> BuildAsync(ZapretSettings settings, bool vpnEnabled, IEnumerable<string> tunExclusions)
    {
        var physical = NetworkUtils.GetLocalNetworkInterfaceNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var indexes = NetworkInterface.GetAllNetworkInterfaces().Where(nic => physical.Contains(nic.Name))
            .SelectMany(nic =>
            {
                var properties = nic.GetIPProperties();
                return new[] { properties.GetIPv4Properties()?.Index, properties.GetIPv6Properties()?.Index };
            }).Where(index => index > 0).Distinct().Order().ToArray();
        if (indexes.Length == 0)
        {
            throw new InvalidDataException("No active physical interface is available for Zapret.");
        }

        var networks = settings.ProtectedNetworks.Concat(tunExclusions).ToList();
        if (vpnEnabled)
        {
            networks.AddRange(await ResolveProxyEndpointsAsync());
        }

        return Build(indexes.Select(index => index!.Value), networks);
    }

    internal static string Build(IEnumerable<int> indexes, IEnumerable<string> networks)
    {
        var adapters = string.Join(" or ", indexes.Select(index => $"ifIdx == {index}"));
        var exclusions = new List<string>
        {
            "tcp.SrcPort == 3389", "tcp.DstPort == 3389",
            "udp.SrcPort == 3389", "udp.DstPort == 3389",
            "tcp.SrcPort == 1194", "tcp.DstPort == 1194",
            "udp.SrcPort == 1194", "udp.DstPort == 1194",
        };
        foreach (var address in networks.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!ZapretBundle.TryNetwork(address, out var network))
            {
                continue;
            }

            var start = network.BaseAddress.GetAddressBytes();
            var end = (byte[])start.Clone();
            for (var bit = network.PrefixLength; bit < end.Length * 8; bit++)
            {
                end[bit / 8] |= (byte)(0x80 >> (bit % 8));
            }
            var first = new IPAddress(start);
            var last = new IPAddress(end);
            var layer = start.Length == 4 ? "ip" : "ipv6";
            foreach (var side in new[] { "SrcAddr", "DstAddr" })
            {
                var field = $"{layer}.{side}";
                exclusions.Add(first.Equals(last)
                    ? $"{field} == {first}"
                    : $"({field} >= {first} and {field} <= {last})");
            }
        }

        return $"(({string.Join(" or ", exclusions)}) ? false : ({adapters}))";
    }

    private static async Task<string[]> ResolveProxyEndpointsAsync()
    {
        var path = Utils.GetBinConfigPath(Global.CoreConfigFileName);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        if (!document.RootElement.TryGetProperty("outbounds", out var outbounds) || outbounds.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Zapret cannot identify the active proxy's upstreams in this core configuration.");
        }

        var hosts = outbounds.EnumerateArray().SelectMany(FindServers).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (hosts.Length == 0)
        {
            throw new InvalidDataException("Zapret could not identify an upstream to protect while VPN is active.");
        }

        var fallback = GetConfiguredCloudflareResolver(document.RootElement);
        using var systemTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var dohTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var dohClient = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });
        var addresses = await Task.WhenAll(hosts.Select(async host =>
        {
            if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
            {
                return new[] { literal };
            }
            if (Uri.TryCreate(host, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            {
                host = uri.IdnHost;
            }
            else if (host.Contains(':') && Uri.TryCreate($"tcp://{host}", UriKind.Absolute, out var endpointUri))
            {
                host = endpointUri.IdnHost;
            }
            try
            {
                var systemAddresses = await Dns.GetHostAddressesAsync(host, systemTimeout.Token);
                if (systemAddresses.Length > 0)
                {
                    return systemAddresses;
                }
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                if (fallback == null)
                {
                    throw new ZapretDnsResolutionException("A proxy upstream could not be resolved. Zapret stayed stopped to protect the tunnel.", ex);
                }
            }

            if (fallback == null)
            {
                throw new ZapretDnsResolutionException("A proxy upstream returned no IP addresses. Zapret stayed stopped to protect the tunnel.");
            }
            try
            {
                var records = await Task.WhenAll(
                    ResolveCloudflareAsync(dohClient, fallback, host, "A", dohTimeout.Token),
                    ResolveCloudflareAsync(dohClient, fallback, host, "AAAA", dohTimeout.Token));
                var resolved = records.SelectMany(record => record).Distinct().ToArray();
                if (resolved.Length > 0)
                {
                    return resolved;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
            {
                throw new ZapretDnsResolutionException("A proxy upstream could not be resolved by system DNS or the configured Cloudflare resolver. Zapret stayed stopped to protect the tunnel.", ex);
            }
            throw new ZapretDnsResolutionException("The configured Cloudflare resolver returned no IP addresses for a proxy upstream.");
        }));
        return addresses.SelectMany(address => address).Select(address => address.ToString())
            .Concat(fallback == null ? [] : new[] { fallback.Host }).Distinct().ToArray();
    }

    internal static Uri? GetConfiguredCloudflareResolver(JsonElement config)
    {
        if (!config.TryGetProperty("dns", out var dns) || dns.ValueKind != JsonValueKind.Object
            || !dns.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        foreach (var server in servers.EnumerateArray())
        {
            var value = server.ValueKind == JsonValueKind.Object && server.TryGetProperty("address", out var address)
                ? address : server;
            if (value.ValueKind == JsonValueKind.String && value.GetString() is
                ("https://1.1.1.1/dns-query" or "https://1.0.0.1/dns-query") and var resolver)
            {
                return new Uri(resolver);
            }
        }
        return null;
    }

    private static async Task<IPAddress[]> ResolveCloudflareAsync(HttpClient client, Uri resolver, string host,
        string type, CancellationToken cancellationToken)
    {
        var uri = new UriBuilder(resolver) { Query = $"name={Uri.EscapeDataString(host)}&type={type}" }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("application/dns-json");
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        var root = json.RootElement;
        if (root.GetProperty("Status").GetInt32() != 0)
        {
            throw new ZapretDnsResolutionException("The configured Cloudflare resolver returned a DNS error for an upstream.");
        }
        if (!root.TryGetProperty("Answer", out var answers))
        {
            return [];
        }
        var family = type == "A" ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6;
        return answers.EnumerateArray()
            .Where(answer => answer.GetProperty("type").GetInt32() == (type == "A" ? 1 : 28))
            .Select(answer => IPAddress.TryParse(answer.GetProperty("data").GetString(), out var parsed) ? parsed : null)
            .OfType<IPAddress>().Where(address => address.AddressFamily == family).ToArray();
    }

    private static IEnumerable<string> FindServers(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String
                    && property.Name is "address" or "server" or "endpoint"
                    && property.Value.GetString() is { Length: > 0 } address)
                {
                    if (IPEndPoint.TryParse(address, out var endpoint))
                    {
                        yield return endpoint.Address.ToString();
                    }
                    else
                    {
                        yield return address;
                    }
                }
                else if (property.Name is "settings" or "vnext" or "servers" or "peers")
                {
                    foreach (var child in FindServers(property.Value))
                    {
                        yield return child;
                    }
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                foreach (var child in FindServers(item))
                {
                    yield return child;
                }
            }
        }
    }
}
