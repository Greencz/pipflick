namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// Whether two apps look at the same files, and how sure that is.
/// </summary>
public enum ConnectedFolderMatch
{
    /// <summary>
    /// It could not be looked at.
    /// </summary>
    NotChecked = 0,

    /// <summary>
    /// Both see the same file with the same size.
    /// </summary>
    Proven = 1,

    /// <summary>
    /// Both see folders with the same names, but no file was compared.
    /// </summary>
    Likely = 2,

    /// <summary>
    /// Nothing speaks against it, but there is nothing to compare either.
    /// </summary>
    Unproven = 3,

    /// <summary>
    /// The files can be seen, but they are in no library of the right kind.
    /// </summary>
    NotInLibrary = 4,

    /// <summary>
    /// There is a folder with this address, but other files are in it.
    /// </summary>
    Different = 5,

    /// <summary>
    /// The files are nowhere to be found.
    /// </summary>
    NotSeen = 6,

    /// <summary>
    /// There is no library for this kind of thing yet.
    /// </summary>
    NoLibrary = 7
}
