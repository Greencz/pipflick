using System.Collections.Generic;

namespace MediaBrowser.Controller.ConnectedApps;

/// <summary>
/// A body to send as a form instead of JSON. Bazarr takes its settings only like this.
/// </summary>
/// <param name="Fields">The fields. One name can come more than once.</param>
public sealed record ConnectedAppForm(IReadOnlyList<KeyValuePair<string, string>> Fields);
