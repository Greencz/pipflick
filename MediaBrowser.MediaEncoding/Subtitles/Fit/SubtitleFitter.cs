using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// Compares when somebody talks with when subtitles are shown.
/// </summary>
/// <remarks>
/// Every possible shift gets a score: how far the match stands out from all the other shifts. The limits come from two whole films
/// and 22-minute cuts of them. As they are, right subtitles scored 3.4 to 15 and wrong ones at most 1.9. The best shift of wrong ones scored
/// at most 5, that of right ones 5 to 22.
/// </remarks>
public sealed class SubtitleFitter
{
    /// <summary>
    /// Raise this when the outcome can differ, so everything is checked again.
    /// </summary>
    public const int Version = 1;

    private const int Rate = SpeechDetector.Rate;
    private const int FurthestMove = 120 * Rate;
    private const double EnoughAsTheyAre = 3.2;
    private const double EnoughMoved = 5.5;

    /// <summary>
    /// How much better the match has to get before the subtitles are cut into parts.
    /// </summary>
    private const double EnoughForParts = 2.5;

    /// <summary>
    /// What a change of the move costs, compared with how well single lines match. Lower, and it follows chance.
    /// </summary>
    private const double PartCost = 110;

    private const int FewestLines = 60;
    private const double ShortestFilm = 10 * 60;

    /// <summary>
    /// With this much to go by, wrong subtitles are recognised without right ones to compare them to.
    /// </summary>
    private const double LongFilm = 40 * 60;

    private const int ManyLines = 250;

    /// <summary>
    /// Nobody notices less than this, in seconds.
    /// </summary>
    private const double NotNoticeable = 0.3;

    /// <summary>
    /// Films shot at 24 frames a second run faster on European television, and some at slightly less than 24.
    /// </summary>
    private static readonly double[] _speeds = [1, 25 / 23.976, 23.976 / 25, 24 / 23.976, 23.976 / 24, 25d / 24, 24d / 25];

    private readonly double[] _speech;
    private readonly double[] _speechBefore;
    private readonly FourierTransform _transform;
    private readonly Complex[] _speechSpectrum;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleFitter"/> class.
    /// </summary>
    /// <param name="speech">How much every fiftieth of a second sounds like speech.</param>
    public SubtitleFitter(IReadOnlyList<byte> speech)
    {
        ArgumentNullException.ThrowIfNull(speech);
        _speech = RemoveTrend(speech.Select(i => (double)i).ToArray());

        var spread = Math.Sqrt(_speech.Sum(i => i * i) / Math.Max(1, _speech.Length));
        _speechBefore = new double[_speech.Length + 1];
        for (var i = 0; i < _speech.Length; i++)
        {
            _speech[i] /= Math.Max(spread, 1e-9);
            _speechBefore[i + 1] = _speechBefore[i] + _speech[i];
        }

        _transform = GetTransform(_speech.Length);
        _speechSpectrum = GetSpectrum(_transform, _speech);
    }

    /// <summary>
    /// Makes a signal out of subtitles that are known to be right, to compare others with. That works better than sound.
    /// </summary>
    /// <param name="lines">The lines.</param>
    /// <param name="length">The length of the signal.</param>
    /// <returns>The signal.</returns>
    public static byte[] ToSpeech(IReadOnlyList<SpokenLine> lines, int length)
        => Draw(lines, length, 1, 0).Select(i => (byte)(255 * i)).ToArray();

    /// <summary>
    /// Finds out whether subtitles match.
    /// </summary>
    /// <param name="lines">When something is said, ordered by time.</param>
    /// <param name="isCertain">Whether the signal is known to be good for telling, because other subtitles matched it.</param>
    /// <returns>The outcome.</returns>
    public SubtitleFit Check(IReadOnlyList<SpokenLine> lines, bool isCertain)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var seconds = (double)_speech.Length / Rate;
        if (lines.Count < FewestLines || seconds < ShortestFilm)
        {
            return new SubtitleFit(SubtitleFitState.NotSure);
        }

