using System.Collections.Concurrent;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// In-memory sliding-window counters, one list of entry times per key. Every check and
/// every change of one key happens under that key's lock, so a check and the entry it
/// adds are one atomic step. Pruning removes a key only under the same lock and only
/// while the dictionary still maps the key to that list, and every writer confirms the
/// mapping under the lock before it writes, so no entry is ever added to a list that
/// pruning has already dropped.
/// </summary>
internal sealed class SlidingWindows<TKey>
    where TKey : notnull
{
    private const int PruneEvery = 256;

    private readonly ConcurrentDictionary<TKey, List<DateTimeOffset>> _windows;
    private long _writes;

    public SlidingWindows(IEqualityComparer<TKey>? comparer = null)
    {
        _windows = new ConcurrentDictionary<TKey, List<DateTimeOffset>>(comparer);
    }

    /// <summary>
    /// Adds an entry at <paramref name="now"/> when fewer than <paramref name="limit"/>
    /// entries are within <paramref name="window"/>, and returns <c>null</c>; otherwise
    /// adds nothing and returns how long until the oldest entry leaves the window.
    /// </summary>
    public TimeSpan? TryAdd(TKey key, int limit, TimeSpan window, DateTimeOffset now)
    {
        var cutoff = now - window;
        var refused = Locked(key, entries =>
        {
            Trim(entries, cutoff);
            if (entries.Count >= limit)
            {
                return entries.Min() + window - now;
            }

            entries.Add(now);
            return (TimeSpan?)null;
        });
        PruneSometimes(cutoff);
        return refused;
    }

    /// <summary>Adds an entry at <paramref name="now"/> unconditionally.</summary>
    public void Add(TKey key, TimeSpan window, DateTimeOffset now)
    {
        var cutoff = now - window;
        Locked(key, entries =>
        {
            Trim(entries, cutoff);
            entries.Add(now);
            return true;
        });
        PruneSometimes(cutoff);
    }

    /// <summary>Removes one entry recorded at <paramref name="entry"/>, if it is still there.</summary>
    public void Remove(TKey key, DateTimeOffset entry)
    {
        if (!_windows.TryGetValue(key, out var entries))
        {
            return;
        }

        lock (entries)
        {
            entries.Remove(entry);
        }
    }

    /// <summary>The entries of <paramref name="key"/> within <paramref name="window"/>.</summary>
    public int Count(TKey key, TimeSpan window, DateTimeOffset now)
    {
        // A list that pruning has just dropped held only expired entries, so reading it
        // gives the same zero a fresh list would.
        if (!_windows.TryGetValue(key, out var entries))
        {
            return 0;
        }

        lock (entries)
        {
            Trim(entries, now - window);
            return entries.Count;
        }
    }

    /// <summary>Drops every key whose entries have all left the window ending at <paramref name="cutoff"/>.</summary>
    internal void Prune(DateTimeOffset cutoff)
    {
        foreach (var (key, entries) in _windows)
        {
            lock (entries)
            {
                if (entries.TrueForAll(entry => entry <= cutoff))
                {
                    _windows.TryRemove(KeyValuePair.Create(key, entries));
                }
            }
        }
    }

    internal int Keys => _windows.Count;

    private T Locked<T>(TKey key, Func<List<DateTimeOffset>, T> action)
    {
        while (true)
        {
            var entries = _windows.GetOrAdd(key, static _ => []);
            lock (entries)
            {
                // Pruning may have dropped this list between the lookup and the lock;
                // then look up again, which adds a fresh one.
                if (_windows.TryGetValue(key, out var current) && ReferenceEquals(current, entries))
                {
                    return action(entries);
                }
            }
        }
    }

    private void PruneSometimes(DateTimeOffset cutoff)
    {
        if (Interlocked.Increment(ref _writes) % PruneEvery == 0)
        {
            Prune(cutoff);
        }
    }

    private static void Trim(List<DateTimeOffset> entries, DateTimeOffset cutoff)
    {
        entries.RemoveAll(entry => entry <= cutoff);
    }
}
