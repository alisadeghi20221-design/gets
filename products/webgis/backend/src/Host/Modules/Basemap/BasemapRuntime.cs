using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace WebGis.Host.Modules.Basemap;

public sealed record CachedBasemapTile(byte[] Bytes, string ContentType, bool NoContent);

public sealed class BasemapTileCache
{
    private sealed class Entry
    {
        public required string Key { get; init; }
        public required CachedBasemapTile Tile { get; init; }
        public required DateTime StoredAtUtc { get; init; }
        public required long Size { get; init; }
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _lru = new();
    private int _ttlSeconds;
    private long _maxBytes;
    private long _bytes;

    public BasemapTileCache(IOptions<BasemapOptions> options)
    {
        _ttlSeconds = options.Value.Cache.TtlSeconds;
        _maxBytes = options.Value.Cache.MaxBytes;
    }

    public int Count { get { lock (_sync) return _map.Count; } }
    public long Bytes { get { lock (_sync) return _bytes; } }

    /** Applies the admin-editable cache limits immediately; shrinking evicts LRU entries. */
    public void Configure(int ttlSeconds, long maxBytes)
    {
        lock (_sync)
        {
            _ttlSeconds = ttlSeconds;
            _maxBytes = maxBytes;
            while (_lru.First is not null && (_ttlSeconds <= 0 || _maxBytes <= 0 || _bytes > _maxBytes))
                RemoveNode(_lru.First);
        }
    }

    public static string BuildKey(Guid sourceId, long revision, string fingerprint, int level, long x, long y) =>
        $"{sourceId:N}:{BasemapDomain.FormatLong(revision)}:{fingerprint}:{level}:{BasemapDomain.FormatLong(x)}:{BasemapDomain.FormatLong(y)}";

    public bool TryGet(string key, out CachedBasemapTile tile)
    {
        lock (_sync)
        {
            tile = null!;
            if (_ttlSeconds <= 0 || _maxBytes <= 0 || !_map.TryGetValue(key, out var node)) return false;
            if (node.Value.StoredAtUtc.AddSeconds(_ttlSeconds) <= DateTime.UtcNow)
            {
                RemoveNode(node);
                return false;
            }
            _lru.Remove(node);
            _lru.AddLast(node);
            tile = node.Value.Tile;
            return true;
        }
    }

    public void Set(string key, CachedBasemapTile tile)
    {
        if (_ttlSeconds <= 0 || _maxBytes <= 0) return;
        var size = (long)tile.Bytes.Length + key.Length * 2L + 96;
        if (size > _maxBytes) return;
        lock (_sync)
        {
            if (_map.TryGetValue(key, out var existing)) RemoveNode(existing);
            while (_bytes + size > _maxBytes && _lru.First is not null) RemoveNode(_lru.First);
            var node = new LinkedListNode<Entry>(new Entry
            {
                Key = key, Tile = tile, StoredAtUtc = DateTime.UtcNow, Size = size
            });
            _lru.AddLast(node);
            _map[key] = node;
            _bytes += size;
        }
    }

    public void InvalidateSource(Guid sourceId)
    {
        var prefix = sourceId.ToString("N") + ":";
        lock (_sync)
        {
            var node = _lru.First;
            while (node is not null)
            {
                var next = node.Next;
                if (node.Value.Key.StartsWith(prefix, StringComparison.Ordinal)) RemoveNode(node);
                node = next;
            }
        }
    }

    private void RemoveNode(LinkedListNode<Entry> node)
    {
        _lru.Remove(node);
        _map.Remove(node.Value.Key);
        _bytes -= node.Value.Size;
    }
}

public sealed record BasemapMetricsSnapshot(
    long totalRequests, long hits, long misses, double hitRatio,
    double p95ColdMs, double p95WarmMs, long coldRequests, long warmRequests,
    long timeouts, long sourceErrors, long queueRejected, long queueCurrent, long queueWaiting,
    int cacheEntries, long cacheBytes);

public sealed class BasemapMetrics(BasemapTileCache cache)
{
    private sealed class LatencyWindow
    {
        private readonly object _sync = new();
        private readonly Queue<double> _values = new();
        private const int Capacity = 512;
        public void Add(double ms)
        {
            lock (_sync)
            {
                _values.Enqueue(ms);
                while (_values.Count > Capacity) _values.Dequeue();
            }
        }
        public double P95()
        {
            lock (_sync)
            {
                if (_values.Count == 0) return 0;
                var ordered = _values.OrderBy(v => v).ToArray();
                var index = (int)Math.Ceiling(ordered.Length * 0.95) - 1;
                return Math.Round(ordered[Math.Clamp(index, 0, ordered.Length - 1)], 2);
            }
        }
    }

