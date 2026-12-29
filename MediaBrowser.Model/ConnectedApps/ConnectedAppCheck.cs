using System.Collections.Generic;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// The result of trying a connected app.
/// </summary>
/// <param name="State">How it went.</param>
/// <param name="Version">The version that answered.</param>
/// <param name="QualityProfiles">The quality profiles to choose from.</param>
/// <param name="RootFolders">The folders to choose from.</param>
public record ConnectedAppCheck(
    ConnectedAppState State,
    string? Version = null,
    IReadOnlyList<ConnectedAppProfile>? QualityProfiles = null,
    IReadOnlyList<string>? RootFolders = null)
{
    /// <summary>
    /// Gets the address it answers at, when that is not quite the one that was given.
    /// </summary>
    public string? BetterUrl { get; init; }

    /// <summary>
    /// Gets the name of the app that answers instead, when it is a well-known one.
    /// </summary>
    public string? FoundApp { get; init; }

    /// <summary>
    /// Gets what still has to be done in the app.
    /// </summary>
    public IReadOnlyList<ConnectedAppProblem> Problems { get; init; } = [];

    /// <summary>
    /// Gets the language profiles to choose from.
    /// </summary>
    public IReadOnlyList<ConnectedAppLanguages>? LanguageProfiles { get; init; }
}
