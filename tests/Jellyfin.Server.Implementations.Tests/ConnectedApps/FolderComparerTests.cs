using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Emby.Server.Implementations.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

/// <summary>
/// Whether two programs look at the same folder. Every film here is big enough to count, unless its size is given.
/// </summary>
public class FolderComparerTests
{
    private const long Film = 900_000_000;

    private readonly Dictionary<string, long> _theirs = [];
    private readonly Dictionary<string, long> _ours = [];
    private readonly HashSet<string> _emptyFolders = [];

    private long? _ourFreeSpace = 1_000_000_000_000;

    [Fact]
    public async Task SameFile_IsProven()
    {
        _theirs["/movies/Sintel (2010)/Sintel.mkv"] = _ours["/movies/Sintel (2010)/Sintel.mkv"] = Film;
        _theirs["/movies/Other/a.mkv"] = 3_000_000;
        var folder = await CompareAsync("/movies", "/movies");
        Assert.Equal((ConnectedFolderMatch.Proven, "Sintel.mkv", Film, "Films", 1, 2), (folder.Match, folder.SharedFile, folder.SharedFileBytes, folder.Library, folder.SharedCount, folder.TotalCount));
    }

    [Theory]
    [InlineData("/movies", "/media/films")]
    [InlineData("/data/movies/", "/media")]
    [InlineData("D:\\Movies", "/media")]
    public async Task SameFolderWithAnotherAddress_IsProven(string theirs, string library)
    {
        var ours = library == "/media" ? "/media/" + FolderComparer.GetName(theirs) : library;
        _theirs[FolderComparer.Join(FolderComparer.Join(theirs, "Sintel (2010)"), "Sintel.mkv")] = _ours[ours + "/Sintel (2010)/Sintel.mkv"] = Film;
        var folder = await CompareAsync(theirs, library);
        Assert.Equal((ConnectedFolderMatch.Proven, ours), (folder.Match, folder.OtherFolder));
    }

    [Fact]
    public async Task Episodes_AreComparedInTheirSeason()
    {
        _theirs["/tv/Show/Season 1/e1.mkv"] = _ours["/tv/Show/Season 1/e1.mkv"] = Film;
        Assert.Equal((ConnectedFolderMatch.Proven, "e1.mkv"), Pick(await CompareAsync("/tv", "/tv")));
    }

    [Fact]
    public async Task SameNamesOnly_AreLikelyAndNothingMore()
    {
        _theirs["/movies/Sintel (2010)/poster.jpg"] = _ours["/movies/Sintel (2010)/poster.jpg"] = 50_000;
        Assert.Equal((ConnectedFolderMatch.Likely, null), Pick(await CompareAsync("/movies", "/movies")));
    }

    [Fact]
    public async Task CopyWithOtherFiles_IsDifferent()
    {
        _theirs["/movies/Sintel (2010)/Sintel.mkv"] = Film;
        _ours["/movies/Sintel (2010)/Sintel.mkv"] = Film + 1;
        Assert.Equal(ConnectedFolderMatch.Different, (await CompareAsync("/movies", "/movies")).Match);
        _ours.Clear();
        _ours["/movies/Else (2011)/Else.mkv"] = Film;
        Assert.Equal(ConnectedFolderMatch.Different, (await CompareAsync("/movies", "/movies")).Match);
    }

    [Fact]
    public async Task FolderNobodyFinds_IsNotSeen()
    {
        _theirs["/movies/Sintel (2010)/Sintel.mkv"] = Film;
        _ours["/media/Else (2011)/Else.mkv"] = Film;
        var folder = await CompareAsync("/movies", "/media");
        Assert.Equal((ConnectedFolderMatch.NotSeen, null), (folder.Match, folder.OtherFolder));
        Assert.Equal(["/media"], folder.LibraryFolders);
    }

