using System.Collections.Concurrent;
using SAM.Core.Models;

namespace SAM.Desktop.Services;

public sealed record CachedAchievements(
    GameAchievements Data,
    DateTimeOffset LoadedAt);

/// <summary>
/// Keeps loaded achievement lists for the lifetime of the process so reopening
/// a game window does not repeat the Steam request.
/// </summary>
public sealed class AchievementCache
{
    private readonly ConcurrentDictionary<uint, CachedAchievements> _items = new();

    public bool TryGet(uint appId, out CachedAchievements? cached) =>
        _items.TryGetValue(appId, out cached);

    public void Set(uint appId, GameAchievements data) =>
        _items[appId] = new CachedAchievements(data, DateTimeOffset.Now);

    public void Invalidate(uint appId) => _items.TryRemove(appId, out _);
}
