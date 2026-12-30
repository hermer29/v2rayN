namespace ServiceLib.Handler;

/// <summary>
/// Core configuration file processing class
/// </summary>
public static class CoreConfigHandler
{
    private static readonly string _tag = "CoreConfigHandler";

    public static async Task<RetResult> GenerateClientConfig(CoreConfigContext context, string? fileName)
    {
        var config = ConfigTextHandler.Config;
        var result = new RetResult();
        var node = context.Node;

        if (node.ConfigType == EConfigType.Custom)
        {
            result = node.CoreType switch
            {
                ECoreType.mihomo => await new CoreConfigClashService(config, context.IsTunEnabled).GenerateClientCustomConfig(node, fileName),
                _ => await GenerateClientCustomConfig(node, fileName, context.RunCoreType)
            };
        }
        else if (context.RunCoreType == ECoreType.sing_box)
        {
            result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
        }
        else
        {
            result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        }
        if (result.Success != true)
        {
            return result;
        }
        NormalizeXrayResult(result, context.RunCoreType);
        if (fileName.IsNotEmpty() && result.Data != null)
        {
            await File.WriteAllTextAsync(fileName, result.Data.ToString());
        }

        return result;
    }

    private static async Task<RetResult> GenerateClientCustomConfig(ProfileItem node, string? fileName, ECoreType coreType)
    {
        var ret = new RetResult();
        try
        {
            if (node == null || fileName is null)
            {
                ret.Msg = ResUI.CheckServerSettings;
                return ret;
            }

            if (File.Exists(fileName))
            {
                File.SetAttributes(fileName, FileAttributes.Normal); //If the file has a read-only attribute, direct deletion will fail
                File.Delete(fileName);
            }

            var addressFileName = node.Address;
            if (!File.Exists(addressFileName))
            {
                addressFileName = Utils.GetConfigPath(addressFileName);
            }
            if (!File.Exists(addressFileName))
            {
                var message = $"{ResUI.FailedReadConfiguration}: {addressFileName}";
                Logging.SaveLog($"{_tag}: {message}");
                ret.Msg = message;
                return ret;
            }
            var content = coreType == ECoreType.Xray ? await File.ReadAllTextAsync(addressFileName) : null;
            var migratedContent = content is null ? null : MigrateLegacyVlessOutbounds(content);
            if (migratedContent is not null && migratedContent != content)
            {
                await File.WriteAllTextAsync(fileName, migratedContent);
            }
            else
            {
                File.Copy(addressFileName, fileName);
                File.SetAttributes(fileName, FileAttributes.Normal);
            }

            //check again
            if (!File.Exists(fileName))
            {
                var message = $"{ResUI.FailedReadConfiguration}: {fileName}";
                Logging.SaveLog($"{_tag}: {message}");
                ret.Msg = message;
                return ret;
            }

            ret.Msg = string.Format(ResUI.SuccessfulConfiguration, "");
            ret.Success = true;
            return ret;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            ret.Msg = ResUI.FailedGenDefaultConfiguration;
            return ret;
        }
    }

    private static void NormalizeXrayResult(RetResult result, ECoreType coreType)
    {
        if (coreType == ECoreType.Xray && result.Data is string content)
        {
            result.Data = MigrateLegacyVlessOutbounds(content);
        }
    }

    private static string MigrateLegacyVlessOutbounds(string content)
    {
        if (JsonUtils.ParseJson(content) is not JsonObject config || config["outbounds"] is not JsonArray outbounds)
        {
            return content;
        }

        var changed = false;
        foreach (var outbound in outbounds.OfType<JsonObject>())
        {
            if (!string.Equals(outbound["protocol"]?.ToString(), "vless", StringComparison.OrdinalIgnoreCase)
                || outbound["settings"] is not JsonObject settings
                || settings["vnext"] is not JsonArray { Count: 1 } servers
                || servers[0] is not JsonObject server
                || server["address"] is null || server["port"] is null
                || server["users"] is not JsonArray { Count: 1 } users
                || users[0] is not JsonObject user || user["id"] is null)
            {
                continue;
            }

            var flat = (JsonObject)settings.DeepClone();
            flat.Remove("vnext");
            // A flat outbound cannot represent multiple endpoints, users, or conflicting fields.
            var conflict = false;
            foreach (var (name, value) in server.Where(field => field.Key != "users").Concat(user))
            {
                if (flat.TryGetPropertyValue(name, out var existing) && !JsonNode.DeepEquals(existing, value))
                {
                    conflict = true;
                    break;
                }
                flat[name] = value?.DeepClone();
            }
            if (!conflict)
            {
                outbound["settings"] = flat;
                changed = true;
            }
        }
        return changed ? JsonUtils.Serialize(config) : content;
    }

    public static async Task<RetResult> GenerateClientSpeedtestConfig(Config config, string fileName, List<ServerTestItem> selecteds, ECoreType coreType)
    {
        var result = new RetResult();
        var dummyNode = new ProfileItem
        {
            CoreType = coreType
        };
        var builderResult = await CoreConfigContextBuilder.Build(config, dummyNode);
        var context = builderResult.Context;
        foreach (var testItem in selecteds)
        {
            var node = testItem.Profile;
            var (actNode, _) = await CoreConfigContextBuilder.ResolveNodeAsync(context, node, true);
            if (node.IndexId == actNode.IndexId)
            {
                continue;
            }
            context.ServerTestItemMap[node.IndexId] = actNode.IndexId;
        }
        if (coreType == ECoreType.sing_box)
        {
            result = new CoreConfigSingboxService(context).GenerateClientSpeedtestConfig(selecteds);
        }
        else if (coreType == ECoreType.Xray)
        {
            result = new CoreConfigV2rayService(context).GenerateClientSpeedtestConfig(selecteds);
        }
        if (result.Success != true)
        {
            return result;
        }
        NormalizeXrayResult(result, coreType);
        await File.WriteAllTextAsync(fileName, result.Data.ToString());
        return result;
    }

    public static async Task<RetResult> GenerateClientSpeedtestConfig(Config config, CoreConfigContext context, ServerTestItem testItem, string fileName)
    {
        var result = new RetResult();
        var initPort = AppManager.Instance.GetLocalPort(EInboundProtocol.speedtest);
        var port = Utils.GetFreePort(initPort + testItem.QueueNum);
        testItem.Port = port;

        if (context.RunCoreType == ECoreType.sing_box)
        {
            result = new CoreConfigSingboxService(context).GenerateClientSpeedtestConfig(port);
        }
        else
        {
            result = new CoreConfigV2rayService(context).GenerateClientSpeedtestConfig(port);
        }
        if (result.Success != true)
        {
            return result;
        }

        NormalizeXrayResult(result, context.RunCoreType);
        await File.WriteAllTextAsync(fileName, result.Data.ToString());
        return result;
    }
}
