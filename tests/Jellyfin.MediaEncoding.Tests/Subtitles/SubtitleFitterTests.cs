using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.MediaEncoding.Subtitles.Fit;
using MediaBrowser.Model.Subtitles;
using Xunit;

namespace Jellyfin.MediaEncoding.Subtitles.Tests;

public class SubtitleFitterTests
{
    private static readonly List<SpokenLine> _film = Write(1, 50);
    private static readonly SubtitleFitter _fitter = new(Speak(_film, 50));

    [Fact]
    public void Check_RightSubtitles_Fit()
    {
        Assert.Equal(new SubtitleFit(SubtitleFitState.Fits), _fitter.Check(_film, false));
        Assert.Equal(new SubtitleFit(SubtitleFitState.Fits), _fitter.Check(Change(i => i + 0.15), false));
    }

    [Theory]
    [InlineData(1, 7.3)]
    [InlineData(1, -31)]
    [InlineData(25 / 23.976, 1)]
    [InlineData(23.976 / 24, 0)]
    public void Check_MovedOrFasterSubtitles_AreCorrected(double speed, double move)
    {
        var fit = _fitter.Check(Change(i => (i - move) / speed), false);

        Assert.Equal(SubtitleFitState.Corrected, fit.State);
        Assert.Equal(speed, fit.Correction!.Speed, 6);
        Assert.InRange(Assert.Single(fit.Correction.Parts).Move, (move * 1000) - 150, (move * 1000) + 150);
    }

    [Fact]
    public void Check_ExtraScene_IsCorrectedFromThereOn()
    {
        var fit = _fitter.Check(Change(i => i > 1500 ? i + 45 : i), false);

        Assert.Equal(SubtitleFitState.Corrected, fit.State);
        Assert.Equal(2, fit.Correction!.Parts.Count);
        Assert.InRange(fit.Correction.Parts[0].Move, -150, 150);
        Assert.InRange(fit.Correction.Parts[1].Move, -45150, -44850);
        Assert.InRange(fit.Correction.Parts[1].From, 1480_000, 1580_000);
    }

    [Fact]
    public void Check_OtherFilm_DoesNotFit()
    {
        for (var film = 2; film < 8; film++)
        {
            Assert.Equal(SubtitleFitState.DoesNotFit, _fitter.Check(Write(film, 50), false).State);
        }
    }

    [Fact]
    public void Check_ShortFilm_NeedsRightSubtitlesToBeSure()
    {
        var film = Write(20, 20);
        var other = Write(21, 20);

        Assert.Equal(SubtitleFitState.NotSure, new SubtitleFitter(Speak(film, 20)).Check(other, false).State);
        var fitter = new SubtitleFitter(SubtitleFitter.ToSpeech(film, 20 * 60 * SpeechDetector.Rate));
        Assert.Equal(SubtitleFitState.DoesNotFit, fitter.Check(other, true).State);
        Assert.Equal(SubtitleFitState.Fits, fitter.Check(film, true).State);
    }

    [Fact]
    public void Check_TooLittleToGoBy_IsNotSure()
    {
        Assert.Equal(SubtitleFitState.NotSure, _fitter.Check(_film.Take(30).ToList(), true).State);
        Assert.Equal(SubtitleFitState.NotSure, new SubtitleFitter([]).Check(_film, true).State);
        Assert.Equal(SubtitleFitState.DoesNotFit, new SubtitleFitter(new byte[50 * 60 * SpeechDetector.Rate]).Check(_film, true).State);
    }

    private static List<SpokenLine> Change(Func<double, double> change)
        => _film.Select(i => new SpokenLine(change(i.Start), change(i.Start) + (i.End - i.Start))).Where(i => i.Start >= 0).ToList();

    private static List<SpokenLine> Write(int seed, int minutes)
    {
        var random = new Random(seed);
        var lines = new List<SpokenLine>();
        for (var time = random.NextDouble() * 20; time < minutes * 60;)
        {
            var end = time + 1 + (random.NextDouble() * 2.5);
            lines.Add(new SpokenLine(time, end));
            time = end + (random.NextDouble() < 0.1 ? random.NextDouble() * 40 : 0.1 + (random.NextDouble() * 3));
        }

        return lines;
    }

    /// <summary>
    /// People pause between words, there are other sounds, and lines stay a little longer than the words.
    /// </summary>
    private static byte[] Speak(List<SpokenLine> lines, int minutes)
    {
        var random = new Random(99);
        var speech = new byte[minutes * 60 * SpeechDetector.Rate];
        for (var i = 0; i < speech.Length; i++)
        {
            speech[i] = (byte)(random.NextDouble() < 0.25 ? random.Next(150) : 0);
        }

        foreach (var line in lines)
        {
            var end = Math.Min(speech.Length, (int)((line.End - (random.NextDouble() * 0.5)) * SpeechDetector.Rate));
            for (var i = (int)(line.Start * SpeechDetector.Rate); i < end; i++)
            {
                speech[i] = (byte)(random.NextDouble() < 0.6 ? random.Next(80, 255) : 0);
            }
        }

        return speech;
    }
}
