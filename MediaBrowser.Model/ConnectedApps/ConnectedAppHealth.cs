using System.Collections.Generic;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// What works in a connected app and what does not.
/// </summary>
/// <param name="Kind">The app.</param>
/// <param name="Check">Whether it answers and is set up.</param>
/// <param name="Folders">Whether it looks at the same files.</param>
public record ConnectedAppHealth(ConnectedAppKind Kind, ConnectedAppCheck Check, IReadOnlyList<ConnectedAppFolder> Folders);
