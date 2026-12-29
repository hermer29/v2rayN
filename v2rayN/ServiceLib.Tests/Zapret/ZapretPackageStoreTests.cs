using System.IO.Compression;
using ServiceLib.Services.Zapret;

namespace ServiceLib.Tests.Zapret;

public class ZapretPackageStoreTests
{
    [Test]
    public async Task SelectsOnlyTheOfficialWindowsZipAndDigest()
    {
        var digest = new string('a', 64);
        using var release = JsonDocument.Parse($$"""
            {"tag_name":"2.0.0","assets":[
               {"name":"zapret-discord-youtube-2.0.0.rar"},
               {"name":"zapret-discord-youtube-2.0.0.zip","size":4096,"digest":"sha256:{{digest}}",
                "browser_download_url":"https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip"}
            ]}
            """);

        var asset = ZapretPackageStore.ParseRelease(release.RootElement);

        await asset.Size.Should().BeEqualTo(4096);
        await asset.Digest.Should().BeEqualTo(digest);
        await ZapretPackageStore.VersionOf(asset.PackageId).Should().BeEqualTo("2.0.0");
    }

    [Test]
    public async Task RejectsAnAssetFromAnUnexpectedHost()
    {
        using var release = JsonDocument.Parse($$"""
            {"tag_name":"2.0.0","assets":[
                {"name":"zapret-discord-youtube-2.0.0.zip","size":4096,"digest":"sha256:{{new string('a', 64)}}",
                 "browser_download_url":"https://example.com/zapret-discord-youtube-2.0.0.zip"}
            ]}
            """);
        var rejected = false;
        try
        {
            ZapretPackageStore.ParseRelease(release.RootElement);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }

        await rejected.Should().BeTrue();
    }

    [Test]
    public async Task VerifiesTheArchiveBeforeExtraction()
    {
        var payload = Encoding.UTF8.GetBytes("official archive fixture");
        var digest = Convert.ToHexString(SHA256.HashData(payload));
        ZapretPackageStore.VerifyDigest(payload, digest);
        payload[0] ^= 0x01;

        var rejected = false;
        try
        {
            ZapretPackageStore.VerifyDigest(payload, digest);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }

        await rejected.Should().BeTrue();
    }

    [Test]
    public async Task ExtractsTheReleaseWrapperIntoTheManagedLayout()
    {
        var directory = Directory.CreateTempSubdirectory("v2rayn-zapret-package-test-");
        try
        {
            using var zip = MakeZip("package/", "package/lists/list-general.txt");
            ZapretPackageStore.Extract(zip, directory.FullName, "package");

            var data = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "lists", "list-general.txt"));
            await data.Should().BeEqualTo("example.com");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments("package/../escape.txt")]
    [Arguments("package/lists/../../escape.txt")]
    [Arguments("package/bin/winws2.exe:stream")]
    [Arguments("unrelated/file.txt")]
    public async Task RejectsArchiveEntriesOutsideTheReleaseLayout(string name)
    {
        var directory = Directory.CreateTempSubdirectory("v2rayn-zapret-package-test-");
        try
        {
            using var zip = MakeZip(name);
            var rejected = false;
            try
            {
                ZapretPackageStore.Extract(zip, directory.FullName, "package");
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }

            await rejected.Should().BeTrue();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static MemoryStream MakeZip(params string[] names)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in names)
            {
                var entry = zip.CreateEntry(name);
                if (!name.EndsWith('/'))
                {
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write("example.com");
                }
            }
        }
        stream.Position = 0;
        return stream;
    }
}
