using System;
using System.IO;
using Xunit;

namespace Jellyfin.Server.Tests;

public sealed class WebClientCachingTests : IDisposable
{
    private const string Build = "a2cf7cbac8a8fc8d0f27";

    private readonly string _web = Directory.CreateTempSubdirectory("web").FullName;

    public WebClientCachingTests()
    {
        File.WriteAllText(
            Path.Combine(_web, "index.html"),
            $"<script defer src=\"main.jellyfin.bundle.js?{Build}\"></script><script defer src=\"node_modules.%40mui.system.bundle.js?{Build}\"></script>");
    }

    public void Dispose() => Directory.Delete(_web, true);

    [Theory]
    [InlineData("home.b761e9fe6274176b6832.css", "")]
    [InlineData("80518.0c911f77bd28527c4876.chunk.js", null)]
    [InlineData("noto-sans-latin-400-normal.7923aca3fed261d1de8b.woff2", "")]
    [InlineData("main.jellyfin.bundle.js", "?" + Build)]
    [InlineData("main.jellyfin.bundle.js", "?" + Build + "&deferred=true")]
    [InlineData("node_modules.@mui.system.bundle.js", "?" + Build)]
    public void IsForGood_AddressChangesWithTheFile_True(string name, string? query)
        => Assert.True(new WebClientCaching(_web).IsForGood(name, query));

    [Theory]
    [InlineData("index.html", "")]
    [InlineData("config.json", "")]
    [InlineData("serviceworker.js", "")]
    [InlineData("theme.css", "")]
    [InlineData("config.json", "?" + Build)]
    [InlineData("main.jellyfin.bundle.js", "")]
    [InlineData("main.jellyfin.bundle.js", "?deferred=true&ts=1")]
    [InlineData("main.jellyfin.bundle.js", "?00000000000000000000")]
    [InlineData("main.jellyfin.bundle.js", "?" + Build + "00")]
    public void IsForGood_SameAddressForTheNextVersion_False(string name, string? query)
        => Assert.False(new WebClientCaching(_web).IsForGood(name, query));

    [Fact]
    public void IsForGood_NoWebClient_OnlyByName()
    {
        var caching = new WebClientCaching(Path.Combine(_web, "nothing"));
        Assert.True(caching.IsForGood("home.b761e9fe6274176b6832.css", null));
        Assert.False(caching.IsForGood("main.jellyfin.bundle.js", "?" + Build));
    }
}
