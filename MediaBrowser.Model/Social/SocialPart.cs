namespace MediaBrowser.Model.Social;

/// <summary>
/// What changed.
/// </summary>
public enum SocialPart
{
    /// <summary>
    /// Who is friends with whom.
    /// </summary>
    Friends = 0,

    /// <summary>
    /// A list you see.
    /// </summary>
    Lists = 1,

    /// <summary>
    /// What somebody asked for.
    /// </summary>
    Requests = 2
}
