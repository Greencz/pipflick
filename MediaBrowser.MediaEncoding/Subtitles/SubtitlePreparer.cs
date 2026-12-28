using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.MediaEncoding.Subtitles;

/// <summary>
/// Prepares subtitles in the background, one video at a time.
/// </summary>
public class SubtitlePreparer : BackgroundService, ISubtitlePreparer
{
    /// <summary>
    /// Someone looking through many films should not make the server read all of them.
    /// </summary>
    private const int MaxWaiting = 4;

    private readonly Channel<Guid> _queue = Channel.CreateBounded<Guid>(new BoundedChannelOptions(MaxWaiting)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });

    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ISubtitleEncoder _subtitleEncoder;
    private readonly ILogger<SubtitlePreparer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitlePreparer"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="subtitleEncoder">The subtitle encoder.</param>
    /// <param name="logger">The logger.</param>
    public SubtitlePreparer(
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        ISubtitleEncoder subtitleEncoder,
        ILogger<SubtitlePreparer> logger)
    {
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _subtitleEncoder = subtitleEncoder;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Queue(Guid itemId) => _queue.Writer.TryWrite(itemId);

    /// <inheritdoc />
    public async Task PrepareAsync(Video video, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        foreach (var source in _mediaSourceManager.GetStaticMediaSources(video, false))
        {
            // Leave remote files alone: reading one means downloading all of it
            if (source.Protocol != MediaProtocol.File
                || !File.Exists(source.Path)
                || !source.MediaStreams.Any(i => i.Type == MediaStreamType.Subtitle && i.IsExtractableSubtitleStream && !i.IsExternal))
            {
                continue;
            }

            await _subtitleEncoder.ExtractAllExtractableSubtitles(source, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var itemId in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                if (_libraryManager.GetItemById(itemId) is Video video)
                {
                    await PrepareAsync(video, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not prepare the subtitles of {ItemId}", itemId);
            }
        }
    }
}
