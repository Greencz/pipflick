namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// A quality profile of a connected app.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name.</param>
public record ConnectedAppProfile(int Id, string Name);
