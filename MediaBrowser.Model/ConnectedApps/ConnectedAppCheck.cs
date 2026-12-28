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
    IReadOnlyList<string>? RootFolders = null);
