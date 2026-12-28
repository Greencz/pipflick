namespace MediaBrowser.Model.Statistics;

/// <summary>
/// How far back to count.
/// </summary>
public enum StatisticsPeriod
{
    /// <summary>
    /// The last seven days.
    /// </summary>
    Week = 0,

    /// <summary>
    /// The last thirty days.
    /// </summary>
    Month = 1,

    /// <summary>
    /// The last twelve months.
    /// </summary>
    Year = 2,

    /// <summary>
    /// Everything since counting began.
    /// </summary>
    Ever = 3
}
