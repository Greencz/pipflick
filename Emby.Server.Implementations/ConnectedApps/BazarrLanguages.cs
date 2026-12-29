using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Subtitles;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// The languages Bazarr knows, and the profiles that tell it which of them a film or series should have.
/// </summary>
internal sealed class BazarrLanguages
{
    private const string ProfilesPath = "/api/system/languages/profiles";

    private const string LanguagesPath = "/api/system/languages";

    /// <summary>
    /// The answer to every known language only changes when Bazarr is updated.
    /// </summary>
    private static readonly TimeSpan _keepLanguages = TimeSpan.FromHours(1);

    /// <summary>
    /// Bazarr counts the missing subtitles of the whole library again before it answers.
    /// </summary>
    private static readonly TimeSpan _saveTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Bazarr replaces all its profiles at once, so nobody may read them while somebody else is about to save them.
    /// </summary>
    private static readonly SemaphoreSlim _profilesLock = new(1, 1);

    /// <summary>
    /// The languages Bazarr made up its own code for, and other names they go by. The first one is the right tag.
    /// </summary>
    private static readonly Dictionary<string, string[]> _ownCodes = new(StringComparer.Ordinal)
    {
        ["pb"] = ["pt-BR", "pob"],
        ["zt"] = ["zh-TW", "zh-Hant", "zh-Hant-TW", "zh-Hant-HK", "zh-HK", "zh-MO", "zht"],
        ["ea"] = ["es-419", "es-MX", "spl"]
    };

    private readonly IConnectedApps _connectedApps;
    private readonly ILocalizationManager _localization;
    private readonly TimeProvider _timeProvider;
    private (DateTimeOffset Read, List<BazarrModels.Language> Languages)? _known;

