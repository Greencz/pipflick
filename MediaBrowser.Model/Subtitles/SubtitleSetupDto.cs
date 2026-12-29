using System.Collections.Generic;

namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// Which subtitles come by themselves with everything new.
/// </summary>
/// <param name="Languages">The tags of the languages, like "cs". Empty as long as nobody chose any.</param>
/// <param name="HasSources">Whether there is any website to get subtitles from.</param>
/// <param name="IsMachineTranslated">Whether subtitles translated by a machine are found too.</param>
public record SubtitleSetupDto(IReadOnlyList<string> Languages, bool HasSources, bool IsMachineTranslated);
