using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Subtitles;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Subtitles;

/// <summary>
/// Remembers how far people moved the subtitles of a film.
/// </summary>
public class SubtitleTimings : ISubtitleTimings
{
    /// <summary>
    /// People hardly move subtitles more precisely than this, in milliseconds.
    /// </summary>
    private const int NotWorthMoving = 400;

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IMediaSourceManager _mediaSourceManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleTimings"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    public SubtitleTimings(IDbContextFactory<JellyfinDbContext> dbProvider, IMediaSourceManager mediaSourceManager)
    {
        _dbProvider = dbProvider;
        _mediaSourceManager = mediaSourceManager;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SubtitleTimingDto>> GetAsync(Guid userId, Video video)
    {
        ArgumentNullException.ThrowIfNull(video);

        Dictionary<string, int> saved;
        var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            saved = await dbContext.SubtitleTimings
                .AsNoTracking()
                .Where(i => i.UserId.Equals(userId) && i.ItemId.Equals(video.Id))
                .ToDictionaryAsync(i => i.Track, i => i.Milliseconds, StringComparer.Ordinal)
                .ConfigureAwait(false);
        }

        if (saved.Count == 0)
        {
            return [];
        }

        var tracks = GetTracks(video);
        return tracks
            .Where(i => saved.ContainsKey(SubtitleTrackKey.Get(i, tracks)))
            .Select(i => new SubtitleTimingDto(i.Index, saved[SubtitleTrackKey.Get(i, tracks)]))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<bool> SetAsync(Guid userId, Video video, SubtitleTimingDto timing)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(timing);

        var tracks = GetTracks(video);
        if (tracks.FirstOrDefault(i => i.Index == timing.Index) is not { } stream)
        {
            return false;
        }

        var track = SubtitleTrackKey.Get(stream, tracks);
        var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var mine = dbContext.SubtitleTimings.Where(i => i.UserId.Equals(userId) && i.ItemId.Equals(video.Id) && i.Track == track);
            if (timing.Milliseconds == 0)
            {
                await mine.ExecuteDeleteAsync().ConfigureAwait(false);
                return true;
            }

            var entry = await mine.FirstOrDefaultAsync().ConfigureAwait(false);
            if (entry is null)
            {
                entry = new SubtitleTiming { UserId = userId, ItemId = video.Id, Track = track };
                dbContext.SubtitleTimings.Add(entry);
            }

            entry.Milliseconds = timing.Milliseconds;
            await dbContext.SaveChangesAsync().ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public async Task ForgetAsync(Guid itemId, string path)
    {
        var track = Path.GetFileName(path);
        var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            await dbContext.SubtitleTimings
                .Where(i => i.ItemId.Equals(itemId) && i.Track == track)
                .ExecuteDeleteAsync()
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task RebaseAsync(Guid itemId, string track, int? milliseconds)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var entries = await dbContext.SubtitleTimings
                .Where(i => i.ItemId.Equals(itemId) && i.Track == track)
                .ToListAsync()
                .ConfigureAwait(false);
            foreach (var entry in entries)
            {
                entry.Milliseconds -= milliseconds ?? entry.Milliseconds;
                if (Math.Abs(entry.Milliseconds) < NotWorthMoving)
                {
                    dbContext.SubtitleTimings.Remove(entry);
                }
            }

            await dbContext.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    private List<MediaStream> GetTracks(Video video)
        => _mediaSourceManager.GetMediaStreams(video.Id).Where(i => i.Type == MediaStreamType.Subtitle).ToList();
}
