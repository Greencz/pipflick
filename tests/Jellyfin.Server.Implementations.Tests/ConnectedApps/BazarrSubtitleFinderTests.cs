using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using Emby.Server.Implementations.ConnectedApps;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Subtitles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

public sealed class BazarrSubtitleFinderTests : IDisposable
{
    private const string Result = "{\"data\":[{\"provider\":\"site\",\"subtitle\":\"id-1\",\"language\":\"cs\",\"forced\":\"False\",\"hearing_impaired\":\"True\",\"original_format\":\"False\",\"release_info\":[\"Charade\\n1963\"],\"score\":73.6,\"uploader\":null}]}";

    private const string Languages = "[{\"name\":\"Czech\",\"code2\":\"cs\",\"code3\":\"ces\",\"enabled\":true},{\"name\":\"English\",\"code2\":\"en\",\"code3\":\"eng\",\"enabled\":true},{\"name\":\"Spanish\",\"code2\":\"es\",\"code3\":\"spa\",\"enabled\":false},{\"name\":\"Spanish (Latino)\",\"code2\":\"ea\",\"code3\":\"spl\",\"enabled\":false},{\"name\":\"Portuguese\",\"code2\":\"pt\",\"code3\":\"por\",\"enabled\":false},{\"name\":\"Portuguese (Brazil)\",\"code2\":\"pb\",\"code3\":\"pob\",\"enabled\":false},{\"name\":\"Chinese Traditional\",\"code2\":\"zt\",\"code3\":\"zht\",\"enabled\":false}]";

    private const string English = "{\"profileId\":2,\"name\":\"English\",\"cutoff\":65535,\"items\":[{\"id\":1,\"language\":\"en\",\"audio_exclude\":\"False\",\"audio_only_include\":\"False\",\"hi\":\"Excluded\",\"forced\":\"False\"}],\"mustContain\":[],\"mustNotContain\":[\"cam\"],\"originalFormat\":0,\"tag\":\"en\",\"profileType\":\"basic\"}";

    private const string Grouped = "{\"profileId\":5,\"name\":\"One of these\",\"cutoff\":null,\"items\":[{\"id\":1,\"language\":\"cs\",\"hi\":\"False\",\"forced\":\"False\"}],\"groups\":[{\"id\":1,\"operator\":\"OR\",\"items\":[{\"id\":1,\"language\":\"cs\",\"hi\":\"False\",\"forced\":\"False\"}]}],\"mustContain\":[],\"mustNotContain\":[],\"originalFormat\":0,\"tag\":null,\"profileType\":\"enhanced\"}";

    private readonly string _folder = Directory.CreateTempSubdirectory("pipflick").FullName;
    private readonly FakeApps _apps = new();
    private readonly Movie _film;
    private readonly BazarrSubtitleFinder _finder;

