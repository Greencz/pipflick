using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Notifications;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

public sealed class NotificationCenterTests : PushTestBase
{
    private static readonly Guid _group = Guid.NewGuid();

    private readonly Mock<ISessionManager> _sessions = new();
    private readonly List<(Guid UserId, NotificationUpdate Update)> _told = [];
    private readonly PushOutbox _outbox;
    private readonly NotificationCenter _center;

    public NotificationCenterTests()
    {
        _sessions.Setup(m => m.Sessions).Returns([]);
        _sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.Notifications, It.IsAny<NotificationUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> to, SessionMessageType _, NotificationUpdate update, CancellationToken _) => _told.AddRange(to.Select(i => (i, update))))
            .Returns(Task.CompletedTask);
        _outbox = new PushOutbox(CreateDbContextFactory(), Users.Object, Devices.Object, Sender.Object, Clock, NullLogger<PushOutbox>.Instance);
        _center = new NotificationCenter(CreateDbContextFactory(), Users.Object, _sessions.Object, _outbox, Clock, NullLogger<NotificationCenter>.Instance);
    }

    [Fact]
    public async Task Add_ReachesThoseItIsFor_ButNotWhoDidIt()
    {
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Anna, Ben));
        var found = Assert.Single((await _center.GetAsync(Ben.Id)).Items);
        Assert.Equal("anna", found.Who);
        Assert.Equal("Charade", found.Details.Title);
        Assert.False(found.IsRead);
        Assert.Empty((await _center.GetAsync(Anna.Id)).Items);
        Assert.Empty((await _center.GetAsync(Carl.Id)).Items);

        var (userId, update) = Assert.Single(_told);
        Assert.Equal(Ben.Id, userId);
        Assert.Equal(1, update.UnreadCount);
        Assert.Equal(found.Id, update.Added!.Id);
    }

    [Fact]
    public async Task Add_LeavesOutDisabledPeople_AndAdministratorNewsForFriends()
    {
        Carl.SetPermission(PermissionKind.IsDisabled, true);
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben, Carl));
        await Add(Draft(NotificationEvent.RequestStarted, Carl, Anna, Ben) with { Topic = "asked:1" });
        Assert.Empty((await _center.GetAsync(Carl.Id)).Items);
        Assert.Equal(NotificationEvent.FriendAsked, Assert.Single((await _center.GetAsync(Ben.Id)).Items).Event);
        Assert.Equal(NotificationEvent.RequestStarted, Assert.Single((await _center.GetAsync(Anna.Id)).Items).Event);
    }

    [Fact]
    public async Task Others_CanNeitherReadNorMark()
    {
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben));
        var id = (await _center.GetAsync(Ben.Id)).Items[0].Id;

        Assert.Null(await _center.GetOneAsync(Carl.Id, id));
        await _center.MarkReadAsync(Carl.Id, [id]);
        await _center.MarkReadAsync(Carl.Id, null);
        await _center.MarkReadAsync(Anna.Id, [id]);
        Assert.Equal(1, (await _center.GetAsync(Ben.Id)).UnreadCount);
        Assert.False((await _center.GetOneAsync(Ben.Id, id))!.IsRead);

        await _center.MarkReadAsync(Ben.Id, [id]);
        Assert.Equal(0, (await _center.GetAsync(Ben.Id)).UnreadCount);
        Assert.Equal((Ben.Id, new NotificationUpdate(0)), _told[^1]);
        Assert.True((await _center.GetOneAsync(Ben.Id, id))!.IsRead);
    }

    [Fact]
    public async Task SameTopic_TakesThePlaceOfWhatIsUnread_AndAddsUp()
    {
        for (var i = 1; i <= 3; i++)
        {
            await Add(Draft(NotificationEvent.ChatMessage, Anna, Ben) with { AddsUp = true, Details = new() { Text = "message " + i } });
        }

        var chat = Assert.Single((await _center.GetAsync(Ben.Id)).Items);
        Assert.Equal(3, chat.Details.Count);
        Assert.Equal("message 3", chat.Details.Text);

        await _center.MarkReadAsync(Ben.Id, null);
        await Add(Draft(NotificationEvent.ChatMessage, Anna, Ben) with { AddsUp = true });
        var all = await _center.GetAsync(Ben.Id);
        Assert.Equal([1, 3], all.Items.Select(i => i.Details.Count));
        Assert.Equal(1, all.UnreadCount);
    }

    [Fact]
    public async Task Pages_GoBackInTime()
    {
        for (var i = 0; i < 5; i++)
        {
            await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "friend:" + i });
        }

        var first = await _center.GetAsync(Ben.Id, null, 3);
        var second = await _center.GetAsync(Ben.Id, first.Items[^1].Id, 3);
        Assert.True(first.HasMore);
        Assert.False(second.HasMore);
        Assert.Equal(5, first.UnreadCount);
        Assert.Equal(5, first.Items.Concat(second.Items).Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public async Task OldOnes_AreTidiedUp()
    {
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "read" });
        await _center.MarkReadAsync(Ben.Id, null);
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "unread" });
        Clock.Advance(TimeSpan.FromDays(31));
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "later" });
        Assert.Equal(2, (await _center.GetAsync(Ben.Id)).Items.Count);
        Clock.Advance(TimeSpan.FromDays(60));
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "latest" });
        Assert.Equal(2, (await _center.GetAsync(Ben.Id)).Items.Count);

        for (var i = 0; i < NotificationCenter.MaxKept + 5; i++)
        {
            _center.Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "many" + i });
        }

        await _center.CatchUpAsync();
        Assert.Equal(NotificationCenter.MaxKept, (await _center.GetAsync(Ben.Id)).UnreadCount);
    }

    [Fact]
    public async Task Withdraw_MarksOrForgets()
    {
        await Add(Draft(NotificationEvent.GroupInvited, Anna, Ben, Carl));
        _center.Withdraw(NotificationTopics.Group(_group), [Ben.Id]);
        await _center.CatchUpAsync();
        Assert.True(Assert.Single((await _center.GetAsync(Ben.Id)).Items).IsRead);
        Assert.Equal(1, (await _center.GetAsync(Carl.Id)).UnreadCount);

        _center.Withdraw(NotificationTopics.Group(_group), null, true);
        await _center.CatchUpAsync();
        Assert.Empty((await _center.GetAsync(Carl.Id)).Items);
    }

    [Fact]
    public async Task Settings_DecideWhereItGoes()
    {
        await AddPhone(Ben);
        await _center.SaveSettingsAsync(Ben.Id, new()
        {
            Choices = [new(NotificationKind.Friend, false, true), new(NotificationKind.Group, true, false), new(NotificationKind.List, false, false)]
        });

        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben) with { Topic = "friend" });
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben));
        await Add(Draft(NotificationEvent.ListAdded, Anna, Ben) with { Topic = "list" });
        await _outbox.SendDueAsync();

        var bell = await _center.GetAsync(Ben.Id);
        Assert.Equal(NotificationEvent.GroupStarted, Assert.Single(bell.Items).Event);
        Assert.Equal(1, bell.UnreadCount);
        var sent = Assert.Single(Sent);
        Assert.Equal(NotificationEvent.FriendAsked, sent.Payload.Notification!.Event);

        // It is not at the bell, but the message on the phone still has to lead somewhere
        Assert.NotNull(await _center.GetOneAsync(Ben.Id, sent.Payload.Notification.Id));
        Assert.False((await _center.GetSettingsAsync(Ben.Id)).Choices.Single(i => i.Kind == NotificationKind.Friend).Bell);
        Assert.True((await _center.GetSettingsAsync(Carl.Id)).Choices.Single(i => i.Kind == NotificationKind.Friend).Bell);
        Assert.Contains((await _center.GetSettingsAsync(Anna.Id)).Choices, i => i.Kind == NotificationKind.AdminDisk);
    }

    [Fact]
    public async Task Devices_GetNoSecretsInTheMessage()
    {
        await AddPhone(Ben);
        await _center.SaveSettingsAsync(Ben.Id, new() { Choices = [new(NotificationKind.Chat, true, true)] });
        await Add(Draft(NotificationEvent.RequestDeclined, null, Ben) with { Topic = "request", Details = new() { Title = "Charade", Reason = "Too big" } });
        await Add(Draft(NotificationEvent.ChatMessage, Anna, Ben) with { Details = new() { Text = "hello" } });
        await _outbox.SendDueAsync();
        Assert.Equal(2, Sent.Count);
        Assert.All(Sent, i => Assert.Null(i.Payload.Notification!.Details.Reason));
        Assert.All(Sent, i => Assert.Null(i.Payload.Notification!.Details.Text));
        Assert.Equal("Too big", (await _center.GetAsync(Ben.Id)).Items[1].Details.Reason);

        Clock.Advance(PushOutbox.ChatPause);
        await _center.SaveSettingsAsync(Ben.Id, new() { Choices = [new(NotificationKind.Chat, true, true)], ShowsChatText = true });
        await Add(Draft(NotificationEvent.ChatMessage, Anna, Ben) with { Details = new() { Text = "hello" } });
        await _outbox.SendDueAsync();
        Assert.Equal("hello", Sent[^1].Payload.Notification!.Details.Text);
    }

    [Fact]
    public async Task QuietHours_CountOnEachDevice()
    {
        await AddPhone(Ben, zone: "Asia/Tokyo");
        await PushDevices.RegisterAsync(Ben.Id, Registration("desk-ben", zone: "Europe/Prague"));

        // Three in the afternoon in Prague, eleven at night in Tokyo
        Clock.Advance(TimeSpan.FromHours(2));
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben));
        await _outbox.SendDueAsync();
        Assert.Equal("desk-ben", Assert.Single(Sent).Device.DeviceId);

        await _center.SaveSettingsAsync(Ben.Id, new() { GroupsMayDisturb = true });
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben));
        await Add(Draft(NotificationEvent.FriendAccepted, Anna, Ben) with { Topic = "friend" });
        await _outbox.SendDueAsync();
        Assert.Equal(["desk-ben", "desk-ben", "desk-ben", "phone-ben"], Sent.Select(i => i.Device.DeviceId).Order());
        Assert.Equal(2, (await _center.GetAsync(Ben.Id)).UnreadCount);
    }

    [Fact]
    public async Task QuietHours_LetThroughWhatSomebodySaidYesTo()
    {
        await AddPhone(Ben, zone: "Asia/Tokyo");
        Clock.Advance(TimeSpan.FromHours(2));
        var reminder = Draft(NotificationEvent.PlanSoon, Anna, Ben) with { Kind = NotificationKind.Plan };

        await Add(reminder);
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);

        await Add(reminder with { IsExpected = true });
        await _outbox.SendDueAsync();
        Assert.Equal(NotificationEvent.PlanSoon, Assert.Single(Sent).Payload.Notification!.Event);
    }

    [Fact]
    public async Task SignedOutDevice_GetsNothing()
    {
        await AddPhone(Ben);
        SignedOut.Add("phone-ben");
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben));
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);
    }

    [Fact]
    public async Task OpenApp_ThatShowedIt_KeepsThePhoneQuiet()
    {
        await AddPhone(Ben);
        OpenApp(Ben);
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben));
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);

        // Somebody else cannot keep it from him
        var id = _told[^1].Update.Added!.Id;
        _center.MarkShown(Carl.Id, [id]);
        _center.MarkShown(Ben.Id, [id]);
        Clock.Advance(PushOutbox.OpenAppPause);
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);
        Assert.Equal(1, (await _center.GetAsync(Ben.Id)).UnreadCount);
    }

    [Fact]
    public async Task OpenApp_InTheBackground_SaysNothing_SoItIsSent()
    {
        await AddPhone(Ben);
        OpenApp(Ben);
        await Add(Draft(NotificationEvent.FriendAsked, Anna, Ben));
        _center.MarkShown(Carl.Id, [_told[^1].Update.Added!.Id]);
        Clock.Advance(PushOutbox.OpenAppPause);
        await _outbox.SendDueAsync();
        Assert.Single(Sent);

        await Add(Draft(NotificationEvent.FriendAccepted, Anna, Ben) with { Topic = "other" });
        await _center.MarkReadAsync(Ben.Id, null);
        Clock.Advance(PushOutbox.OpenAppPause);
        await _outbox.SendDueAsync();
        Assert.Single(Sent);
    }

    [Fact]
    public async Task ManyChatMessages_BecomeOne()
    {
        await AddPhone(Ben);
        await _center.SaveSettingsAsync(Ben.Id, new() { Choices = [new(NotificationKind.Chat, true, true)] });
        for (var i = 0; i < 5; i++)
        {
            await Add(Draft(NotificationEvent.ChatMessage, Anna, Ben) with { AddsUp = true });
            await _outbox.SendDueAsync();
            Clock.Advance(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(1, Assert.Single(Sent).Payload.Notification!.Details.Count);
        Clock.Advance(PushOutbox.ChatPause);
        await _outbox.SendDueAsync();
        Assert.Equal(2, Sent.Count);
        Assert.Equal(5, Sent[1].Payload.Notification!.Details.Count);
        Assert.Equal(Sent[0].Payload.Tag, Sent[1].Payload.Tag);
    }

    [Fact]
    public async Task Invitation_WaitsForTheFilm()
    {
        await AddPhone(Ben);
        await Add(Draft(NotificationEvent.GroupInvited, Anna, Ben) with { Details = new() { TargetId = _group } });
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);
        await Add(Draft(NotificationEvent.GroupInvited, Anna, Ben));
        Clock.Advance(PushOutbox.InvitationPause);
        await _outbox.SendDueAsync();
        Assert.Equal("Charade", Assert.Single(Sent).Payload.Notification!.Details.Title);
    }

    [Fact]
    public async Task GroupThatIsOver_IsTakenBackFromTheDevices()
    {
        await AddPhone(Ben);
        await AddPhone(Carl, "https://web.push.apple.com/carl");
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben, Carl));
        await _outbox.SendDueAsync();
        Assert.Equal(2, Sent.Count);
        Assert.All(Sent, i => Assert.True(i.IsUrgent && i.KeepFor < TimeSpan.FromHours(1)));

        _center.WithdrawFromDevices(NotificationTopics.Group(_group));
        await _center.CatchUpAsync();
        await _outbox.SendDueAsync();

        // Apple cuts off whoever sends messages that show nothing
        Assert.Equal(3, Sent.Count);
        Assert.Null(Sent[2].Payload.Notification);
        Assert.Equal("phone-ben", Sent[2].Device.DeviceId);
        Assert.Equal(Sent[0].Payload.Tag, Sent[2].Payload.Tag);
        Assert.Equal(1, (await _center.GetAsync(Ben.Id)).UnreadCount);

        // Once is enough
        _center.Withdraw(NotificationTopics.Group(_group));
        await _center.CatchUpAsync();
        await _outbox.SendDueAsync();
        Assert.Equal(3, Sent.Count);
    }

    [Fact]
    public async Task WhatWasNeverSent_IsNotTakenBack()
    {
        await AddPhone(Ben);
        OpenApp(Ben);
        await Add(Draft(NotificationEvent.GroupStarted, Anna, Ben));
        _center.Withdraw(NotificationTopics.Group(_group));
        await _center.CatchUpAsync();
        Clock.Advance(TimeSpan.FromMinutes(1));
        await _outbox.SendDueAsync();
        Assert.Empty(Sent);
    }

    protected override void Dispose(bool disposing)
    {
        _center.Dispose();
        _outbox.Dispose();
        base.Dispose(disposing);
    }

    private static NotificationDraft Draft(NotificationEvent what, User? actor, params User[] people) => new()
    {
        Event = what,
        Kind = what switch
        {
            NotificationEvent.ChatMessage => NotificationKind.Chat,
            NotificationEvent.FriendAsked or NotificationEvent.FriendAccepted => NotificationKind.Friend,
            NotificationEvent.ListAdded => NotificationKind.List,
            NotificationEvent.RequestStarted => NotificationKind.AdminRequest,
            NotificationEvent.RequestDeclined => NotificationKind.Request,
            _ => NotificationKind.Group
        },
        UserIds = people.Select(i => i.Id).ToList(),
        Topic = NotificationTopics.Group(_group),
        ActorId = actor?.Id,
        Details = new() { Title = "Charade", TargetId = _group }
    };

    private Task Add(NotificationDraft draft)
    {
        _center.Add(draft);
        return _center.CatchUpAsync();
    }

    private void OpenApp(User user)
    {
        var controller = new Mock<ISessionController>();
        controller.Setup(m => m.IsSessionActive).Returns(true);
        _sessions.Setup(m => m.Sessions).Returns([new SessionInfo(_sessions.Object, NullLogger.Instance) { UserId = user.Id, SessionControllers = [controller.Object] }]);
    }
}
