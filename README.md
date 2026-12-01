# In-Memory Key-Value Caching Engine

A thread-safe, bounded in-memory key-value cache library written in C# (.NET 8) featuring $O(1)$ average-case lookups and evictions, per-key TTL expiration, and atomic disk snapshots.

## Architecture & Data Structures

To guarantee constant-time operations under bounded memory constraints, the engine combines two core structures:

```
Hash Map (Dictionary<TKey, CacheNode>) ---> O(1) Key Lookup
                    |
                    v
Doubly Linked List (Head <-> ... <-> Tail) ---> O(1) LRU Promotion & Eviction
```

- **Hash Table (`Dictionary<TKey, CacheNode>`)**: Maps keys directly to their internal list nodes.
- **Doubly Linked List**: Tracks access recency. Newly inserted or accessed entries move to `Head`; when capacity is reached, `Tail` is evicted without scanning.
- **Concurrency Control**: Synchronized via `ReaderWriterLockSlim` so state mutations and LRU pointer updates remain consistent across worker threads.
- **Dual Expiration Strategy**:
  1. *Lazy expiration* on `TryGet` checks `ExpiresAtUtc` immediately before returning stale data.
  2. *Background sweep* (`System.Threading.Timer`) optionally purges expired nodes in the background.
- **Snapshot Persistence**: Serializes active entries to a temporary file and performs an atomic `File.Move` replacement to prevent partial writes on crash.

## Usage

```csharp
using InMemoryCache.Core;

using var cache = new LruCacheEngine<string, string>(
    capacity: 1000,
    backgroundCleanupInterval: TimeSpan.FromSeconds(30));

cache.Set("user:1042", "active", ttl: TimeSpan.FromMinutes(5));

if (cache.TryGet("user:1042", out var status))
{
    Console.WriteLine($"User status: {status}");
}

cache.SaveSnapshot("cache.snapshot.json");
```

## Running Tests

```bash
dotnet test
```

## Complexity Analysis

| Operation | Average Time | Space |
| :--- | :---: | :---: |
| `Set` | $O(1)$ | $O(N)$ |
| `TryGet` | $O(1)$ | $O(1)$ |
| `Remove` | $O(1)$ | $O(1)$ |
| `PurgeExpired` | $O(N)$ | $O(1)$ |
