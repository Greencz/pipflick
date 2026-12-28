using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using MediaBrowser.Model.Requests;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Films and series people asked for.
/// </summary>
public sealed class MediaRequests : BackgroundService, IMediaRequests
{
    private static readonly TimeSpan _lookEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _pointOutEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan _progressAge = TimeSpan.FromSeconds(8);

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<MediaRequestKind, (DateTime Date, IReadOnlyDictionary<int, int> Progress)> _progress = new();
    private readonly Dictionary<(MediaRequestKind Kind, int ExternalId), DateTime> _pointedOut = [];
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IUserManager _userManager;
    private readonly ISessionManager _sessionManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly ILogger<MediaRequests> _logger;
    private readonly MediaDownloader _downloader;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaRequests"/> class.
    /// </summary>
    /// <param name="dbProvider">The database.</param>
    /// <param name="apps">Radarr and Sonarr.</param>
    /// <param name="userManager">The users.</param>
    /// <param name="sessionManager">The sessions, to tell people about news.</param>
    /// <param name="libraryManager">The library.</param>
    /// <param name="libraryMonitor">Is told about new folders.</param>
    /// <param name="logger">The logger.</param>
    public MediaRequests(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IConnectedApps apps,
        IUserManager userManager,
        ISessionManager sessionManager,
        ILibraryManager libraryManager,
        ILibraryMonitor libraryMonitor,
        ILogger<MediaRequests> logger)
    {
        _dbProvider = dbProvider;
        _userManager = userManager;
        _sessionManager = sessionManager;
        _libraryManager = libraryManager;
        _libraryMonitor = libraryMonitor;
        _logger = logger;
        _downloader = new MediaDownloader(apps);
    }

    private bool IsAvailable => _downloader.IsSet(MediaRequestKind.Movie) || _downloader.IsSet(MediaRequestKind.Series);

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

        var isAdministrator = IsAdministrator(userId);
        var requests = await ReadAsync(all => all).ConfigureAwait(false);
        var progress = await GetProgressAsync(cancellationToken).ConfigureAwait(false);
        var items = parts
            .SelectMany(i => (i ?? []).Except(FindInLibrary(i ?? []).Keys).Select((media, place) => (Media: media, Place: IsMatch(media.Title, term) ? -1 : place)))
            .OrderBy(i => i.Place)
            .ThenByDescending(i => i.Media.Votes)
            .Select(i => ToDto(i.Media))
            .ToList();
        return new MediaSearchDto(items, true, parts.Any(i => i is null));