        var best = (Score: double.MinValue, Move: 0, Speed: 1d);
        double asTheyAre = 0;
        foreach (var speed in _speeds)
        {
            var scores = Compare(_transform, _speechSpectrum, Draw(lines, _speech.Length, speed, 0), FurthestMove);
            var at = Array.IndexOf(scores, scores.Max());
            if (speed == 1)
            {
                asTheyAre = MaxAround(scores, FurthestMove, Rate);
            }

            if (scores[at] > best.Score)
            {
                best = (scores[at], at - FurthestMove, speed);
            }
        }

        if (best.Score >= EnoughMoved)
        {
            var move = (double)best.Move / Rate;
            var parts = FindParts(lines, best.Speed, move);
            if (parts.Count > 1 && GetScore(lines, best.Speed, parts) < GetScore(lines, best.Speed, [new(0, move)]) + EnoughForParts)
            {
                parts = [new(0, move)];
            }

            if (best.Speed == 1 && parts.Count == 1 && Math.Abs(parts[0].Move) < NotNoticeable)
            {
                return new SubtitleFit(SubtitleFitState.Fits);
            }

            return new SubtitleFit(
                SubtitleFitState.Corrected,
                new SubtitleCorrection(best.Speed, parts.Select(i => new SubtitlePart((int)Math.Round(i.From * 1000), (int)Math.Round(i.Move * 1000))).ToList()));
        }

        if (asTheyAre >= EnoughAsTheyAre)
        {
            return new SubtitleFit(SubtitleFitState.Fits);
        }

