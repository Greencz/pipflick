using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class PhoneAppControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private const string ShortAddress = "/app.apk";
    private const string Links = "/.well-known/assetlinks.json";
    private readonly JellyfinApplicationFactory _factory;

    public PhoneAppControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task App_IsGivenToAnybody_AndOnlyWhenThereIsOne()
    {
        // Nobody signs in here: a friend gets the app before the account
        var client = _factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var folder = Path.Combine(_factory.Services.GetRequiredService<IServerApplicationPaths>().ProgramDataPath, "phone-app");

        foreach (var path in new[] { "/PhoneApp", "/PhoneApp/File", ShortAddress, Links })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, token)).StatusCode);
        }

        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "app.apk"), "an app", token);
        await Describe("app.apk");

        var app = await client.GetFromJsonAsync<JsonElement>("/PhoneApp", token);
        Assert.Equal("1.2.0", app.GetProperty("Version").GetString());
        Assert.Equal(1020099, app.GetProperty("VersionCode").GetInt64());
        Assert.Equal(6, app.GetProperty("Size").GetInt64());
        Assert.Equal("Novinky", app.GetProperty("WhatsNew").GetProperty("cs").GetString());

        using var file = await client.GetAsync("/PhoneApp/File", token);
        Assert.Equal("application/vnd.android.package-archive", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal("PipFlick-1.2.0.apk", file.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal("an app", await file.Content.ReadAsStringAsync(token));

        Assert.Equal("an app", await client.GetStringAsync(ShortAddress, token));
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, ShortAddress), token);
        Assert.Equal(6, head.Content.Headers.ContentLength);

        using var links = await client.GetAsync(Links, token);
        Assert.Equal("application/json", links.Content.Headers.ContentType?.MediaType);
        var target = (await links.Content.ReadFromJsonAsync<JsonElement>(token))[0].GetProperty("target");
        Assert.Equal("test.app", target.GetProperty("package_name").GetString());
        Assert.Equal("AA:BB", target.GetProperty("sha256_cert_fingerprints")[0].GetString());

        // A name that leads out of the folder finds nothing
        await File.WriteAllTextAsync(Path.Combine(folder, "..", "secret.txt"), "secret", token);
        await Describe("../secret.txt");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/PhoneApp/File", token)).StatusCode);

        await File.WriteAllTextAsync(Path.Combine(folder, "app.json"), "half of a fi", token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/PhoneApp", token)).StatusCode);

        Task Describe(string name) => DescribeAsync(folder, name, "1.2.0", token);
    }

    [Fact]
    public async Task App_ThatCameWithTheServer_IsGivenUntilSomebodyBringsTheirOwn()
    {
        using var factory = new JellyfinApplicationFactory();
        var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var paths = factory.Services.GetRequiredService<IServerApplicationPaths>();
        var own = Path.Combine(paths.ProgramDataPath, "phone-app");
        var included = Path.Combine(paths.ProgramSystemPath, "phone-app");
        try
        {
            Directory.CreateDirectory(included);
            await File.WriteAllTextAsync(Path.Combine(included, "PipFlick.apk"), "included", token);
            await DescribeAsync(included, "PipFlick.apk", "3.0.0", token);
            Assert.Equal("3.0.0", await GetVersion());
            Assert.Equal("included", await client.GetStringAsync("/PhoneApp/File", token));

            // Also when it is older: phones that have it would refuse the other key
            Directory.CreateDirectory(own);
            await File.WriteAllTextAsync(Path.Combine(own, "app.apk"), "own", token);
            await DescribeAsync(own, "app.apk", "1.2.0", token);
            Assert.Equal("1.2.0", await GetVersion());
            Assert.Equal("own", await client.GetStringAsync("/PhoneApp/File", token));
        }
        finally
        {
            Directory.Delete(included, true);
        }

        async Task<string?> GetVersion() => (await client.GetFromJsonAsync<JsonElement>("/PhoneApp", token)).GetProperty("Version").GetString();
    }

    private static Task DescribeAsync(string folder, string name, string version, CancellationToken token)
    {
        var app = new { Version = version, VersionCode = 1020099, Package = "test.app", Sha256 = "00", WhatsNew = new { cs = "Novinky" } };
        var stored = JsonSerializer.Serialize(new { App = app, File = name, Certificates = new[] { "AA:BB" } });
        return File.WriteAllTextAsync(Path.Combine(folder, "app.json"), stored, token);
    }
}
