using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using Emby.Server.Implementations.ConnectedApps;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Subtitles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

public sealed class BazarrSubtitleFinderTests : IDisposable
{
    private const string Result = "{\"data\":[{\"provider\":\"site\",\"subtitle\":\"id-1\",\"language\":\"cs\",\"forced\":\"False\",\"hearing_impaired\":\"True\",\"original_format\":\"False\",\"release_info\":[\"Charade\\n1963\"],\"score\":73.6,\"uploader\":null}]}";

    private readonly string _folder = Directory.CreateTempSubdirectory("pipflick").FullName;
    private readonly FakeApps _apps = new();
    private readonly Movie _film;
    private readonly BazarrSubtitleFinder _finder;

    public BazarrSubtitleFinderTests()
    {
        _film = new Movie { Id = Guid.NewGuid(), Path = Path.Combine(_folder, "Charade (1963).mkv") };
        _finder = new BazarrSubtitleFinder(
            _apps,
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<ISubtitleTimings>(),
            Mock.Of<IFileSystem>(),
            new NamingOptions(),
            TimeProvider.System,
            NullLogger<BazarrSubtitleFinder>.Instance);
        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[{\"radarrId\":7,\"path\":\"/other/name/Charade (1963).mkv\",\"imdbId\":\"\",\"profileId\":2}]}";
        _apps.Answers["GET /api/providers/movies?radarrid=7"] = Result;
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public async Task Search_OtherFolderName_FindsTheFilmByItsFile()
    {
        var search = await Search();

        Assert.Equal(SubtitleSearchState.Done, search.State);
        Assert.Equal([new FoundSubtitleDto("id-1", "cs", "Charade 1963", "site", null, 74, false, true)], search.Results);
    }

    [Fact]
    public async Task Search_Twice_AsksBazarrOnce()
    {
        await Search();
        await Search();
        Assert.Single(_apps.Asked, i => i.Contains("providers", StringComparison.Ordinal));
        await _finder.SearchAsync(_film, true, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(2, _apps.Asked.FindAll(i => i.Contains("providers", StringComparison.Ordinal)).Count);
    }

    [Fact]
    public async Task Search_FilmWithoutLanguages_GetsTheOnesOthersHave()
    {
        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[{\"radarrId\":7,\"path\":\"Charade (1963).mkv\"},{\"radarrId\":8,\"path\":\"a.mkv\",\"profileId\":3},{\"radarrId\":9,\"path\":\"b.mkv\",\"profileId\":3},{\"radarrId\":10,\"path\":\"c.mkv\",\"profileId\":1}]}";
        Assert.Equal(SubtitleSearchState.Done, (await Search()).State);
        Assert.Contains("POST /api/movies?radarrid=7&profileid=3", _apps.Asked);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(9, 3)]
    public async Task Search_FilmWithoutLanguages_GetsTheChosenOnes_IfTheyStillExist(int chosen, int expected)
    {
        _apps.Options.Bazarr.LanguageProfileId = chosen;
        _apps.Answers["GET /api/system/languages/profiles"] = "[{\"profileId\":3,\"name\":\"a\"},{\"profileId\":5,\"name\":\"b\"}]";
        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[{\"radarrId\":7,\"path\":\"Charade (1963).mkv\"},{\"radarrId\":8,\"path\":\"a.mkv\",\"profileId\":3}]}";
        await Search();
        Assert.Contains("POST /api/movies?radarrid=7&profileid=" + expected, _apps.Asked);
    }

    [Fact]
    public async Task Search_NothingSetUp_SaysWhatIsMissing()
    {
        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[{\"radarrId\":7,\"path\":\"Charade (1963).mkv\"}]}";
        _apps.Answers["GET /api/system/languages/profiles"] = "[]";
        Assert.Equal(SubtitleSearchState.NoLanguages, (await Search()).State);

        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[]}";
        Assert.Equal(SubtitleSearchState.NotKnown, (await Search()).State);

        _apps.Answers.Clear();
        Assert.Equal(SubtitleSearchState.Failed, (await Search()).State);

        _apps.IsConnected = false;
        Assert.Equal(SubtitleSearchState.NotConnected, (await Search()).State);
    }

    [Fact]
    public async Task Search_SlowBazarr_AnswersThatItIsStillSearching()
    {
        _apps.Hold = new TaskCompletionSource();
        Assert.Equal(SubtitleSearchState.Searching, (await _finder.SearchAsync(_film, false, TimeSpan.FromMilliseconds(20), CancellationToken.None)).State);
        _apps.Hold.SetResult();
        Assert.Equal(SubtitleSearchState.Done, (await Search()).State);
    }

    [Fact]
    public async Task Download_WebsiteFails_PassesOnTheReason()
    {
        await Search();
        _apps.Answers["GET /api/system/jobs"] = "{\"data\":[{\"job_id\":3,\"job_name\":\"Manually downloaded Subtitles for Old (1950)\",\"status\":\"completed\"}]}";
        _apps.AfterPost = () => _apps.Answers["GET /api/system/jobs"] = "{\"data\":[{\"job_id\":4,\"job_name\":\"Failed to manually download Subtitles for Charade (1963): Error downloading Subtitles\",\"status\":\"failed\"},{\"job_id\":3,\"job_name\":\"Manually downloaded Subtitles for Old (1950)\",\"status\":\"completed\"}]}";

        var result = await _finder.DownloadAsync(_film, "id-1", CancellationToken.None);

        Assert.Equal(new SubtitleDownloadDto(SubtitleDownloadState.Failed, null, "Error downloading Subtitles"), result);
        Assert.Contains("POST /api/providers/movies?radarrid=7&hi=True&forced=False&original_format=False&provider=site&subtitle=id-1", _apps.Asked);
    }

    [Fact]
    public async Task Download_FileNotInOurFolder_SaysSo()
    {
        await Search();
        _apps.Answers["GET /api/system/jobs"] = "{\"data\":[]}";
        _apps.AfterPost = () => _apps.Answers["GET /api/system/jobs"] = "{\"data\":[{\"job_id\":1,\"job_name\":\"Manually downloaded Subtitles for Charade (1963)\",\"status\":\"completed\"}]}";
        Assert.Equal(SubtitleDownloadState.NotVisible, (await _finder.DownloadAsync(_film, "id-1", CancellationToken.None)).State);
        Assert.Equal(SubtitleDownloadState.Expired, (await _finder.DownloadAsync(_film, "id-2", CancellationToken.None)).State);
    }

    private Task<SubtitleSearchDto> Search() => _finder.SearchAsync(_film, false, TimeSpan.FromSeconds(5), CancellationToken.None);

    private sealed class FakeApps : IConnectedApps
    {
        public Dictionary<string, string> Answers { get; } = [];

        public List<string> Asked { get; } = [];

        public bool IsConnected { get; set; } = true;

        public TaskCompletionSource? Hold { get; set; }

        public Action? AfterPost { get; set; }

        public ConnectedAppsOptions Options { get; } = new();

        public bool IsSet(ConnectedAppKind kind) => IsConnected;

        public void Save(ConnectedAppsOptions options) => throw new NotSupportedException();

        public string GetSavedKey(ConnectedAppKind kind, string url) => throw new NotSupportedException();

        public Task<ConnectedAppCheck> CheckAsync(ConnectedAppKind kind, string url, string apiKey, CancellationToken cancellationToken) => throw new NotSupportedException();

        public async Task<T?> SendAsync<T>(ConnectedAppKind kind, HttpMethod method, string path, object? body = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var key = method + " " + path;
            Asked.Add(key);
            if (Hold is not null)
            {
                await Hold.Task;
            }

            if (method == HttpMethod.Post)
            {
                AfterPost?.Invoke();
                return default;
            }

            return Answers.TryGetValue(key, out var answer)
                ? JsonSerializer.Deserialize<T>(answer, JsonSerializerOptions.Web)
                : throw new ConnectedAppException(ConnectedAppState.Unreachable, "No answer");
        }
    }
}
