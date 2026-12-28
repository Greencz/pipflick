namespace MediaBrowser.Model.Requests;

/// <summary>
/// The answer to asking for something.
/// </summary>
/// <param name="Outcome">What became of it.</param>
public record MediaAskResultDto(MediaAskOutcome Outcome);
