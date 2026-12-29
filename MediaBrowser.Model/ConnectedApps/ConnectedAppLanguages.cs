using System.Collections.Generic;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// A language profile of Bazarr.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name.</param>
/// <param name="Languages">The codes of its languages, the most wanted first.</param>
public record ConnectedAppLanguages(int Id, string Name, IReadOnlyList<string> Languages);
