namespace MediaBrowser.Model.Requests;

/// <summary>
/// What people may want to hear about.
/// </summary>
public enum MediaRequestNews
{
    /// <summary>
    /// Nothing.
    /// </summary>
    None = 0,

    /// <summary>
    /// Somebody asks and waits for the answer of an administrator.
    /// </summary>
    Asked = 1,

    /// <summary>
    /// Somebody asked for something and it is being downloaded. For administrators.
    /// </summary>
    Started = 2,

    /// <summary>
    /// An administrator said yes.
    /// </summary>
    Approved = 3,

    /// <summary>
    /// An administrator said no, or stopped it.
    /// </summary>
    Declined = 4,

    /// <summary>
    /// The first episodes are here.
    /// </summary>
    PartlyHere = 5,

    /// <summary>
    /// Everything that was asked for is here.
    /// </summary>
    Here = 6,

    /// <summary>
    /// It does not get any further.
    /// </summary>
    Stuck = 7,

    /// <summary>
    /// Nothing is started because the disk is nearly full. For administrators.
    /// </summary>
    DiskFull = 8,

    /// <summary>
    /// The one who asked took it back. For administrators, who then have nothing to answer any more.
    /// </summary>
    Cancelled = 9,

    /// <summary>
    /// Somebody else who waits for it chose another quality.
    /// </summary>
    QualityChanged = 10
}
