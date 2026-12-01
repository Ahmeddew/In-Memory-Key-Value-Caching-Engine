using System.Text.Json;

namespace InMemoryCache.Core;

public sealed class LruCacheEngine<TKey, TValue> : ICacheStore<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, CacheNode<TKey, TValue>> _map;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly Timer? _cleanupTimer;
    private CacheNode<TKey, TValue>? _head;
    private CacheNode<TKey, TValue>? _tail;
    private bool _disposed;

    public LruCacheEngine(int capacity, TimeSpan? backgroundCleanupInterval = null)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be greater than zero.");

        _capacity = capacity;
        _map = new Dictionary<TKey, CacheNode<TKey, TValue>>(capacity);

        if (backgroundCleanupInterval.HasValue)
        {
            _cleanupTimer = new Timer(_ => PurgeExpired(), null, backgroundCleanupInterval.Value, backgroundCleanupInterval.Value);
        }
    }

    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _map.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    public void Set(TKey key, TValue value, TimeSpan? ttl = null)
    {
        if (ttl.HasValue && ttl.Value <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "TTL must be positive.");

        DateTime? expiresAt = ttl.HasValue ? DateTime.UtcNow.Add(ttl.Value) : null;

        _lock.EnterWriteLock();
        try
        {
            if (_map.TryGetValue(key, out var existing))
            {
                existing.Value = value;
                existing.ExpiresAtUtc = expiresAt;
                MoveToHead(existing);
                return;
            }

            if (_map.Count >= _capacity)
            {
                EvictLeastRecentlyUsed();
            }

            var node = new CacheNode<TKey, TValue>(key, value, expiresAt);
            _map[key] = node;
            AddToHead(node);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public bool TryGet(TKey key, out TValue? value)
    {
        _lock.EnterWriteLock();
        try
        {
            if (!_map.TryGetValue(key, out var node))
            {
                value = default;
                return false;
            }

            if (node.IsExpired(DateTime.UtcNow))
            {
                RemoveNode(node);
                _map.Remove(key);
                value = default;
                return false;
            }

            MoveToHead(node);
            value = node.Value;
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public bool Remove(TKey key)
    {
        _lock.EnterWriteLock();
        try
        {
            if (!_map.TryGetValue(key, out var node))
                return false;

            RemoveNode(node);
            return _map.Remove(key);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public void Clear()
    {
        _lock.EnterWriteLock();
        try
        {
            _map.Clear();
            _head = null;
            _tail = null;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public void SaveSnapshot(string filePath)
    {
        List<SnapshotRecord<TKey, TValue>> records;
        var now = DateTime.UtcNow;

        _lock.EnterReadLock();
        try
        {
            records = new List<SnapshotRecord<TKey, TValue>>(_map.Count);
            var current = _tail;
            while (current != null)
            {
                if (!current.IsExpired(now))
                {
                    records.Add(new SnapshotRecord<TKey, TValue>(current.Key, current.Value, current.ExpiresAtUtc));
                }
                current = current.Prev;
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }

        var tempFile = filePath + ".tmp";
        var json = JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = false });
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, filePath, overwrite: true);
    }

    public void LoadSnapshot(string filePath)
    {
        if (!File.Exists(filePath))
            return;

        var json = File.ReadAllText(filePath);
        var records = JsonSerializer.Deserialize<List<SnapshotRecord<TKey, TValue>>>(json);
        if (records == null)
            return;

        var now = DateTime.UtcNow;
        _lock.EnterWriteLock();
        try
        {
            _map.Clear();
            _head = null;
            _tail = null;

            foreach (var rec in records)
            {
                if (rec.ExpiresAtUtc.HasValue && now >= rec.ExpiresAtUtc.Value)
                    continue;

                if (_map.Count >= _capacity)
                    EvictLeastRecentlyUsed();

                var node = new CacheNode<TKey, TValue>(rec.Key, rec.Value, rec.ExpiresAtUtc);
                _map[rec.Key] = node;
                AddToHead(node);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void PurgeExpired()
    {
        var now = DateTime.UtcNow;
        _lock.EnterWriteLock();
        try
        {
            var current = _tail;
            while (current != null)
            {
                var prev = current.Prev;
                if (current.IsExpired(now))
                {
                    RemoveNode(current);
                    _map.Remove(current.Key);
                }
                current = prev;
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void AddToHead(CacheNode<TKey, TValue> node)
    {
        node.Prev = null;
        node.Next = _head;

        if (_head != null)
            _head.Prev = node;

        _head = node;
        _tail ??= node;
    }

    private void MoveToHead(CacheNode<TKey, TValue> node)
    {
        if (ReferenceEquals(node, _head))
            return;

        RemoveNode(node);
        AddToHead(node);
    }

    private void RemoveNode(CacheNode<TKey, TValue> node)
    {
        if (node.Prev != null)
            node.Prev.Next = node.Next;
        else
            _head = node.Next;

        if (node.Next != null)
            node.Next.Prev = node.Prev;
        else
            _tail = node.Prev;

        node.Prev = null;
        node.Next = null;
    }

    private void EvictLeastRecentlyUsed()
    {
        if (_tail == null)
            return;

        var victim = _tail;
        RemoveNode(victim);
        _map.Remove(victim.Key);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _cleanupTimer?.Dispose();
        _lock.Dispose();
        _disposed = true;
    }

    private sealed record SnapshotRecord<TK, TV>(TK Key, TV Value, DateTime? ExpiresAtUtc);
}
