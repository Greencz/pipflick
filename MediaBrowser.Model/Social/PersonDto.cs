using System;

namespace MediaBrowser.Model.Social;

/// <summary>
/// Somebody on this server.
/// </summary>
/// <param name="Id">The id of the user.</param>
/// <param name="Name">The name.</param>
/// <param name="State">Whether you are friends.</param>
/// <param name="IsOnline">Whether a friend has the app open. Others don't get to know.</param>
public record PersonDto(Guid Id, string Name, FriendState State, bool IsOnline);
