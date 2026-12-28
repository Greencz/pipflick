using System;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// An episode as Sonarr knows it.
/// </summary>
internal readonly record struct KnownEpisode(int Season, int Number, DateTime? DateOut, bool HasFile)
{
    public bool IsOut => DateOut <= DateTime.UtcNow;
}
