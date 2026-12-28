using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Notifications;

namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// What people should hear about: in the app at the bell, and on their devices while it is closed.
/// This is the one place for it. <see cref="Add"/> and <see cref="Withdraw"/> return at once, the work is done in the background.
/// </summary>
public interface INotifications
{
    /// <summary>
    /// Tells people something, as far as they want to hear about it.
    /// </summary>
    /// <param name="draft">What to tell whom.</param>
    void Add(NotificationDraft draft);

    /// <summary>
    /// Takes something back that is no longer true, or that was answered.
    /// </summary>
    /// <param name="topic">What it is about, see <see cref="NotificationTopics"/>.</param>
    /// <param name="userIds">From whom, or null for everybody.</param>
    /// <param name="isGone">Whether to forget it. Otherwise it stays at the bell as read.</param>
    void Withdraw(string topic, IReadOnlyCollection<Guid>? userIds = null, bool isGone = false);

    /// <summary>
    /// Takes messages back from the devices, but leaves them unread at the bell.
    /// </summary>
    /// <param name="topic">What it is about.</param>
    void WithdrawFromDevices(string topic);

    /// <summary>
    /// Gets what the bell shows.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="beforeId">Only older ones than this.</param>
    /// <param name="limit">How many at most.</param>
    /// <returns>The notifications.</returns>
    Task<NotificationsDto> GetAsync(Guid userId, long? beforeId = null, int limit = 30);

    /// <summary>
    /// Gets one notification of a person.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="id">The id of the notification.</param>
    /// <returns>The notification, or null when this person has no such one.</returns>
    Task<NotificationDto?> GetOneAsync(Guid userId, long id);

    /// <summary>
    /// Marks notifications of a person as read.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="ids">Which ones, or null for all of them. Those of others are left alone.</param>
    /// <returns>A task.</returns>
    Task MarkReadAsync(Guid userId, IReadOnlyCollection<long>? ids);

    /// <summary>
    /// Notes that an open app just showed these, so that they are not sent to the devices as well.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="ids">Which ones.</param>
    void MarkShown(Guid userId, IReadOnlyCollection<long> ids);

    /// <summary>
    /// Gets what a person wants to hear about.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <returns>The settings, with a choice for everything this person can hear about.</returns>
    Task<NotificationSettingsDto> GetSettingsAsync(Guid userId);

    /// <summary>
    /// Saves what a person wants to hear about.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>A task.</returns>
    Task SaveSettingsAsync(Guid userId, NotificationSettingsDto settings);
}
