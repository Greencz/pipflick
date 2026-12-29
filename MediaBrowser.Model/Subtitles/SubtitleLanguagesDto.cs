using System.Collections.Generic;

namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// The languages subtitles can be found in.
/// </summary>
/// <param name="State">Whether Bazarr could be asked: done, not connected or failed.</param>
/// <param name="Languages">The languages, by their English name.</param>
public record SubtitleLanguagesDto(SubtitleSearchState State, IReadOnlyList<SubtitleLanguageDto> Languages);
