using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

/// <summary>
/// What pointed at a film leads to its new file, whichever of the two the library notices first.
/// </summary>
public sealed class ReplacedItemsTests : SqliteDbTestFixture
{
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<ISavedLists> _lists = new();
    private readonly Mock<ISyncPlayManager> _groups = new();
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly List<BaseItem> _here = [];
    private readonly ReplacedItems _replaced;

    public ReplacedItemsTests()
    {
        _library.Setup(m => m.GetItemList(It.IsAny<InternalItemsQuery>())).Returns(() => _here.ToList());
        _library.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns((Guid id) => _here.FirstOrDefault(i => i.Id.Equals(id)));
        _sessions.Setup(m => m.Sessions).Returns([]);
        _replaced = new ReplacedItems(_library.Object, _lists.Object, _groups.Object, _sessions.Object, CreateDbContextFactory(), TimeProvider.System, NullLogger<ReplacedItems>.Instance);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Film_TakesEverythingAlong(bool isNewFirst)
    {
        var (old, better) = (Film("19"), Film("19"));
        Guid group = Guid.NewGuid(), other = Guid.NewGuid();
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(_anna, _ben);
            context.HiddenTitles.AddRange(
                new HiddenTitle { UserId = _anna.Id, ItemId = old.Id },
                new HiddenTitle { UserId = _ben.Id, ItemId = old.Id },
                new HiddenTitle { UserId = _ben.Id, ItemId = better.Id });
            context.MediaRequests.Add(new MediaRequest { Id = Guid.NewGuid(), UserId = _anna.Id, Kind = MediaRequestKind.Movie, ExternalId = 19, Title = "Metropolis", ItemId = old.Id });
            context.PlaybackHistory.Add(new PlaybackHistory { Id = Guid.NewGuid(), UserId = _anna.Id, ItemId = old.Id, Title = "Metropolis" });
            context.WatchGroups.Add(new WatchGroup { Id = group, Queue = [other, old.Id] });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        if (isNewFirst)
        {
            Add(better);
            Remove(old);
        }
        else
        {
            Remove(old);
            await _replaced.WorkAsync();
            Assert.Equal((true, null), _replaced.Find(old.Id));
            Add(Film("20"));
            Add(better);
        }

        await _replaced.WorkAsync();

        Assert.Equal((true, better), _replaced.Find(old.Id));
        Assert.Equal((false, null), _replaced.Find(better.Id));
        _groups.Verify(m => m.ReplaceItem(old.Id, better.Id), Times.Once);
        _lists.Verify(m => m.ReplaceItemAsync(old.Id, better.Id), Times.Once);
        _sessions.Verify(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.LibraryChanged, It.Is<LibraryUpdateInfo>(i => i.ItemsRemoved.Single() == old.Id.ToString("N")), It.IsAny<System.Threading.CancellationToken>()), Times.Once);
        using var after = CreateDbContext();
        Assert.Equal(new[] { _anna.Id, _ben.Id }.Order(), after.HiddenTitles.Where(i => i.ItemId.Equals(better.Id)).Select(i => i.UserId).ToList().Order());
        Assert.Equal(2, after.HiddenTitles.Count());
        Assert.Equal(better.Id, after.MediaRequests.Single().ItemId);
        Assert.Equal(better.Id, after.PlaybackHistory.Single().ItemId);
        Assert.Equal([other, better.Id], after.WatchGroups.Single().Queue);
    }

    [Fact]
    public async Task Film_ReplacedTwice_LeadsToTheLastOne()
    {
        var films = new[] { Film("19"), Film("19"), Film("19") };
        foreach (var film in films.Skip(1))
        {
            var before = films[Array.IndexOf(films, film) - 1];
            Remove(before);
            Add(film);
            await _replaced.WorkAsync();
        }

        Assert.Equal((true, films[2]), _replaced.Find(films[0].Id));

        // The first file is back
        Remove(films[2]);
        Add(films[0]);
        await _replaced.WorkAsync();
        Assert.Equal((false, null), _replaced.Find(films[0].Id));
        Assert.Equal((true, films[0]), _replaced.Find(films[1].Id));
    }

    [Fact]
    public async Task Episode_IsKnownByItsNumber()
    {
        var series = Guid.NewGuid();
        Episode old = Part(series, 2), next = Part(series, 3), better = Part(series, 2);
        Remove(old);
        Add(next);
        Add(better);
        await _replaced.WorkAsync();
        Assert.Equal((true, better), _replaced.Find(old.Id));
    }

    protected override void Dispose(bool disposing)
    {
        _replaced.Dispose();
        base.Dispose(disposing);
    }

    private static Movie Film(string number)
    {
        var film = new Movie { Id = Guid.NewGuid() };
        film.SetProviderId(MetadataProvider.Tmdb, number);
        return film;
    }

    private static Episode Part(Guid series, int number) => new() { Id = Guid.NewGuid(), SeriesId = series, ParentIndexNumber = 1, IndexNumber = number };

    private void Add(BaseItem item)
    {
        _here.Add(item);
        _library.Raise(m => m.ItemAdded += null, _library.Object, new ItemChangeEventArgs { Item = item });
    }

    private void Remove(BaseItem item)
    {
        _here.Remove(item);
        _library.Raise(m => m.ItemRemoved += null, _library.Object, new ItemChangeEventArgs { Item = item });
    }
}
