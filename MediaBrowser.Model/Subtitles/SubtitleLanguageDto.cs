namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// A language subtitles can be found in.
/// </summary>
/// <param name="Tag">The language tag, like cs or pt-BR.</param>
/// <param name="Name">The English name.</param>
/// <param name="LocalName">The name in the language of the reader, for browsers that do not know it. They only know the most common ones.</param>
public record SubtitleLanguageDto(string Tag, string Name, string? LocalName = null);
