using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// What people hear about when they never changed anything, and when it is quiet.
/// </summary>
internal static class NotificationRules
{
    /// <summary>
    /// The options for everything that is saved or sent as JSON.
    /// </summary>
    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly NotificationChoice[] _defaults =
    [
        new(NotificationKind.Group, true, true),
        new(NotificationKind.Plan, true, true),
        new(NotificationKind.Request, true, true),
        new(NotificationKind.NewEpisode, true, true),
        new(NotificationKind.Friend, true, true),
        new(NotificationKind.List, true, false),
        new(NotificationKind.Chat, true, false),
        new(NotificationKind.AdminRequest, true, false),
        new(NotificationKind.AdminDisk, true, true),
        new(NotificationKind.AdminApps, true, true)
    ];

    /// <summary>
    /// Whether only administrators hear about it.
    /// </summary>
    /// <param name="kind">What it is about.</param>
    /// <returns><c>true</c> if so.</returns>
    internal static bool IsForAdministrators(NotificationKind kind) => kind is NotificationKind.AdminRequest or NotificationKind.AdminDisk or NotificationKind.AdminApps;

    /// <summary>
    /// Fills in what a person never changed.
    /// </summary>
    /// <param name="saved">What was saved.</param>
    /// <param name="isAdministrator">Whether the person is an administrator.</param>
    /// <returns>The settings, with a choice for everything the person can hear about.</returns>
    internal static NotificationSettingsDto Complete(NotificationSettingsDto saved, bool isAdministrator)
        => saved with
        {
            Choices = _defaults
                .Where(i => isAdministrator || !IsForAdministrators(i.Kind))
                .Select(i => saved.Choices.LastOrDefault(choice => choice.Kind == i.Kind) ?? i)
                .ToList()
        };

    /// <summary>
    /// Leaves out what a person did not change, so that something better can become the default one day.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>What has to be saved.</returns>
    internal static NotificationSettingsDto Reduce(NotificationSettingsDto settings)
        => settings with
        {
            Choices = settings.Choices
                .Where(i => Enum.IsDefined(i.Kind) && !_defaults.Contains(i))
                .DistinctBy(i => i.Kind)
                .ToList()
        };

    /// <summary>
    /// Reads what a person wants to hear about.
    /// </summary>
    /// <param name="context">The database.</param>
    /// <param name="userId">The id of the user.</param>
    /// <returns>What was saved.</returns>
    internal static async Task<NotificationSettingsDto> ReadAsync(JellyfinDbContext context, Guid userId)
    {
        var saved = await context.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(i => i.UserId.Equals(userId)).ConfigureAwait(false);
        return saved is null ? new NotificationSettingsDto() : Parse<NotificationSettingsDto>(saved.Choices) ?? new NotificationSettingsDto();
    }

    /// <summary>
    /// Reads something that was saved as JSON.
    /// </summary>
    /// <param name="json">The text.</param>
    /// <typeparam name="T">What it is.</typeparam>
    /// <returns>What it says, or null when it cannot be read.</returns>
    internal static T? Parse<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether nothing should be sent to a device now.
    /// </summary>
    /// <param name="settings">What the person wants.</param>
    /// <param name="kind">What it is about.</param>
    /// <param name="timeZone">Where the device is.</param>
    /// <param name="now">The time.</param>
    /// <returns><c>true</c> if it is quiet.</returns>
    internal static bool IsQuiet(NotificationSettingsDto settings, NotificationKind kind, string? timeZone, DateTimeOffset now)
    {
        if (!settings.HasQuietHours || (kind == NotificationKind.Group && settings.GroupsMayDisturb))
        {
            return false;
        }

        var zone = timeZone is not null && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found) ? found : TimeZoneInfo.Local;
        var time = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        // IsBetween knows about midnight. The same time twice is no time at all.
        return settings.QuietFrom != settings.QuietTo && time.IsBetween(settings.QuietFrom, settings.QuietTo);
    }

    /// <summary>
    /// A short name for what a notification is about, that says nothing about it. Push services allow 32 characters.
    /// </summary>
    /// <param name="topic">What it is about.</param>
    /// <returns>The name.</returns>
    internal static string GetTag(string topic) => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(topic)))[..24];
}
