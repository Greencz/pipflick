using System;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Session;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Session;

public sealed class PlaybackHistoryRecorderTests : SqliteDbTestFixture
{
    private readonly User _user = new("anna", "provider", "provider");
    private readonly Movie _film = new() { Id = Guid.NewGuid(), Name = "Charade" };
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Clock _clock = new();

    [Fact]
    public async Task Watching_WithAPauseAndASilence_CountsOnlyWhatPlayed()
    {
        var recorder = await StartAsync();

        Report(0, false);
        Report(50, false);
        Report(50, true); // Paused from here
        Report(50, false);
        Report(50, false);
        Report(600, false); // Nothing heard for ten minutes
        Report(20, false);
        await recorder.StopAsync(CancellationToken.None);

        using var context = CreateDbContext();
        var entry = Assert.Single(context.PlaybackHistory);
        Assert.Equal(TimeSpan.FromSeconds(50 + 50 + 50 + 20), TimeSpan.FromTicks(entry.PlayedTicks));
        Assert.Equal(_user.Id, entry.UserId);
        Assert.Equal("Charade", entry.Title);
        Assert.Equal(_group, entry.GroupId);
    }

    [Fact]
    public async Task Watching_ForAMoment_IsNotRecorded()
    {
        var recorder = await StartAsync();
        Report(0, false);
        Report(30, false);
        await recorder.StopAsync(CancellationToken.None);

        using var context = CreateDbContext();
        Assert.Empty(context.PlaybackHistory);
    }

    private async Task<PlaybackHistoryRecorder> StartAsync()
    {
        using (var context = CreateDbContext())
        {
            context.Users.Add(_user);
            await context.SaveChangesAsync();
        }

        var syncPlay = new Mock<ISyncPlayManager>();
        syncPlay.Setup(m => m.GetWatchGroupId("session")).Returns(_group);
        var recorder = new PlaybackHistoryRecorder(_sessions.Object, syncPlay.Object, CreateDbContextFactory(), _clock, NullLogger<PlaybackHistoryRecorder>.Instance);
        await recorder.StartAsync(CancellationToken.None);
        return recorder;
    }

    private void Report(int secondsLater, bool isPaused)
    {
        _clock.Now += TimeSpan.FromSeconds(secondsLater);
        _sessions.Raise(m => m.PlaybackProgress += null, _sessions.Object, new PlaybackProgressEventArgs
        {
            Item = _film,
            IsPaused = isPaused,
            Session = new SessionInfo(_sessions.Object, NullLogger.Instance) { Id = "session", UserId = _user.Id }
        });
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
