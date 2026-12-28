using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.MediaEncoding.Subtitles.Fit;
using Xunit;

namespace Jellyfin.MediaEncoding.Subtitles.Tests;

public class SpeechDetectorTests
{
    [Fact]
    public async Task Listen_VoiceInNoise_FindsTheVoice()
    {
        // A minute of noise. Between 30 and 33 seconds somebody hums at 150 Hz, and between 40 and 43 the noise gets loud.
        var random = new Random(3);
        var samples = new short[60 * SpeechDetector.SampleRate];
        for (var i = 0; i < samples.Length; i++)
        {
            var second = (double)i / SpeechDetector.SampleRate;
            var value = (random.NextDouble() - 0.5) * (second is >= 40 and < 43 ? 8000 : 400);
            if (second is >= 30 and < 33)
            {
                value += Enumerable.Range(1, 20).Sum(j => 1500d / j * Math.Sin(2 * Math.PI * 150 * j * second));
            }

            samples[i] = (short)value;
        }

        var speech = await SpeechDetector.ListenAsync(new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray()), CancellationToken.None);

        Assert.InRange(speech.Length, (60 * SpeechDetector.Rate) - 1, 60 * SpeechDetector.Rate);
        double Average(int from, int to) => speech[(from * SpeechDetector.Rate)..(to * SpeechDetector.Rate)].Average(i => (double)i);
        Assert.True(Average(30, 33) > 150, $"voice {Average(30, 33)}");
        Assert.True(Average(40, 43) < 80, $"noise {Average(40, 43)}");
        Assert.True(Average(5, 25) < 20, $"silence {Average(5, 25)}");
    }

    [Fact]
    public async Task Listen_Nothing_ReturnsNothing()
        => Assert.Empty(await SpeechDetector.ListenAsync(Stream.Null, CancellationToken.None));
}
