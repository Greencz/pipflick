using System;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Requests;

namespace Jellyfin.Server.Implementations.Events.Consumers.Library;

/// <summary>
/// Puts what became of requests at the bell of those who should know.
/// </summary>
public class MediaRequestNewsRecorder : IEventConsumer<MediaRequestNewsEventArgs>
{
    private readonly INotifications _notifications;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaRequestNewsRecorder"/> class.
    /// </summary>
    /// <param name="notifications">What people should hear about.</param>
    public MediaRequestNewsRecorder(INotifications notifications)
    {
        _notifications = notifications;
    }

    /// <inheritdoc />
    public Task OnEvent(MediaRequestNewsEventArgs eventArgs)
    {
        // The name of who asked is only for administrators. Whoever chose another quality waits for it together with those who are told
        var isForAdministrators = eventArgs.News != MediaRequestNews.QualityChanged
            && (eventArgs.AskedBy is not null || eventArgs.News is MediaRequestNews.Asked or MediaRequestNews.Started or MediaRequestNews.DiskFull);
        var asked = NotificationTopics.Asked(eventArgs.Kind, eventArgs.ExternalId);
        if (eventArgs.News is MediaRequestNews.Approved or MediaRequestNews.Declined or MediaRequestNews.Here or MediaRequestNews.Cancelled)
        {
            _notifications.Withdraw(asked);
        }

        if (eventArgs.News == MediaRequestNews.Here)
        {
            _notifications.Withdraw(NotificationTopics.PartlyHere(eventArgs.Kind, eventArgs.ExternalId), eventArgs.UserIds);
        }

        if (GetEvent(eventArgs.News) is not { } what)
        {
            return Task.CompletedTask;
        }

        _notifications.Add(new NotificationDraft
        {
            Kind = GetKind(eventArgs.News, isForAdministrators),
            Event = what,
            UserIds = eventArgs.UserIds,
            Topic = GetTopic(eventArgs, isForAdministrators),
            Details = new NotificationDetails
            {
                Title = eventArgs.Title,
                AskedBy = eventArgs.AskedBy,
                TargetId = eventArgs.ItemId,
                Reason = eventArgs.Reason,
                Problem = eventArgs.Problem == MediaRequestProblem.None ? null : eventArgs.Problem,
                EpisodesHere = eventArgs.EpisodesHere,
                EpisodesWanted = eventArgs.EpisodesWanted,
                Quality = eventArgs.Quality
            }
        });
        return Task.CompletedTask;
    }

    private static NotificationKind GetKind(MediaRequestNews news, bool isForAdministrators)
        => (news, isForAdministrators) switch
        {
            (MediaRequestNews.DiskFull, _) => NotificationKind.AdminDisk,
            (_, true) => NotificationKind.AdminRequest,
            _ => NotificationKind.Request
        };

    private static string GetTopic(MediaRequestNewsEventArgs eventArgs, bool isForAdministrators)
        => (eventArgs.News, isForAdministrators) switch
        {
            (MediaRequestNews.DiskFull, _) => NotificationTopics.Disk(eventArgs.Kind),
            (_, true) => NotificationTopics.Asked(eventArgs.Kind, eventArgs.ExternalId),
            (MediaRequestNews.PartlyHere, _) => NotificationTopics.PartlyHere(eventArgs.Kind, eventArgs.ExternalId),
            _ => NotificationTopics.Request(eventArgs.Kind, eventArgs.ExternalId)
        };

    private static NotificationEvent? GetEvent(MediaRequestNews news)
        => news switch
        {
            MediaRequestNews.Asked => NotificationEvent.RequestAsked,
            MediaRequestNews.Started => NotificationEvent.RequestStarted,
            MediaRequestNews.Approved => NotificationEvent.RequestApproved,
            MediaRequestNews.Declined => NotificationEvent.RequestDeclined,
            MediaRequestNews.PartlyHere => NotificationEvent.RequestPartlyHere,
            MediaRequestNews.Here => NotificationEvent.RequestHere,
            MediaRequestNews.Stuck => NotificationEvent.RequestStuck,
            MediaRequestNews.DiskFull => NotificationEvent.DiskFull,
            MediaRequestNews.QualityChanged => NotificationEvent.RequestQualityChanged,
            _ => null
        };
}
