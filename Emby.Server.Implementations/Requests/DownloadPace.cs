using System;
using System.Collections.Generic;
using System.Linq;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Watches whether downloads get on. The apps only say so when nothing moves at all.
/// </summary>
internal sealed class DownloadPace
{
    /// <summary>
    /// How long a slow download gets before another copy is tried.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(20);

    private const double SlowBytesPerSecond = 300_000;
    private static readonly TimeSpan _shortest = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan _longest = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _tooLong = TimeSpan.FromHours(3);

    private readonly Dictionary<string, Watch> _downloads = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public DownloadPace(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    // Takes what is left of all downloads of one app. Those that are not in there any more are forgotten.
    public void Note(string app, IReadOnlyDictionary<string, (double Left, bool IsMoving)> left)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_downloads)
        {
            foreach (var gone in _downloads.Where(i => i.Value.App == app && !left.ContainsKey(i.Key)).Select(i => i.Key).ToList())
            {
                _downloads.Remove(gone);
            }

            foreach (var (id, (bytes, isMoving)) in left)
            {
                if (!_downloads.TryGetValue(id, out var watch))
                {
                    _downloads[id] = watch = new Watch(app);
                }

                if (!isMoving)
                {
                    // Waiting for its turn is not slow
                    watch.Samples.Clear();
                    watch.SlowSince = null;
                    continue;
                }

                watch.Samples.Add((now, bytes));
                while (watch.Samples.Count > 2 && now - watch.Samples[1].Date >= _longest)
                {
                    watch.Samples.RemoveAt(0);
                }

                var (start, before) = watch.Samples[0];
                var time = now - start;
                if (time < _shortest)
                {
                    continue;
                }

                var speed = Math.Max(0, before - bytes) / time.TotalSeconds;
                var isSlow = speed < SlowBytesPerSecond && (speed <= 0 || bytes / speed > _tooLong.TotalSeconds);
                watch.SlowSince = isSlow ? watch.SlowSince ?? start : null;
            }
        }
    }

    // Gets whether a download is slow, and when another copy is tried. There is no such time when there is no other copy.
    public (bool IsSlow, DateTime? NextTry) Get(string id)
    {
        lock (_downloads)
        {
            return _downloads.TryGetValue(id, out var watch) && watch.SlowSince is { } since
                ? (true, watch.IsOnlyCopy ? null : (since + Patience).UtcDateTime)
                : (false, null);
        }
    }

    // There is nothing better, so it goes on with this one.
    public void Keep(string id)
    {
        lock (_downloads)
        {
            if (_downloads.TryGetValue(id, out var watch))
            {
                watch.IsOnlyCopy = true;
            }
        }
    }

    // Nobody could say whether there is another one, so that is asked again later.
    public void Postpone(string id)
    {
        lock (_downloads)
        {
            if (_downloads.TryGetValue(id, out var watch) && watch.SlowSince is not null)
            {
                watch.SlowSince = _timeProvider.GetUtcNow();
            }
        }
    }

    private sealed class Watch(string app)
    {
        public string App { get; } = app;

        public List<(DateTimeOffset Date, double Left)> Samples { get; } = [];

        public DateTimeOffset? SlowSince { get; set; }

        public bool IsOnlyCopy { get; set; }
    }
}
