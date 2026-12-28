using System;
using System.Globalization;
using System.Text.RegularExpressions;
using MediaBrowser.Controller.Subtitles;

namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// Changes the times inside a subtitle file and nothing else, so styles stay as they are.
/// </summary>
public static partial class SubtitleTimesRewriter
{
    private const string Time = @"(?:(\d+):)?(\d{1,2}):(\d{2})[.,](\d{2,3})";

    /// <summary>
    /// Moves every line.
    /// </summary>
    /// <param name="text">The content of an ASS, SSA, SRT or VTT file.</param>
    /// <param name="correction">What to do.</param>
    /// <returns>The new content.</returns>
    public static string Rewrite(string text, SubtitleCorrection correction)
        => LinePattern().Replace(text, match =>
        {
            var isAss = match.Groups["ass"].Success;
            // The groups of the other formats come after those of ASS
            var first = isAss ? 1 : 9;
            var (start, end) = correction.Apply(Read(match, first), Read(match, first + 4));
            var separator = match.Value.Contains(',', StringComparison.Ordinal) ? ',' : '.';
            return isAss
                ? match.Groups["ass"].Value + WriteAss(start) + "," + WriteAss(end)
                : Write(start, separator) + " --> " + Write(end, separator);
        });

    private static TimeSpan Read(Match match, int first)
    {
        var fraction = match.Groups[first + 3].Value;
        return new TimeSpan(
            0,
            match.Groups[first].Success ? int.Parse(match.Groups[first].Value, CultureInfo.InvariantCulture) : 0,
            int.Parse(match.Groups[first + 1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[first + 2].Value, CultureInfo.InvariantCulture),
            int.Parse(fraction, CultureInfo.InvariantCulture) * (fraction.Length == 2 ? 10 : 1));
    }

    private static string Write(TimeSpan time, char separator)
        => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}{separator}{time.Milliseconds:000}");

    private static string WriteAss(TimeSpan time)
        => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 10:00}");

    [GeneratedRegex(@"^(?:(?<ass>(?:Dialogue|Comment):[^,\r\n]*,)\s*" + Time + @"\s*,\s*" + Time + "|" + Time + @"[ \t]+-->[ \t]+" + Time + ")", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LinePattern();
}
