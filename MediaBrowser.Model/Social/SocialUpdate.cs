namespace MediaBrowser.Model.Social;

/// <summary>
/// Tells a client to ask for something again.
/// </summary>
/// <param name="Part">What changed.</param>
/// <param name="AskedBy">The name of somebody who just asked to be friends, or null.</param>
public record SocialUpdate(SocialPart Part, string? AskedBy = null);
