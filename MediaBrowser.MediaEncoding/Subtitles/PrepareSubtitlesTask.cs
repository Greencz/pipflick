using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.MediaEncoding.Subtitles;

/// <summary>
/// Prepares the subtitles of the whole library at night, so they appear at once when a film starts.
/// </summary>
public class PrepareSubtitlesTask : IScheduledTask
{
    private const int QueryPageLimit = 100;

    private readonly ILogger<PrepareSubtitlesTask> _logger;
    private readonly ILibraryManager _libraryManager;
    private readonly ILocalizationManager _localization;
    private readonly ISubtitlePreparer _subtitlePreparer;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrepareSubtitlesTask"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="localization">The localization manager.</param>
    /// <param name="subtitlePreparer">The subtitle preparer.</param>
    public PrepareSubtitlesTask(
        ILogger<PrepareSubtitlesTask> logger,
        ILibraryManager libraryManager,
        ILocalizationManager localization,
        ISubtitlePreparer subtitlePreparer)
    {
        _logger = logger;
        _libraryManager = libraryManager;
        _localization = localization;
        _subtitlePreparer = subtitlePreparer;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskPrepareSubtitles");

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskPrepareSubtitlesDescription");

    /// <inheritdoc />
    public string Key => "PrepareSubtitles";

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(4).Ticks,
            MaxRuntimeTicks = TimeSpan.FromHours(4).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Newest first: those are watched next, and the run stops after a few hours
        var query = new InternalItemsQuery
        {
            MediaTypes = [MediaType.Video],
            SourceTypes = [SourceType.Library],
            HasSubtitles = true,
            IsVirtualItem = false,
            IsFolder = false,
            Recursive = true,
            IncludeOwnedItems = true,
            OrderBy = [(ItemSortBy.DateCreated, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
            Limit = QueryPageLimit
        };

        var total = _libraryManager.GetCount(query);
        var done = 0;

        for (var startIndex = 0; startIndex < total; startIndex += QueryPageLimit)
        {
            query.StartIndex = startIndex;

            foreach (var video in _libraryManager.GetItemList(query).OfType<Video>())
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await _subtitlePreparer.PrepareAsync(video, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not prepare the subtitles of {ItemName}", video.Name);
                }

                progress.Report(100d * ++done / total);
            }
        }

        progress.Report(100);
    }
}
