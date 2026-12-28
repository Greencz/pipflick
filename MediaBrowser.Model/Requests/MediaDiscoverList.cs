namespace MediaBrowser.Model.Requests;

/// <summary>
/// What somebody without a title in mind can look through.
/// </summary>
public enum MediaDiscoverList
{
    /// <summary>
    /// What many people look at now.
    /// </summary>
    Popular = 0,

    /// <summary>
    /// Films that can be had at home for a short time, and series that have just started.
    /// </summary>
    New = 1,

    /// <summary>
    /// What comes out in the next months.
    /// </summary>
    ComingSoon = 2
}
