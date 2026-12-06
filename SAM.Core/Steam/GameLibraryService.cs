using System.Collections.Concurrent;
using SAM.Core.Models;
using SAM.Core.Storage;

namespace SAM.Core.Steam;

public sealed record LibraryLoadResult(
    IReadOnlyList<GameSummary> Games,
    bool UsedWebApi,
    bool IsComplete,
    string? Warning);

public class GameLibraryService
{
    protected readonly LocalSteam _local;
    protected readonly SteamWebApiClient _api;
    protected readonly AppStorage _storage;

    public GameLibraryService(LocalSteam local, SteamWebApiClient api, AppStorage storage)
    {
        _local = local;
        _api = api;
        _storage = storage;
    }

    public virtual async Task<LibraryLoadResult> LoadAsync(
        string? apiKey,
        ulong steamId,
        int cacheHours,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var installed = _local.GetInstalledGames();
        var games = new Dictionary<uint, GameSummary>();
        foreach (InstalledGame item in installed)
        {
            games[item.AppId] = new GameSummary
            {
                AppId = item.AppId,
                Name = item.Name,
                IsInstalled = item.IsFullyInstalled,
                InstallDir = item.InstallDir,
                LastPlayed = item.LastPlayed,
            };
        }

        bool usedApi = !string.IsNullOrWhiteSpace(apiKey) && steamId != 0;
        bool isComplete = !usedApi;
        string? warning = null;
        if (usedApi)
        {
            try
            {
                IReadOnlyList<OwnedGame> owned = await _api.GetOwnedGamesAsync(
                    apiKey!,
                    steamId,
                    cancellationToken).ConfigureAwait(false);
                if (owned.Count == 0)
                {
                    warning = "Steam returned an empty library. Check the API key and profile privacy settings.";
                }
                else
                {
                    isComplete = true;
                }

                foreach (OwnedGame item in owned)
                {
                    if (games.TryGetValue(item.AppId, out GameSummary? game))
                    {
                        game.Name = item.Name;
                        game.PlaytimeMinutes = item.PlaytimeMinutes;
                        game.LastPlayed = item.LastPlayed ?? game.LastPlayed;
                        game.IconHash = item.IconHash;
                    }
                    else
                    {
                        games[item.AppId] = new GameSummary
                        {
                            AppId = item.AppId,
                            Name = item.Name,
                            PlaytimeMinutes = item.PlaytimeMinutes,
                            LastPlayed = item.LastPlayed,
                            IconHash = item.IconHash,
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warning = $"Could not load the owned games list: {ex.Message}";
            }
        }

        foreach (GameSummary game in games.Values)
        {
            if (game.AchievementTotal == 0)
            {
                game.AchievementTotal = _local.GetLocalAchievementDefinitions(game.AppId).Count;
            }
        }

        IReadOnlyDictionary<uint, (int PlaytimeMinutes, DateTimeOffset? LastPlayed)> playtimes =
            _local.GetLocalPlaytimes(steamId);
        foreach (GameSummary game in games.Values)
        {
            if (playtimes.TryGetValue(game.AppId, out var playtime))
            {
                if (game.PlaytimeMinutes <= 0)
                {
                    game.PlaytimeMinutes = playtime.PlaytimeMinutes;
                }

                game.LastPlayed ??= playtime.LastPlayed;
            }
        }

        Dictionary<uint, CachedProgress> cache = _storage.LoadProgressCache();
        foreach (GameSummary game in games.Values)
        {
            if (cache.TryGetValue(game.AppId, out CachedProgress? cached))
            {
                ApplyProgress(game, cached.Unlocked, cached.Total, cached.AllUnlocked, cached.FetchedAt);
            }
        }

        if (usedApi)
        {
            var stale = games.Values
                .Where(g => forceRefresh || IsStale(g, cacheHours))
                .Select(g => g.AppId)
                .ToList();

            if (stale.Count > 0)
            {
                try
                {
                    IReadOnlyList<AchievementProgress> progress = await _api
                        .GetAchievementsProgressAsync(apiKey!, steamId, stale, cancellationToken)
                        .ConfigureAwait(false);
                    DateTimeOffset now = DateTimeOffset.Now;
                    foreach (AchievementProgress item in progress)
                    {
                        if (!games.TryGetValue(item.AppId, out GameSummary? game))
                        {
                            continue;
                        }

                        ApplyProgress(game, item.Unlocked, item.Total, item.AllUnlocked, now);
                        cache[item.AppId] = new CachedProgress
                        {
                            Unlocked = item.Unlocked,
                            Total = item.Total,
                            AllUnlocked = item.AllUnlocked,
                            FetchedAt = now,
                        };
                    }

                    await _storage.SaveProgressCacheAsync(cache, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    warning ??= $"Could not refresh achievement progress: {ex.Message}";
                }
            }

            try
            {
                IReadOnlyList<BadgeInfo> badges = await _api
                    .GetBadgesAsync(apiKey!, steamId, cancellationToken)
                    .ConfigureAwait(false);
                foreach (BadgeInfo badge in badges)
                {
                    if (games.TryGetValue(badge.AppId, out GameSummary? game))
                    {
                        game.BadgeLevel = badge.Level;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warning ??= $"Could not load badges: {ex.Message}";
            }
        }

        foreach (GameSummary game in games.Values)
        {
            if (game.AchievementTotal == 0)
            {
                game.AchievementTotal = _local.GetLocalAchievementDefinitions(game.AppId).Count;
            }
        }

        return new LibraryLoadResult(
            games.Values
                .OrderByDescending(g => g.IsInstalled)
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            usedApi,
            isComplete,
            warning);
    }

    public async Task<GameAchievements?> GetAchievementsAsync(
        string? apiKey,
        ulong steamId,
        uint appId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AchievementDefinition> definitions = await GetDefinitionsAsync(
            apiKey,
            appId,
            cancellationToken).ConfigureAwait(false);

        if (definitions.Count == 0)
        {
            return null;
        }

        IReadOnlyList<AchievementState> states = Array.Empty<AchievementState>();
        if (!string.IsNullOrWhiteSpace(apiKey) && steamId != 0)
        {
            GameAchievements? achievements = await _api
                .GetPlayerAchievementsAsync(apiKey!, steamId, appId, cancellationToken)
                .ConfigureAwait(false);
            states = achievements?.States ?? Array.Empty<AchievementState>();
        }

        return new GameAchievements(appId, definitions, states);
    }

    public async Task<IReadOnlyList<GameAchievements>> GetAllAchievementsAsync(
        string? apiKey,
        ulong steamId,
        IReadOnlyList<uint> appIds,
        IProgress<(int Done, int Total)>? progress,
        CancellationToken cancellationToken = default)
    {
        var results = new ConcurrentBag<GameAchievements>();
        int done = 0;
        await Parallel.ForEachAsync(
                appIds,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = 4,
                    CancellationToken = cancellationToken,
                },
                async (appId, token) =>
                {
                    try
                    {
                        GameAchievements? data = await GetAchievementsAsync(
                                apiKey,
                                steamId,
                                appId,
                                token)
                            .ConfigureAwait(false);
                        if (data is not null)
                        {
                            results.Add(data);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // keep scanning other games
                    }

                    int current = Interlocked.Increment(ref done);
                    progress?.Report((current, appIds.Count));
                })
            .ConfigureAwait(false);

        return results.ToList();
    }

    public async Task<IReadOnlyList<AchievementDefinition>> GetDefinitionsAsync(
        string? apiKey,
        uint appId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AchievementDefinition> definitions =
            _storage.LoadSchemaCache(appId)
            ?? _local.GetLocalAchievementDefinitions(appId);

        if (definitions.Count == 0 && !string.IsNullOrWhiteSpace(apiKey))
        {
            IReadOnlyList<AchievementDefinition>? fetched = await _api
                .GetSchemaForGameAsync(apiKey!, appId, cancellationToken)
                .ConfigureAwait(false);
            if (fetched is not null)
            {
                definitions = fetched;
                await _storage.SaveSchemaCacheAsync(appId, definitions, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return definitions;
    }

    private static bool IsStale(GameSummary game, int cacheHours)
    {
        if (game.ProgressFetchedAt is null)
        {
            return true;
        }

        return game.ProgressFetchedAt.Value.AddHours(Math.Max(1, cacheHours)) < DateTimeOffset.Now;
    }

    private static void ApplyProgress(
        GameSummary game,
        int unlocked,
        int total,
        bool allUnlocked,
        DateTimeOffset fetchedAt)
    {
        if (total > 0)
        {
            game.AchievementTotal = total;
            game.AchievementUnlocked = Math.Clamp(unlocked, 0, total);
            game.ProgressKnown = true;
            game.ProgressFetchedAt = fetchedAt;
        }
    }
}
