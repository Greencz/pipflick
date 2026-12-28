using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Subtitles;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Subtitles;

/// <summary>
/// Remembers which subtitles match their film. All of it is kept in memory, because it is needed for every film that is shown.
/// </summary>
public class SubtitleFits : ISubtitleFits
{
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly Lazy<ConcurrentDictionary<(Guid ItemId, string Track), Known>> _known;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleFits"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    public SubtitleFits(IDbContextFactory<JellyfinDbContext> dbProvider)
    {
        _dbProvider = dbProvider;
        // A failure must not be kept, or nothing would be known until the next start
        _known = new(Load, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <inheritdoc />
    public SubtitleFit? Get(Guid itemId, MediaStream stream, IReadOnlyList<MediaStream> tracks)
        => _known.Value.TryGetValue((itemId, SubtitleTrackKey.Get(stream, tracks)), out var known) ? known.Fit : null;

    /// <inheritdoc />
    public string? GetFingerprint(Guid itemId, string key)
        => _known.Value.TryGetValue((itemId, key), out var known) ? known.Fingerprint : null;

    /// <inheritdoc />
    public IReadOnlyList<MediaStream> GetGood(Guid itemId, IReadOnlyList<MediaStream> tracks, bool isOnlyBest)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        var ranks = tracks
            .Where(i => i.Type == MediaStreamType.Subtitle)
            .ToDictionary(i => i, i => GetRank(Get(itemId, i, tracks)?.State));
        if (ranks.Values.Distinct().Count() < 2 && !ranks.ContainsValue(int.MaxValue))
        {
            return tracks;
        }

        // Only the best ones of a language. Forced ones have too few lines to be sure about and are something else anyway.
        var best = ranks
            .Where(i => !i.Key.IsForced)
            .GroupBy(i => i.Key.Language ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(i => i.Key, i => i.Min(j => j.Value), StringComparer.OrdinalIgnoreCase);
        return tracks
            .Where(i => !ranks.TryGetValue(i, out var rank)
                || (rank != int.MaxValue && (!isOnlyBest || i.IsForced || rank == best[i.Language ?? string.Empty])))
            .ToList();
    }

    /// <inheritdoc />
    public async Task SetAsync(Guid itemId, string key, string fingerprint, SubtitleFit fit)
    {
        ArgumentNullException.ThrowIfNull(fit);

        var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var entry = await dbContext.SubtitleFits.FirstOrDefaultAsync(i => i.ItemId.Equals(itemId) && i.Track == key).ConfigureAwait(false);
            if (entry is null)
            {
                entry = new SubtitleFitEntry { ItemId = itemId, Track = key, Fingerprint = fingerprint };
                dbContext.SubtitleFits.Add(entry);
            }

            entry.Fingerprint = fingerprint;
            entry.State = (int)fit.State;
            entry.Correction = fit.Correction is null ? null : JsonSerializer.Serialize(fit.Correction);
            await dbContext.SaveChangesAsync().ConfigureAwait(false);
        }

        _known.Value[(itemId, key)] = new Known(fingerprint, fit);
    }

    private static int GetRank(SubtitleFitState? state) => state switch
    {
        SubtitleFitState.Fits => 0,
        SubtitleFitState.Corrected => 1,
        SubtitleFitState.DoesNotFit => int.MaxValue,
        SubtitleFitState.NotSure => 3,
        _ => 2
    };

    private ConcurrentDictionary<(Guid ItemId, string Track), Known> Load()
    {
        using var dbContext = _dbProvider.CreateDbContext();
        return new(dbContext.SubtitleFits
            .AsNoTracking()
            .AsEnumerable()
            .Select(i => KeyValuePair.Create(
                (i.ItemId, i.Track),
                new Known(
                    i.Fingerprint,
                    new SubtitleFit(
                        (SubtitleFitState)i.State,
                        i.Correction is null ? null : JsonSerializer.Deserialize<SubtitleCorrection>(i.Correction))))));
    }

    private sealed record Known(string Fingerprint, SubtitleFit Fit);
}
