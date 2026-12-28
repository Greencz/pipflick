using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using MediaBrowser.Model.Subtitles;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// Listens to a film and compares it with its subtitles.
/// </summary>
public partial class SubtitleFitChecker : ISubtitleFitChecker
{
    private readonly ConcurrentDictionary<(Guid ItemId, string Track), string> _failed = new();
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ISubtitleEncoder _subtitleEncoder;
    private readonly ISubtitleFits _subtitleFits;
    private readonly ISubtitleTimings _subtitleTimings;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IPathManager _pathManager;
    private readonly ILogger<SubtitleFitChecker> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleFitChecker"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="subtitleEncoder">The subtitle encoder.</param>
    /// <param name="subtitleFits">Where the outcome is kept.</param>
    /// <param name="subtitleTimings">How far people moved subtitles themselves.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <param name="pathManager">The path manager.</param>
    /// <param name="logger">The logger.</param>
    public SubtitleFitChecker(
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        ISubtitleEncoder subtitleEncoder,
        ISubtitleFits subtitleFits,
        ISubtitleTimings subtitleTimings,
        IMediaEncoder mediaEncoder,
        IPathManager pathManager,
        ILogger<SubtitleFitChecker> logger)
    {
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _subtitleEncoder = subtitleEncoder;
        _subtitleFits = subtitleFits;
        _subtitleTimings = subtitleTimings;
        _mediaEncoder = mediaEncoder;
        _pathManager = pathManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public IReadOnlyList<SubtitleFitDto> GetFits(Guid itemId)
    {
        if (_libraryManager.GetItemById(itemId) is not Video video || !video.IsFileProtocol || !File.Exists(video.Path))
        {
            return [];
        }

        var tracks = _mediaSourceManager.GetMediaStreams(itemId);
        return tracks
            .Where(CanCheck)
            .Select(i =>
            {
                var key = SubtitleTrackKey.Get(i, tracks);
                var fingerprint = GetFingerprint(video.Path, i);
                if (!string.Equals(_subtitleFits.GetFingerprint(itemId, key), fingerprint, StringComparison.Ordinal))
                {
                    var hasFailed = _failed.TryGetValue((itemId, key), out var failed) && string.Equals(failed, fingerprint, StringComparison.Ordinal);
                    return new SubtitleFitDto(i.Index, hasFailed ? SubtitleFitState.NotSure : SubtitleFitState.Checking);
                }

                var fit = _subtitleFits.Get(itemId, i, tracks)!;
                return new SubtitleFitDto(i.Index, fit.State, fit.Correction?.Parts[0].Move ?? 0, fit.Correction?.Parts.Count ?? 0);
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task CheckAsync(MediaSourceInfo source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source.Protocol != MediaProtocol.File || !File.Exists(source.Path) || !Guid.TryParse(source.Id, out var itemId))
        {
            return;
        }

        var tracks = source.MediaStreams
            .Where(CanCheck)
            .Select(i => new Track(i, SubtitleTrackKey.Get(i, source.MediaStreams), GetFingerprint(source.Path, i)))
            .ToList();
        var waiting = tracks
            .Where(i => !string.Equals(_subtitleFits.GetFingerprint(itemId, i.Key), i.Fingerprint, StringComparison.Ordinal)
                && !(_failed.TryGetValue((itemId, i.Key), out var failed) && string.Equals(failed, i.Fingerprint, StringComparison.Ordinal)))
            .ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        try
        {
            await CheckAsync(source, itemId, tracks, waiting, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not saved, so it is tried again after the next start
            _logger.LogError(ex, "Could not check the subtitles of {Path}", source.Path);
            foreach (var track in waiting)
            {
                _failed[(itemId, track.Key)] = track.Fingerprint;
            }
        }
    }

    /// <summary>
    /// Gets what the film and the subtitle file look like, to notice when one of them is replaced.
    /// </summary>
    /// <param name="path">The film.</param>
    /// <param name="stream">The subtitle track.</param>
    /// <returns>The fingerprint.</returns>
    internal static string GetFingerprint(string path, MediaStream? stream = null)
    {
        var film = new FileInfo(path);
        var fingerprint = FormattableString.Invariant($"{SubtitleFitter.Version} {film.LastWriteTimeUtc.Ticks} {film.Length}");
        if (stream is not { IsExternal: true })
        {
            return fingerprint;
        }

        var file = new FileInfo(stream.Path);
        return fingerprint + FormattableString.Invariant($" {file.LastWriteTimeUtc.Ticks} {file.Length}");
    }

    private static bool CanCheck(MediaStream stream)
        => stream is { Type: MediaStreamType.Subtitle, IsTextSubtitleStream: true }
            && (stream.IsExternal
                ? !string.IsNullOrEmpty(stream.Path) && !stream.Path.EndsWith(".mks", StringComparison.OrdinalIgnoreCase) && File.Exists(stream.Path)
                : stream.IsExtractableSubtitleStream);

    /// <summary>
    /// Sounds and music are described in brackets, and nobody talks then.
    /// </summary>
    private static bool IsSpoken(string text) => LetterPattern().IsMatch(NotSpokenPattern().Replace(text, string.Empty));

    [GeneratedRegex(@"<[^>]*>|\{[^}]*\}|\[[^\]]*\]|\([^)]*\)|[♪♫#][^♪♫#]*[♪♫#]?", RegexOptions.CultureInvariant)]
    private static partial Regex NotSpokenPattern();

    [GeneratedRegex(@"\p{L}", RegexOptions.CultureInvariant)]
    private static partial Regex LetterPattern();

    private static int? GetMove(SubtitleFit? fit) => fit?.Correction switch
    {
        null => 0,
        { Speed: 1, Parts.Count: 1 } correction => correction.Parts[0].Move,
        _ => null
    };

    private async Task CheckAsync(MediaSourceInfo source, Guid itemId, List<Track> tracks, List<Track> waiting, CancellationToken cancellationToken)
    {
        var lines = new Dictionary<Track, List<SpokenLine>>();
        foreach (var track in tracks)
        {
            try
            {
                lines[track] = await GetLinesAsync(source, track.Stream, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not read the subtitles {Track} of {Path}", track.Key, source.Path);
                _failed[(itemId, track.Key)] = track.Fingerprint;
            }
        }

        waiting = waiting.Where(lines.ContainsKey).ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        var time = Stopwatch.StartNew();
        var speech = await GetSpeechAsync(source, cancellationToken).ConfigureAwait(false);
        var listened = time.Elapsed;

        var found = new Dictionary<Track, SubtitleFit>();
        var fitter = new SubtitleFitter(speech);
        foreach (var track in waiting)
        {
            cancellationToken.ThrowIfCancellationRequested();
            found[track] = fitter.Check(lines[track], false);
        }

        // Where the sound says too little, compare with subtitles that are known to be right
        var fits = tracks.ToDictionary(i => i, i => found.TryGetValue(i, out var fit) ? fit : _subtitleFits.Get(itemId, i.Stream, source.MediaStreams));
        var right = fits
            .Where(i => i.Value?.State is SubtitleFitState.Fits or SubtitleFitState.Corrected && lines.ContainsKey(i.Key))
            .OrderByDescending(i => lines[i.Key].Count)
            .Select(i => i.Key)
            .FirstOrDefault();
        if (right is not null && found.ContainsValue(new SubtitleFit(SubtitleFitState.NotSure)))
        {
            var correction = fits[right]!.Correction;
            var rightLines = lines[right].Select(i => Correct(i, correction)).ToList();
            var other = new SubtitleFitter(SubtitleFitter.ToSpeech(rightLines, speech.Length));
            foreach (var track in waiting.Where(i => found[i].State == SubtitleFitState.NotSure))
            {
                found[track] = other.Check(lines[track], true);
            }
        }

        foreach (var (track, fit) in found)
        {
            var move = GetMove(fit) - GetMove(_subtitleFits.Get(itemId, track.Stream, source.MediaStreams));
            await _subtitleFits.SetAsync(itemId, track.Key, track.Fingerprint, fit).ConfigureAwait(false);
            if (move != 0)
            {
                await _subtitleTimings.RebaseAsync(itemId, track.Key, move).ConfigureAwait(false);
            }

            _logger.LogInformation(
                "Subtitles {Track} of {Path}: {State}, speed {Speed}, moved {Parts}",
                track.Key,
                source.Path,
                fit.State,
                fit.Correction?.Speed ?? 1,
                fit.Correction is null ? "0" : string.Join(", ", fit.Correction.Parts.Select(i => FormattableString.Invariant($"{i.Move} ms from {i.From / 1000} s"))));
        }

        _logger.LogInformation("Checked {Count} subtitles of {Path}, listened for {Listened}, compared for {Compared}", found.Count, source.Path, listened, time.Elapsed - listened);
    }

    private static SpokenLine Correct(SpokenLine line, SubtitleCorrection? correction)
    {
        if (correction is null)
        {
            return line;
        }

        var (start, end) = correction.Apply(TimeSpan.FromSeconds(line.Start), TimeSpan.FromSeconds(line.End));
        return new SpokenLine(start.TotalSeconds, end.TotalSeconds);
    }

    private async Task<List<SpokenLine>> GetLinesAsync(MediaSourceInfo source, MediaStream stream, CancellationToken cancellationToken)
        => (await _subtitleEncoder.GetLinesAsync(source, stream, cancellationToken).ConfigureAwait(false))
            .Where(i => i.End > i.Start && IsSpoken(i.Text))
            .Select(i => new SpokenLine(i.Start.TotalSeconds, i.End.TotalSeconds))
            .OrderBy(i => i.Start)
            .ToList();

    /// <summary>
    /// What was heard is small and kept, so subtitles added later are checked in no time.
    /// </summary>
    private async Task<byte[]> GetSpeechAsync(MediaSourceInfo source, CancellationToken cancellationToken)
    {
        var folder = _pathManager.GetSubtitleFolderPath(source.Id)!;
        var path = Path.Join(folder, "speech.bin");
        var header = Encoding.UTF8.GetBytes(GetFingerprint(source.Path) + "\n");
        if (File.Exists(path))
        {
            var kept = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            if (kept.AsSpan().StartsWith(header))
            {
                return kept[header.Length..];
            }
        }

        var speech = await ListenAsync(source, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(folder);
        var temporary = path + ".tmp";
        await File.WriteAllBytesAsync(temporary, [.. header, .. speech], cancellationToken).ConfigureAwait(false);
        File.Move(temporary, path, true);
        return speech;
    }

    private async Task<byte[]> ListenAsync(MediaSourceInfo source, CancellationToken cancellationToken)
    {
        var audio = source.MediaStreams.Where(i => i.Type == MediaStreamType.Audio && !i.IsExternal).OrderByDescending(i => i.IsDefault).FirstOrDefault();
        if (audio is null)
        {
            return [];
        }

        // People talk in the middle, music comes from the sides. The other filter fills gaps, so times stay right.
        var hasMiddle = audio.ChannelLayout?.StartsWith("5.1", StringComparison.Ordinal) == true || audio.ChannelLayout?.StartsWith("7.1", StringComparison.Ordinal) == true;
        var filter = (hasMiddle ? "pan=mono|c0=FC+0.2*FL+0.2*FR," : string.Empty) + "aresample=async=1:first_pts=0";
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(_mediaEncoder.EncoderPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        foreach (var argument in (string[])[
            "-v", "error", "-nostdin", "-threads", "1", "-i", "file:" + source.Path,
            "-map", "0:" + audio.Index.ToString(CultureInfo.InvariantCulture), "-vn", "-sn", "-dn",
            "-af", filter, "-ac", "1", "-ar", SpeechDetector.SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"])
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not lower the priority of ffmpeg");
        }

        try
        {
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            var speech = await SpeechDetector.ListenAsync(process.StandardOutput.BaseStream, cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("ffmpeg could not read the sound: " + await errors.ConfigureAwait(false));
            }

            return speech;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }

    private sealed record Track(MediaStream Stream, string Key, string Fingerprint);
}
