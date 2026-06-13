using System.Collections.Concurrent;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Vision;

public static class OcrSnapshotCache
{
    private static readonly ConcurrentDictionary<string, CacheEntry> Entries = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(3);

    public static bool TryGet(string key, out OcrExtractionResult result)
    {
        result = new OcrExtractionResult();
        if (!Entries.TryGetValue(key, out var entry))
            return false;
        if (DateTime.UtcNow - entry.CapturedAtUtc > Ttl)
        {
            Entries.TryRemove(key, out _);
            return false;
        }
        result = entry.Result;
        return true;
    }

    public static void Set(string key, OcrExtractionResult result) =>
        Entries[key] = new CacheEntry { Result = result, CapturedAtUtc = DateTime.UtcNow };

    public static string BuildKey(long windowHandle, int width, int height, string area) =>
        $"{windowHandle}:{width}x{height}:{area}";

    public static void Invalidate(long windowHandle)
    {
        var prefix = $"{windowHandle}:";
        foreach (var key in Entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
            Entries.TryRemove(key, out _);
    }

    private sealed class CacheEntry
    {
        public OcrExtractionResult Result { get; init; } = new();
        public DateTime CapturedAtUtc { get; init; }
    }
}
