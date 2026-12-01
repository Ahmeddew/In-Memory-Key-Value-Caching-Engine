namespace InMemoryCache.Core;

public interface ICacheStore<TKey, TValue> : IDisposable where TKey : notnull
{
    void Set(TKey key, TValue value, TimeSpan? ttl = null);
    bool TryGet(TKey key, out TValue? value);
    bool Remove(TKey key);
    int Count { get; }
    void Clear();
    void SaveSnapshot(string filePath);
    void LoadSnapshot(string filePath);
}
