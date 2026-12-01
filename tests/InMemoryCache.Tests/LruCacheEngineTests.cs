using InMemoryCache.Core;
using Xunit;

namespace InMemoryCache.Tests;

public class LruCacheEngineTests
{
    [Fact]
    public void SetAndGet_ReturnsStoredValue()
    {
        using var cache = new LruCacheEngine<string, int>(capacity: 3);
        cache.Set("user:1", 42);

        var found = cache.TryGet("user:1", out var val);

        Assert.True(found);
        Assert.Equal(42, val);
    }

    [Fact]
    public void CapacityExceeded_EvictsLeastRecentlyUsedItem()
    {
        using var cache = new LruCacheEngine<string, string>(capacity: 2);
        cache.Set("k1", "v1");
        cache.Set("k2", "v2");

        // Access k1 so k2 becomes the least recently used entry
        _ = cache.TryGet("k1", out _);
        cache.Set("k3", "v3");

        Assert.False(cache.TryGet("k2", out _));
        Assert.True(cache.TryGet("k1", out _));
        Assert.True(cache.TryGet("k3", out _));
    }

    [Fact]
    public async Task ExpiredKey_IsNotReturned()
    {
        using var cache = new LruCacheEngine<string, string>(capacity: 5);
        cache.Set("session", "abc", TimeSpan.FromMilliseconds(50));

        await Task.Delay(90);

        Assert.False(cache.TryGet("session", out _));
    }

    [Fact]
    public void SaveAndLoadSnapshot_PreservesOrderAndNonExpiredKeys()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var cache = new LruCacheEngine<string, int>(capacity: 3))
            {
                cache.Set("a", 1);
                cache.Set("b", 2);
                cache.SaveSnapshot(path);
            }

            using var restored = new LruCacheEngine<string, int>(capacity: 3);
            restored.LoadSnapshot(path);

            Assert.True(restored.TryGet("a", out var a));
            Assert.Equal(1, a);
            Assert.True(restored.TryGet("b", out var b));
            Assert.Equal(2, b);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task ConcurrentReadsAndWrites_DoNotCorruptState()
    {
        using var cache = new LruCacheEngine<int, int>(capacity: 100);
        var tasks = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                int key = (worker * 500 + i) % 150;
                cache.Set(key, i);
                cache.TryGet(key, out _);
            }
        }));

        await Task.WhenAll(tasks);
        Assert.True(cache.Count <= 100);
    }
}
