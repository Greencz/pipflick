using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.Subtitles;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Subtitles;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Subtitles;

public sealed class SubtitleFitsTests : SqliteDbTestFixture
{
    private readonly Guid _film = Guid.NewGuid();
    private readonly List<MediaStream> _tracks =
    [
        new() { Type = MediaStreamType.Audio, Index = 0 },
        Track(1, "eng", "wrong.srt"),
        Track(2, "eng", "doubtful.srt"),
        Track(3, "eng", "right.srt"),
        Track(4, "cze", "czech.srt"),
        Track(5, "ger", "german.srt")
    ];

    public SubtitleFitsTests()
    {
        using var context = CreateDbContext();
        context.BaseItems.Add(new BaseItemEntity { Id = _film, Type = "Movie" });
        context.SaveChanges();
    }

    [Fact]
    public async Task GetGood_LeavesOutWrongOnesAndDoubtfulOnesWithABetterOne()
    {
        var fits = new SubtitleFits(CreateDbContextFactory());
        Assert.Same(_tracks, fits.GetGood(_film, _tracks, true));

        await Set(fits, 1, new SubtitleFit(SubtitleFitState.DoesNotFit));
        await Set(fits, 2, new SubtitleFit(SubtitleFitState.NotSure));
        await Set(fits, 3, new SubtitleFit(SubtitleFitState.Corrected, new SubtitleCorrection(1.001, [new(0, 5), new(9000, -7)])));
        await Set(fits, 4, new SubtitleFit(SubtitleFitState.NotSure));

        // Also after a restart
        foreach (var store in (SubtitleFits[])[fits, new SubtitleFits(CreateDbContextFactory())])
        {
            Assert.Equal([0, 3, 4, 5], store.GetGood(_film, _tracks, true).Select(i => i.Index));
            Assert.Equal([0, 2, 3, 4, 5], store.GetGood(_film, _tracks, false).Select(i => i.Index));
            Assert.Equal("then", store.GetFingerprint(_film, "right.srt"));
            Assert.Null(store.GetFingerprint(_film, "german.srt"));
            var correction = store.Get(_film, _tracks[3], _tracks)!.Correction!;
            Assert.Equal(1.001, correction.Speed);
            Assert.Equal([new(0, 5), new(9000, -7)], correction.Parts);
        }

        await Set(fits, 1, new SubtitleFit(SubtitleFitState.Fits));
        Assert.Equal([0, 1, 4, 5], fits.GetGood(_film, _tracks, true).Select(i => i.Index));
    }

    private static MediaStream Track(int index, string language, string file)
        => new() { Type = MediaStreamType.Subtitle, Index = index, Language = language, IsExternal = true, Path = "/films/" + file };

    private Task Set(SubtitleFits fits, int index, SubtitleFit fit)
        => fits.SetAsync(_film, SubtitleTrackKey.Get(_tracks[index], _tracks), "then", fit);
}
