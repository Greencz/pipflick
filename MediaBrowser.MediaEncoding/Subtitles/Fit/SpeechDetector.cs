using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// Turns sound into how much it sounds like somebody talking, fifty times a second.
/// </summary>
/// <remarks>
/// It multiplies how much louder the voice range is than the background with how clearly there is a pitch of a voice.
/// Compared with the detector of WebRTC on real films this tells right and wrong subtitles apart at least as well.
/// </remarks>
public static class SpeechDetector
{
    /// <summary>
    /// How many samples of sound a second are expected.
    /// </summary>
    public const int SampleRate = 16000;

    /// <summary>
    /// How many results there are for a second.
    /// </summary>
    public const int Rate = 50;

    private const int Hop = SampleRate / Rate;
    private const int Window = 2 * Hop;
    private const int TransformLength = 1024;

    // Bins of 15.6 Hz: 300 to 3450 Hz are what makes speech understandable, below 1250 Hz is what carries its pitch
    private const int FirstVoiceBin = 19;
    private const int LastVoiceBin = 220;
    private const int LastPitchBin = 79;

    // 80 to 350 Hz
    private const int ShortestPitch = 46;
    private const int LongestPitch = 199;

    private const int FloorStep = 10 * Rate;
    private const float LoudestDecibels = 25;

    /// <summary>
    /// Listens to 16-bit mono sound until it ends.
    /// </summary>
    /// <param name="sound">The sound.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>For every fiftieth of a second how much it sounds like speech, 0 to 255.</returns>
    public static async Task<byte[]> ListenAsync(Stream sound, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sound);

        var transform = new FourierTransform(TransformLength);
        var shape = new double[Window];
        for (var i = 0; i < Window; i++)
        {
            shape[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (Window - 1)));
        }

        var spectrum = new Complex[TransformLength];
        var levels = new List<float>();
        var pitches = new List<float>();
        var buffer = new byte[Window * sizeof(short)];
        await sound.ReadAtLeastAsync(buffer.AsMemory(0, buffer.Length / 2), buffer.Length / 2, false, cancellationToken).ConfigureAwait(false);
        while (await sound.ReadAtLeastAsync(buffer.AsMemory(buffer.Length / 2), buffer.Length / 2, false, cancellationToken).ConfigureAwait(false) == buffer.Length / 2)
        {
            var (level, pitch) = Measure(MemoryMarshal.Cast<byte, short>(buffer), shape, transform, spectrum);
            levels.Add(level);
            pitches.Add(pitch);
            buffer.AsSpan(buffer.Length / 2).CopyTo(buffer);
        }

        var floor = GetFloor(levels);
        var result = new byte[levels.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = (byte)Math.Round(255 * Math.Clamp((levels[i] - floor[i]) / LoudestDecibels, 0, 1) * pitches[i]);
        }

        return result;
    }

    private static (float Level, float Pitch) Measure(ReadOnlySpan<short> samples, double[] shape, FourierTransform transform, Complex[] spectrum)
    {
        double sum = 0;
        foreach (var sample in samples)
        {
            sum += sample;
        }

        var mean = sum / samples.Length;
        Array.Clear(spectrum);
        for (var i = 0; i < samples.Length; i++)
        {
            spectrum[i] = (samples[i] - mean) * shape[i];
        }

        transform.Forward(spectrum);

        double voice = 0;
        for (var i = FirstVoiceBin; i <= LastVoiceBin; i++)
        {
            voice += Power(spectrum[i]);
        }

        // The power spectrum transformed back says how much the sound resembles itself a little later
        for (var i = 0; i <= LastPitchBin; i++)
        {
            spectrum[i] = Power(spectrum[i]);
        }

        Array.Clear(spectrum, LastPitchBin + 1, TransformLength - LastPitchBin - 1);
        for (var i = 1; i <= LastPitchBin; i++)
        {
            spectrum[TransformLength - i] = spectrum[i];
        }

        transform.BackToReal(spectrum);

        double best = 0;
        for (var i = ShortestPitch; i <= LongestPitch; i++)
        {
            best = Math.Max(best, spectrum[i].Real);
        }

        // The added numbers keep silence from looking like something
        return ((float)(10 * Math.Log10(voice + 200)), (float)Math.Clamp(best / (spectrum[0].Real + (100d * TransformLength)), 0, 1));
    }

    private static double Power(Complex value) => (value.Real * value.Real) + (value.Imaginary * value.Imaginary);

    /// <summary>
    /// What is quiet differs between scenes, so it is measured over twenty seconds at a time.
    /// </summary>
    private static float[] GetFloor(List<float> levels)
    {
        var points = new float[Math.Max(1, levels.Count / FloorStep)];
        for (var i = 0; i < points.Length; i++)
        {
            var part = levels.Skip(i * FloorStep).Take(2 * FloorStep).Order().ToArray();
            points[i] = part.Length == 0 ? 0 : part[(int)(0.15 * (part.Length - 1))];
        }

        var floor = new float[levels.Count];
        for (var i = 0; i < floor.Length; i++)
        {
            var at = Math.Clamp(((double)i / FloorStep) - 1, 0, points.Length - 1);
            var before = (int)at;
            var after = Math.Min(before + 1, points.Length - 1);
            floor[i] = (float)(points[before] + ((points[after] - points[before]) * (at - before)));
        }

        return floor;
    }
}
