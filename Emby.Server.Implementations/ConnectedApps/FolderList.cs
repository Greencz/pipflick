using System.Collections.Generic;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// What is directly in a folder.
/// </summary>
/// <param name="Folders">The names of the folders in it.</param>
/// <param name="Files">The files in it and their sizes.</param>
internal sealed record FolderList(IReadOnlyList<string> Folders, IReadOnlyDictionary<string, long> Files)
{
    public bool IsEmpty => Folders.Count == 0 && Files.Count == 0;
}