    public BazarrSubtitleFinderTests()
    {
        _film = new Movie { Id = Guid.NewGuid(), Path = Path.Combine(_folder, "Charade (1963).mkv") };
        var localization = new Mock<ILocalizationManager>();
        localization.Setup(i => i.FindLanguageInfo("cze")).Returns(new CultureDto("Czech", "Czech", "cs", ["ces", "cze"]));
        _finder = new BazarrSubtitleFinder(
            _apps,
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<ISubtitleTimings>(),
            Mock.Of<IFileSystem>(),
            new NamingOptions(),
            localization.Object,
            TimeProvider.System,
            NullLogger<BazarrSubtitleFinder>.Instance);
        _apps.Answers["GET /api/movies?start=0&length=-1"] = "{\"data\":[{\"radarrId\":7,\"path\":\"/other/name/Charade (1963).mkv\",\"imdbId\":\"\",\"profileId\":2}]}";
        _apps.Answers["GET /api/providers/movies?radarrid=7"] = Result;
        _apps.Answers["GET /api/movies?radarrid[]=7"] = "{\"data\":[{\"radarrId\":7,\"profileId\":2}]}";
        _apps.Answers["GET /api/system/languages"] = Languages;
        _apps.Answers["GET /api/system/languages/profiles"] = "[" + English + "," + Grouped + "]";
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
        await _finder.SearchAsync(_film, null, true, TimeSpan.FromSeconds(5), CancellationToken.None);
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
        Assert.Equal(SubtitleSearchState.Searching, (await _finder.SearchAsync(_film, null, false, TimeSpan.FromMilliseconds(20), CancellationToken.None)).State);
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

    [Fact]
    public async Task Languages_HaveProperTags_AndAreReadOnce()
    {
        var languages = await _finder.GetLanguagesAsync(null, CancellationToken.None);
        await _finder.GetLanguagesAsync(null, CancellationToken.None);
        Assert.Equal(["cs", "en", "es", "es-419", "pt", "pt-BR", "zh-TW"], languages.Languages.Select(i => i.Tag));
        Assert.Null(languages.Languages[0].LocalName);
        Assert.Equal("španělština", (await _finder.GetLanguagesAsync("cs", CancellationToken.None)).Languages[2].LocalName);
        Assert.Equal("Spanisch", (await _finder.GetLanguagesAsync("de", CancellationToken.None)).Languages[2].LocalName);
        Assert.Null((await _finder.GetLanguagesAsync("../x", CancellationToken.None)).Languages[2].LocalName);
        Assert.Single(_apps.Asked);

        _apps.IsConnected = false;
        Assert.Equal(SubtitleSearchState.NotConnected, (await _finder.GetLanguagesAsync(null, CancellationToken.None)).State);
    }

    [Fact]
    public async Task Languages_SilentBazarr_SaysSo()
    {
        _apps.Answers.Clear();
        Assert.Equal(SubtitleSearchState.Failed, (await _finder.GetLanguagesAsync(null, CancellationToken.None)).State);
        Assert.Equal(SubtitleSearchState.Failed, (await Search("es")).State);
    }

    [Fact]
    public async Task Search_NewLanguage_AddsItToTheFilm_AndKeepsEverythingElse()
    {
        Assert.Equal(SubtitleSearchState.Done, (await Search("es")).State);

        var form = Assert.Single(_apps.Forms);
        Assert.Equal(["cs", "en", "es"], form.Where(i => i.Key == "languages-enabled").Select(i => i.Value));
        var profiles = JsonNode.Parse(Assert.Single(form, i => i.Key == "languages-profiles").Value)!.AsArray();
        Assert.Equal(3, profiles.Count);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(English), profiles[0]));

        // Bazarr takes the groups back in another place than it sends them
        Assert.Null(profiles[1]!["groups"]);
        Assert.Equal("OR", (string?)profiles[1]!["items"]!["groups"]![0]!["operator"]);

