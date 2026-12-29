using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Finds the folder of Radarr or Sonarr among those of the libraries. In containers the same folder can have two addresses,
/// and the same address can be two folders, so names and sizes of files are compared and not only addresses.
/// </summary>
internal sealed class FolderComparer
{
    /// <summary>
    /// Pictures and descriptions are often the same in copies, films are not.
    /// </summary>
    private const long MinSize = 1_000_000;

    private const int MaxSamples = 8;

    private readonly Func<string, Task<FolderList>> _theirs;
    private readonly Func<string, FolderList?> _ours;
    private readonly Func<string, long?> _ourFreeSpace;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderComparer"/> class.
    /// </summary>
    /// <param name="theirs">Lists a folder as the app sees it.</param>
    /// <param name="ours">Lists a folder as this server sees it, or gets null when there is none.</param>
    /// <param name="ourFreeSpace">Gets how much is free where a folder is.</param>
    public FolderComparer(Func<string, Task<FolderList>> theirs, Func<string, FolderList?> ours, Func<string, long?> ourFreeSpace)
    {
        _theirs = theirs;
        _ours = ours;
        _ourFreeSpace = ourFreeSpace;
    }

    public async Task<ConnectedAppFolder> CompareAsync(ConnectedAppKind source, string folder, long? freeSpace, IReadOnlyList<(string Name, string Folder)> libraries)
    {
        var result = new ConnectedAppFolder(source, folder, ConnectedFolderMatch.NotSeen)
        {
            LibraryFolders = libraries.Select(i => i.Folder).Distinct(StringComparer.Ordinal).ToList()
        };
        var their = Clean(await _theirs(folder).ConfigureAwait(false));
        result = result with { TotalCount = their.Folders.Count };

        var places = GetPlaces(folder, libraries)
            .Select(i => (Path: i, List: _ours(i)))
            .Where(i => i.List is not null)
            .Select(i =>
            {
                var list = Clean(i.List!);
                return new Place(i.Path, list, GetLibrary(i.Path, libraries), list.Folders.Intersect(their.Folders, StringComparer.Ordinal).ToList());
            })
            .OrderByDescending(i => i.Shared.Count)
            .ThenByDescending(i => i.Library is not null)
            .ThenByDescending(i => IsSame(i.Path, folder))
            .ToList();
        var sameAddress = places.Find(i => IsSame(i.Path, folder));
        if (their.IsEmpty)
        {
            return CompareEmpty(result, places, sameAddress, freeSpace, libraries.Count > 0);
        }

        ConnectedAppFolder? likely = null;
        var hasOtherFiles = false;
        foreach (var place in places)
        {
            var (file, size, wereCompared) = await FindSharedFileAsync(folder, their, place).ConfigureAwait(false);
            if (file is null && place.Shared.Count == 0)
            {
                continue;
            }

            var found = Describe(result, place, freeSpace);
            if (file is not null)
            {
                return found with { Match = Judge(ConnectedFolderMatch.Proven, place, libraries.Count > 0), SharedFile = file, SharedFileBytes = size };
            }

            // Films of the same name, but none of them the same file: a copy, or another collection
            hasOtherFiles |= wereCompared;
            if (!wereCompared)
            {
                likely ??= found with { Match = Judge(ConnectedFolderMatch.Likely, place, libraries.Count > 0) };
            }
        }

        if (likely is not null)
        {
            return likely;
        }

        if (sameAddress is not null)
        {
            return Describe(result, sameAddress, freeSpace) with { Match = ConnectedFolderMatch.Different };
        }

        return hasOtherFiles
            ? Describe(result, places[0], freeSpace) with { Match = ConnectedFolderMatch.Different }
            : result with { Match = libraries.Count == 0 ? ConnectedFolderMatch.NoLibrary : ConnectedFolderMatch.NotSeen };
    }