    [Fact]
    public async Task FolderInNoLibrary_IsNotFinished()
    {
        _theirs["/movies/Sintel (2010)/Sintel.mkv"] = _ours["/movies/Sintel (2010)/Sintel.mkv"] = Film;
        _emptyFolders.Add("/media");
        Assert.Equal(ConnectedFolderMatch.NotInLibrary, (await CompareAsync("/movies", "/media")).Match);
        Assert.Equal(ConnectedFolderMatch.NoLibrary, (await CompareAsync("/movies")).Match);
    }

    [Theory]
    [InlineData("/movies", 1_000_100_000_000, ConnectedFolderMatch.Unproven, true)]
    [InlineData("/movies", 200_000_000_000, ConnectedFolderMatch.Unproven, false)]
    [InlineData("/movies", null, ConnectedFolderMatch.Unproven, null)]
    [InlineData("/films", 1_000_100_000_000, ConnectedFolderMatch.Unproven, true)]
    [InlineData("/films", 200_000_000_000, ConnectedFolderMatch.NotSeen, null)]
    public async Task EmptyFolders_ProveNothing(string library, long? freeSpace, ConnectedFolderMatch expected, bool? isSame)
    {
        // What a NAS puts there by itself is no film
        _theirs["/movies/.DS_Store"] = 6000;
        _emptyFolders.Add(library);
        var folder = await CompareAsync("/movies", freeSpace, library);
        Assert.Equal((expected, isSame), (folder.Match, folder.HasSameFreeSpace));
    }

    [Fact]
    public async Task OneOfThemEmpty_IsDifferent()
    {
        _ours["/movies/Sintel (2010)/Sintel.mkv"] = Film;
        Assert.Equal(ConnectedFolderMatch.Different, (await CompareAsync("/movies", "/movies")).Match);
    }

    [Theory]
    [InlineData("/tv/Show", "/tv/Show")]
    [InlineData("/movies", "/films")]
    [InlineData("/movies/a", "/films/a")]
    [InlineData("/movies2/a", "/movies2/a")]
    public void Bazarr_TranslatesAddresses(string folder, string expected)
        => Assert.Equal(expected, ConnectedAppsHealth.Map(folder, JsonNode.Parse("[[\"\",\"\"],[\"/movies/\",\"/films\"],[\"/movies\",\"/never\"],[\"/half\"]]")!.AsArray()));

    private static (ConnectedFolderMatch Match, string? File) Pick(ConnectedAppFolder folder) => (folder.Match, folder.SharedFile);

    private static FolderList? List(Dictionary<string, long> files, string folder)
    {
        folder = folder.TrimEnd('/', '\\');
        var inside = files.Where(i => i.Key.Length > folder.Length + 1 && i.Key.StartsWith(folder, StringComparison.Ordinal) && i.Key[folder.Length] is '/' or '\\')
            .Select(i => (Parts: i.Key[(folder.Length + 1)..].Split('/', '\\'), i.Value)).ToList();
        return inside.Count == 0
            ? null
            : new FolderList(inside.Where(i => i.Parts.Length > 1).Select(i => i.Parts[0]).Distinct().ToList(), inside.Where(i => i.Parts.Length == 1).ToDictionary(i => i.Parts[0], i => i.Value));
    }

    private Task<ConnectedAppFolder> CompareAsync(string folder, params string[] libraries) => CompareAsync(folder, null, libraries);

    private Task<ConnectedAppFolder> CompareAsync(string folder, long? freeSpace, params string[] libraries)
    {
        var empty = new FolderList([], new Dictionary<string, long>());
        return new FolderComparer(
            path => Task.FromResult(List(_theirs, path) ?? empty),
            path => List(_ours, path) ?? (_emptyFolders.Contains(path) ? empty : null),
            _ => _ourFreeSpace).CompareAsync(ConnectedAppKind.Radarr, folder, freeSpace, libraries.Select(i => ("Films", i)).ToList());
    }
}
