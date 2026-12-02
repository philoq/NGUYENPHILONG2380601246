using Microsoft.Extensions.Caching.Memory;

namespace TravelPlannerAPI.Services;

// Cache only validated itinerary JSON, never conversation history or database entities.
public sealed class AiGenerationCache : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 64 });
    public string? Get(string key) => _cache.TryGetValue(key, out string? value) ? value : null;
    public void Set(string key, string value) => _cache.Set(key, value,
        new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10), Size = 1 });
    public void Dispose() => _cache.Dispose();
}