        return new SubtitleFit(isCertain || (seconds >= LongFilm && lines.Count >= ManyLines) ? SubtitleFitState.DoesNotFit : SubtitleFitState.NotSure);
    }

    private static FourierTransform GetTransform(int length)
        => new((int)BitOperations.RoundUpToPowerOf2((uint)(length + (2 * FurthestMove))));

    private static Complex[] GetSpectrum(FourierTransform transform, ReadOnlySpan<double> signal)
    {
        var spectrum = new Complex[transform.Length];
        for (var i = 0; i < signal.Length; i++)
        {
            spectrum[i] = signal[i];
        }

        transform.Forward(spectrum);
        return spectrum;
    }

    /// <summary>
    /// Scores every move, the first one is the furthest backwards.
    /// </summary>
    private static double[] Compare(FourierTransform transform, Complex[] speech, double[] shown, int furthest)
    {
        var spectrum = GetSpectrum(transform, RemoveTrend(shown));
        for (var i = 0; i < spectrum.Length; i++)
        {
            spectrum[i] = speech[i] * Complex.Conjugate(spectrum[i]);
        }

        transform.BackToReal(spectrum);

        var scores = new double[(2 * furthest) + 1];
        for (var i = 0; i < scores.Length; i++)
        {
            scores[i] = spectrum[(i - furthest + transform.Length) % transform.Length].Real;
        }

        var best = Array.IndexOf(scores, scores.Max());
        double sum = 0;
        double squares = 0;
        var count = 0;
        for (var i = 0; i < scores.Length; i++)
        {
            if (Math.Abs(i - best) > 5 * Rate)
            {
                sum += scores[i];
                squares += scores[i] * scores[i];
                count++;
            }
        }

        var mean = sum / count;
        var spread = Math.Sqrt(Math.Max(0, (squares / count) - (mean * mean)));
        for (var i = 0; i < scores.Length; i++)
        {
            scores[i] = spread > 1e-9 ? scores[i] / spread : 0;
        }

        return scores;
    }

    private static double MaxAround(double[] scores, int middle, int reach)
        => scores.AsSpan(middle - reach, (2 * reach) + 1).ToArray().Max();

    private static double[] Draw(IReadOnlyList<SpokenLine> lines, int length, double speed, double move)
    {
        var shown = new double[length];
        foreach (var line in lines)
        {
            var start = Math.Clamp((int)(((line.Start * speed) + move) * Rate), 0, length);
            var end = Math.Clamp((int)(((line.End * speed) + move) * Rate), start, length);
            shown.AsSpan(start, end - start).Fill(1);
        }

        return shown;
    }

    /// <summary>
    /// Takes away the average of the twenty seconds around, so only the rhythm counts and not that some scenes have more talking.
    /// </summary>
    private static double[] RemoveTrend(double[] signal)
    {
        const int Half = 10 * Rate;
        var before = new double[signal.Length + 1];
        for (var i = 0; i < signal.Length; i++)
        {
            before[i + 1] = before[i] + signal[i];
        }

        var result = new double[signal.Length];
        for (var i = 0; i < signal.Length; i++)
        {
            var from = Math.Max(0, i - Half);
            var to = Math.Min(signal.Length, i + Half);
            result[i] = signal[i] - ((before[to] - before[from]) / (to - from));
        }

        return result;
    }

    private static List<SpokenLine> Apply(IReadOnlyList<SpokenLine> lines, double speed, List<Part> parts)
    {
        var result = new List<SpokenLine>(lines.Count);
        var part = 0;
        foreach (var line in lines)
        {
            while (part + 1 < parts.Count && parts[part + 1].From <= line.Start)
            {
                part++;
            }

            result.Add(new SpokenLine((line.Start * speed) + parts[part].Move, (line.End * speed) + parts[part].Move));
        }

        return result;
    }

    private double GetScore(IReadOnlyList<SpokenLine> lines, double speed, List<Part> parts)
        => MaxAround(Compare(_transform, _speechSpectrum, Draw(Apply(lines, speed, parts), _speech.Length, 1, 0), FurthestMove), FurthestMove, Rate / 2);

    /// <summary>
    /// A cut with an extra scene matches from there on with another move. Collects the moves that match some stretch of the film,
    /// then gives every line one of them so that the lines match best with as few changes as possible.
    /// </summary>
    private List<Part> FindParts(IReadOnlyList<SpokenLine> lines, double speed, double move)
    {
        var moves = CollectMoves(lines, speed, move);
        var matches = new double[moves.Count];
        var cameFrom = new int[lines.Count][];
        for (var i = 0; i < lines.Count; i++)
        {
            var best = Array.IndexOf(matches, matches.Max());
            var afterChange = matches[best] - PartCost;
            cameFrom[i] = new int[moves.Count];
            for (var j = 0; j < moves.Count; j++)
            {
                var stays = i == 0 || matches[j] >= afterChange;
                cameFrom[i][j] = stays ? j : best;
                matches[j] = (stays ? matches[j] : afterChange) + GetMatch(lines[i], speed, moves[j]);
            }
        }

        var parts = new List<Part>();
        var current = Array.IndexOf(matches, matches.Max());
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var previous = cameFrom[i][current];
            if (i == 0 || previous != current)
            {
                parts.Insert(0, new Part(i == 0 ? 0 : lines[i].Start, moves[current]));
            }

            current = previous;
        }

        return parts;
    }

    private double GetMatch(SpokenLine line, double speed, double move)
    {
        var start = Math.Clamp((int)(((line.Start * speed) + move) * Rate), 0, _speech.Length);
        var end = Math.Clamp((int)(((line.End * speed) + move) * Rate), start, _speech.Length);
        return (_speechBefore[end] - _speechBefore[start]) / Math.Sqrt(Rate / 4d);
    }

    private List<double> CollectMoves(IReadOnlyList<SpokenLine> lines, double speed, double move)
    {
        const int Furthest = 60 * Rate;
        var moves = new List<double> { move };
        var shown = Draw(lines, _speech.Length, speed, move);
        foreach (var minutes in (int[])[5, 10, 20])
        {
            var length = minutes * 60 * Rate;
            var transform = GetTransform(length);
            for (var start = 0; start + (length / 2) <= _speech.Length; start += length)
            {
                var end = Math.Min(_speech.Length, start + length);
                var piece = shown[start..end];
                if (piece.Average() < 0.05)
                {
                    continue;
                }

                var scores = Compare(transform, GetSpectrum(transform, _speech.AsSpan(start, end - start)), piece, Furthest);
                var best = Array.IndexOf(scores, scores.Max());
                var found = move + ((double)(best - Furthest) / Rate);
                if (scores[best] >= 4.5 && moves.TrueForAll(i => Math.Abs(i - found) > 0.25))
                {
                    moves.Add(found);
                }
            }
        }

        return moves;
    }

    private readonly record struct Part(double From, double Move);
}
