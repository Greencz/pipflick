using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AsyncKeyedLock;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Requests;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Films and series people asked for. Everybody who wants the same title has a row of their own.
/// </summary>
public sealed class MediaRequests : BackgroundService, IMediaRequests
{
    private const long Gigabyte = 1_000_000_000;
    private static readonly TimeSpan _lookEvery = TimeSpan.FromMinutes(1);

    // The last step, which only the library stands for
    private static readonly TimeSpan _lookSoon = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan _maxAge = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _retryEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _keepOthers = TimeSpan.FromHours(3);
    private static readonly TimeSpan _saySubtitlesAgain = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _lookNow = new(0);
    private readonly AsyncKeyedLocker<(MediaRequestKind Kind, int ExternalId)> _titleLocks = new();
    private readonly ConcurrentDictionary<(MediaRequestKind Kind, int ExternalId), (DateTime Date, TitleNow Title)> _titles = new();
    private readonly ConcurrentDictionary<(MediaRequestKind Kind, int ExternalId), (DateTime Date, MediaCopy? Copy)> _others = new();
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IConfigurationManager _configurationManager;
    private readonly IUserManager _userManager;
    private readonly ISessionManager _sessionManager;
    private readonly IEventManager _eventManager;
    private readonly IMediaCatalog _catalog;
    private readonly IFriends _friends;
    private readonly ISavedLists _lists;
    private readonly ILogger<MediaRequests> _logger;
    private readonly MediaDownloader _downloader;
    private readonly RequestLibrary _library;
    private readonly ISubtitleFinder _subtitles;
    private readonly ConcurrentDictionary<(MediaRequestKind Kind, int ExternalId), (string Languages, int Times, DateTimeOffset Date)> _subtitlesAsked = new();
    private volatile bool _isNearlyHere;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaRequests"/> class.
    /// </summary>
    /// <param name="dbProvider">The database.</param>
    /// <param name="configurationManager">Where the settings are.</param>
    /// <param name="apps">Radarr and Sonarr.</param>
    /// <param name="catalog">The film database.</param>
    /// <param name="friends">Who is friends with whom.</param>
    /// <param name="lists">The lists people make, where titles wait to turn up.</param>
    /// <param name="userManager">The users.</param>
    /// <param name="sessionManager">The sessions, to have lists read again.</param>
    /// <param name="eventManager">Is told all news.</param>
    /// <param name="libraryManager">The library.</param>
    /// <param name="libraryMonitor">Is told about new folders.</param>
    /// <param name="subtitles">Gets the subtitles that come with it.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public MediaRequests(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IConfigurationManager configurationManager,
        IConnectedApps apps,
        IMediaCatalog catalog,
        IFriends friends,
        ISavedLists lists,
        IUserManager userManager,
        ISessionManager sessionManager,
        IEventManager eventManager,
        ILibraryManager libraryManager,
        ILibraryMonitor libraryMonitor,
        ISubtitleFinder subtitles,
        TimeProvider timeProvider,
        ILogger<MediaRequests> logger)
    {
        _dbProvider = dbProvider;
        _configurationManager = configurationManager;
        _catalog = catalog;
        _friends = friends;
        _lists = lists;
        _userManager = userManager;
        _sessionManager = sessionManager;
        _eventManager = eventManager;
        _logger = logger;
        _timeProvider = timeProvider;
        _subtitles = subtitles;
        _downloader = new MediaDownloader(apps, timeProvider);
        _library = new RequestLibrary(libraryManager, libraryMonitor, timeProvider, logger);
    }

    private bool IsAvailable => _downloader.IsSet(MediaRequestKind.Movie) || _downloader.IsSet(MediaRequestKind.Series);

    private MediaRequestsOptions Options => (MediaRequestsOptions)_configurationManager.GetConfiguration(MediaRequestsOptions.ConfigurationKey);

    /// <inheritdoc />
    public async Task<MediaSearchDto> SearchAsync(Guid userId, string term, CancellationToken cancellationToken)
    {
        term = term.Trim();
        if (!IsAvailable || term.Length < 2)
        {
            return new MediaSearchDto([], IsAvailable, false);
        }

        var movies = SearchKindAsync(MediaRequestKind.Movie, term, cancellationToken);
        var series = SearchKindAsync(MediaRequestKind.Series, term, cancellationToken);
        var parts = await Task.WhenAll(movies, series).ConfigureAwait(false);
        var found = parts
            .SelectMany(i => (i ?? []).Select((media, place) => (Media: media, Place: IsMatch(media.Title, term) ? -1 : place)))
            .OrderBy(i => i.Place)
            .ThenByDescending(i => i.Media.Votes)
            .Select(i => i.Media)
            .ToList();
        var here = _library.Find(found);
        var wishes = await ReadWishesAsync(userId, cancellationToken).ConfigureAwait(false);
        List<MediaSearchItemDto> items = [];
        foreach (var media in found)
        {
            var item = here.GetValueOrDefault(media);
            var seasonsHere = CountSeasons(media.Kind, item);
            if (item is null || seasonsHere < media.Seasons.Count)
            {
                items.Add(wishes.Describe(media, item?.Id, seasonsHere, media.DateOut));
            }
        }

        return new MediaSearchDto(items, true, parts.Any(i => i is null));
    }

    /// <inheritdoc />
    public async Task<MediaDiscoverDto> DiscoverAsync(Guid userId, MediaRequestKind kind, MediaDiscoverList list, MediaDiscoverFilter filter, int page, string? language, CancellationToken cancellationToken)
    {
        if (!_downloader.IsSet(kind))
        {
            return new MediaDiscoverDto([], false, [], true);
        }

        if (await _catalog.DiscoverAsync(kind, list, filter, page, GetLanguage(language), cancellationToken).ConfigureAwait(false) is not { } found)
        {
            return new MediaDiscoverDto([], false, [], false);
        }

        var all = found.Items
            .Select(i => (
                Media: FoundMedia.Of(kind, i.ExternalId, i.Title) with { Year = i.DateOut?.Year, Overview = string.IsNullOrWhiteSpace(i.Overview) ? null : i.Overview, PosterUrl = i.PosterUrl, Rating = i.Rating },
                i.DateOut))
            .ToList();
        var here = _library.Find(all.Select(i => i.Media).ToList());
        var wishes = await ReadWishesAsync(userId, cancellationToken).ConfigureAwait(false);
        var items = all
            .Where(i => kind == MediaRequestKind.Series || !here.ContainsKey(i.Media))
            .Select(i => wishes.Describe(i.Media, here.GetValueOrDefault(i.Media)?.Id, CountSeasons(kind, here.GetValueOrDefault(i.Media)), i.DateOut > DateTime.UtcNow ? i.DateOut : null))
            .ToList();
        return new MediaDiscoverDto(items, found.HasMore, found.Genres, true);
    }

    /// <inheritdoc />
    public Task<MediaAboutDto?> GetAboutAsync(MediaRequestKind kind, int externalId, string? language, CancellationToken cancellationToken)
        => _catalog.GetAboutAsync(kind, externalId, GetLanguage(language), cancellationToken);

    /// <inheritdoc />
    public async Task<MediaTitleDto?> FindAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        if (!_downloader.IsSet(kind) || await _downloader.FindAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is not { } media)
        {
            return null;
        }

        return new MediaTitleDto(kind, externalId, media.Title, media.Year, media.PosterUrl, _library.Find([media]).GetValueOrDefault(media)?.Id, media.Overview, media.DateOut, media.Minutes);
    }

    /// <inheritdoc />
    public async Task<SeriesSeasonsDto?> GetSeasonsAsync(Guid userId, int externalId, CancellationToken cancellationToken)
    {
        if (await _downloader.FindAsync(MediaRequestKind.Series, externalId, cancellationToken).ConfigureAwait(false) is not { } media)
        {
            return null;
        }

        var mine = await ReadAsync(all => all.Where(i => i.UserId.Equals(userId) && i.Kind == MediaRequestKind.Series && i.ExternalId == externalId)).ConfigureAwait(false);
        var item = _library.Find([media]).GetValueOrDefault(media);
        return new SeriesSeasonsDto(
            media.ExternalId,
            media.Title,
            media.Year,
            media.Overview,
            media.PosterUrl,
            media.IsEnded,
            mine.Any(i => i.WantsNewEpisodes && i.DateDeclined is null),
            item?.Id,
            await ReadSeasonsAsync(media, item, mine, cancellationToken).ConfigureAwait(false),
            media.Minutes);
    }

    /// <inheritdoc />
    public async Task<MediaRequestsDto> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var isAdministrator = IsAdministrator(userId);
        var all = await ReadAsync(all => all).ConfigureAwait(false);
        var ofFriends = isAdministrator ? null : await GetVisibleAsync(userId, all).ConfigureAwait(false);
        var requests = isAdministrator ? all : all.Where(i => i.UserId.Equals(userId) || ofFriends!.Contains(i.Id)).ToList();
        var downloads = await ReadDownloadsAsync().ConfigureAwait(false);
        var statuses = new ConcurrentDictionary<Guid, (MediaStatus Status, int? Here, int? Wanted, Guid? ItemId)>();
        var silent = new ConcurrentDictionary<MediaRequestKind, string>();
        await Parallel.ForEachAsync(
            requests.Where(i => GetState(i) == MediaRequestState.OnItsWay).GroupBy(i => (i.Kind, i.ExternalId)),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (same, token) =>
            {
                foreach (var request in same)
                {
                    statuses[request.Id] = await GetStatusAsync(request, silent, downloads.GetValueOrDefault(same.Key)?.DateSearched, token).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

        return new MediaRequestsDto(IsAvailable, Enum.GetValues<MediaRequestKind>().Where(_downloader.IsSet).ToList(), Options.NeedsApproval, requests.Select(ToDto).ToList());

        MediaRequestDto ToDto(MediaRequest request)
        {
            var (status, here, wanted, itemId) = statuses.TryGetValue(request.Id, out var known) ? known : (new MediaStatus(MediaRequestStep.None), null, null, null);
            itemId ??= request.ItemId;
            var download = downloads.GetValueOrDefault((request.Kind, request.ExternalId));
            var state = GetState(request);
            var other = status.Problem is MediaRequestProblem.NothingFound or MediaRequestProblem.DownloadFailed ? _others.GetValueOrDefault((request.Kind, request.ExternalId)).Copy : null;
            return new MediaRequestDto
            {
                Id = request.Id,
                UserId = request.UserId,
                UserName = _userManager.GetUserById(request.UserId)?.Username ?? string.Empty,
                Kind = request.Kind,
                ExternalId = request.ExternalId,
                Title = request.Title,
                Year = request.Year,
                PosterUrl = request.PosterUrl,
                Seasons = SeasonNumbers.Parse(request.SeasonNumbers) ?? [],
                WantsNewEpisodes = request.WantsNewEpisodes,
                State = state,
                Step = status.Step,
                Progress = status.Progress,
                MinutesLeft = status.MinutesLeft,
                Size = status.Size,
                SizeLeft = status.SizeLeft,
                Quality = status.Quality ?? request.Quality,
                IsReplacement = request.IsReplacement,
                DateNextTry = status.DateNextTry,
                OtherQuality = other?.Quality,
                OtherSize = other?.Size,
                SubtitleLanguages = SplitLanguages(request.SubtitleLanguages),
                Problem = state == MediaRequestState.Waiting ? GetWaitingProblem(request) : status.Problem,
                ProblemDetail = isAdministrator ? status.Detail : null,
                DateOut = status.DateOut,
                EpisodesHere = here,
                EpisodesWanted = wanted,
                DeclineReason = request.DeclineReason,
                ItemId = itemId is { } id && _library.CanSee(id, userId) ? id : null,
                IsNews = request.IsNews,
                IsHidden = request.IsHidden,
                DateAsked = request.DateAsked,
                CanDeleteFiles = isAdministrator
                    && state == MediaRequestState.OnItsWay
                    && download is { WasAdded: true, WasInLibrary: false }
                    && here > 0
                    && !requests.Any(i => i.Kind == request.Kind && i.ExternalId == request.ExternalId && IsLive(i) && (i.SeasonNumbers != request.SeasonNumbers || i.WantsNewEpisodes != request.WantsNewEpisodes))
            };
        }
    }

    /// <inheritdoc />
    public async Task<MediaAskOutcome> AskAsync(Guid userId, MediaAsk ask, CancellationToken cancellationToken)
    {
        var (kind, externalId, seasons, wantsNewEpisodes, isHidden, _, _) = ask;
        using var titleLock = await _titleLocks.LockAsync((kind, externalId), cancellationToken).ConfigureAwait(false);

        // The title comes from the app and not from the client, so nobody can ask for something under another name
        if (await _downloader.FindAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is not { } media)
        {
            return MediaAskOutcome.NotFound;
        }

        // Something nobody may choose is as good as nothing chosen
        var quality = ask.Quality is { } chosen && await CanChooseAsync(kind, externalId, chosen, cancellationToken).ConfigureAwait(false) ? chosen : (MediaQuality?)null;
        var item = _library.Find([media]).GetValueOrDefault(media);
        var same = await ReadAsync(all => all.Where(i => i.Kind == kind && i.ExternalId == externalId)).ConfigureAwait(false);
        var mine = same.Where(i => i.UserId.Equals(userId)).ToList();
        var request = new MediaRequest
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Kind = kind,
            ExternalId = externalId,
            Title = media.Title,
            Year = media.Year,
            PosterUrl = media.PosterUrl,
            DateAsked = DateTime.UtcNow,
            IsHidden = isHidden,
            ItemId = item?.Id,
            Quality = quality ?? await GetUsualAsync(kind, cancellationToken).ConfigureAwait(false),
            SubtitleLanguages = JoinLanguages(ask.SubtitleLanguages ?? GetUsualLanguages(userId))
        };
        if (kind == MediaRequestKind.Movie)
        {
            if (item is not null)
            {
                return MediaAskOutcome.AlreadyHere;
            }

            if (mine.FirstOrDefault(i => GetState(i) is MediaRequestState.Waiting or MediaRequestState.OnItsWay) is { } asked)
            {
                return GetOutcome(asked);
            }
        }
        else
        {
            wantsNewEpisodes &= !media.IsEnded && !mine.Any(i => i.WantsNewEpisodes && i.DateDeclined is null);
            var all = await ReadSeasonsAsync(media, item, mine, cancellationToken).ConfigureAwait(false);
            var wanted = all.Where(i => seasons is null || seasons.Count == 0 || seasons.Contains(i.Number)).ToList();
            var missing = wanted.Where(i => i.State == MediaRequestState.None).Select(i => i.Number).ToList();
            if (wantsNewEpisodes && all.Count > 0)
            {
                // New episodes belong to the season that is running
                missing.Add(all[^1].Number);
            }

            if (missing.Count == 0)
            {
                return wanted.Count == 0 ? MediaAskOutcome.NotFound
                    : wanted.Any(i => i.State == MediaRequestState.OnItsWay) ? MediaAskOutcome.OnItsWay
                    : wanted.Any(i => i.Problem == MediaRequestProblem.NoSpace) ? MediaAskOutcome.WaitsForSpace
                    : wanted.Any(i => i.State == MediaRequestState.Waiting) ? MediaAskOutcome.WaitsForAnswer
                    : MediaAskOutcome.AlreadyHere;
            }

            request.SeasonNumbers = SeasonNumbers.Format(missing);
            request.WantsNewEpisodes = wantsNewEpisodes;
            request.EpisodesTold = all.Where(i => missing.Contains(i.Number)).Sum(i => i.EpisodesHere);
        }

        // A title only comes in one quality, and what is on its way for somebody does not begin anew because of this
        request.Quality = same.FirstOrDefault(IsLive) is { } live ? live.Quality : request.Quality;

        // What is on its way for somebody else needs no further answer
        var outcome = same.Any(i => IsLive(i) && Covers(i, request))
            ? MediaAskOutcome.OnItsWay
            : await StartAsync(request, IsAdministrator(userId), cancellationToken).ConfigureAwait(false);
        var isOnItsWay = outcome == MediaAskOutcome.OnItsWay;
        request.DateApproved = isOnItsWay ? DateTime.UtcNow : null;
        request.Problem = outcome == MediaAskOutcome.WaitsForSpace ? MediaRequestProblem.NoSpace : MediaRequestProblem.None;
        var replaced = mine.Where(i => GetState(i) is MediaRequestState.Declined or MediaRequestState.Arrived && !IsLive(i) && Covers(request, i)).Select(i => i.Id).ToList();
        await ChangeAsync(async context =>
        {
            context.MediaRequests.RemoveRange(await context.MediaRequests.Where(i => replaced.Contains(i.Id)).ToListAsync(CancellationToken.None).ConfigureAwait(false));
            context.MediaRequests.Add(request);
        }).ConfigureAwait(false);
        if (isOnItsWay)
        {
            await ApproveOthersAsync(request).ConfigureAwait(false);
        }

        await RefreshAsync(GetWatchers(userId)).ConfigureAwait(false);
        await TellAsync(
            outcome switch
            {
                MediaAskOutcome.OnItsWay => MediaRequestNews.Started,
                MediaAskOutcome.WaitsForSpace => MediaRequestNews.DiskFull,
                _ => MediaRequestNews.Asked
            },
            request,
            GetAdministrators().Where(i => !i.Equals(userId)),
            askedBy: _userManager.GetUserById(userId)?.Username).ConfigureAwait(false);
        return outcome;
    }

    /// <inheritdoc />
    public async Task<MediaAskOutcome> ApproveAsync(Guid requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } known)
        {
            return MediaAskOutcome.NotFound;
        }

        using var titleLock = await _titleLocks.LockAsync((known.Kind, known.ExternalId), cancellationToken).ConfigureAwait(false);
        return await ApproveLockedAsync(requestId, true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<MediaRemoveResult> DeclineAsync(Guid administratorId, Guid requestId, string? reason, bool deleteFiles, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } known)
        {
            return MediaRemoveResult.NotFound;
        }

        using var titleLock = await _titleLocks.LockAsync((known.Kind, known.ExternalId), cancellationToken).ConfigureAwait(false);
        var same = await ReadAsync(all => all.Where(i => i.Kind == known.Kind && i.ExternalId == known.ExternalId)).ConfigureAwait(false);
        var request = same.FirstOrDefault(i => i.Id.Equals(requestId));
        if (request is null || GetState(request) is not (MediaRequestState.Waiting or MediaRequestState.OnItsWay))
        {
            return MediaRemoveResult.NotFound;
        }

        var stopped = same
            .Where(i => GetState(i) == GetState(request) && i.SeasonNumbers == request.SeasonNumbers && i.WantsNewEpisodes == request.WantsNewEpisodes)
            .ToList();
        if (deleteFiles && !await CanDeleteFilesAsync(administratorId, stopped, same).ConfigureAwait(false))
        {
            return MediaRemoveResult.FilesAreNotOurs;
        }

        if (GetState(request) == MediaRequestState.OnItsWay)
        {
            await StopAsync(stopped, same, deleteFiles, cancellationToken).ConfigureAwait(false);
        }

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var ids = stopped.Select(i => i.Id).ToList();
        await ChangeAsync(async context =>
        {
            foreach (var declined in await context.MediaRequests.Where(i => ids.Contains(i.Id)).ToListAsync(CancellationToken.None).ConfigureAwait(false))
            {
                // Nobody has to be told about their own answer
                if (declined.UserId.Equals(administratorId))
                {
                    context.MediaRequests.Remove(declined);
                    continue;
                }

                declined.DateApproved = null;
                declined.DateDeclined = DateTime.UtcNow;
                declined.DeclineReason = reason;
                declined.Problem = MediaRequestProblem.None;
                declined.IsNews = true;
            }
        }).ConfigureAwait(false);

        await TellAsync(MediaRequestNews.Declined, request, stopped.Select(i => i.UserId).Where(i => !i.Equals(administratorId)), reason: reason).ConfigureAwait(false);
        await RefreshAsync(GetAdministrators()).ConfigureAwait(false);
        return MediaRemoveResult.Removed;
    }

    /// <inheritdoc />
    public async Task<MediaRemoveResult> RemoveAsync(Guid userId, Guid requestId, bool deleteFiles, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } known || !IsAllowed(userId, known))
        {
            return MediaRemoveResult.NotFound;
        }

        using var titleLock = await _titleLocks.LockAsync((known.Kind, known.ExternalId), cancellationToken).ConfigureAwait(false);
        var same = await ReadAsync(all => all.Where(i => i.Kind == known.Kind && i.ExternalId == known.ExternalId)).ConfigureAwait(false);
        if (same.FirstOrDefault(i => i.Id.Equals(requestId)) is not { } request)
        {
            return MediaRemoveResult.NotFound;
        }

        if (deleteFiles && !await CanDeleteFilesAsync(userId, [request], same).ConfigureAwait(false))
        {
            return MediaRemoveResult.FilesAreNotOurs;
        }

        if (IsLive(request))
        {
            await StopAsync([request], same, deleteFiles, cancellationToken).ConfigureAwait(false);
        }

        await ChangeAsync(async context =>
        {
            context.MediaRequests.RemoveRange(await context.MediaRequests.Where(i => i.Id.Equals(requestId)).ToListAsync(CancellationToken.None).ConfigureAwait(false));
        }).ConfigureAwait(false);
        if (IsLive(request) && !request.UserId.Equals(userId))
        {
            await TellAsync(MediaRequestNews.Declined, request, [request.UserId]).ConfigureAwait(false);
        }
        else if (GetState(request) is MediaRequestState.Waiting or MediaRequestState.OnItsWay && same.All(i => i.Id.Equals(requestId) || !IsLive(i)))
        {
            await TellAsync(MediaRequestNews.Cancelled, request, GetAdministrators()).ConfigureAwait(false);
        }

        await RefreshAsync(GetWatchers(request.UserId)).ConfigureAwait(false);
        return MediaRemoveResult.Removed;
    }

    /// <inheritdoc />
    public async Task<MediaAskOutcome> RetryAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } known || !IsAllowed(userId, known))
        {
            return MediaAskOutcome.NotFound;
        }

        using var titleLock = await _titleLocks.LockAsync((known.Kind, known.ExternalId), cancellationToken).ConfigureAwait(false);
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } request)
        {
            return MediaAskOutcome.NotFound;
        }

        switch (GetState(request))
        {
            case MediaRequestState.Waiting when request.Problem == MediaRequestProblem.NoSpace:
                return await ApproveLockedAsync(requestId, IsAdministrator(userId), cancellationToken).ConfigureAwait(false);
            case MediaRequestState.OnItsWay:
                break;
            default:
                return GetOutcome(request);
        }

        var download = (await ReadDownloadsAsync().ConfigureAwait(false)).GetValueOrDefault((request.Kind, request.ExternalId));
        if (DateTime.UtcNow - download?.DateSearched < _retryEvery)
        {
            // It has only just been tried
            return MediaAskOutcome.OnItsWay;
        }

        var seasons = SeasonNumbers.Parse(request.SeasonNumbers);
        if (await _downloader.GetKnownAsync(request.Kind, request.ExternalId, cancellationToken).ConfigureAwait(false) is not { } media)
        {
            // Somebody took it out, so it has to be added again
            var outcome = await StartAsync(request, true, cancellationToken).ConfigureAwait(false);
            if (outcome != MediaAskOutcome.OnItsWay)
            {
                return outcome;
            }
        }
        else
        {
            // What to do depends on what is wrong right now
            _downloader.Forget();
            var status = await GetDownloadAsync(request, media, download?.DateSearched ?? DateTime.MinValue, cancellationToken).ConfigureAwait(false);
            var problem = AddFolderProblem(status, media).Problem;
            if (problem == MediaRequestProblem.NotInLibrary)
            {
                // The folders may be right by now. Nothing has to be downloaded for that
                _library.Forget(media.Folder);
                _library.PointOut(request.Kind, media.Folder);
            }

            await _downloader.RetryAsync(request.Kind, media, seasons, problem, cancellationToken).ConfigureAwait(false);
        }

        _titles.TryRemove((request.Kind, request.ExternalId), out _);
        await ChangeAsync(async context =>
        {
            var changed = await context.MediaRequests.FirstOrDefaultAsync(i => i.Id.Equals(requestId), CancellationToken.None).ConfigureAwait(false);
            if (changed is not null)
            {
                changed.Problem = MediaRequestProblem.None;
            }

            if (await context.MediaDownloads.FirstOrDefaultAsync(i => i.Kind == request.Kind && i.ExternalId == request.ExternalId, CancellationToken.None).ConfigureAwait(false) is { } searched)
            {
                searched.DateSearched = DateTime.UtcNow;
            }
        }).ConfigureAwait(false);
        await RefreshAsync(GetAdministrators().Append(request.UserId)).ConfigureAwait(false);
        return MediaAskOutcome.OnItsWay;
    }

    /// <inheritdoc />
    public async Task<MediaQualitiesDto> GetQualitiesAsync(Guid userId, MediaRequestKind kind, int? externalId, CancellationToken cancellationToken)
    {
        var options = Options;
        var app = MediaDownloader.AppFor(kind);
        if (!_downloader.IsSet(kind))
        {
            return new MediaQualitiesDto([], MediaQuality.Hd, null);
        }

        var usual = await GetUsualAsync(kind, cancellationToken).ConfigureAwait(false) ?? MediaQuality.Hd;
        var (sizes, speed) = await _downloader.Qualities.GetNumbersAsync(app, cancellationToken).ConfigureAwait(false);
        var qualities = GetQualities(options, usual).Select(i => new MediaQualityDto(i, sizes[i])).ToList();
        if (externalId is not { } id || await _downloader.GetKnownAsync(kind, id, cancellationToken).ConfigureAwait(false) is not { } known)
        {
            return new MediaQualitiesDto(qualities, usual, speed);
        }

        var current = kind == MediaRequestKind.Movie && known.HasFile
            ? known.FileQuality
            : (await _downloader.Qualities.FindAsync(app, known.ProfileId, cancellationToken).ConfigureAwait(false))?.Quality;
        return new MediaQualitiesDto(qualities, usual, speed, current, await CanChangeAsync(userId, kind, id, known).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<MediaAskOutcome> ChangeQualityAsync(Guid userId, MediaRequestKind kind, int externalId, MediaQuality quality, CancellationToken cancellationToken)
    {
        if (!_downloader.IsSet(kind) || !await CanChooseAsync(kind, externalId, quality, cancellationToken).ConfigureAwait(false))
        {
            return MediaAskOutcome.NotFound;
        }

        using var titleLock = await _titleLocks.LockAsync((kind, externalId), cancellationToken).ConfigureAwait(false);
        var same = await ReadAsync(all => all.Where(i => i.Kind == kind && i.ExternalId == externalId)).ConfigureAwait(false);
        var known = await _downloader.GetKnownAsync(kind, externalId, cancellationToken).ConfigureAwait(false);
        var mine = same.Where(i => i.UserId.Equals(userId) && GetState(i) != MediaRequestState.Declined).ToList();
        if (known is null)
        {
            // Nothing began yet, so only the wish changes
            var waiting = mine.Where(i => GetState(i) == MediaRequestState.Waiting).Select(i => i.Id).ToList();
            foreach (var id in waiting)
            {
                await UpdateAsync(id, i => i.Quality = quality).ConfigureAwait(false);
            }

            await RefreshAsync(GetWatchers(userId)).ConfigureAwait(false);
            return waiting.Count == 0 ? MediaAskOutcome.NotFound : GetOutcome(mine[0]);
        }

        if (!await CanChangeAsync(userId, kind, externalId, known).ConfigureAwait(false))
        {
            return MediaAskOutcome.NotFound;
        }

        var isReplacement = kind == MediaRequestKind.Movie && known.HasFile;
        if (isReplacement && (known.FileQuality is not { } has || has >= quality))
        {
            // The player makes the picture smaller by itself, so nothing has to be downloaded for less
            return MediaAskOutcome.AlreadyHere;
        }

        var live = same.Where(IsLive).ToList();
        if (live.Count > 0 && live.All(i => i.Quality == quality))
        {
            return MediaAskOutcome.OnItsWay;
        }

        var request = mine.FirstOrDefault(IsLive) ?? live.FirstOrDefault() ?? mine.FirstOrDefault();
        var isNew = isReplacement && live.Count == 0;
        if (isNew)
        {
            if (_library.Find(kind, externalId) is not { } item || await _downloader.FindAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is not { } media)
            {
                return MediaAskOutcome.NotFound;
            }

            request = new MediaRequest { Id = Guid.NewGuid(), UserId = userId, Kind = kind, ExternalId = externalId, Title = media.Title, Year = media.Year, PosterUrl = media.PosterUrl, DateAsked = DateTime.UtcNow, ItemId = item.Id, IsReplacement = true };

            // The subtitles here belong to the old file, so the same languages are looked for again
            request.SubtitleLanguages = JoinLanguages([.. mine.SelectMany(i => SplitLanguages(i.SubtitleLanguages)), .. RequestLibrary.GetAddedSubtitles(item), .. GetUsualLanguages(userId)]);
        }

        if (request is null)
        {
            return MediaAskOutcome.NotFound;
        }

        request.Quality = quality;
        var outcome = await StartAsync(request, !isNew || IsAdministrator(userId), cancellationToken, true).ConfigureAwait(false);
        if (isNew)
        {
            request.DateApproved = outcome == MediaAskOutcome.OnItsWay ? DateTime.UtcNow : null;
            request.Problem = outcome == MediaAskOutcome.WaitsForSpace ? MediaRequestProblem.NoSpace : MediaRequestProblem.None;
            var replaced = mine.Select(i => i.Id).ToList();
            await ChangeAsync(async context =>
            {
                context.MediaRequests.RemoveRange(await context.MediaRequests.Where(i => replaced.Contains(i.Id)).ToListAsync(CancellationToken.None).ConfigureAwait(false));
                context.MediaRequests.Add(request);
            }).ConfigureAwait(false);
        }
        else if (outcome == MediaAskOutcome.OnItsWay)
        {
            foreach (var one in live)
            {
                await UpdateAsync(one.Id, i =>
                {
                    i.Quality = quality;
                    i.Problem = MediaRequestProblem.None;
                }).ConfigureAwait(false);
            }

            // Who hides that they wait for it is not named either
            var changedBy = mine.Any(i => IsLive(i) && !i.IsHidden) ? _userManager.GetUserById(userId)?.Username : null;
            await TellAsync(MediaRequestNews.QualityChanged, request, live.Select(i => i.UserId).Where(i => !i.Equals(userId)), changedBy, quality: quality).ConfigureAwait(false);
        }

        await RefreshAsync(live.Select(i => i.UserId).Append(userId).SelectMany(GetWatchers)).ConfigureAwait(false);
        return outcome;
    }

    /// <inheritdoc />
    public async Task<bool> SetHiddenAsync(Guid userId, Guid requestId, bool isHidden)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } request || !request.UserId.Equals(userId))
        {
            return false;
        }

        await UpdateAsync(requestId, i => i.IsHidden = isHidden).ConfigureAwait(false);
        await RefreshAsync(GetWatchers(userId)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task MarkSeenAsync(Guid userId)
    {
        var hadNews = false;
        await ChangeAsync(async context =>
        {
            var news = await context.MediaRequests.Where(i => i.UserId.Equals(userId) && i.IsNews).ToListAsync(CancellationToken.None).ConfigureAwait(false);
            news.ForEach(i => i.IsNews = false);
            hadNews = news.Count > 0;
        }).ConfigureAwait(false);
        if (hadNews)
        {
            await RefreshAsync([userId]).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<MediaRequestsSettingsDto> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var options = Options;
        List<MediaDiskDto> disks = [];
        IReadOnlyList<MediaQualityDto> qualities = [];
        foreach (var kind in Enum.GetValues<MediaRequestKind>().Where(_downloader.IsSet))
        {
            try
            {
                var (folder, free, coming) = await _downloader.GetSpaceAsync(kind, cancellationToken).ConfigureAwait(false);
                disks.Add(new MediaDiskDto(MediaDownloader.AppFor(kind), folder, free, coming, true, IsNearlyFull(options, free, coming)));
                if (qualities.Count == 0)
                {
                    var (sizes, _) = await _downloader.Qualities.GetNumbersAsync(MediaDownloader.AppFor(kind), cancellationToken).ConfigureAwait(false);
                    qualities = sizes.Select(i => new MediaQualityDto(i.Key, i.Value)).OrderBy(i => i.Quality).ToList();
                }
            }
            catch (ConnectedAppException)
            {
                disks.Add(new MediaDiskDto(MediaDownloader.AppFor(kind), null, null, 0, false, false));
            }
        }

        return new MediaRequestsSettingsDto(options.NeedsApproval, options.KeepFreeGigabytes, disks, GetQualities(options, null), options.UsualQuality ?? await GetUsualAsync(MediaRequestKind.Movie, cancellationToken).ConfigureAwait(false) ?? MediaQuality.Hd, qualities);
    }

    /// <inheritdoc />
    public void SaveSettings(MediaRequestsOptions options)
    {
        options.Qualities = options.Qualities.Where(Enum.IsDefined).Distinct().Order().ToArray();
        _configurationManager.SaveConfiguration(MediaRequestsOptions.ConfigurationKey, options);

        // What waits may be allowed now
        _lookNow.Release();
        _ = PrepareQualitiesAsync(options);
    }

    // So that a problem shows in the apps right away, and not when the first film is asked for. Whatever is missing then is made then.
    private async Task PrepareQualitiesAsync(MediaRequestsOptions options)
    {
        foreach (var kind in Enum.GetValues<MediaRequestKind>().Where(_downloader.IsSet))
        {
            try
            {
                foreach (var quality in GetQualities(options, options.UsualQuality))
                {
                    await _downloader.Qualities.EnsureAsync(MediaDownloader.AppFor(kind), quality, false, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is ConnectedAppException or ObjectDisposedException)
            {
                _logger.LogWarning("{App} could not be prepared for the qualities: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
            }
        }
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _writeLock.Dispose();
        _lookNow.Dispose();
        _titleLocks.Dispose();
        _downloader.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Looks how far everything is that people wait for, and tells them when something happened.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task LookAsync(CancellationToken cancellationToken)
    {
        var coming = await ReadAsync(all => all.Where(i => i.DateApproved != null && i.DateArrived == null)).ConfigureAwait(false);
        _isNearlyHere = false;
        foreach (var title in coming.Select(i => (i.Kind, i.ExternalId)).Distinct())
        {
            using var titleLock = await _titleLocks.LockAsync(title, cancellationToken).ConfigureAwait(false);
            await LookAtAsync(title.Kind, title.ExternalId, cancellationToken).ConfigureAwait(false);
        }

        await _lists.FillWishesAsync(_library.Find).ConfigureAwait(false);
        var waiting = await ReadAsync(all => all.Where(i => i.DateApproved == null && i.DateDeclined == null)).ConfigureAwait(false);
        foreach (var sameKind in waiting.Reverse().GroupBy(i => i.Kind))
        {
            await StartWaitingAsync(sameKind, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Has the subtitles looked for that people want with what has just come.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    internal async Task AddSubtitlesAsync(CancellationToken cancellationToken)
    {
        // Bazarr hears of new files with a delay, so this is tried for a while
        var since = DateTime.UtcNow - _keepOthers;
        var all = await ReadAsync(requests => requests.Where(i => i.SubtitleLanguages != null && i.SubtitleLanguages != string.Empty && i.DateApproved != null)).ConfigureAwait(false);
        foreach (var title in all.GroupBy(i => (i.Kind, i.ExternalId)))
        {
            // A series comes little by little
            if (!title.Any(i => i.DateArrived > since || (i.Kind == MediaRequestKind.Series && i.DateArrived is null)))
            {
                continue;
            }

            var languages = title.SelectMany(i => SplitLanguages(i.SubtitleLanguages)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
            var text = string.Join(',', languages);
            var last = _subtitlesAsked.GetValueOrDefault(title.Key);
            var isSaid = last.Languages == text;

            // When a file is replaced Bazarr forgets the film for a moment, and its languages with it
            var isEnough = last.Times >= (title.Any(i => i.IsReplacement) ? 2 : 1) || _timeProvider.GetUtcNow() - last.Date < _saySubtitlesAgain;
            if ((isSaid && isEnough) || _library.Find(title.Key.Kind, title.Key.ExternalId) is null)
            {
                continue;
            }

            if (await _subtitles.AddLanguagesAsync(title.Key.Kind, title.Key.ExternalId, languages, cancellationToken).ConfigureAwait(false))
            {
                _subtitlesAsked[title.Key] = (text, isSaid ? last.Times + 1 : 1, _timeProvider.GetUtcNow());
            }
        }
    }

    /// <summary>
    /// Has the next look ask Radarr and Sonarr again, even when they were asked a moment ago.
    /// </summary>
    public void Forget()
    {
        _titles.Clear();
        _downloader.Forget();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Asking the search sites takes a minute, and what arrives meanwhile should not wait for that
            await Task.WhenAll(
                RepeatAsync(() => _lookNow.WaitAsync(_isNearlyHere ? _lookSoon : _lookEvery, stoppingToken), LookAsync, stoppingToken),
                RepeatAsync(() => Task.Delay(_lookEvery, stoppingToken), LookForOthersAsync, stoppingToken),
                RepeatAsync(() => Task.Delay(_retryEvery, stoppingToken), AddSubtitlesAsync, stoppingToken)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The server stops
        }
    }

    private async Task RepeatAsync(Func<Task> waitAsync, Func<CancellationToken, Task> lookAsync, CancellationToken stoppingToken)
    {
        while (true)
        {
            await waitAsync().ConfigureAwait(false);
            try
            {
                await lookAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Could not look for what people asked for");
            }
        }
    }

    internal static MediaRequestState GetState(MediaRequest request)
    {
        if (request.DateArrived is not null)
        {
            return MediaRequestState.Arrived;
        }

        if (request.DateApproved is not null)
        {
            return MediaRequestState.OnItsWay;
        }

        return request.DateDeclined is null ? MediaRequestState.Waiting : MediaRequestState.Declined;
    }

    private static MediaAskOutcome GetOutcome(MediaRequest request) => GetState(request) switch
    {
        MediaRequestState.Arrived => MediaAskOutcome.AlreadyHere,
        MediaRequestState.OnItsWay => MediaAskOutcome.OnItsWay,
        _ => request.Problem == MediaRequestProblem.NoSpace ? MediaAskOutcome.WaitsForSpace : MediaAskOutcome.WaitsForAnswer
    };

    /// <summary>
    /// Gets whether Radarr or Sonarr still has to do something for a request.
    /// </summary>
    private static bool IsLive(MediaRequest request)
        => request.DateApproved is not null && (request.DateArrived is null || request.WantsNewEpisodes);

    /// <summary>
    /// Gets whether who has one request gets everything of the other one too.
    /// </summary>
    private static bool Covers(MediaRequest request, MediaRequest other)
        => SeasonNumbers.Covers(request.SeasonNumbers, other.SeasonNumbers) && (request.WantsNewEpisodes || !other.WantsNewEpisodes);

    // Only the language and not the country, so that few different pages have to be kept
    private static string GetLanguage(string? language)
        => language is { Length: >= 2 } && char.IsAsciiLetter(language[0]) && char.IsAsciiLetter(language[1]) ? language[..2].ToLowerInvariant() : "en";

    private static bool IsMatch(string title, string term)
        => CultureInfo.InvariantCulture.CompareInfo.Compare(title, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols) == 0;

    private static bool IsNearlyFull(MediaRequestsOptions options, long? free, long coming)
        => options.KeepFreeGigabytes > 0 && free - coming < options.KeepFreeGigabytes * Gigabyte;

    private async Task<IReadOnlyList<FoundMedia>?> SearchKindAsync(MediaRequestKind kind, string term, CancellationToken cancellationToken)
    {
        if (!_downloader.IsSet(kind))
        {
            return [];
        }

        try
        {
            return await _downloader.SearchAsync(kind, term, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogWarning("Could not look for {Term} in {App}: {Problem}", term, MediaDownloader.AppFor(kind), ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Gets the seasons of a series, what is here of them and what a user already waits for.
    /// </summary>
    private async Task<IReadOnlyList<SeasonDto>> ReadSeasonsAsync(FoundMedia media, BaseItem? item, IReadOnlyList<MediaRequest> mine, CancellationToken cancellationToken)
    {
        var here = item is null ? null : _library.GetEpisodes(item);
        var episodes = (await _downloader.GetKnownAsync(media.Kind, media.ExternalId, cancellationToken).ConfigureAwait(false))?.Episodes ?? [];
        IReadOnlyDictionary<int, (int Episodes, DateTime? DateOut)> counts = episodes
            .GroupBy(i => i.Season)
            .ToDictionary(i => i.Key, i => (i.Count(), i.Min(episode => episode.DateOut)));
        if (counts.Count == 0 && media.ProviderIds.TryGetValue("Tmdb", out var tmdbId))
        {
            counts = await _catalog.GetSeasonsAsync(int.Parse(tmdbId, CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
        }

        return media.Seasons.Select(number =>
        {
            var known = counts.TryGetValue(number, out var season);
            var count = here?.Count(i => i.Season == number) ?? 0;
            var asked = mine.Where(i => IsWaitedFor(i, number)).ToList();
            var state = known && season.Episodes > 0 && count >= season.Episodes
                ? MediaRequestState.Arrived
                : asked.Select(GetState).DefaultIfEmpty(MediaRequestState.None).Max();
            var problem = state == MediaRequestState.Waiting ? asked.Select(GetWaitingProblem).Max() : MediaRequestProblem.None;
            return new SeasonDto(number, known ? season.Episodes : null, count, known ? season.DateOut : null, state, problem);
        }).ToList();

        static bool IsWaitedFor(MediaRequest request, int season)
            => GetState(request) is MediaRequestState.Waiting or MediaRequestState.OnItsWay && SeasonNumbers.Parse(request.SeasonNumbers)?.Contains(season) != false;
    }

    /// <summary>
    /// Has something downloaded, when nobody has to be asked and there is room for it.
    /// </summary>
    private async Task<MediaAskOutcome> StartAsync(MediaRequest request, bool isAnswered, CancellationToken cancellationToken, bool isChange = false)
    {
        var options = Options;
        if (options.NeedsApproval && !isAnswered)
        {
            return MediaAskOutcome.WaitsForAnswer;
        }

        var (_, free, coming) = await _downloader.GetSpaceAsync(request.Kind, cancellationToken).ConfigureAwait(false);
        if (IsNearlyFull(options, free, coming))
        {
            _logger.LogWarning("{Title} is not downloaded because only {Free} GB are free", request.Title, (free - coming) / Gigabyte);
            return MediaAskOutcome.WaitsForSpace;
        }

        var wasInLibrary = _library.Find(request.Kind, request.ExternalId) is not null;
        var change = await _downloader.GetAsync(request.Kind, request.ExternalId, SeasonNumbers.Parse(request.SeasonNumbers), request.WantsNewEpisodes, request.Quality, request.IsReplacement, isChange, cancellationToken).ConfigureAwait(false);
        _others.TryRemove((request.Kind, request.ExternalId), out _);
        _titles.TryRemove((request.Kind, request.ExternalId), out _);
        _logger.LogInformation("{Title} was asked for and is being looked for", request.Title);
        await ChangeAsync(async context =>
        {
            var download = await context.MediaDownloads.FirstOrDefaultAsync(i => i.Kind == request.Kind && i.ExternalId == request.ExternalId, CancellationToken.None).ConfigureAwait(false);
            if (download is null)
            {
                download = new MediaDownload { Kind = request.Kind, ExternalId = request.ExternalId, WasInLibrary = wasInLibrary };
                context.MediaDownloads.Add(download);
            }

            if (download.AppId != change.AppId)
            {
                // Somebody else may have put it there since, so what was changed before does not count any more
                download.AppId = change.AppId;
                download.WasAdded = false;
                download.WasTurnedOn = false;
                download.WereNewSeasonsTurnedOn = false;
                download.SeasonsTurnedOn = null;
                download.SeasonsMarkedBefore = null;
            }

            download.WasAdded |= change.WasAdded;
            download.WasTurnedOn |= change.WasTurnedOn;
            download.WereNewSeasonsTurnedOn |= change.WereNewSeasonsTurnedOn;
            download.SeasonsTurnedOn = SeasonNumbers.Format((SeasonNumbers.Parse(download.SeasonsTurnedOn) ?? []).Concat(change.SeasonsTurnedOn));
            download.SeasonsMarkedBefore ??= SeasonNumbers.Format(change.SeasonsMarkedBefore);
            download.DateSearched = DateTime.UtcNow;
        }).ConfigureAwait(false);
        return MediaAskOutcome.OnItsWay;
    }

    /// <summary>
    /// Stops what nobody else wants. When the app does not answer this fails, and nothing is claimed to be stopped.
    /// </summary>
    private async Task StopAsync(IReadOnlyList<MediaRequest> stopped, IReadOnlyList<MediaRequest> same, bool deleteFiles, CancellationToken cancellationToken)
    {
        var (kind, externalId) = (stopped[0].Kind, stopped[0].ExternalId);
        var others = same.Where(i => IsLive(i) && stopped.All(gone => !gone.Id.Equals(i.Id))).ToList();
        var download = (await ReadDownloadsAsync().ConfigureAwait(false)).GetValueOrDefault((kind, externalId));
        var wanted = others.Any(i => i.SeasonNumbers is null) ? null : others.SelectMany(i => SeasonNumbers.Parse(i.SeasonNumbers)!).ToList();
        var isFilmKept = false;
        if (download is not null && _downloader.IsSet(kind) && kind == MediaRequestKind.Movie && !deleteFiles && others.Count == 0 && stopped.All(i => i.IsReplacement))
        {
            isFilmKept = await _downloader.StopReplacingAsync(download, cancellationToken).ConfigureAwait(false);
        }

        if (download is not null && _downloader.IsSet(kind) && !isFilmKept)
        {
            await _downloader.StopAsync(download, others.Count > 0, wanted, others.Any(i => i.WantsNewEpisodes), deleteFiles, cancellationToken).ConfigureAwait(false);
        }

        _titles.TryRemove((kind, externalId), out _);
        await ChangeAsync(async context =>
        {
            if (await context.MediaDownloads.FirstOrDefaultAsync(i => i.Kind == kind && i.ExternalId == externalId, CancellationToken.None).ConfigureAwait(false) is not { } known)
            {
                return;
            }

            if (isFilmKept)
            {
                // What PipFlick got itself it may also delete one day
                return;
            }

            if (others.Count == 0)
            {
                context.MediaDownloads.Remove(known);
            }
            else if (wanted is not null)
            {
                known.SeasonsTurnedOn = SeasonNumbers.Format((SeasonNumbers.Parse(known.SeasonsTurnedOn) ?? []).Where(wanted.Contains));
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts what waits for an answer that nobody has to give any more, or for room that is there now.
    /// </summary>
    private async Task StartWaitingAsync(IEnumerable<MediaRequest> sameKind, CancellationToken cancellationToken)
    {
        var hasTriedRoom = false;
        foreach (var next in sameKind)
        {
            // Those go one after the other, because every download takes some of the room
            var isHeld = next.Problem == MediaRequestProblem.NoSpace;
            if (isHeld && hasTriedRoom)
            {
                continue;
            }

            try
            {
                using var titleLock = await _titleLocks.LockAsync((next.Kind, next.ExternalId), cancellationToken).ConfigureAwait(false);

                // Somebody may have answered in the meantime
                if (await FindAsync(next.Id).ConfigureAwait(false) is not { } request || GetState(request) != MediaRequestState.Waiting)
                {
                    continue;
                }

                var outcome = await ApproveLockedAsync(next.Id, IsAdministrator(next.UserId), cancellationToken).ConfigureAwait(false);
                hasTriedRoom |= isHeld && outcome != MediaAskOutcome.WaitsForAnswer;
                if (outcome == MediaAskOutcome.WaitsForSpace && !isHeld)
                {
                    await UpdateAsync(next.Id, i => i.Problem = MediaRequestProblem.NoSpace).ConfigureAwait(false);
                    await RefreshAsync(GetWatchers(next.UserId)).ConfigureAwait(false);
                }
            }
            catch (ConnectedAppException ex)
            {
                // The others would not get an answer either
                _logger.LogDebug("{App} did not answer: {Problem}", MediaDownloader.AppFor(next.Kind), ex.Message);
                return;
            }
        }
    }

    private async Task<MediaAskOutcome> ApproveLockedAsync(Guid requestId, bool isAnswered, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId).ConfigureAwait(false) is not { } request)
        {
            return MediaAskOutcome.NotFound;
        }

        if (GetState(request) is MediaRequestState.OnItsWay or MediaRequestState.Arrived)
        {
            return GetOutcome(request);
        }

        var outcome = await StartAsync(request, isAnswered, cancellationToken).ConfigureAwait(false);
        if (outcome == MediaAskOutcome.OnItsWay)
        {
            await ApproveOthersAsync(request).ConfigureAwait(false);
        }

        return outcome;
    }

    /// <summary>
    /// Approves a request, and those of others who asked for as much or less of the same.
    /// </summary>
    private async Task ApproveOthersAsync(MediaRequest request)
    {
        List<Guid> told = [];
        await ChangeAsync(async context =>
        {
            var same = await context.MediaRequests
                .Where(i => i.Kind == request.Kind && i.ExternalId == request.ExternalId && i.DateApproved == null)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            foreach (var other in same.Where(i => i.Id.Equals(request.Id) || Covers(request, i)))
            {
                other.DateApproved = DateTime.UtcNow;
                other.DateDeclined = null;
                other.DeclineReason = null;
                other.Problem = MediaRequestProblem.None;
                other.IsNews = !IsAdministrator(other.UserId);
                told.Add(other.UserId);
            }
        }).ConfigureAwait(false);

        await TellAsync(MediaRequestNews.Approved, request, told.Where(i => !IsAdministrator(i))).ConfigureAwait(false);
        await RefreshAsync(GetAdministrators()).ConfigureAwait(false);
    }

    /// <summary>
    /// Looks how far one title is for everybody who waits for it.
    /// </summary>
    private async Task LookAtAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        // Somebody may have cancelled it in the meantime
        var waiting = await ReadAsync(all => all.Where(i => i.Kind == kind && i.ExternalId == externalId && i.DateApproved != null && i.DateArrived == null)).ConfigureAwait(false);
        if (waiting.Count == 0)
        {
            return;
        }

        var item = _library.Find(kind, externalId);
        if (kind == MediaRequestKind.Movie && item is not null)
        {
            // Who wants a better copy waits for that one
            var arriving = waiting.Where(i => !i.IsReplacement).ToList();
            if (arriving.Count > 0)
            {
                _library.Forget(item);
                await ArriveAsync(arriving, item.Id).ConfigureAwait(false);
            }

            waiting = waiting.Except(arriving).ToList();
            if (waiting.Count == 0)
            {
                return;
            }
        }

        if (!_downloader.IsSet(kind))
        {
            return;
        }

        var searched = (await ReadDownloadsAsync().ConfigureAwait(false)).GetValueOrDefault((kind, externalId))?.DateSearched;
        TitleNow title;
        Dictionary<Guid, MediaStatus> statuses = [];
        try
        {
            title = await GetTitleAsync(kind, externalId, item, cancellationToken).ConfigureAwait(false);
            foreach (var request in waiting)
            {
                statuses[request.Id] = title.Known is null
                    ? new MediaStatus(MediaRequestStep.None, Problem: MediaRequestProblem.Removed)
                    : await GetDownloadAsync(request, title.Known, searched ?? request.DateApproved!.Value, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogDebug("{App} did not answer: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
            return;
        }

        List<MediaRequest> arrived = [];
        foreach (var request in waiting)
        {
            var status = statuses[request.Id];
            if (kind == MediaRequestKind.Series && title.Known is not null)
            {
                var (here, wanted, files) = title.Count(request);
                if (wanted > 0 && here >= wanted)
                {
                    arrived.Add(request);
                    continue;
                }

                if (files > here)
                {
                    AwaitLibrary(kind, title.Known.Folder);
                    status = AddFolderProblem(status, title.Known);
                }
                else
                {
                    _library.Forget(title.Known.Folder);
                }

                // While more of it is coming in there is no need to report every single episode, but nobody has to wait for the last season or for what is stuck
                var isMoving = status is { Step: MediaRequestStep.Queued or MediaRequestStep.Downloading or MediaRequestStep.Importing, Problem: MediaRequestProblem.None };
                if (files <= here && (isMoving ? title.CountInWholeSeasons(request) : here) > request.EpisodesTold)
                {
                    await UpdateAsync(request.Id, i =>
                    {
                        i.EpisodesTold = here;
                        i.ItemId = item?.Id;
                        i.IsNews = true;
                    }).ConfigureAwait(false);
                    await TellAsync(MediaRequestNews.PartlyHere, request, [request.UserId], itemId: item?.Id, here: here, wanted: wanted).ConfigureAwait(false);
                }
            }
            else if (title.Known?.HasFile == true)
            {
                if (request.IsReplacement && status.Step == MediaRequestStep.Importing && item is not null && !status.IsInQueue && title.Known.FileQuality >= request.Quality)
                {
                    // The old file is gone, so the film can only be watched once the library knows the new one
                    if (item.Path is null || File.Exists(item.Path))
                    {
                        _library.Forget(title.Known.Folder);
                        arrived.Add(request);
                        continue;
                    }

                    AwaitLibrary(kind, title.Known.Folder);
                    await LookForProblemsAsync(request, AddFolderProblem(status, title.Known)).ConfigureAwait(false);
                    continue;
                }

                if (request.IsReplacement)
                {
                    await LookForProblemsAsync(request, status).ConfigureAwait(false);
                    continue;
                }

                AwaitLibrary(kind, title.Known.Folder);
                status = AddFolderProblem(status, title.Known);
            }

            await LookForProblemsAsync(request, status).ConfigureAwait(false);
        }

        if (arrived.Count > 0)
        {
            await ArriveAsync(arrived, item!.Id).ConfigureAwait(false);
        }
    }

    private void AwaitLibrary(MediaRequestKind kind, string? folder)
    {
        _library.PointOut(kind, folder);
        _isNearlyHere |= !_library.IsLate(folder);
    }

    /// <summary>
    /// What was downloaded a while ago and still is not in the library lies in a folder this server does not look at.
    /// </summary>
    private MediaStatus AddFolderProblem(MediaStatus status, KnownMedia known)
        => status is { Problem: MediaRequestProblem.None, Step: MediaRequestStep.Importing or MediaRequestStep.NotOutYet } && _library.IsLate(known.Folder)
            ? status with { Problem = MediaRequestProblem.NotInLibrary }
            : status;

    private async Task LookForProblemsAsync(MediaRequest request, MediaStatus status)
    {
        if (status.Problem == request.Problem)
        {
            return;
        }

        // Other problems come and go by themselves, so they are only shown
        var isWorthTelling = status.Problem is MediaRequestProblem.NothingFound or MediaRequestProblem.NoSpace or MediaRequestProblem.DownloadFailed or MediaRequestProblem.ImportFailed or MediaRequestProblem.Removed or MediaRequestProblem.NotInLibrary;
        if (!isWorthTelling && (status.Problem != MediaRequestProblem.None || status.Step == MediaRequestStep.Searching))
        {
            return;
        }

        await UpdateAsync(request.Id, i =>
        {
            i.Problem = status.Problem;
            i.IsNews |= isWorthTelling;
        }).ConfigureAwait(false);
        if (isWorthTelling)
        {
            await TellAsync(MediaRequestNews.Stuck, request, [request.UserId], problem: status.Problem).ConfigureAwait(false);
            await TellAsync(
                MediaRequestNews.Stuck,
                request,
                GetAdministrators().Where(i => !i.Equals(request.UserId)),
                askedBy: _userManager.GetUserById(request.UserId)?.Username,
                problem: status.Problem).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Looks for another copy when a download is too slow, and for other qualities when there is nothing in the wanted one.
    /// The search sites take their time, so this only does one title at once and holds nobody up.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    internal async Task LookForOthersAsync(CancellationToken cancellationToken)
    {
        var coming = await ReadAsync(all => all.Where(i => i.DateApproved != null && i.DateArrived == null)).ConfigureAwait(false);
        foreach (var (kind, externalId) in coming.Select(i => (i.Kind, i.ExternalId)).Distinct())
        {
            var request = coming.First(i => i.Kind == kind && i.ExternalId == externalId);
            var searched = (await ReadDownloadsAsync().ConfigureAwait(false)).GetValueOrDefault((kind, externalId))?.DateSearched ?? DateTime.MinValue;
            if (!_downloader.IsSet(kind))
            {
                continue;
            }

            IReadOnlyList<string> slow = [];
            try
            {
                var item = _library.Find(kind, externalId);
                if ((await GetTitleAsync(kind, externalId, item, cancellationToken).ConfigureAwait(false)).Known is not { } known)
                {
                    continue;
                }

                var status = await GetDownloadAsync(request, known, searched, cancellationToken).ConfigureAwait(false);
                slow = status.DownloadIds;
                var isDue = status.DateNextTry <= _timeProvider.GetUtcNow().UtcDateTime;
                var isNothing = status is { Problem: MediaRequestProblem.NothingFound or MediaRequestProblem.DownloadFailed, IsInQueue: false } && !(_others.TryGetValue((kind, externalId), out var last) && DateTime.UtcNow - last.Date < _keepOthers);
                if (!isDue && !isNothing)
                {
                    continue;
                }

                var season = SeasonNumbers.Parse(request.SeasonNumbers)?.Order().Cast<int?>().FirstOrDefault();
                var copies = await _downloader.GetCopiesAsync(kind, known, season, cancellationToken).ConfigureAwait(false);
                if (isNothing)
                {
                    var allowed = GetQualities(Options, request.Quality).Append(MediaQuality.Sd).ToHashSet();
                    var other = copies
                        .Where(i => i.IsShared && i.IsOnlyOtherQuality && i.Quality != request.Quality && allowed.Contains(i.Quality))
                        .OrderBy(i => Math.Abs((int)i.Quality - (int)(request.Quality ?? MediaQuality.Hd)))
                        .ThenByDescending(i => i.Quality)
                        .ThenBy(i => i.Size)
                        .FirstOrDefault();
                    _others[(kind, externalId)] = (DateTime.UtcNow, other);
                    if (other is not null)
                    {
                        await RefreshAsync(GetWatchers(request.UserId)).ConfigureAwait(false);
                    }
                }
                else if (copies.Any(i => i.IsShared && i.IsWanted && !status.Copies.Contains(i.Title, StringComparer.OrdinalIgnoreCase)))
                {
                    using var titleLock = await _titleLocks.LockAsync((kind, externalId), cancellationToken).ConfigureAwait(false);
                    _logger.LogInformation("The download of {Title} hardly moves, so another copy is tried", request.Title);
                    await _downloader.RetryAsync(kind, known, SeasonNumbers.Parse(request.SeasonNumbers), status.Problem, cancellationToken).ConfigureAwait(false);
                    await SetSearchedAsync(kind, externalId).ConfigureAwait(false);
                    await RefreshAsync(GetWatchers(request.UserId)).ConfigureAwait(false);
                }
                else
                {
                    _downloader.Keep(status.DownloadIds);
                }

                return;
            }
            catch (ConnectedAppException ex)
            {
                // Not again every minute
                _logger.LogDebug("{App} did not answer: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
                _others[(kind, externalId)] = (DateTime.UtcNow, null);
                _downloader.Postpone(slow);
            }
        }
    }

    private Task SetSearchedAsync(MediaRequestKind kind, int externalId) => ChangeAsync(async context =>
    {
        if (await context.MediaDownloads.FirstOrDefaultAsync(i => i.Kind == kind && i.ExternalId == externalId, CancellationToken.None).ConfigureAwait(false) is { } download)
        {
            download.DateSearched = DateTime.UtcNow;
        }
    });

    /// <summary>
    /// Gets how far a download is. The file that is here says nothing about the better one somebody waits for.
    /// </summary>
    private async Task<MediaStatus> GetDownloadAsync(MediaRequest request, KnownMedia known, DateTime searched, CancellationToken cancellationToken)
    {
        var status = await _downloader.GetStatusAsync(request.Kind, known, SeasonNumbers.Parse(request.SeasonNumbers), searched, cancellationToken).ConfigureAwait(false);
        if (!request.IsReplacement || status.Step != MediaRequestStep.Importing || status.IsInQueue || known.FileQuality is null || known.FileQuality >= request.Quality)
        {
            return status;
        }

        return DateTime.UtcNow - searched < MediaStatus.SearchTime
            ? new MediaStatus(MediaRequestStep.Searching)
            : new MediaStatus(MediaRequestStep.Searching, Problem: MediaRequestProblem.NothingFound);
    }

    /// <summary>
    /// Gets the qualities people can choose. The usual one is always among them.
    /// </summary>
    private static IReadOnlyList<MediaQuality> GetQualities(MediaRequestsOptions options, MediaQuality? usual)
        => options.Qualities.Concat(usual is { } quality ? [quality] : []).Where(Enum.IsDefined).Distinct().Order().ToList();

    private async Task<MediaQuality?> GetUsualAsync(MediaRequestKind kind, CancellationToken cancellationToken)
        => Options.UsualQuality ?? (_downloader.IsSet(kind) ? await _downloader.Qualities.GetChosenAsync(MediaDownloader.AppFor(kind), cancellationToken).ConfigureAwait(false) : null);

    /// <summary>
    /// Gets whether people can have a quality: one of the list, or the one that was offered because there is no other.
    /// </summary>
    private async Task<bool> CanChooseAsync(MediaRequestKind kind, int externalId, MediaQuality quality, CancellationToken cancellationToken)
        => GetQualities(Options, await GetUsualAsync(kind, cancellationToken).ConfigureAwait(false)).Contains(quality)
            || _others.GetValueOrDefault((kind, externalId)).Copy?.Quality == quality;

    /// <summary>
    /// Everybody changes what they asked for themselves, and what is here already.
    /// </summary>
    private async Task<bool> CanChangeAsync(Guid userId, MediaRequestKind kind, int externalId, KnownMedia known)
    {
        if (IsAdministrator(userId) || (await ReadAsync(all => all.Where(i => i.UserId.Equals(userId) && i.Kind == kind && i.ExternalId == externalId)).ConfigureAwait(false)).Any(IsLive))
        {
            return true;
        }

        return kind == MediaRequestKind.Movie && known.HasFile && _library.Find(kind, externalId) is { } item && _library.CanSee(item.Id, userId);
    }

    private static string JoinLanguages(IEnumerable<string> languages)
        // Only what looks like a language, because it is handed on to another app
        => string.Join(',', languages.Select(i => i.Trim()).Where(i => i.Length is >= 2 and <= 12 && i.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-')).Distinct(StringComparer.OrdinalIgnoreCase).Take(8));

    private static IReadOnlyList<string> SplitLanguages(string? languages) => languages?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

    // Their own language, and English because there are subtitles in it for almost everything
    private IEnumerable<string> GetUsualLanguages(Guid userId)
        => new[] { _userManager.GetUserById(userId)?.SubtitleLanguagePreference, "en" }.OfType<string>().Where(i => i.Length > 0);

    private async Task ArriveAsync(IReadOnlyList<MediaRequest> arrived, Guid itemId)
    {
        foreach (var request in arrived)
        {
            await UpdateAsync(request.Id, i =>
            {
                i.DateArrived = DateTime.UtcNow;
                i.ItemId = itemId;
                i.Problem = MediaRequestProblem.None;
                i.IsNews = true;
            }).ConfigureAwait(false);
        }

        _subtitlesAsked.TryRemove((arrived[0].Kind, arrived[0].ExternalId), out _);
        await TellAsync(MediaRequestNews.Here, arrived[0], arrived.Select(i => i.UserId), itemId: itemId).ConfigureAwait(false);
        await RefreshAsync(GetAdministrators()).ConfigureAwait(false);
    }

    private async Task<(MediaStatus Status, int? Here, int? Wanted, Guid? ItemId)> GetStatusAsync(MediaRequest request, ConcurrentDictionary<MediaRequestKind, string> silent, DateTime? searched, CancellationToken cancellationToken)
    {
        var item = _library.Find(request.Kind, request.ExternalId);
        if (request.Kind == MediaRequestKind.Movie && item is not null && !request.IsReplacement)
        {
            // It is noticed within a minute
            return (new MediaStatus(MediaRequestStep.Importing), null, null, item.Id);
        }

        if (!_downloader.IsSet(request.Kind))
        {
            silent[request.Kind] = MediaDownloader.AppFor(request.Kind) + " is not connected";
        }

        if (!silent.ContainsKey(request.Kind))
        {
            try
            {
                var title = await GetTitleAsync(request.Kind, request.ExternalId, item, cancellationToken).ConfigureAwait(false);
                if (title.Known is null)
                {
                    return (new MediaStatus(MediaRequestStep.None, Problem: MediaRequestProblem.Removed), null, null, item?.Id);
                }

                var status = await GetDownloadAsync(request, title.Known, searched ?? request.DateApproved!.Value, cancellationToken).ConfigureAwait(false);
                if (status.Step == MediaRequestStep.Importing && !status.IsInQueue && !_isNearlyHere && !_library.IsLate(title.Known.Folder))
                {
                    // Somebody watches while the download ends, so they need not wait for the next look
                    _isNearlyHere = true;
                    _lookNow.Release();
                }

                if (request.Kind == MediaRequestKind.Movie)
                {
                    return (request.IsReplacement ? status : AddFolderProblem(status, title.Known), null, null, item?.Id);
                }

                var (here, wanted, files) = title.Count(request);
                return (files > here ? AddFolderProblem(status, title.Known) : status, here, wanted, item?.Id);
            }
            catch (ConnectedAppException ex)
            {
                // One silence is enough, the other titles don't have to wait for it too
                silent[request.Kind] = ex.Message;
            }
        }

        return (new MediaStatus(MediaRequestStep.None, Problem: MediaRequestProblem.NotAnswering, Detail: silent[request.Kind]), null, null, item?.Id);
    }

    private async Task<TitleNow> GetTitleAsync(MediaRequestKind kind, int externalId, BaseItem? item, CancellationToken cancellationToken)
    {
        if (_titles.TryGetValue((kind, externalId), out var known) && DateTime.UtcNow - known.Date < _maxAge)
        {
            return known.Title;
        }

        var title = new TitleNow(
            await _downloader.GetKnownAsync(kind, externalId, cancellationToken).ConfigureAwait(false),
            item is null || kind == MediaRequestKind.Movie ? new HashSet<(int Season, int Number)>() : _library.GetEpisodes(item));
        _titles[(kind, externalId)] = (DateTime.UtcNow, title);
        return title;
    }

    private async Task<IReadOnlyDictionary<MediaRequestKind, IReadOnlyDictionary<int, int>>> GetProgressAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<MediaRequestKind, IReadOnlyDictionary<int, int>>();
        foreach (var kind in Enum.GetValues<MediaRequestKind>())
        {
            result[kind] = new Dictionary<int, int>();
            try
            {
                if (_downloader.IsSet(kind))
                {
                    result[kind] = await _downloader.GetProgressAsync(kind, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (ConnectedAppException ex)
            {
                _logger.LogDebug("{App} did not say how far it is: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
            }
        }

        return result;
    }

    /// <summary>
    /// Files are only deleted for an administrator, when they came because of these requests and nobody else wants them.
    /// </summary>
    private async Task<bool> CanDeleteFilesAsync(Guid userId, IReadOnlyList<MediaRequest> stopped, IReadOnlyList<MediaRequest> same)
        => IsAdministrator(userId)
            && stopped.All(IsLive)
            && (await ReadDownloadsAsync().ConfigureAwait(false)).GetValueOrDefault((stopped[0].Kind, stopped[0].ExternalId)) is { WasAdded: true, WasInLibrary: false }
            && !same.Any(i => IsLive(i) && stopped.All(gone => !gone.Id.Equals(i.Id)));

    private int CountSeasons(MediaRequestKind kind, BaseItem? item)
        => item is null || kind == MediaRequestKind.Movie ? 0 : _library.GetEpisodes(item).Select(i => i.Season).Where(i => i > 0).Distinct().Count();

    /// <summary>
    /// Gets what friends of somebody wait for, without what they keep to themselves.
    /// </summary>
    private async Task<IReadOnlySet<Guid>> GetVisibleAsync(Guid userId, IReadOnlyList<MediaRequest> all)
    {
        var friends = _friends.GetFriendIds(userId);
        var shown = all.Where(i => friends.Contains(i.UserId) && !i.IsHidden && GetState(i) is MediaRequestState.Waiting or MediaRequestState.OnItsWay).ToList();
        if (shown.Count == 0)
        {
            return new HashSet<Guid>();
        }

        HashSet<(Guid UserId, Guid ItemId)> hidden;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            hidden = (await context.HiddenTitles.AsNoTracking().ToListAsync().ConfigureAwait(false)).Select(i => (i.UserId, i.ItemId)).ToHashSet();
        }

        return shown.Where(i => i.ItemId is not { } itemId || !hidden.Contains((i.UserId, itemId))).Select(i => i.Id).ToHashSet();
    }

    private async Task<Wishes> ReadWishesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var all = await ReadAsync(all => all.Where(i => i.DateDeclined == null || i.UserId.Equals(userId))).ConfigureAwait(false);
        var visible = await GetVisibleAsync(userId, all).ConfigureAwait(false);
        var names = all.Select(i => i.UserId).Distinct().ToDictionary(i => i, i => _userManager.GetUserById(i)?.Username ?? string.Empty);
        return new Wishes(userId, IsAdministrator(userId), all, visible, names, GetWaitingProblem, await GetProgressAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets why a request waits, apart from the answer of an administrator. Once that is needed, room alone does not start it.
    /// </summary>
    private MediaRequestProblem GetWaitingProblem(MediaRequest request)
        => GetState(request) != MediaRequestState.Waiting || (Options.NeedsApproval && !IsAdministrator(request.UserId)) ? MediaRequestProblem.None : request.Problem;

    // Those who may see what somebody asks for
    private IEnumerable<Guid> GetWatchers(Guid userId) => GetAdministrators().Concat(_friends.GetFriendIds(userId)).Append(userId).Distinct();

    private bool IsAdministrator(Guid userId) => _userManager.GetUserById(userId)?.HasPermission(PermissionKind.IsAdministrator) == true;

    private bool IsAllowed(Guid userId, MediaRequest request) => request.UserId.Equals(userId) || IsAdministrator(userId);

    private IEnumerable<Guid> GetAdministrators()
        => _userManager.GetUsers().Where(i => i.HasPermission(PermissionKind.IsAdministrator)).Select(i => i.Id);

    private async Task<MediaRequest?> FindAsync(Guid requestId)
        => (await ReadAsync(all => all.Where(i => i.Id.Equals(requestId))).ConfigureAwait(false)).FirstOrDefault();

    private async Task<IReadOnlyList<MediaRequest>> ReadAsync(Func<IQueryable<MediaRequest>, IQueryable<MediaRequest>> filter)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await filter(context.MediaRequests.AsNoTracking()).OrderByDescending(i => i.DateAsked).ToListAsync().ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), MediaDownload>> ReadDownloadsAsync()
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.MediaDownloads.AsNoTracking().ToDictionaryAsync(i => (i.Kind, i.ExternalId)).ConfigureAwait(false);
        }
    }

    private async Task ChangeAsync(Func<JellyfinDbContext, Task> change)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                await change(context).ConfigureAwait(false);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private Task UpdateAsync(Guid requestId, Action<MediaRequest> update)
        => ChangeAsync(async context =>
        {
            if (await context.MediaRequests.FirstOrDefaultAsync(i => i.Id.Equals(requestId), CancellationToken.None).ConfigureAwait(false) is { } request)
            {
                update(request);
            }
        });

    /// <summary>
    /// All news go through here.
    /// </summary>
    private Task TellAsync(
        MediaRequestNews news,
        MediaRequest request,
        IEnumerable<Guid> userIds,
        string? askedBy = null,
        string? reason = null,
        MediaRequestProblem problem = MediaRequestProblem.None,
        Guid? itemId = null,
        int? here = null,
        int? wanted = null,
        MediaQuality? quality = null)
    {
        var people = userIds.Distinct().ToList();
        return people.Count == 0 ? Task.CompletedTask : _eventManager.PublishAsync(new MediaRequestNewsEventArgs
        {
            News = news,
            UserIds = people,
            Kind = request.Kind,
            ExternalId = request.ExternalId,
            Title = request.Title,
            PosterUrl = request.PosterUrl,
            ItemId = itemId,
            AskedBy = askedBy,
            Reason = reason,
            Problem = problem,
            EpisodesHere = here,
            EpisodesWanted = wanted,
            Quality = quality
        });
    }

    /// <summary>
    /// Has open pages read the requests again. This is no news.
    /// </summary>
    private Task RefreshAsync(IEnumerable<Guid> userIds)
        => _sessionManager.SendMessageToUserSessions(userIds.Distinct().ToList(), SessionMessageType.Social, new SocialUpdate(SocialPart.Requests), CancellationToken.None);

    /// <summary>
    /// What Radarr or Sonarr and the library have of a title.
    /// </summary>
    private sealed record TitleNow(KnownMedia? Known, IReadOnlySet<(int Season, int Number)> Library)
    {
        public (int Here, int Wanted, int Files) Count(MediaRequest request)
        {
            var wanted = Known?.GetWanted(SeasonNumbers.Parse(request.SeasonNumbers), request.WantsNewEpisodes) ?? [];
            return (wanted.Count(i => Library.Contains((i.Season, i.Number))), wanted.Count, wanted.Count(i => i.HasFile));
        }

        // Counts the episodes of those seasons that are here from the first to the last one
        public int CountInWholeSeasons(MediaRequest request)
            => (Known?.GetWanted(SeasonNumbers.Parse(request.SeasonNumbers), request.WantsNewEpisodes) ?? [])
                .GroupBy(i => i.Season)
                .Where(season => season.All(i => Library.Contains((i.Season, i.Number))))
                .Sum(season => season.Count());
    }
}