    private readonly LatencyWindow _cold = new();
    private readonly LatencyWindow _warm = new();
    private long _total, _hits, _misses, _coldRequests, _warmRequests, _timeouts, _sourceErrors, _queueRejected;
    private long _queueCurrent, _queueWaiting;

    public void RecordLookup(bool hit)
    {
        Interlocked.Increment(ref _total);
        if (hit) Interlocked.Increment(ref _hits); else Interlocked.Increment(ref _misses);
    }
    public void RecordCold(double ms) { Interlocked.Increment(ref _coldRequests); _cold.Add(ms); }
    public void RecordWarm(double ms) { Interlocked.Increment(ref _warmRequests); _warm.Add(ms); }
    public void RecordTimeout() => Interlocked.Increment(ref _timeouts);
    public void RecordSourceError() => Interlocked.Increment(ref _sourceErrors);
    public void RecordQueueRejected() => Interlocked.Increment(ref _queueRejected);
    public void SetQueue(long current, long waiting)
    {
        Interlocked.Exchange(ref _queueCurrent, current);
        Interlocked.Exchange(ref _queueWaiting, waiting);
    }

    public BasemapMetricsSnapshot Snapshot()
    {
        var total = Interlocked.Read(ref _total);
        var hits = Interlocked.Read(ref _hits);
        var misses = Interlocked.Read(ref _misses);
        return new(
            total, hits, misses, total == 0 ? 0 : Math.Round((double)hits / total, 4),
            _cold.P95(), _warm.P95(), Interlocked.Read(ref _coldRequests), Interlocked.Read(ref _warmRequests),
            Interlocked.Read(ref _timeouts), Interlocked.Read(ref _sourceErrors), Interlocked.Read(ref _queueRejected),
            Interlocked.Read(ref _queueCurrent), Interlocked.Read(ref _queueWaiting), cache.Count, cache.Bytes);
    }
}

public sealed class BasemapUpstreamGate
{
    private sealed class Lease(BasemapUpstreamGate owner) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Release();
        }
    }

    private readonly SemaphoreSlim _semaphore;
    private readonly object _sync = new();
    private readonly int _maxQueue;
    private readonly BasemapMetrics _metrics;
    private int _current;
    private int _waiting;

    public BasemapUpstreamGate(IOptions<BasemapOptions> options, BasemapMetrics metrics)
    {
        _semaphore = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrentUpstream));
        _maxQueue = Math.Max(0, options.Value.MaxQueuedUpstream);
        _metrics = metrics;
    }

    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        if (_semaphore.Wait(0))
        {
            lock (_sync) { _current++; Publish(); }
            return new Lease(this);
        }
        lock (_sync)
        {
            if (_waiting >= _maxQueue)
            {
                _metrics.RecordQueueRejected();
                throw new BasemapUpstreamException(429, "basemap_queue_full", "ظرفیت صف سرویس نقشه پایه تکمیل است؛ لطفاً بعداً تلاش کنید");
            }
            _waiting++;
            Publish();
        }
        try
        {
            await _semaphore.WaitAsync(ct);
        }
        finally
        {
            lock (_sync)
            {
                _waiting--;
                if (!ct.IsCancellationRequested) _current++;
                Publish();
            }
        }
        return new Lease(this);
    }

    private void Release()
    {
        _semaphore.Release();
        lock (_sync) { _current--; Publish(); }
    }

    private void Publish() => _metrics.SetQueue(_current, _waiting);
}
