namespace ServiceLib.Services;

public sealed partial class RoutingDiagnosticsSession(string presetId, ECoreType coreType)
{
    private readonly Dictionary<string, (string Id, string? Conditions)> _rules = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ruleIds = new(StringComparer.Ordinal);
    private readonly string _xrayTagPrefix = $"v2rayN-diagnostic-{Guid.NewGuid():N}";
    private readonly ConcurrentDictionary<string, RoutingRuleHit> _hits = new(StringComparer.Ordinal);

    public string PresetId { get; } = presetId;

    public string RegisterXrayRule(string ruleId, string conditions)
    {
        var tag = $"{_xrayTagPrefix}-{_rules.Count}";
        _rules.Add(tag, (ruleId, conditions));
        _ruleIds.Add(ruleId);
        return tag;
    }

    public void RegisterSingboxRule(int index, string ruleId)
    {
        _rules.Add(index.ToString(System.Globalization.CultureInfo.InvariantCulture), (ruleId, null));
        _ruleIds.Add(ruleId);
    }

    public RoutingRuleHit? GetHit(string ruleId)
        => _ruleIds.Contains(ruleId) ? _hits.GetValueOrDefault(ruleId, RoutingRuleHit.Zero) : null;

    public bool TryRecord(string line)
    {
        var match = coreType == ECoreType.Xray ? XrayMatch().Match(line) : SingboxMatch().Match(line);
        if (!match.Success || !_rules.TryGetValue(match.Groups["rule"].Value, out var rule))
        {
            return false;
        }

        var reason = coreType == ECoreType.Xray
            ? $"{match.Groups["target"].Value} → {match.Groups["outbound"].Value} · {rule.Conditions}"
            : match.Groups["reason"].Value.Trim();
        if (reason.Length > 800)
        {
            reason = reason[..799] + "…";
        }
        var hit = new RoutingRuleHit(1, $"{coreType}: {reason}", DateTimeOffset.UtcNow);
        _hits.AddOrUpdate(rule.Id, hit, (_, previous) =>
            (previous.Timestamp > hit.Timestamp ? previous : hit) with { Count = previous.Count + 1 });
        return true;
    }

    [GeneratedRegex(@"\[Info\][^\r\n]*?app/dispatcher: Hit route rule: \[(?<rule>v2rayN-diagnostic-[a-f0-9]{32}-\d+)\] so taking detour \[(?<outbound>[^\r\n]+?)\] for \[(?<target>[^\r\n]+)\]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex XrayMatch();

    [GeneratedRegex(@"\brouter:\s+match\[(?<rule>\d+)\]\s+(?<reason>[^\r\n]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SingboxMatch();
}

public sealed record RoutingRuleHit(long Count, string Reason, DateTimeOffset Timestamp)
{
    public static RoutingRuleHit Zero { get; } = new(0, string.Empty, default);
}
