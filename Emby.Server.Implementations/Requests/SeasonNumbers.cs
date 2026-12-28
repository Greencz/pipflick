using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Seasons as they are kept in the database: "1,3", or null for all of them.
/// </summary>
internal static class SeasonNumbers
{
    public static IReadOnlyList<int>? Parse(string? text)
        => text?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(i => int.Parse(i, CultureInfo.InvariantCulture)).ToList();

    public static string? Format(IEnumerable<int>? numbers)
        => numbers is null ? null : string.Join(',', numbers.Distinct().Order().Select(i => i.ToString(CultureInfo.InvariantCulture)));

    // Gets whether everything in one is in the other one too.
    public static bool Covers(string? all, string? part)
        => all is null || (Parse(part) is { } numbers && numbers.All(Parse(all)!.Contains));
}
