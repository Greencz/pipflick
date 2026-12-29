namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// Subtitles that can be downloaded.
/// </summary>
/// <param name="Id">The id to download them with.</param>
/// <param name="Language">The two-letter language, with a region where it matters.</param>
/// <param name="Name">The release they were made for.</param>
/// <param name="Provider">The website they are on.</param>
/// <param name="Uploader">Who put them there.</param>
/// <param name="Score">How well they match the file, in percent.</param>
/// <param name="IsForced">Whether they only cover the foreign parts.</param>
/// <param name="IsHearingImpaired">Whether they also describe sounds.</param>
/// <param name="IsMachineTranslated">Whether a machine translated them.</param>
public record FoundSubtitleDto(
    string Id,
    string Language,
    string Name,
    string Provider,
    string? Uploader,
    int Score,
    bool IsForced,
    bool IsHearingImpaired,
    bool IsMachineTranslated = false);
