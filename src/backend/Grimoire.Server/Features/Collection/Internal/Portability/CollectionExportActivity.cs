namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>
/// The owners whose collection is being exported right now (design, Decision 21 and Global
/// Constraints, Export In Progress Notice): a count of running exports per owner id under one
/// lock, in the web process's memory and nowhere else. The export pipeline begins one before
/// its read transaction and disposes it when the export ends, however it ends; a browser
/// change route asks <see cref="IsRunning"/> after its change committed.
/// </summary>
internal sealed class CollectionExportActivity
{
    private readonly Dictionary<Guid, int> _running = [];
    private readonly Lock _lock = new();

    /// <summary>Counts one more running export for <paramref name="ownerId"/> until the handle is disposed.</summary>
    public IDisposable Begin(Guid ownerId)
    {
        lock (_lock)
        {
            _running[ownerId] = _running.GetValueOrDefault(ownerId) + 1;
        }

        return new Handle(this, ownerId);
    }

    /// <summary>Whether at least one export of <paramref name="ownerId"/>'s collection is running.</summary>
    public bool IsRunning(Guid ownerId)
    {
        lock (_lock)
        {
            return _running.ContainsKey(ownerId);
        }
    }

    private void End(Guid ownerId)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(ownerId, out var count))
            {
                if (count <= 1)
                {
                    _running.Remove(ownerId);
                }
                else
                {
                    _running[ownerId] = count - 1;
                }
            }
        }
    }

    /// <summary>One running export; disposing it ends it once, and a second dispose does nothing.</summary>
    private sealed class Handle(CollectionExportActivity activity, Guid ownerId) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                activity.End(ownerId);
            }
        }
    }
}
