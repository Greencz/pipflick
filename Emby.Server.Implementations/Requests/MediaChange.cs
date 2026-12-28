using System.Collections.Generic;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// What was changed in Radarr or Sonarr to get something.
/// </summary>
internal sealed record MediaChange(int AppId, bool WasAdded, bool WasTurnedOn, bool WereNewSeasonsTurnedOn, IReadOnlyList<int> SeasonsTurnedOn, IReadOnlyList<int>? SeasonsMarkedBefore = null);
