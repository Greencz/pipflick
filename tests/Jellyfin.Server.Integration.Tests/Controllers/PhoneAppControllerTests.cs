using System.IO;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class PhoneAppControllerTests : IClassFixture<JellyfinApplicationFactory>
{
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

        foreach (var path in new[] { "/PhoneApp", "/PhoneApp/File", Links })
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

        Task Describe(string name)
        {
            var app = new { Version = "1.2.0", VersionCode = 1020099, Package = "test.app", Sha256 = "00", WhatsNew = new { cs = "Novinky" } };
            var stored = JsonSerializer.Serialize(new { App = app, File = name, Certificates = new[] { "AA:BB" } });
            return File.WriteAllTextAsync(Path.Combine(folder, "app.json"), stored, token);
        }
    }
}
