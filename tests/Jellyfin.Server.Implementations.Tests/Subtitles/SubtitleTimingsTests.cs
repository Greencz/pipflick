using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Emby.Server.Implementations.Subtitles;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Subtitles;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Subtitles;

public sealed class SubtitleTimingsTests : SqliteDbTestFixture
{
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly Movie _film = new() { Id = Guid.NewGuid() };
    private readonly Mock<IMediaSourceManager> _sources = new();
    private readonly SubtitleTimings _timings;

    public SubtitleTimingsTests()
    {
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(_anna, _ben);
            context.SaveChanges();
        }

        _timings = new SubtitleTimings(CreateDbContextFactory(), _sources.Object);
        SetTracks(Inside(2), File(3, "/films/film.en.srt"));
    }

    [Fact]
    public async Task Set_FilesAddedLater_StaysOnTheTrack()
    {
        Assert.True(await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(2, 500)));
        Assert.True(await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(3, -1500)));
        Assert.True(await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(3, -2000)));
        Assert.False(await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(1, 1)));

        SetTracks(File(0, "/films/film.cs.srt"), File(1, "/films/film.en.srt"), Inside(4));

        Assert.Equal([new(1, -2000), new(4, 500)], await _timings.GetAsync(_anna.Id, _film));
        Assert.Empty(await _timings.GetAsync(_ben.Id, _film));
    }

    [Fact]
    public async Task Set_ZeroOrNewFile_Forgets()
    {
        await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(2, 500));
        await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(2, 0));
        await _timings.SetAsync(_ben.Id, _film, new SubtitleTimingDto(3, 700));
        await _timings.ForgetAsync(_film.Id, "/elsewhere/film.en.srt");

        Assert.Empty(await _timings.GetAsync(_anna.Id, _film));
        Assert.Empty(await _timings.GetAsync(_ben.Id, _film));
    }

    [Fact]
    public async Task Rebase_ServerMovedThem_KeepsWhatPeopleSee()
    {
        await _timings.SetAsync(_anna.Id, _film, new SubtitleTimingDto(3, 7200));
        await _timings.SetAsync(_ben.Id, _film, new SubtitleTimingDto(3, 9000));
        await _timings.SetAsync(_ben.Id, _film, new SubtitleTimingDto(2, 500));

        await _timings.RebaseAsync(_film.Id, "film.en.srt", 7300);
        Assert.Empty(await _timings.GetAsync(_anna.Id, _film));
        Assert.Equal([new(2, 500), new(3, 1700)], await _timings.GetAsync(_ben.Id, _film));

        await _timings.RebaseAsync(_film.Id, "film.en.srt", null);
        Assert.Equal([new(2, 500)], await _timings.GetAsync(_ben.Id, _film));
    }

    private static MediaStream Inside(int index) => new() { Type = MediaStreamType.Subtitle, Index = index, Codec = "subrip", Language = "eng" };

    private static MediaStream File(int index, string path) => new() { Type = MediaStreamType.Subtitle, Index = index, IsExternal = true, Path = path };

    private void SetTracks(params MediaStream[] tracks)
        => _sources.Setup(i => i.GetMediaStreams(_film.Id)).Returns(new List<MediaStream>(tracks));
}