        MediaSearchItemDto ToDto(FoundMedia media)
        {
            var same = requests.Where(i => i.Kind == media.Kind && i.ExternalId == media.ExternalId).ToList();
            var mine = same.FirstOrDefault(i => i.UserId.Equals(userId));
            var state = MediaRequestState.None;
            if (media.IsOnItsWay || same.Any(i => i.DateApproved is not null))
            {
                state = MediaRequestState.OnItsWay;
            }
            else if (mine is not null && !isAdministrator)
            {
                state = GetState(mine);
            }

            return new MediaSearchItemDto(
                media.Kind,
                media.ExternalId,
                media.Title,
                media.Year,
                media.Overview,
                media.PosterUrl,
                media.SeasonCount,
                state,
                state == MediaRequestState.OnItsWay && progress[media.Kind].TryGetValue(media.ExternalId, out var percent) ? percent : null);
        }
    }

    /// <inheritdoc />
    public async Task<MediaRequestsDto> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var requests = await ReadAsync(all => IsAdministrator(userId) ? all : all.Where(i => i.UserId.Equals(userId))).ConfigureAwait(false);
        IReadOnlyDictionary<MediaRequestKind, IReadOnlyDictionary<int, int>>? progress = null;
        if (requests.Any(i => GetState(i) == MediaRequestState.OnItsWay))
        {
            progress = await GetProgressAsync(cancellationToken).ConfigureAwait(false);
        }

        return new MediaRequestsDto(IsAvailable, requests.Select(i =>
        {
            var state = GetState(i);
            return new MediaRequestDto(
                i.Id,
                i.UserId,
                _userManager.GetUserById(i.UserId)?.Username ?? string.Empty,
                i.Kind,
                i.ExternalId,
                i.Title,
                i.Year,
                i.PosterUrl,
                i.Seasons,
                state,
                state == MediaRequestState.OnItsWay && progress is not null && progress[i.Kind].TryGetValue(i.ExternalId, out var percent) ? percent : null,
                i.ItemId is { } itemId && _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null ? itemId : null,
                i.IsNews,
                i.DateAsked);
        }).ToList());
    }

    /// <inheritdoc />
    public async Task<bool> AskAsync(Guid userId, MediaRequestKind kind, int externalId, MediaRequestSeasons seasons, CancellationToken cancellationToken)
    {
        // The title comes from the app and not from the client, so nobody can ask for something under another name
        if (await _downloader.FindAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is not { } media)
        {
            return false;
        }

        MediaRequest? request = null;
        await ChangeAsync(async context =>
        {
            request = await context.MediaRequests.FirstOrDefaultAsync(i => i.UserId.Equals(userId) && i.Kind == kind && i.ExternalId == externalId, CancellationToken.None).ConfigureAwait(false);
            if (request is null)
            {
                request = new MediaRequest { Id = Guid.NewGuid(), UserId = userId, Kind = kind, ExternalId = externalId, Title = media.Title };
                context.MediaRequests.Add(request);
            }
            else if (GetState(request) is MediaRequestState.Waiting or MediaRequestState.OnItsWay)
            {
                return;
            }

            request.Title = media.Title;
            request.Year = media.Year;
            request.PosterUrl = media.PosterUrl;
            request.Seasons = kind == MediaRequestKind.Series ? seasons : MediaRequestSeasons.All;
            request.DateAsked = DateTime.UtcNow;
            request.DateApproved = null;
            request.DateDeclined = null;
            request.DateArrived = null;
            request.ItemId = null;
            request.IsNews = false;
        }).ConfigureAwait(false);

        if (IsAdministrator(userId))
        {
            try
            {
                return await ApproveAsync(request!.Id, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Nobody has to answer this one, so it would only wait forever
                await RemoveAsync(userId, request!.Id).ConfigureAwait(false);
                throw;
            }
        }

        await NotifyAsync([userId], new SocialUpdate(SocialPart.Requests)).ConfigureAwait(false);
        await NotifyAsync(GetAdministrators(), new SocialUpdate(SocialPart.Requests, _userManager.GetUserById(userId)?.Username, media.Title, MediaRequestState.Waiting)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> ApproveAsync(Guid requestId, CancellationToken cancellationToken)
    {
        if ((await ReadAsync(all => all.Where(i => i.Id.Equals(requestId))).ConfigureAwait(false)).FirstOrDefault() is not { } request)
        {
            return false;
        }

        if (GetState(request) is MediaRequestState.OnItsWay or MediaRequestState.Arrived)
        {
            return true;
        }

        await _downloader.GetAsync(request.Kind, request.ExternalId, request.Seasons, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("{Title} was asked for and approved", request.Title);

        // Others who asked for the same as much or less of it get it too
        List<Guid> told = [];
        await ChangeAsync(async context =>
        {
            var same = await context.MediaRequests
                .Where(i => i.Kind == request.Kind && i.ExternalId == request.ExternalId && i.DateApproved == null)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            foreach (var other in same.Where(i => i.Id.Equals(requestId) || request.Seasons == MediaRequestSeasons.All || i.Seasons == request.Seasons))
            {
                other.DateApproved = DateTime.UtcNow;
                other.DateDeclined = null;
                other.IsNews = !IsAdministrator(other.UserId);
                told.Add(other.UserId);
            }
        }).ConfigureAwait(false);

        await NotifyAsync(told.Where(i => !IsAdministrator(i)), new SocialUpdate(SocialPart.Requests, null, request.Title, MediaRequestState.OnItsWay)).ConfigureAwait(false);
        await NotifyAsync(GetAdministrators(), new SocialUpdate(SocialPart.Requests)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> DeclineAsync(Guid requestId)
    {
        MediaRequest? declined = null;
        await ChangeAsync(async context =>
        {
            var request = await context.MediaRequests.FirstOrDefaultAsync(i => i.Id.Equals(requestId), CancellationToken.None).ConfigureAwait(false);
            if (request is null || GetState(request) != MediaRequestState.Waiting)
            {
                return;
            }

            request.DateDeclined = DateTime.UtcNow;
            request.IsNews = true;
            declined = request;
        }).ConfigureAwait(false);
        if (declined is null)
        {
            return false;
        }

        await NotifyAsync([declined.UserId], new SocialUpdate(SocialPart.Requests, null, declined.Title, MediaRequestState.Declined)).ConfigureAwait(false);
        await NotifyAsync(GetAdministrators(), new SocialUpdate(SocialPart.Requests)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(Guid userId, Guid requestId)
    {
        MediaRequest? removed = null;
        await ChangeAsync(async context =>
        {
            removed = await context.MediaRequests.FirstOrDefaultAsync(i => i.Id.Equals(requestId), CancellationToken.None).ConfigureAwait(false);
            if (removed is not null && !removed.UserId.Equals(userId) && !IsAdministrator(userId))
            {
                removed = null;
            }

            if (removed is not null)
            {
                context.MediaRequests.Remove(removed);
            }
        }).ConfigureAwait(false);
        if (removed is null)
        {
            return false;
        }

        await NotifyAsync(GetAdministrators().Append(removed.UserId), new SocialUpdate(SocialPart.Requests)).ConfigureAwait(false);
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
            await NotifyAsync([userId], new SocialUpdate(SocialPart.Requests)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _writeLock.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Looks whether something that was on its way is in the library now.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task LookForArrivalsAsync(CancellationToken cancellationToken)
    {
        var coming = await ReadAsync(all => all.Where(i => i.DateApproved != null && i.DateArrived == null)).ConfigureAwait(false);
        if (coming.Count == 0)
        {
            return;
        }

        foreach (var same in coming.GroupBy(i => (i.Kind, i.ExternalId)))
        {
            var (kind, externalId) = same.Key;
            var media = new FoundMedia(kind, externalId, string.Empty, null, null, null, 0, true, 0, new Dictionary<string, string>
            {
                [(kind == MediaRequestKind.Movie ? MetadataProvider.Tmdb : MetadataProvider.Tvdb).ToString()] = externalId.ToString(CultureInfo.InvariantCulture)
            });
            if (!FindInLibrary([media]).TryGetValue(media, out var item))
            {
                await PointOutAsync(kind, externalId, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var ids = same.Select(i => i.Id).ToList();
            await ChangeAsync(async context =>
            {
                foreach (var request in await context.MediaRequests.Where(i => ids.Contains(i.Id)).ToListAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    request.DateArrived = DateTime.UtcNow;
                    request.ItemId = item.Id;
                    request.IsNews = true;
                }
            }).ConfigureAwait(false);
            await NotifyAsync(same.Select(i => i.UserId), new SocialUpdate(SocialPart.Requests, null, same.First().Title, MediaRequestState.Arrived)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_lookEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await LookForArrivalsAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Could not look for what people asked for");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server stops
        }
    }

    private static MediaRequestState GetState(MediaRequest request)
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

    private static bool IsMatch(string title, string term)
        => CultureInfo.InvariantCulture.CompareInfo.Compare(title, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols) == 0;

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

    private Dictionary<FoundMedia, BaseItem> FindInLibrary(IReadOnlyList<FoundMedia> found)
    {
        var result = new Dictionary<FoundMedia, BaseItem>();
        if (found.Count == 0)
        {
            return result;
        }

        var ids = found
            .SelectMany(i => i.ProviderIds)
            .GroupBy(i => i.Key, i => i.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(i => i.Key, i => i.Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [found[0].Kind == MediaRequestKind.Movie ? BaseItemKind.Movie : BaseItemKind.Series],
            HasAnyProviderIds = ids,
            Recursive = true,
            DtoOptions = new DtoOptions(false) { Fields = [ItemFields.ProviderIds] }
        });
        foreach (var media in found)
        {
            var item = items.FirstOrDefault(i => media.ProviderIds.Any(id => string.Equals(i.GetProviderId(id.Key), id.Value, StringComparison.OrdinalIgnoreCase)));
            if (item is not null)
            {
                result[media] = item;
            }
        }

        return result;
    }

    /// <summary>
    /// The library notices new files by itself on most systems, but not on every network drive. So it is told.
    /// </summary>
    private async Task PointOutAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        if (!_downloader.IsSet(kind) || (_pointedOut.TryGetValue((kind, externalId), out var last) && DateTime.UtcNow - last < _pointOutEvery))
        {
            return;
        }

        string? folder;
        try
        {
            folder = await _downloader.GetFinishedFolderAsync(kind, externalId, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogDebug("{App} did not answer: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
            return;
        }

        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        _pointedOut[(kind, externalId)] = DateTime.UtcNow;

        // In containers the same folder often has another address, only its name stays the same
        var name = folder.TrimEnd('/', '\\').Split('/', '\\')[^1];
        var type = kind == MediaRequestKind.Movie ? CollectionTypeOptions.movies : CollectionTypeOptions.tvshows;
        var path = _libraryManager.GetVirtualFolders()
            .Where(i => i.CollectionType is null || i.CollectionType == type || i.CollectionType == CollectionTypeOptions.mixed)
            .SelectMany(i => i.Locations)
            .Select(i => Path.Combine(i, name))
            .Prepend(folder)
            .FirstOrDefault(Directory.Exists);
        if (path is null)
        {
            _logger.LogWarning("{App} finished {Folder}, but no library has a folder of that name. Do both look at the same files?", MediaDownloader.AppFor(kind), folder);
            return;
        }

        _libraryMonitor.ReportFileSystemChanged(path);
    }

    private async Task<IReadOnlyDictionary<MediaRequestKind, IReadOnlyDictionary<int, int>>> GetProgressAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<MediaRequestKind, IReadOnlyDictionary<int, int>>();
        foreach (var kind in Enum.GetValues<MediaRequestKind>())
        {
            if (!_progress.TryGetValue(kind, out var known) || DateTime.UtcNow - known.Date > _progressAge)
            {
                known = (DateTime.UtcNow, new Dictionary<int, int>());
                try
                {
                    if (_downloader.IsSet(kind))
                    {
                        known.Progress = await _downloader.GetProgressAsync(kind, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (ConnectedAppException ex)
                {
                    _logger.LogDebug("{App} did not say how far it is: {Problem}", MediaDownloader.AppFor(kind), ex.Message);
                }

                _progress[kind] = known;
            }

            result[kind] = known.Progress;
        }

        return result;
    }

    private bool IsAdministrator(Guid userId) => _userManager.GetUserById(userId)?.HasPermission(PermissionKind.IsAdministrator) == true;

    private IEnumerable<Guid> GetAdministrators()
        => _userManager.GetUsers().Where(i => i.HasPermission(PermissionKind.IsAdministrator)).Select(i => i.Id);

    private async Task<IReadOnlyList<MediaRequest>> ReadAsync(Func<IQueryable<MediaRequest>, IQueryable<MediaRequest>> filter)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await filter(context.MediaRequests.AsNoTracking()).OrderByDescending(i => i.DateAsked).ToListAsync().ConfigureAwait(false);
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

    private Task NotifyAsync(IEnumerable<Guid> userIds, SocialUpdate update)
        => _sessionManager.SendMessageToUserSessions(userIds.Distinct().ToList(), SessionMessageType.Social, update, CancellationToken.None);
}
