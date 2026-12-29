using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Requests;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Notifications;
using MediaBrowser.Model.ConnectedApps;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Requests;

public class MediaQualitiesTests
{
    [Theory]
    [InlineData(2160, "webdl", MediaQuality.Uhd)]
    [InlineData(1080, "bluray", MediaQuality.FullHd)]
    [InlineData(720, "tv", MediaQuality.Hd)]
    [InlineData(480, "dvd", MediaQuality.Sd)]
    [InlineData(0, "dvd", MediaQuality.Sd)]
    [InlineData(0, "unknown", null)]
    public void Of_GoesByTheLines(int lines, string source, MediaQuality? expected)
        => Assert.Equal(expected, MediaQualities.Of(new JsonObject { ["resolution"] = lines, ["source"] = source }));

    [Fact]
    public async Task Ensure_MakesAProfileOnceThatTakesOnlyThisQuality()
    {
        var apps = new FakeApps();
        using var qualities = new MediaQualities(apps);
        var profile = await qualities.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.Hd, false, CancellationToken.None);
        Assert.Equal(("PipFlick: HD", MediaQuality.Hd), (profile.Name, profile.Quality));
        Assert.Equal([MediaQuality.Hd], profile.Allowed);

        // Good enough is good enough, or it would go on replacing what is here
        var made = apps.Profiles[^1];
        Assert.Equal((1001, true), (made["cutoff"]!.GetValue<int>(), made["upgradeAllowed"]!.GetValue<bool>()));

        await qualities.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.Hd, false, CancellationToken.None);
        Assert.Equal(2, apps.Profiles.Count);

        // A whole disc is the same picture in ten times the size
        await qualities.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.FullHd, false, CancellationToken.None);
        var allowed = apps.Profiles[^1]["items"]!.AsArray().Where(i => i!["allowed"]!.GetValue<bool>()).Select(i => i!["quality"]!["name"]!.ToString());
        Assert.Equal(["WEBDL-1080p", "Bluray-1080p"], allowed);
    }

    [Fact]
    public async Task Ensure_TakesTheProfileOfTheOwner_UnlessAFileHasToBeReplaced()
    {
        var apps = new FakeApps();
        using var qualities = new MediaQualities(apps);
        var theirs = await qualities.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.Hd, false, CancellationToken.None);
        apps.Profiles[^1]["name"] = "Small";
        apps.Options.Get(ConnectedAppKind.Radarr).QualityProfileId = theirs.Id;
        using var later = new MediaQualities(apps);
        Assert.Equal(MediaQuality.Hd, await later.GetChosenAsync(ConnectedAppKind.Radarr, CancellationToken.None));
        Assert.Equal(theirs.Id, (await later.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.Hd, false, CancellationToken.None)).Id);
        Assert.NotEqual(theirs.Id, (await later.EnsureAsync(ConnectedAppKind.Radarr, MediaQuality.Hd, true, CancellationToken.None)).Id);
    }

    [Fact]
    public void Speed_IsTheMiddleOfWhatCameBefore()
    {
        var history = new JsonArray();
        foreach (var (id, seconds) in new[] { ("a", 100), ("b", 200), ("c", 10000) })
        {
            history.Add(new JsonObject { ["downloadId"] = id, ["eventType"] = "grabbed", ["date"] = "2026-01-01T00:00:00Z", ["data"] = new JsonObject { ["size"] = "2000000000" } });
            history.Add(new JsonObject { ["downloadId"] = id, ["eventType"] = "downloadFolderImported", ["date"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToString("O") });
        }

        // Only just begun
        history.Add(new JsonObject { ["downloadId"] = "d", ["eventType"] = "grabbed", ["date"] = "2026-01-01T00:00:00Z" });
        Assert.Equal(10, MediaQualities.ReadSpeed(history));
        Assert.Null(MediaQualities.ReadSpeed([]));
    }

    [Fact]
    public void Pace_NoticesWhatHardlyMoves()
    {
        var clock = new Clock();
        var pace = new DownloadPace(clock);
        double slow = 4e9, quick = 4e9;
        for (var minute = 0; minute <= 5; minute++)
        {
            Note();
            Assert.False(pace.Get("quick").IsSlow);
            Assert.Equal(minute >= 4, pace.Get("slow").IsSlow);
            clock.Advance(TimeSpan.FromMinutes(1));
            slow -= 60 * 20_000;
            quick -= 60 * 2_000_000;
        }

        var next = pace.Get("slow").NextTry;
        Assert.Equal(clock.GetUtcNow().UtcDateTime + DownloadPace.Patience - TimeSpan.FromMinutes(6), next);

        // Nobody could say whether there is another one
        pace.Postpone("slow");
        Assert.True(pace.Get("slow").NextTry > next);
        pace.Keep("slow");
        Assert.Equal((true, null), pace.Get("slow"));

        // It picks up again
        slow -= 3e9;
        clock.Advance(TimeSpan.FromMinutes(1));
        Note();
        Assert.False(pace.Get("slow").IsSlow);

        // Waiting for its turn is not slow
        clock.Advance(TimeSpan.FromMinutes(30));
        pace.Note("Radarr", new Dictionary<string, (double Left, bool IsMoving)> { ["slow"] = (slow, false) });
        Assert.False(pace.Get("slow").IsSlow);

        void Note() => pace.Note("Radarr", new Dictionary<string, (double Left, bool IsMoving)> { ["slow"] = (slow, true), ["quick"] = (quick, true) });
    }
}
