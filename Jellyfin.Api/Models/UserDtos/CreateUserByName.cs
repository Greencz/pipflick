using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.UserDtos;

/// <summary>
/// The create user by name request body.
/// </summary>
public class CreateUserByName
{
    /// <summary>
    /// Gets or sets the username.
    /// </summary>
    [Required]
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the password.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user sees all libraries.
    /// Leave it out to keep the default, or send false together with <see cref="EnabledFolders"/>.
    /// </summary>
    public bool? EnableAllFolders { get; set; }

    /// <summary>
    /// Gets or sets the libraries the user sees when not all of them.
    /// </summary>
    public IReadOnlyList<Guid>? EnabledFolders { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user sees all channels.
    /// Leave it out to keep the default, or send false together with <see cref="EnabledChannels"/>.
    /// </summary>
    public bool? EnableAllChannels { get; set; }

    /// <summary>
    /// Gets or sets the channels the user sees when not all of them.
    /// </summary>
    public IReadOnlyList<Guid>? EnabledChannels { get; set; }
}
