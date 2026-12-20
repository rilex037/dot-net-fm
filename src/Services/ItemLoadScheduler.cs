namespace DotNetFM;

/// <summary>
/// Lazy, on-demand loader for the slow per-item extras of a folder listing: real thumbnails/icons and
/// folder entry counts. Nothing is loaded up front. The view reports the items that are on screen
/// (<see cref="Request"/>) and only those are fetched, by a few background workers, nearest first.
/// A new request replaces the previous queue, so items the user scrolled past are dropped instead of
/// being loaded for nothing.
/// </summary>
public sealed class ItemLoadScheduler : IDisposable
{
    private const int WorkerCount = 4;

    private sealed class Generation
    {
        public Generation(int iconSize)
        {
            IconSize = iconSize;
            Token = Cts.Token;
        }

        public readonly CancellationTokenSource Cts = new();
        public readonly CancellationToken Token;
        public readonly HashSet<FolderItem> InFlight = new();
        public readonly int IconSize;
        public List<FolderItem> Queue = new();
        public int Head;
        public int Active;
    }

    private readonly IFileProvider _provider;
    private readonly object _gate = new();
    private Generation _gen = new(64);
    private bool _disposed;

    public ItemLoadScheduler(IFileProvider provider)
    {
        _provider = provider;
    }

    /// <summary>Drops everything queued or running (new folder, new icon size).</summary>
    public void Reset(int iconSize)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _gen.Cts.Cancel();
            _gen = new Generation(iconSize);
        }
    }

    /// <summary>Queues the given on-screen items (nearest first) that still need their icon or count.</summary>
    public void Request(IReadOnlyList<FolderItem> visible)
    {
        Generation gen;
        int spawn;

        lock (_gate)
        {
            if (_disposed) return;
            gen = _gen;

            var next = new List<FolderItem>();
            foreach (var item in visible)
            {
                if (item.NeedsLoad && !gen.InFlight.Contains(item))
                    next.Add(item);
            }

            gen.Queue = next;
            gen.Head = 0;

            spawn = Math.Min(WorkerCount - gen.Active, next.Count);
            if (spawn < 0) spawn = 0;
            gen.Active += spawn;
        }

        for (int i = 0; i < spawn; i++)
            _ = Task.Run(() => WorkerAsync(gen));
    }

    private async Task WorkerAsync(Generation gen)
    {
        var token = gen.Token;

        while (true)
        {
            FolderItem item;
            lock (_gate)
            {
                if (token.IsCancellationRequested || gen.Head >= gen.Queue.Count)
                {
                    gen.Active--;
                    return;
                }

                item = gen.Queue[gen.Head++];
                gen.InFlight.Add(item);
            }

            try
            {
                if (!item.IconRequested)
                {
                    item.IconRequested = true;
                    await item.LoadIconAsync(token, gen.IconSize).ConfigureAwait(false);
                }

                if (item.ItemCountPending && !token.IsCancellationRequested)
                {
                    try
                    {
                        string? text = await _provider.GetFolderSummaryAsync(item.FullPath, token).ConfigureAwait(false);
                        if (text != null && !token.IsCancellationRequested)
                            item.ItemCount = text;
                    }
                    finally
                    {
                        if (!token.IsCancellationRequested)
                            item.ItemCountPending = false;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
            finally
            {
                lock (_gate) { gen.InFlight.Remove(item); }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _gen.Cts.Cancel();
        }
    }
}
