using MediaBrowser.Model.Requests;

namespace MediaBrowser.Model.Social;

/// <summary>
/// Tells a client to ask for something again.
/// </summary>
/// <param name="Part">What changed.</param>
/// <param name="AskedBy">The name of somebody who just asked for something, or null.</param>
/// <param name="Title">The film or series this is about, or null.</param>
/// <param name="RequestState">What became of the film or series somebody asked for.</param>
public record SocialUpdate(SocialPart Part, string? AskedBy = null, string? Title = null, MediaRequestState RequestState = MediaRequestState.None);
