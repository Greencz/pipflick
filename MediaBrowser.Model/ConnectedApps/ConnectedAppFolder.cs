using System.Collections.Generic;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// One folder as two apps see it: Radarr or Sonarr on one side, this server or Bazarr on the other.
/// </summary>
/// <param name="Source">Who puts files there, Radarr or Sonarr.</param>
/// <param name="Folder">The address of the folder for Radarr or Sonarr.</param>
/// <param name="Match">Whether the other side sees the same files.</param>
public record ConnectedAppFolder(ConnectedAppKind Source, string Folder, ConnectedFolderMatch Match)
{
    /// <summary>
    /// Gets the address of the same folder on the other side, or null when it was not found.
    /// </summary>
    public string? OtherFolder { get; init; }

    /// <summary>
    /// Gets the name of the library it belongs to.
    /// </summary>
    public string? Library { get; init; }

    /// <summary>
    /// Gets how many folders have the same name on both sides.
    /// </summary>
    public int SharedCount { get; init; }

    /// <summary>
    /// Gets how many folders Radarr or Sonarr has there.
    /// </summary>
    public int TotalCount { get; init; }

    /// <summary>
    /// Gets the name of a file both sides see with the same size.
    /// </summary>
    public string? SharedFile { get; init; }

    /// <summary>
    /// Gets the size of that file.
    /// </summary>
    public long? SharedFileBytes { get; init; }

    /// <summary>
    /// Gets a value indicating whether both sides report the same free space, or null when that is not known.
    /// </summary>
    public bool? HasSameFreeSpace { get; init; }

    /// <summary>
    /// Gets the folders of the libraries that were looked through.
    /// </summary>
    public IReadOnlyList<string> LibraryFolders { get; init; } = [];
}
