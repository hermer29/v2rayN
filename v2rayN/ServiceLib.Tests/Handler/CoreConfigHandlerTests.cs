namespace ServiceLib.Tests.Handler;

public class CoreConfigHandlerTests
{
    [Test]
    [Arguments(ECoreType.Xray, false, true)]
    [Arguments(ECoreType.Xray, true, false)]
    [Arguments(ECoreType.v2fly, false, false)]
    public async Task GenerateClientConfig_CustomProfile_ShouldMigrateOnlySingleUserXrayVless(ECoreType coreType, bool multipleUsers, bool shouldMigrate)
    {
        var sourcePath = Path.GetTempFileName();
        var outputPath = Path.GetTempFileName();
        var user = """{"id":"00000000-0000-0000-0000-000000000001","encryption":"none","flow":"xtls-rprx-vision"}""";
        var users = multipleUsers ? $"{user}, {user}" : user;
        var source = $$$"""
            {"outbounds":[{"tag":"bridge","protocol":"vless","settings":{"vnext":[{"address":"example.com","port":443,"users":[{{{users}}}]}]},"streamSettings":{"network":"tcp"}}]}
            """;
        var context = new CoreConfigContext
        {
            Node = new ProfileItem { ConfigType = EConfigType.Custom, Address = sourcePath },
            RunCoreType = coreType,
        };

        try
        {
            await File.WriteAllTextAsync(sourcePath, source);
            var result = await CoreConfigHandler.GenerateClientConfig(context, outputPath);
            await result.Success.Should().BeTrue();
            await (await File.ReadAllTextAsync(sourcePath)).Should().BeEqualTo(source);
            var output = await File.ReadAllTextAsync(outputPath);
            if (!shouldMigrate)
            {
                await output.Should().BeEqualTo(source);
                return;
            }

            var outbound = System.Text.Json.Nodes.JsonNode.Parse(output)!["outbounds"]![0]!;
            var settings = outbound["settings"]!;
            await outbound["tag"]!.ToString().Should().BeEqualTo("bridge");
            await outbound["streamSettings"]!["network"]!.ToString().Should().BeEqualTo("tcp");
            await (settings["vnext"] is null).Should().BeTrue();
            await settings["address"]!.ToString().Should().BeEqualTo("example.com");
            await settings["port"]!.GetValue<int>().Should().BeEqualTo(443);
            await settings["id"]!.ToString().Should().BeEqualTo("00000000-0000-0000-0000-000000000001");
            await settings["encryption"]!.ToString().Should().BeEqualTo("none");
            await settings["flow"]!.ToString().Should().BeEqualTo("xtls-rprx-vision");
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(outputPath);
        }
    }

    [Test]
    public async Task GenerateClientConfig_CustomProfileWithMissingSource_ShouldIncludeSourcePath()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"v2rayN-missing-{Guid.NewGuid():N}.json");
        var outputPath = Path.Combine(Path.GetTempPath(), $"v2rayN-output-{Guid.NewGuid():N}.json");
        var node = new ProfileItem
        {
            ConfigType = EConfigType.Custom,
            Address = sourcePath,
            Remarks = "missing custom config",
        };
        var context = new CoreConfigContext
        {
            Node = node,
            RunCoreType = ECoreType.Xray,
        };

        try
        {
            var result = await CoreConfigHandler.GenerateClientConfig(context, outputPath);

            await result.Success.Should().BeFalse();
            await result.Msg.Should().Contain(ResUI.FailedReadConfiguration);
            await result.Msg.Should().Contain(sourcePath);
            await File.Exists(outputPath).Should().BeFalse();
        }
        finally
        {
            File.Delete(outputPath);
        }
    }
}
