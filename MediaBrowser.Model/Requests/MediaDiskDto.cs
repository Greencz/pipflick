using MediaBrowser.Model.ConnectedApps;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// The room for new films or series.
/// </summary>
/// <param name="App">Who reports it.</param>
/// <param name="Folder">The folder new films or series go to.</param>
/// <param name="FreeBytes">How much is free, or null when the app does not say.</param>
/// <param name="ComingBytes">How much what is being downloaded still needs.</param>
/// <param name="IsAnswering">Whether the app answers.</param>
/// <param name="IsNearlyFull">Whether nothing new is started because of it.</param>
public record MediaDiskDto(ConnectedAppKind App, string? Folder, long? FreeBytes, long ComingBytes, bool IsAnswering, bool IsNearlyFull);
