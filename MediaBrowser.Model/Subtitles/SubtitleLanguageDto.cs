namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// A language subtitles can be found in.
/// </summary>
/// <param name="Tag">The language tag, like cs or pt-BR.</param>
/// <param name="Name">The English name, for browsers that do not know the language.</param>
public record SubtitleLanguageDto(string Tag, string Name);
