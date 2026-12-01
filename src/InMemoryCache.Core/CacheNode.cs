namespace InMemoryCache.Core;

internal sealed class CacheNode<TKey, TValue> where TKey : notnull
{
    public TKey Key { get; }
    public TValue Value { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public CacheNode<TKey, TValue>? Prev { get; set; }
    public CacheNode<TKey, TValue>? Next { get; set; }

    public CacheNode(TKey key, TValue value, DateTime? expiresAtUtc)
    {
        Key = key;
        Value = value;
        ExpiresAtUtc = expiresAtUtc;
    }

    public bool IsExpired(DateTime utcNow) =>
        ExpiresAtUtc.HasValue && utcNow >= ExpiresAtUtc.Value;
}
