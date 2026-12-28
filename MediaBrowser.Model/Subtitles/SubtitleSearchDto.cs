using System.Collections.Generic;

namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// The result of a search for subtitles.
/// </summary>
/// <param name="State">How it went.</param>
/// <param name="Results">What was found, the best first.</param>
/// <param name="Message">What went wrong, in Bazarr's words.</param>
public record SubtitleSearchDto(
    SubtitleSearchState State,
    IReadOnlyList<FoundSubtitleDto> Results,
    string? Message = null);