    public BazarrLanguages(IConnectedApps connectedApps, ILocalizationManager localization, TimeProvider timeProvider)
    {
        _connectedApps = connectedApps;
        _localization = localization;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Bazarr's own codes mean nothing to anybody else.
    /// </summary>
    public static string ToTag(string? language)
    {
        var code = GetOwnCode(language);
        return code is null ? language ?? string.Empty : _ownCodes[code][0];
    }

    /// <summary>
    /// Whether a result is in the wanted language. Brazilian Portuguese is not Portuguese.
    /// </summary>
    public static bool IsIn(string? language, string code)
        => string.Equals(GetOwnCode(language) ?? GetPrimary(language), code, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<SubtitleLanguageDto>> GetAllAsync(string? readerLanguage, CancellationToken cancellationToken)
    {
        var known = await GetKnownAsync(cancellationToken).ConfigureAwait(false);
        var before = CultureInfo.CurrentUICulture;
        var reader = FindCulture(readerLanguage?.Replace('_', '-'));
        try
        {
            // Names are only given in the language of whoever is running
            CultureInfo.CurrentUICulture = reader ?? before;
            return known
                .Select(i => new SubtitleLanguageDto(ToTag(i.Code2), i.Name ?? i.Code2!, reader is null ? null : GetLocalName(ToTag(i.Code2))))
                .ToList();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private static string? GetLocalName(string tag)
        => FindCulture(tag)?.DisplayName is { } name && !string.Equals(name, tag, StringComparison.OrdinalIgnoreCase) ? name : null;

    private static CultureInfo? FindCulture(string? name)
    {
        try
        {
            return string.IsNullOrEmpty(name) ? null : CultureInfo.GetCultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds Bazarr's code for a language, whichever way it is written.
    /// </summary>
    public async Task<string?> FindCodeAsync(string language, CancellationToken cancellationToken)
    {
        var known = await GetKnownAsync(cancellationToken).ConfigureAwait(false);
        if (GetOwnCode(language) is { } own)
        {
            return known.Find(i => i.Code2 == own)?.Code2;
        }

        var primary = GetPrimary(language);
        if (primary.Length is not (2 or 3))
        {
            return null;
        }

        return Find(primary) ?? (_localization.FindLanguageInfo(primary)?.TwoLetterISOLanguageName is { Length: 2 } other ? Find(other) : null);

        string? Find(string code) => known.Find(i => string.Equals(i.Code2, code, StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Code3, code, StringComparison.OrdinalIgnoreCase))?.Code2;
    }

    /// <summary>
    /// Makes sure Bazarr looks for these languages of a film or series. What it looks for already stays, also for everything else.
    /// </summary>
    /// <param name="readPath">Where to read the film or series.</param>
    /// <param name="writePath">Where to give it another profile.</param>
    /// <param name="fallback">Finds the profile to start from when it has none.</param>
    /// <param name="codes">The languages in Bazarr's codes.</param>
    /// <returns>A task.</returns>
    public async Task WidenAsync(string readPath, string writePath, Func<Task<int?>> fallback, IReadOnlyCollection<string> codes)
    {
        await _profilesLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Read again, somebody may just have added another language to it
            var current = (await AskAsync<BazarrModels.Envelope<BazarrModels.Title>>(readPath).ConfigureAwait(false))?.Data?.FirstOrDefault()?.ProfileId;
            var profiles = await AskAsync<JsonArray>(ProfilesPath).ConfigureAwait(false) ?? [];
            var start = current ?? await fallback().ConfigureAwait(false);
            var old = profiles.OfType<JsonObject>().FirstOrDefault(i => GetId(i) == start);
            var items = (old?["items"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            var missing = codes
                .Where(code => !items.Exists(i => Text(i["language"]) == code && Text(i["forced"]) != "True"))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var wanted = GetId(old);
            if (missing.Count > 0)
            {
                var profile = Extend(old, items, missing);
                var same = profiles.OfType<JsonObject>().FirstOrDefault(i => IsSame(i, profile));
                if (same is null)
                {
                    profile["profileId"] = profiles.OfType<JsonObject>().Select(i => GetId(i) ?? 0).DefaultIfEmpty(0).Max() + 1;
                    profiles.Add(profile);
                }

                await SaveAsync(missing, same is null ? profiles : null).ConfigureAwait(false);
                wanted = GetId(same ?? profile);
            }

            if (wanted is not null && wanted != current)
            {
                await _connectedApps.SendAsync<object>(
                    ConnectedAppKind.Bazarr,
                    HttpMethod.Post,
                    writePath + "&profileid=" + wanted.Value.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            }
        }
        finally
        {
            _profilesLock.Release();
        }
    }

    /// <summary>
    /// Finds the profile with exactly these languages, and makes it when there is none.
    /// </summary>
    /// <param name="preferred">The one that is taken when several fit.</param>
    /// <param name="codes">The languages in Bazarr's codes.</param>
    /// <returns>Its number.</returns>
    public async Task<int> EnsureAsync(int? preferred, IReadOnlyCollection<string> codes)
    {
        await _profilesLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var profiles = await AskAsync<JsonArray>(ProfilesPath).ConfigureAwait(false) ?? [];
            var wanted = codes.Distinct(StringComparer.Ordinal).ToList();
            var profile = Extend(null, [], wanted);
            var same = profiles.OfType<JsonObject>()
                .Where(i => IsSame(i, profile) || (GetId(i) == preferred && GetCodes(i).SetEquals(wanted)))
                .OrderBy(i => GetId(i) == preferred ? 0 : 1)
                .FirstOrDefault();
            if (GetId(same) is { } known)
            {
                return known;
            }

            var id = profiles.OfType<JsonObject>().Select(i => GetId(i) ?? 0).DefaultIfEmpty(0).Max() + 1;
            profile["profileId"] = id;
            profiles.Add(profile);
            await SaveAsync(wanted, profiles).ConfigureAwait(false);
            return id;
        }
        finally
        {
            _profilesLock.Release();
        }
    }

    private static HashSet<string> GetCodes(JsonObject profile)
        => (profile["items"] as JsonArray ?? []).OfType<JsonObject>().Select(i => Text(i["language"])).ToHashSet(StringComparer.Ordinal);

    private static string? GetOwnCode(string? language)
        => _ownCodes.FirstOrDefault(i => string.Equals(i.Key, language, StringComparison.OrdinalIgnoreCase)
            || i.Value.Contains(language, StringComparer.OrdinalIgnoreCase)).Key;

    private static string GetPrimary(string? language) => (language ?? string.Empty).Trim().Split('-', '_')[0];

    private static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;

    private static int? GetId(JsonObject? profile)
        => int.TryParse(Text(profile?["profileId"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>
    /// The same rules with more languages. Without a cutoff, because that would stop the search at the first language that is there.
    /// </summary>
    private static JsonObject Extend(JsonObject? old, List<JsonObject> items, List<string> missing)
    {
        var id = items.Select(i => int.TryParse(Text(i["id"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0).DefaultIfEmpty(0).Max();
        var all = new JsonArray(items.Select(i => i.DeepClone()).ToArray());
        foreach (var code in missing)
        {
            all.Add(new JsonObject
            {
                ["id"] = ++id,
                ["language"] = code,
                ["audio_exclude"] = "False",
                ["audio_only_include"] = "False",
                ["hi"] = "False",
                ["forced"] = "False"
            });
        }

        return new JsonObject
        {
            ["name"] = "PipFlick: " + string.Join(", ", all.Select(i => Text(i!["language"])).Distinct(StringComparer.Ordinal)),
            ["cutoff"] = null,
            ["items"] = all,
            ["mustContain"] = old?["mustContain"]?.DeepClone() ?? new JsonArray(),
            ["mustNotContain"] = old?["mustNotContain"]?.DeepClone() ?? new JsonArray(),
            ["originalFormat"] = old?["originalFormat"]?.DeepClone(),
            ["tag"] = null
        };
    }

    private static bool IsSame(JsonObject one, JsonObject other)
        => one["cutoff"] is null
            && one["groups"] is null
            && Text(one["mustContain"]) == Text(other["mustContain"])
            && Text(one["mustNotContain"]) == Text(other["mustNotContain"])
            && (Text(one["originalFormat"]) is "1" or "true") == (Text(other["originalFormat"]) is "1" or "true")
            && GetRules(one).SetEquals(GetRules(other));

    private static HashSet<string> GetRules(JsonObject profile)
        => ((profile["items"] as JsonArray) ?? [])
            .OfType<JsonObject>()
            .Select(i => string.Join('|', new[] { "language", "hi", "forced", "audio_exclude", "audio_only_include" }.Select(name => i[name] is { } value ? value.ToString() : "False")))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Bazarr sends the languages of a profile with groups twice, but only takes the groups back.
    /// </summary>
    private static JsonNode ToSaved(JsonNode? node)
    {
        if (node is not JsonObject profile || GetId(profile) is null || profile["name"] is null || profile["items"] is null)
        {
            // Saving a list that is not understood would delete profiles
            throw new ConnectedAppException(ConnectedAppState.WrongApp, "The language profiles make no sense");
        }

        var saved = profile.DeepClone().AsObject();
        if (saved["groups"] is JsonArray groups)
        {
            saved.Remove("groups");
            saved["items"] = new JsonObject { ["groups"] = groups };
        }

        return saved;
    }

    /// <summary>
    /// Each part replaces everything Bazarr has, so only what has to change is sent, and always complete.
    /// </summary>
    private async Task SaveAsync(List<string> codes, JsonArray? profiles)
    {
        var fields = new List<KeyValuePair<string, string>>();
        var enabled = (await AskAsync<List<BazarrModels.Language>>(LanguagesPath).ConfigureAwait(false) ?? [])
            .Where(i => i.Enabled && !string.IsNullOrEmpty(i.Code2))
            .Select(i => i.Code2!)
            .ToList();
        if (codes.Exists(i => !enabled.Contains(i)))
        {
            fields.AddRange(enabled.Union(codes, StringComparer.Ordinal).Select(i => new KeyValuePair<string, string>("languages-enabled", i)));
        }

        if (profiles is not null)
        {
            fields.Add(new("languages-profiles", new JsonArray(profiles.Select(ToSaved).ToArray()).ToJsonString()));
        }

        if (fields.Count > 0)
        {
            await _connectedApps.SendAsync<object>(
                ConnectedAppKind.Bazarr,
                HttpMethod.Post,
                "/api/system/settings",
                new ConnectedAppForm(fields),
                _saveTimeout).ConfigureAwait(false);
        }
    }

    private async Task<List<BazarrModels.Language>> GetKnownAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        if (_known is { } known && now - known.Read < _keepLanguages)
        {
            return known.Languages;
        }

        var languages = (await AskAsync<List<BazarrModels.Language>>(LanguagesPath, cancellationToken).ConfigureAwait(false) ?? [])
            .Where(i => !string.IsNullOrEmpty(i.Code2))
            .ToList();
        if (languages.Count > 0)
        {
            _known = (now, languages);
        }

        return languages;
    }

    private Task<T?> AskAsync<T>(string path, CancellationToken cancellationToken = default)
        => _connectedApps.SendAsync<T>(ConnectedAppKind.Bazarr, HttpMethod.Get, path, cancellationToken: cancellationToken);
}
