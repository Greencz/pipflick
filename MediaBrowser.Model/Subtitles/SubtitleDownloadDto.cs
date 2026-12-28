namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// The result of downloading subtitles.
/// </summary>
/// <param name="State">How it ended.</param>
/// <param name="Index">The index of the new track.</param>
/// <param name="Message">What went wrong, in Bazarr's words.</param>
public record SubtitleDownloadDto(SubtitleDownloadState State, int? Index = null, string? Message = null);
