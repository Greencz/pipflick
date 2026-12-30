using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Jellyfin.Server;

/// <summary>
/// Says which files of the web client a browser may keep for good, because a new version of them has a new address.
/// </summary>
public sealed partial class WebClientCaching
{
    private readonly string _index;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebClientCaching"/> class.
    /// </summary>
    /// <param name="webPath">The folder of the web client.</param>
    public WebClientCaching(string webPath)
    {
        var index = Path.Combine(webPath, "index.html");
        _index = File.Exists(index) ? File.ReadAllText(index) : string.Empty;
    }

    /// <summary>
    /// Whether the file never changes under this address.
    /// </summary>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="query">The query of the address, with its question mark.</param>
    /// <returns><c>true</c> when it can be kept for good.</returns>
    public bool IsForGood(string fileName, string? query)
    {
        if (HashInName().IsMatch(fileName))
        {
            return true;
        }

        // The first scripts keep their names, and the page asks for them with the hash of the whole build. The hash of another build
        // would get today's file, which must not stay under that address.
        var build = HashInQuery().Match(query ?? string.Empty);
        return build.Success && _index.Contains(fileName.Replace("@", "%40", StringComparison.Ordinal) + build.Value, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\.[0-9a-f]{20}\.")]
    private static partial Regex HashInName();

    [GeneratedRegex(@"^\?[0-9a-f]{20}(?=&|\?|$)")]
    private static partial Regex HashInQuery();
}
