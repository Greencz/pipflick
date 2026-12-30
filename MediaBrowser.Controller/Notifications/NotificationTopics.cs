using System;
using System.Globalization;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.ConnectedApps;

namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// What notifications are about. Only the latest one about the same is kept unread.
/// </summary>
public static class NotificationTopics
{
    /// <summary>
    /// A group that starts or invites.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The topic.</returns>
    public static string Group(Guid groupId) => Name("group", groupId);

    /// <summary>
    /// The chat of a group.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The topic.</returns>
    public static string Chat(Guid groupId) => Name("chat", groupId);

    /// <summary>
    /// Who came into a group with an invitation.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The topic.</returns>
    public static string Joined(Guid groupId) => Name("joined", groupId);

    /// <summary>
    /// What a group wants to watch next.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The topic.</returns>
    public static string Choice(Guid groupId) => Name("choice", groupId);

    /// <summary>
    /// When a group meets.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The topic.</returns>
    public static string Plan(Guid groupId) => Name("plan", groupId);

    /// <summary>
    /// Whether somebody comes when a group meets.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="userId">The id of who answered.</param>
    /// <returns>The topic.</returns>
    public static string Answer(Guid groupId, Guid userId) => string.Create(CultureInfo.InvariantCulture, $"{Name("answer", groupId)}:{userId:N}");

    /// <summary>
    /// A friendship.
    /// </summary>
    /// <param name="userId">The id of the other one.</param>
    /// <returns>The topic.</returns>
    public static string Friend(Guid userId) => Name("friend", userId);

    /// <summary>
    /// A shared list.
    /// </summary>
    /// <param name="listId">The id of the list.</param>
    /// <returns>The topic.</returns>
    public static string List(Guid listId) => Name("list", listId);

    /// <summary>
    /// The new episodes of a series.
    /// </summary>
    /// <param name="seriesId">The id of the series.</param>
    /// <returns>The topic.</returns>
    public static string Episodes(Guid seriesId) => Name("episodes", seriesId);

    /// <summary>
    /// Something a person asked for.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB or TheTVDB.</param>
    /// <returns>The topic.</returns>
    public static string Request(MediaRequestKind kind, int externalId) => Name("request", kind, externalId);

    /// <summary>
    /// The episodes that are here while the rest is on its way. What goes wrong with the rest must not hide them.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB or TheTVDB.</param>
    /// <returns>The topic.</returns>
    public static string PartlyHere(MediaRequestKind kind, int externalId) => Name("partly", kind, externalId);

    /// <summary>
    /// The same for administrators, about what others asked for.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB or TheTVDB.</param>
    /// <returns>The topic.</returns>
    public static string Asked(MediaRequestKind kind, int externalId) => Name("asked", kind, externalId);

    /// <summary>
    /// The disk.
    /// </summary>
    /// <param name="kind">Whether it is the one for films or for series.</param>
    /// <returns>The topic.</returns>
    public static string Disk(MediaRequestKind kind) => string.Create(CultureInfo.InvariantCulture, $"disk:{kind}");

    /// <summary>
    /// A connected app that does not work.
    /// </summary>
    /// <param name="app">The app.</param>
    /// <returns>The topic.</returns>
    public static string App(ConnectedAppKind app) => string.Create(CultureInfo.InvariantCulture, $"app:{app}");

    private static string Name(string what, Guid id) => string.Create(CultureInfo.InvariantCulture, $"{what}:{id:N}");

    private static string Name(string what, MediaRequestKind kind, int id) => string.Create(CultureInfo.InvariantCulture, $"{what}:{kind}:{id}");
}
