using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// The parts of Bazarr's answers that are used here.
/// </summary>
internal static class BazarrModels
{
    internal sealed record Envelope<T>(List<T>? Data);

    /// <summary>
    /// A film or a series.
    /// </summary>
    internal sealed record Title(int? ProfileId);

    /// <summary>
    /// A film in Radarr or a series in Sonarr.
    /// </summary>
    internal sealed record Source(int Id);

    internal sealed record Movie(int RadarrId, string? Path, string? ImdbId, int? ProfileId);

    internal sealed record Series(int SonarrSeriesId, string? Path, string? ImdbId, int? ProfileId);

    internal sealed record Episode(int SonarrEpisodeId, string? Path, int Season, [property: JsonPropertyName("episode")] int Number);

    internal sealed record Profile(int ProfileId, List<ProfileItem>? Items = null);

    internal sealed record ProfileItem(string? Language);

    internal sealed record Language(string? Name, string? Code2, string? Code3, bool Enabled);

    internal sealed record Subtitle(
        string? Provider,
        [property: JsonPropertyName("subtitle")] string? Id,
        string? Language,
        string? Forced,
        [property: JsonPropertyName("hearing_impaired")] string? HearingImpaired,
        [property: JsonPropertyName("original_format")] string? OriginalFormat,
        [property: JsonPropertyName("release_info")] List<string>? ReleaseInfo,
        double Score,
        string? Uploader);

    internal sealed record Job(
        [property: JsonPropertyName("job_id")] int Id,
        [property: JsonPropertyName("job_name")] string? Name,
        string? Status);
}
