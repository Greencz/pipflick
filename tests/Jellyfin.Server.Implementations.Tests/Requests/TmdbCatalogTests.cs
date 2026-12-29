using Emby.Server.Implementations.Requests;
using TMDbLib.Objects.General;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Requests;

public class TmdbCatalogTests
{
    [Theory]
    [InlineData(7.849, 900, 7.8)]
    [InlineData(7.25, 10, 7.3)]
    [InlineData(10.0, 2, null)]
    [InlineData(0.0, 900, null)]
    [InlineData(null, 0, null)]
    public void GetRating_NeedsEnoughVotes(double? average, int votes, double? expected)
        => Assert.Equal(expected, TmdbCatalog.GetRating(average, votes));

    [Fact]
    public void FindTrailer_PrefersOfficialTrailers()
    {
        Video[] videos =
        [
            new() { Site = "Vimeo", Type = "Trailer", Key = "aaaaaaaaaaa", Official = true },
            new() { Site = "YouTube", Type = "Clip", Key = "bbbbbbbbbbb", Official = true },
            new() { Site = "YouTube", Type = "Teaser", Key = "ccccccccccc", Official = true },
            new() { Site = "YouTube", Type = "Trailer", Key = "ddddddddddd" },
            new() { Site = "YouTube", Type = "Trailer", Key = "a?b=c&d=\"x\"", Official = true },
            new() { Site = "YouTube", Type = "Trailer", Key = "eeeee-eee_e", Official = true }
        ];
        Assert.Equal("eeeee-eee_e", TmdbCatalog.FindTrailer(videos));
        Assert.Equal("ccccccccccc", TmdbCatalog.FindTrailer(videos[..3]));
        Assert.Null(TmdbCatalog.FindTrailer(videos[..2]));
        Assert.Null(TmdbCatalog.FindTrailer(null));
    }
}
