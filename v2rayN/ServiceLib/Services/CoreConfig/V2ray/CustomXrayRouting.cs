namespace ServiceLib.Services.CoreConfig;

internal static partial class CustomXrayRouting
{
    internal static string DescribeValidationFailure(string output)
    {
        var geodata = InvalidGeodataCode().Match(output);
        if (geodata.Success)
        {
            var assetKind = geodata.Groups["kind"].Value.ToLowerInvariant();
            var code = geodata.Groups["code"].Value.ToLowerInvariant();
            return string.Format(ResUI.CustomRoutingValidationGeodata, $"{assetKind}:{code}", $"{assetKind}.dat");
        }

        return ResUI.CustomRoutingValidationFailed;
    }

    [GeneratedRegex(@"common/geodata:\s+failed to (?:check|load) code (?<code>[a-z0-9._@!+-]{1,128}) from (?<kind>geosite|geoip)\.dat\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InvalidGeodataCode();

    public static RetResult Apply(string content, RoutingItem? preset, RoutingDiagnosticsSession? diagnostics)
    {
        if (preset is null
            || JsonUtils.ParseJson(content) is not JsonObject config
            || config["inbounds"] is not JsonArray inbounds
            || config["outbounds"] is not JsonArray outbounds
            || config["routing"] is not (null or JsonObject))
        {
            return new(false, ResUI.CustomRoutingUnsupported);
        }

        var clientInbounds = inbounds.OfType<JsonObject>()
            .Where(inbound => Text(inbound, "protocol") is "socks" or "http" or "mixed" or "tun")
            .Select(inbound => Text(inbound, "tag")).Where(tag => tag.IsNotEmpty()).ToArray();
        if (clientInbounds.Length == 0)
        {
            return new(false, ResUI.CustomRoutingNoInbound);
        }

        var routing = config["routing"] as JsonObject ?? new JsonObject();
        if (routing["rules"] is not (null or JsonArray))
        {
            return new(false, ResUI.CustomRoutingUnsupported);
        }
        var nativeRules = routing["rules"] as JsonArray ?? new JsonArray();
        var outboundList = outbounds.OfType<JsonObject>().ToList();
        var balancers = (routing["balancers"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(balancer => Text(balancer, "tag")).ToHashSet(StringComparer.Ordinal);
        var proxyOutbounds = outboundList.Where(outbound => Text(outbound, "protocol") is { Length: > 0 }
                and not ("freedom" or "blackhole" or "dns" or "loopback"))
            .Select(outbound => Text(outbound, "tag")).Where(tag => tag.IsNotEmpty()).ToHashSet(StringComparer.Ordinal);
        var proxyTarget = FindProxyTarget();
        var directTag = FindProtocolTag("freedom", Global.DirectTag);
        var blockTag = FindProtocolTag("blackhole", Global.BlockTag);
        var compiledRules = new List<JsonObject>();

        var userRules = JsonUtils.Deserialize<List<RulesItem>>(preset.RuleSet) ?? [];
        foreach (var item in userRules)
        {
            if (!item.Enabled || item.RuleType == ERuleType.DNS)
            {
                continue;
            }
            var rule = JsonUtils.Deserialize<RulesItem4Ray>(JsonUtils.Serialize(item));
            if (rule is null)
            {
                continue;
            }
            if (!CoreConfigV2rayService.NormalizeUserRule(rule, item.Id, null))
            {
                continue;
            }
            rule.inboundTag = rule.inboundTag is { Count: > 0 }
                ? [.. rule.inboundTag.Intersect(clientInbounds, StringComparer.Ordinal)]
                : [.. clientInbounds];
            if (rule.inboundTag.Count == 0)
            {
                continue;
            }

            var requestedTarget = rule.outboundTag.NullIfEmpty() ?? Global.ProxyTag;
            var target = ResolveTarget(requestedTarget);
            if (target.Tag.IsNullOrEmpty())
            {
                return new(false, string.Format(ResUI.CustomRoutingNoOutbound, item.Remarks, requestedTarget));
            }
            rule.outboundTag = target.IsBalancer ? null : target.Tag;
            rule.balancerTag = target.IsBalancer ? target.Tag : null;
            CoreConfigV2rayService.NormalizeUserRule(rule, item.Id, diagnostics);
            var ruleJson = (JsonObject)JsonNode.Parse(JsonUtils.Serialize(rule))!;
            ruleJson["type"] = "field";
            compiledRules.Add(ruleJson);
        }
        if (compiledRules.Count == 0 && userRules.Any(rule => rule.Enabled && rule.RuleType != ERuleType.DNS))
        {
            return new(false, ResUI.CustomRoutingNoRules);
        }

        var firstTrafficRule = nativeRules.TakeWhile(IsInfrastructureRule).Count();
        foreach (var rule in compiledRules)
        {
            nativeRules.Insert(firstTrafficRule++, rule);
        }
        if (routing["rules"] is null)
        {
            routing["rules"] = nativeRules;
        }
        if (Global.DomainStrategies.Contains(preset.DomainStrategy))
        {
            routing["domainStrategy"] = preset.DomainStrategy;
        }
        if (config["routing"] is null)
        {
            config["routing"] = routing;
        }
        if (diagnostics is not null)
        {
            config["log"] ??= new JsonObject();
            if (config["log"] is not JsonObject log)
            {
                return new(false, ResUI.CustomRoutingUnsupported);
            }
            if (Text(log, "loglevel") != "debug")
            {
                log["loglevel"] = "info";
            }
            log.Remove("error");
        }
        return new(true, string.Format(ResUI.CustomRoutingApplied, preset.Remarks), JsonUtils.Serialize(config));

        (string? Tag, bool IsBalancer) FindProxyTarget()
        {
            if (proxyOutbounds.Contains(Global.ProxyTag))
            {
                return (Global.ProxyTag, false);
            }
            foreach (var existing in nativeRules.OfType<JsonObject>().Reverse().Where(IsCatchAll))
            {
                var balancer = Text(existing, "balancerTag");
                if (balancer.IsNotEmpty() && balancers.Contains(balancer))
                {
                    return (balancer, true);
                }
                var outbound = Text(existing, "outboundTag");
                if (proxyOutbounds.Contains(outbound))
                {
                    return (outbound, false);
                }
            }
            var first = outboundList.FirstOrDefault();
            var firstTag = first is null ? string.Empty : Text(first, "tag");
            return proxyOutbounds.Contains(firstTag) ? (firstTag, false) : (null, false);
        }

        string? FindProtocolTag(string protocol, string preferredTag)
            => outboundList.Where(outbound => Text(outbound, "protocol") == protocol)
                .Select(outbound => Text(outbound, "tag")).Where(tag => tag.IsNotEmpty())
                .OrderByDescending(tag => tag == preferredTag).FirstOrDefault();

        (string? Tag, bool IsBalancer) ResolveTarget(string target)
        {
            if (target == Global.ProxyTag) return proxyTarget;
            if (target == Global.DirectTag) return (directTag, false);
            if (target == Global.BlockTag) return (blockTag, false);
            if (outboundList.Any(outbound => Text(outbound, "tag") == target)) return (target, false);
            return balancers.Contains(target) ? (target, true) : (null, false);
        }

        bool IsInfrastructureRule(JsonNode? node)
            => node is JsonObject rule
                && (Text(rule, "port") == "53" || (rule["inboundTag"] is JsonArray { Count: > 0 } tags
                    && !tags.Any(tag => tag is JsonValue value && value.TryGetValue<string>(out var text) && clientInbounds.Contains(text))));
    }

    private static string Text(JsonObject node, string key)
        => node[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    private static bool IsCatchAll(JsonObject rule)
        => rule.All(field => field.Key is "type" or "ruleTag" or "outboundTag" or "balancerTag" or "ip" or "network")
            && (rule["network"] is null || Text(rule, "network") is "tcp,udp" or "udp,tcp")
            && (rule["ip"] is null || rule["ip"] is JsonArray { Count: 2 } addresses
                && addresses.Any(address => address?.ToString() == "0.0.0.0/0")
                && addresses.Any(address => address?.ToString() == "::/0"));
}
