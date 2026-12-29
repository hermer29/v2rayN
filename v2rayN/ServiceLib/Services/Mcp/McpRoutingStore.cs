using System.Security.Cryptography;

namespace ServiceLib.Services.Mcp;

internal static class McpRoutingStore
{
    public static string Revision(IEnumerable<RoutingItem> presets) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            presets.OrderBy(preset => preset.Id, StringComparer.Ordinal).ToArray(),
            McpDesktopJsonContext.Default.RoutingItemArray)));

    public static McpRoutingPreset Describe(RoutingItem item) =>
        new(item.Id, item.Remarks, item.Url, item.RuleNum, item.RuleVersion, item.Enabled,
            item.CustomIcon, item.CustomRulesetPath4Singbox, item.DomainStrategy, item.DomainStrategy4Singbox,
            item.FinalOutboundTag, item.Sort, item.IsActive, ParseRules(item.RuleSet));

    public static RoutingItem[] Prepare(McpRoutingPreset[] presets, IReadOnlyList<RoutingItem> baseline)
    {
        if (presets == null || presets.Any(preset => preset == null)
            || presets.Count(preset => preset.IsActive) != 1
            || presets.Any(preset => string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.Remarks))
            || presets.Select(preset => preset.Id).Distinct(StringComparer.Ordinal).Count() != presets.Length)
        {
            throw new InvalidDataException("Supply unique preset IDs, names and exactly one active preset.");
        }

        var existing = baseline.ToDictionary(preset => preset.Id, StringComparer.Ordinal);
        return presets.Select(preset => ToRow(preset, existing.GetValueOrDefault(preset.Id))).ToArray();
    }

    public static bool SameRuntime(RoutingItem? before, RoutingItem after) =>
        before != null && before.Enabled == after.Enabled
        && before.DomainStrategy == after.DomainStrategy && before.DomainStrategy4Singbox == after.DomainStrategy4Singbox
        && before.CustomRulesetPath4Singbox == after.CustomRulesetPath4Singbox
        && before.FinalOutboundTag == after.FinalOutboundTag
        && before.RuleVersion == after.RuleVersion && JsonElement.DeepEquals(ParseRules(before.RuleSet), ParseRules(after.RuleSet));

    public static bool ReplacesLegacyDomains(RoutingItem active, string[] domains)
    {
        if (!active.Enabled)
        {
            return false;
        }

        var first = JsonUtils.Deserialize<List<RulesItem>>(active.RuleSet)?.FirstOrDefault(rule => rule.Enabled);
        return first is { OutboundTag: "proxy", Domain.Count: > 0, RuleType: null }
            && string.IsNullOrEmpty(first.Port) && string.IsNullOrEmpty(first.Network)
            && first.InboundTag is not { Count: > 0 } && first.Ip is not { Count: > 0 }
            && first.Protocol is not { Count: > 0 } && first.Process is not { Count: > 0 }
            && domains.All(domain => first.Domain.Contains("domain:" + domain, StringComparer.OrdinalIgnoreCase));
    }

    public static async Task<bool> ReplaceAsync(string revision, RoutingItem[] replacement)
    {
        var replaced = false;
        await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
        {
            var current = connection.Table<RoutingItem>().ToArray();
            if (Revision(current) != revision)
            {
                return;
            }

            var candidateIds = replacement.Select(preset => preset.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var removed in current.Where(preset => !candidateIds.Contains(preset.Id)))
            {
                connection.Delete(removed);
            }

            var existing = current.ToDictionary(preset => preset.Id, StringComparer.Ordinal);
            foreach (var preset in replacement)
            {
                if (!existing.TryGetValue(preset.Id, out var saved) || Revision([saved]) != Revision([preset]))
                {
                    connection.InsertOrReplace(preset, typeof(RoutingItem));
                }
            }
            replaced = true;
        });
        return replaced;
    }

    private static RoutingItem ToRow(McpRoutingPreset preset, RoutingItem? saved)
    {
        if (preset.Rules.ValueKind != JsonValueKind.Array
            || JsonUtils.Deserialize<List<RulesItem>>(preset.Rules.GetRawText()) is not { } parsed
            || parsed.Any(rule => rule == null))
        {
            throw new InvalidDataException($"Preset {preset.Id} must contain an array of routing rule objects.");
        }

        var unchanged = saved != null && JsonElement.DeepEquals(ParseRules(saved.RuleSet), preset.Rules);
        if (!unchanged && (parsed.Any(rule => string.IsNullOrWhiteSpace(rule.Id))
            || parsed.Select(rule => rule.Id).Distinct(StringComparer.Ordinal).Count() != parsed.Count))
        {
            throw new InvalidDataException($"Rules in preset {preset.Id} must have unique, nonempty Id values.");
        }

        return new RoutingItem
        {
            Id = preset.Id,
            Remarks = preset.Remarks,
            Url = preset.Url,
            RuleSet = unchanged ? saved!.RuleSet : preset.Rules.GetRawText(),
            RuleNum = unchanged ? saved!.RuleNum : parsed.Count,
            RuleVersion = preset.RuleVersion,
            Enabled = preset.Enabled,
            CustomIcon = preset.CustomIcon,
            CustomRulesetPath4Singbox = preset.CustomRulesetPath4Singbox,
            DomainStrategy = preset.DomainStrategy,
            DomainStrategy4Singbox = preset.DomainStrategy4Singbox,
            FinalOutboundTag = preset.FinalOutboundTag,
            Sort = preset.Sort,
            IsActive = preset.IsActive,
        };
    }

    private static JsonElement ParseRules(string? raw)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) || raw == "null" ? "[]" : raw);
        return document.RootElement.Clone();
    }
}
