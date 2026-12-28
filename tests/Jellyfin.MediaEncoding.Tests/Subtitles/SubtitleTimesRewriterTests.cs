using MediaBrowser.Controller.Subtitles;
using MediaBrowser.MediaEncoding.Subtitles.Fit;
using Xunit;

namespace Jellyfin.MediaEncoding.Subtitles.Tests;

public class SubtitleTimesRewriterTests
{
    private static readonly SubtitleCorrection _twoParts = new(1, [new(0, -2000), new(60_000, 1500)]);

    [Theory]
    [InlineData("1\n00:00:05,000 --> 00:00:06,250\nAt 00:00:05,000 --> he\n", "1\n00:00:03,000 --> 00:00:04,250\nAt 00:00:05,000 --> he\n")]
    [InlineData("1\r\n00:00:01,000 --> 00:00:02,500\r\nHi\r\n", "1\r\n00:00:00,000 --> 00:00:00,500\r\nHi\r\n")]
    [InlineData("WEBVTT\n\n01:05.000 --> 01:06.000 line:10%\nHi", "WEBVTT\n\n00:01:06.500 --> 00:01:07.500 line:10%\nHi")]
    [InlineData("Format: Layer, Start, End\nDialogue: 0,0:00:59.50,0:01:02.00,Default,,0,0,0,,Hi, 0:00:01.00\n", "Format: Layer, Start, End\nDialogue: 0,0:00:57.50,0:01:00.00,Default,,0,0,0,,Hi, 0:00:01.00\n")]
    [InlineData("Dialogue: Marked=0,1:00:00.00,1:00:02.00,Default,,0,0,0,,Hi", "Dialogue: Marked=0,1:00:01.50,1:00:03.50,Default,,0,0,0,,Hi")]
    public void Rewrite_MovesOnlyTheTimes(string text, string expected)
        => Assert.Equal(expected, SubtitleTimesRewriter.Rewrite(text, _twoParts));

    [Fact]
    public void Rewrite_OtherSpeed_StretchesTheTimes()
        => Assert.Equal(
            "00:01:44,250 --> 00:01:46,335",
            SubtitleTimesRewriter.Rewrite("00:01:40,000 --> 00:01:42,000", new SubtitleCorrection(1.0425, [new(0, 0)])));
}