        var added = profiles[2]!;
        Assert.Equal("PipFlick: en, es", (string?)added["name"]);
        Assert.Equal(6, (int)added["profileId"]!);
        Assert.Null(added["cutoff"]);
        Assert.Null(added["tag"]);
        Assert.Equal("cam", (string?)added["mustNotContain"]![0]);
        Assert.Equal(["en Excluded 1", "es False 2"], added["items"]!.AsArray().Select(i => $"{i!["language"]} {i["hi"]} {i["id"]}"));
        Assert.Contains("POST /api/movies?radarrid=7&profileid=6", _apps.Asked);
        Assert.True(_apps.Asked.IndexOf("POST /api/system/settings") < _apps.Asked.IndexOf("GET /api/providers/movies?radarrid=7"));
    }

    [Fact]
    public async Task Setup_NewBazarr_GetsLanguagesAndWebsitesWithoutAnAccount()
    {
        _apps.Answers["GET /api/system/languages/profiles"] = "[]";
        _apps.Answers["GET /api/system/settings"] = "{\"general\":{\"enabled_providers\":[]},\"subtitlecat\":{\"include_machine_translated\":false}}";
        _apps.Options.Bazarr.ApiKey = "key";
        var before = await _finder.GetSetupAsync(CancellationToken.None);
        Assert.Empty(before.Languages);
        Assert.False(before.HasSources || before.IsMachineTranslated);

        Assert.True(await _finder.SaveSetupAsync(["es", "cze", "xx"], false, CancellationToken.None));

        Assert.Contains(_apps.Forms[0], i => i is { Key: "settings-general-enabled_providers", Value: "yifysubtitles" });
        Assert.DoesNotContain(_apps.Forms[0], i => i.Key.Contains("machine", StringComparison.Ordinal));
        var made = Assert.Single(JsonNode.Parse(Assert.Single(_apps.Forms[1], i => i.Key == "languages-profiles").Value)!.AsArray())!;
        Assert.Equal(["es", "cs"], made["items"]!.AsArray().Select(i => (string)i!["language"]!));
        Assert.Equal((1, "key"), (_apps.Options.Bazarr.LanguageProfileId, _apps.Options.Bazarr.ApiKey));
    }

    [Fact]
    public async Task Setup_KeepsWhatIsThere()
    {
        _apps.Options.Bazarr.LanguageProfileId = 2;
        _apps.Answers["GET /api/system/settings"] = "{\"general\":{\"enabled_providers\":[\"theirs\"]},\"subtitlecat\":{\"include_machine_translated\":false}}";
        Assert.Equal(["en"], (await _finder.GetSetupAsync(CancellationToken.None)).Languages);

        // The same as before changes nothing at all
        Assert.True(await _finder.SaveSetupAsync(["en"], false, CancellationToken.None));
        Assert.Empty(_apps.Forms);
        Assert.Equal(2, _apps.Options.Bazarr.LanguageProfileId);

        // Their own website stays, and the profiles stay as well
        Assert.True(await _finder.SaveSetupAsync(["en", "pt-BR"], true, CancellationToken.None));
        Assert.Equal(["theirs", "subtitlecat", "true"], _apps.Forms[0].Select(i => i.Value));
        Assert.Equal(3, JsonNode.Parse(_apps.Forms[1].Single(i => i.Key == "languages-profiles").Value)!.AsArray().Count);
        Assert.Equal(6, _apps.Options.Bazarr.LanguageProfileId);
    }

    [Fact]
    public async Task Setup_NothingBazarrKnows_ChangesNothing()
    {
        Assert.False(await _finder.SaveSetupAsync(["xx"], true, CancellationToken.None));
        _apps.Answers["GET /api/system/settings"] = "{}";
        await Assert.ThrowsAsync<ConnectedAppException>(() => _finder.SaveSetupAsync(["en"], false, CancellationToken.None));
        Assert.Empty(_apps.Forms);
    }

    [Fact]
    public async Task Search_LanguageTheFilmHas_ChangesNothing()
    {
        await Search("en-US");
        Assert.DoesNotContain(_apps.Asked, i => i.StartsWith("POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_SameLanguagesAsBefore_UsesTheProfileAgain()
    {
        var wide = JsonNode.Parse(English)!.AsObject();
        wide["profileId"] = 9;
        wide["cutoff"] = null;
        var item = wide["items"]![0]!.DeepClone();
        item["id"] = 2;
        item["language"] = "cs";
        item["hi"] = "False";
        wide["items"]!.AsArray().Insert(0, item);
        _apps.Answers["GET /api/system/languages/profiles"] = "[" + English + "," + wide.ToJsonString() + "]";

        await Search("cs");

        Assert.Empty(_apps.Forms);
        Assert.Contains("POST /api/movies?radarrid=7&profileid=9", _apps.Asked);
    }

    [Fact]
    public async Task Search_ProfilesThatMakeNoSense_AreNotOverwritten()
    {
        _apps.Answers["GET /api/system/languages/profiles"] = "[" + English + ",{\"id\":3}]";
        Assert.Equal(SubtitleSearchState.Failed, (await Search("es")).State);
        Assert.Empty(_apps.Forms);
    }

    [Fact]
    public async Task Search_TwoLanguagesAtOnce_KeepsBoth()
    {
        _apps.OnForm = form =>
        {
            if (form.Where(i => i.Key == "languages-profiles").Select(i => i.Value).FirstOrDefault() is { } saved)
            {
                _apps.Answers["GET /api/system/languages/profiles"] = saved;
            }
        };
        _apps.OnPost = path =>
        {
            if (path.Contains("profileid=", StringComparison.Ordinal))
            {
                _apps.Answers["GET /api/movies?radarrid[]=7"] = "{\"data\":[{\"profileId\":" + path[(path.LastIndexOf('=') + 1)..] + "}]}";
            }
        };

        await Task.WhenAll(Search("es"), Search("pt-BR"));

        var last = JsonNode.Parse(_apps.Forms[^1].Single(i => i.Key == "languages-profiles").Value)!.AsArray()[^1]!;
        Assert.Equal(["en", "es", "pb"], last["items"]!.AsArray().Select(i => (string)i!["language"]!).Order());
        Assert.Contains("POST /api/movies?radarrid=7&profileid=" + last["profileId"], _apps.Asked);
    }

    [Fact]
    public async Task Search_OneLanguage_LeavesOutTheOthers_AndIsNotTheOldAnswer()
    {
        Assert.Single((await Search()).Results);
        _apps.Answers["GET /api/providers/movies?radarrid=7"] = "{\"data\":["
            + Found("a", "pt", "one") + "," + Found("b", "pt-BR", "two") + "," + Found("c", "es-MX", "three [machine translated]") + "," + Found("d", "en", "four") + "]}";

        Assert.Equal(["b pt-BR False"], (await Search("pt-BR")).Results.Select(i => $"{i.Id} {i.Language} {i.IsMachineTranslated}"));
        Assert.Equal(["a pt False"], (await Search("por")).Results.Select(i => $"{i.Id} {i.Language} {i.IsMachineTranslated}"));
        Assert.Equal(["c es-419 True three"], (await Search("es-419")).Results.Select(i => $"{i.Id} {i.Language} {i.IsMachineTranslated} {i.Name}"));
        Assert.Empty((await Search("zh-Hant")).Results);
        Assert.Equal("id-1", Assert.Single((await Search()).Results).Id);

        // Every search that is still remembered can be downloaded from
        _apps.Answers["GET /api/system/jobs"] = "{\"data\":[]}";
        _apps.AfterPost = () => _apps.Answers["GET /api/system/jobs"] = "{\"data\":[{\"job_id\":1,\"job_name\":\"Manually downloaded Subtitles for Charade (1963)\",\"status\":\"completed\"}]}";
        Assert.Equal(SubtitleDownloadState.NotVisible, (await _finder.DownloadAsync(_film, "b", CancellationToken.None)).State);
        Assert.Contains(_apps.Asked, i => i.EndsWith("&subtitle=b", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("xx")]
    [InlineData("nonsense")]
    [InlineData("&profileid=1")]
    public async Task Search_UnknownLanguage_AsksNoWebsite(string language)
    {
        Assert.Equal(SubtitleSearchState.UnknownLanguage, (await Search(language)).State);
        Assert.Equal(["GET /api/system/languages"], _apps.Asked);
    }

    [Fact]
    public async Task Search_FilmWithoutLanguages_StartsFromTheOnesOthersHave()
    {
        _apps.Answers["GET /api/movies?radarrid[]=7"] = "{\"data\":[{\"radarrId\":7,\"profileId\":null}]}";
        await Search("es");
        Assert.Contains("PipFlick: en, es", _apps.Forms[0].Single(i => i.Key == "languages-profiles").Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddLanguages_Film_WidensAndStartsLooking()
    {
        _apps.Answers["GET /api/v3/movie?tmdbId=4808"] = "[{\"id\":7}]";
        Assert.True(await Add(MediaRequestKind.Movie, 4808, "cze", "eng", "cs", "xx"));
        Assert.Contains("PipFlick: en, cs\"", _apps.Forms[0].Single(i => i.Key == "languages-profiles").Value, StringComparison.Ordinal);
        Assert.Equal("PATCH /api/movies?radarrid=7&action=search-missing", _apps.Asked[^1]);
    }

    [Fact]
    public async Task AddLanguages_SeriesThatHasJustArrived_IsFetchedFirst()
    {
        _apps.Answers["GET /api/v3/series?tvdbId=71471"] = "[{\"id\":3}]";
        _apps.Answers["GET /api/series?seriesid[]=3"] = "{\"data\":[]}";
        Assert.False(await Add(MediaRequestKind.Series, 71471, "en"));

        _apps.OnPatch = _ => _apps.Answers["GET /api/series?seriesid[]=3"] = "{\"data\":[{\"sonarrSeriesId\":3,\"profileId\":2}]}";
        Assert.True(await Add(MediaRequestKind.Series, 71471, "en"));
        Assert.Equal(["PATCH /api/series?seriesid=3&action=sync", "PATCH /api/series?seriesid=3&action=search-missing"], _apps.Asked.FindAll(i => i.StartsWith("PATCH", StringComparison.Ordinal))[^2..]);
    }

    [Fact]
    public async Task AddLanguages_NothingToAsk_SaysNo()
    {
        Assert.False(await Add(MediaRequestKind.Movie, 1, "en"));
        _apps.Answers["GET /api/v3/movie?tmdbId=1"] = "[]";
        Assert.False(await Add(MediaRequestKind.Movie, 1, "en"));
        _apps.Answers["GET /api/v3/movie?tmdbId=1"] = "[{\"id\":7}]";
        Assert.False(await Add(MediaRequestKind.Movie, 1, "xx"));
        _apps.IsConnected = false;
        Assert.False(await Add(MediaRequestKind.Movie, 1, "en"));
        Assert.Empty(_apps.Forms);
    }

    private static string Found(string id, string language, string release)
        => "{\"provider\":\"site\",\"subtitle\":\"" + id + "\",\"language\":\"" + language + "\",\"forced\":\"False\",\"hearing_impaired\":\"False\",\"release_info\":[\"" + release + "\"],\"score\":50}";

    private Task<bool> Add(MediaRequestKind kind, int id, params string[] languages) => _finder.AddLanguagesAsync(kind, id, languages, CancellationToken.None);

    private Task<SubtitleSearchDto> Search(string language) => _finder.SearchAsync(_film, language, false, TimeSpan.FromSeconds(5), CancellationToken.None);

    private Task<SubtitleSearchDto> Search() => _finder.SearchAsync(_film, null, false, TimeSpan.FromSeconds(5), CancellationToken.None);

    private sealed class FakeApps : IConnectedApps
    {
        public Dictionary<string, string> Answers { get; } = [];

        public List<string> Asked { get; } = [];

        public bool IsConnected { get; set; } = true;

        public TaskCompletionSource? Hold { get; set; }

        public Action? AfterPost { get; set; }

        public Action<string>? OnPost { get; set; }

        public Action<string>? OnPatch { get; set; }

        public Action<IReadOnlyList<KeyValuePair<string, string>>>? OnForm { get; set; }

        public List<IReadOnlyList<KeyValuePair<string, string>>> Forms { get; } = [];

        public ConnectedAppsOptions Options { get; private set; } = new();

        public bool IsSet(ConnectedAppKind kind) => IsConnected;

        public void Save(ConnectedAppsOptions options) => Options = options;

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

            if (body is ConnectedAppForm form)
            {
                Forms.Add(form.Fields);
                OnForm?.Invoke(form.Fields);
            }

            if (method == HttpMethod.Patch)
            {
                OnPatch?.Invoke(path);
                return default;
            }

            if (method == HttpMethod.Post)
            {
                OnPost?.Invoke(path);
                AfterPost?.Invoke();
                return default;
            }

            return Answers.TryGetValue(key, out var answer)
                ? JsonSerializer.Deserialize<T>(answer, JsonSerializerOptions.Web)
                : throw new ConnectedAppException(ConnectedAppState.Unreachable, "No answer");
        }
    }
}
