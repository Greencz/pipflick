using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// What somebody asks for.
/// </summary>
/// <param name="Kind">Whether it is a film or a series.</param>
/// <param name="ExternalId">Its number at TMDB for a film or at TheTVDB for a series.</param>
/// <param name="Seasons">The seasons of a series. Null or empty for all of them.</param>
/// <param name="WantsNewEpisodes">Whether new episodes are wanted as they come out.</param>
/// <param name="IsHidden">Whether friends don't see it.</param>
/// <param name="Quality">The quality, or null for the usual one.</param>
/// <param name="SubtitleLanguages">The languages of the subtitles to get with it, or null for the usual ones.</param>
public record MediaAsk(
    MediaRequestKind Kind,
    int ExternalId,
    IReadOnlyList<int>? Seasons = null,
    bool WantsNewEpisodes = false,
    bool IsHidden = false,
    MediaQuality? Quality = null,
    IReadOnlyList<string>? SubtitleLanguages = null);