    /// <summary>
    /// Leaves out what the system or a NAS puts there and only one of the two shows.
    /// </summary>
    internal static FolderList Clean(FolderList list)
        => new(
            list.Folders.Where(i => !IsHidden(i)).ToList(),
            list.Files.Where(i => !IsHidden(i.Key)).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal));

    internal static bool IsSame(string one, string other) => string.Equals(Trim(one), Trim(other), StringComparison.Ordinal);

    internal static string Join(string folder, string name)
        => folder.TrimEnd('/', '\\') + (folder.Contains('\\', StringComparison.Ordinal) && !folder.Contains('/', StringComparison.Ordinal) ? '\\' : '/') + name;

    internal static string GetName(string folder) => Trim(folder)[(Trim(folder).LastIndexOfAny(['/', '\\']) + 1)..];

    private static string Trim(string folder) => folder.TrimEnd('/', '\\');

    private static bool IsHidden(string name) => name.Length == 0 || name[0] is '.' or '@' or '#' or '$' || name is "lost+found" or "System Volume Information";

    private static bool IsWithin(string folder, string parent) => IsSame(folder, parent) || folder.StartsWith(Trim(parent) + "/", StringComparison.Ordinal);

    private static string? GetLibrary(string folder, IReadOnlyList<(string Name, string Folder)> libraries)
        => libraries.Where(i => IsWithin(folder, i.Folder)).Select(i => i.Name).FirstOrDefault();

    /// <summary>
    /// Where the folder could be: at the same address, at a library, or in a library that holds several of them.
    /// </summary>
    private static IEnumerable<string> GetPlaces(string folder, IReadOnlyList<(string Name, string Folder)> libraries)
        => libraries
            .SelectMany(i => new[] { i.Folder, Path.Combine(i.Folder, GetName(folder)) })
            .Prepend(folder)
            .Select(i => Trim(i))
            .Where(i => i.Length > 0)
            .Distinct(StringComparer.Ordinal);

    private static ConnectedFolderMatch Judge(ConnectedFolderMatch match, Place place, bool hasLibraries)
        => (place.Library, hasLibraries) switch
        {
            (not null, _) => match,
            (_, true) => ConnectedFolderMatch.NotInLibrary,
            _ => ConnectedFolderMatch.NoLibrary
        };

    private ConnectedAppFolder CompareEmpty(ConnectedAppFolder result, List<Place> places, Place? sameAddress, long? freeSpace, bool hasLibraries)
    {
        if (sameAddress is not null)
        {
            return Describe(result, sameAddress, freeSpace) with
            {
                Match = sameAddress.List.IsEmpty ? Judge(ConnectedFolderMatch.Unproven, sameAddress, hasLibraries) : ConnectedFolderMatch.Different
            };
        }

        // Two empty folders look alike, the free space at least hints at the same disk
        var other = places
            .Where(i => i.List.IsEmpty)
            .Select(i => Describe(result, i, freeSpace) with { Match = ConnectedFolderMatch.Unproven })
            .FirstOrDefault(i => i.HasSameFreeSpace == true);
        return other ?? result with { Match = hasLibraries ? ConnectedFolderMatch.NotSeen : ConnectedFolderMatch.NoLibrary };
    }

    private ConnectedAppFolder Describe(ConnectedAppFolder result, Place place, long? freeSpace)
    {
        var ourFreeSpace = _ourFreeSpace(place.Path);

        // Both are asked one after the other, and something may be written in between
        bool? isSame = freeSpace is null || ourFreeSpace is null
            ? null
            : Math.Abs(freeSpace.Value - ourFreeSpace.Value) <= Math.Max(500_000_000, freeSpace.Value / 200);
        return result with
        {
            OtherFolder = place.Path,
            Library = place.Library,
            SharedCount = place.Shared.Count,
            HasSameFreeSpace = isSame
        };
    }

    /// <summary>
    /// Looks for one film or episode that is there for both, with the same name and size.
    /// </summary>
    private async Task<(string? File, long Size, bool WereCompared)> FindSharedFileAsync(string folder, FolderList their, Place place)
    {
        var (file, size, wereCompared) = Compare(their, place.List);
        if (file is not null)
        {
            return (file, size, true);
        }

        foreach (var name in place.Shared.Take(MaxSamples))
        {
            var theirPath = Join(folder, name);
            var ourPath = Path.Combine(place.Path, name);
            var theirFilm = Clean(await _theirs(theirPath).ConfigureAwait(false));
            var ourFilm = Clean(_ours(ourPath) ?? new FolderList([], new Dictionary<string, long>()));
            var pairs = new List<(FolderList Their, FolderList Our)> { (theirFilm, ourFilm) };

            // Episodes are one folder further down
            var season = theirFilm.Folders.Intersect(ourFilm.Folders, StringComparer.Ordinal).FirstOrDefault();
            if (season is not null && !theirFilm.Files.Values.Any(i => i >= MinSize))
            {
                pairs.Add((
                    Clean(await _theirs(Join(theirPath, season)).ConfigureAwait(false)),
                    Clean(_ours(Path.Combine(ourPath, season)) ?? new FolderList([], new Dictionary<string, long>()))));
            }

            foreach (var (theirList, ourList) in pairs)
            {
                var (sharedFile, sharedSize, were) = Compare(theirList, ourList);
                if (sharedFile is not null)
                {
                    return (sharedFile, sharedSize, true);
                }

                wereCompared |= were;
            }
        }

        return (null, 0, wereCompared);
    }

    private static (string? File, long Size, bool WereCompared) Compare(FolderList their, FolderList our)
    {
        var big = their.Files.Where(i => i.Value >= MinSize).ToList();
        var same = big.Where(i => our.Files.TryGetValue(i.Key, out var size) && size == i.Value).OrderByDescending(i => i.Value).FirstOrDefault();
        return (same.Key, same.Value, big.Count > 0 && our.Files.Values.Any(i => i >= MinSize));
    }

    private sealed record Place(string Path, FolderList List, string? Library, IReadOnlyList<string> Shared);
}
