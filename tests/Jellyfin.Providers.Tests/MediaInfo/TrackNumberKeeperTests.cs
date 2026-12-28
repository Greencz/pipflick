using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Model.Entities;
using MediaBrowser.Providers.MediaInfo;
using Xunit;

namespace Jellyfin.Providers.Tests.MediaInfo;

public class TrackNumberKeeperTests
{
    private static readonly MediaStream[] _tracks =
    [
        new() { Type = MediaStreamType.Video },
        new() { Type = MediaStreamType.Audio, Language = "eng" },
        new() { Type = MediaStreamType.Audio, Language = "cze" },
        new() { Type = MediaStreamType.Subtitle, Language = "cze", IsForced = true },
        new() { Type = MediaStreamType.Subtitle, Language = "cze" }
    ];

    [Theory]
    [InlineData(MediaStreamType.Audio, 2, 3)]
    [InlineData(MediaStreamType.Subtitle, 4, 5)]
    [InlineData(MediaStreamType.Subtitle, -1, -1)]
    [InlineData(MediaStreamType.Subtitle, null, null)]
    [InlineData(MediaStreamType.Subtitle, 2, null)]
    public void FindNewIndex_SubtitleFileAdded_FollowsTheTrack(MediaStreamType type, int? index, int? expected)
    {
        var before = Number(_tracks);
        var after = Number([new() { Type = MediaStreamType.Subtitle, Language = "eng", IsExternal = true, Path = "film.srt" }, .. _tracks]);
        Assert.Equal(expected, TrackNumberKeeper.FindNewIndex(index, type, before, after));
    }

    [Fact]
    public void FindNewIndex_TrackRemoved_IsForgotten()
    {
        var file = new MediaStream { Type = MediaStreamType.Subtitle, Language = "eng", IsExternal = true, Path = "film.srt" };
        Assert.Null(TrackNumberKeeper.FindNewIndex(0, MediaStreamType.Subtitle, Number([file, .. _tracks]), Number(_tracks)));
    }

    [Fact]
    public void FindNewIndex_IdenticalTracks_KeepTheirOrder()
    {
        MediaStream Same() => new() { Type = MediaStreamType.Audio, Language = "eng" };
        var before = Number([Same(), Same()]);
        var after = Number([new() { Type = MediaStreamType.Subtitle, IsExternal = true, Path = "film.srt" }, Same(), Same()]);
        Assert.Equal(2, TrackNumberKeeper.FindNewIndex(1, MediaStreamType.Audio, before, after));
    }

    [Fact]
    public void AddFiles_NewFile_LeavesTheOtherNumbersAlone()
    {
        static MediaStream File(string path) => new() { Type = MediaStreamType.Subtitle, Language = "eng", IsExternal = true, Path = path };
        var before = Number([.. _tracks, File("film.en.srt")]);
        List<MediaStream> after = [.. _tracks];
        TrackNumberKeeper.AddFiles(after, [File("film.cs.srt"), File("film.en.srt")], before);

        Assert.Equal(["film.en.srt", "film.cs.srt"], after.Skip(_tracks.Length).Select(i => i.Path));
        for (var i = 0; i < before.Count; i++)
        {
            Assert.Equal(i, TrackNumberKeeper.FindNewIndex(i, before[i].Type, before, Number(after)));
        }
    }

    private static List<MediaStream> Number(IEnumerable<MediaStream> streams)
    {
        var result = new List<MediaStream>();
        foreach (var i in streams)
        {
            result.Add(new MediaStream { Index = result.Count, Type = i.Type, Language = i.Language, IsForced = i.IsForced, IsExternal = i.IsExternal, Path = i.Path });
        }

        return result;
    }
}
