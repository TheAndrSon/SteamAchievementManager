using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using SAM.Core.Models;

namespace SAM.Core.Steam;

public sealed class SteamWebApiClient : IDisposable
{
    private const string BaseUrl = "https://api.steampowered.com/";
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(4, 4);

    public SteamWebApiClient(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.BaseAddress ??= new Uri(BaseUrl);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SAM-Studio/8.0");
    }

    public async Task<IReadOnlyList<OwnedGame>> GetOwnedGamesAsync(
        string apiKey,
        ulong steamId,
        CancellationToken cancellationToken = default)
    {
        string url =
            "IPlayerService/GetOwnedGames/v1/" +
            $"?key={Uri.EscapeDataString(apiKey)}" +
            $"&steamid={steamId.ToString(CultureInfo.InvariantCulture)}" +
            "&include_appinfo=1&include_played_free_games=1&format=json";

        OwnedGamesResponse? response = await GetJsonAsync<OwnedGamesResponse>(url, cancellationToken)
            .ConfigureAwait(false);
        if (response?.Response?.Games is null)
        {
            return Array.Empty<OwnedGame>();
        }

        return response.Response.Games
            .Where(g => g.AppId != 0)
            .Select(g => new OwnedGame(
                g.AppId,
                string.IsNullOrWhiteSpace(g.Name) ? $"App {g.AppId}" : g.Name,
                g.PlaytimeForever,
                g.LastPlayed > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(g.LastPlayed).ToLocalTime()
                    : null,
                string.IsNullOrWhiteSpace(g.IconHash) ? null : g.IconHash,
                g.HasCommunityVisibleStats))
            .ToList();
    }

    public async Task<IReadOnlyList<AchievementProgress>> GetAchievementsProgressAsync(
        string apiKey,
        ulong steamId,
        IReadOnlyCollection<uint> appIds,
        CancellationToken cancellationToken = default)
    {
        if (appIds.Count == 0)
        {
            return Array.Empty<AchievementProgress>();
        }

        var results = new List<AchievementProgress>(appIds.Count);
        foreach (uint[] batch in appIds.Distinct().Chunk(100))
        {
            var query = new List<string>
            {
                $"key={Uri.EscapeDataString(apiKey)}",
                $"steamid={steamId.ToString(CultureInfo.InvariantCulture)}",
                "format=json",
            };
            for (int i = 0; i < batch.Length; i++)
            {
                query.Add($"appids[{i}]={batch[i].ToString(CultureInfo.InvariantCulture)}");
            }

            string url = "IPlayerService/GetAchievementsProgress/v1/?" + string.Join("&", query);
            AchievementsProgressResponse? response =
                await GetJsonAsync<AchievementsProgressResponse>(url, cancellationToken)
                    .ConfigureAwait(false);
            if (response?.Response?.Progress is null)
            {
                continue;
            }

            foreach (AchievementProgressEntry entry in response.Response.Progress)
            {
                results.Add(new AchievementProgress(
                    entry.AppId,
                    entry.Unlocked,
                    entry.Total,
                    entry.AllUnlocked));
            }
        }

        return results;
    }

    public async Task<GameAchievements?> GetPlayerAchievementsAsync(
        string apiKey,
        ulong steamId,
        uint appId,
        CancellationToken cancellationToken = default)
    {
        string url =
            "ISteamUserStats/GetPlayerAchievements/v1/" +
            $"?key={Uri.EscapeDataString(apiKey)}" +
            $"&steamid={steamId.ToString(CultureInfo.InvariantCulture)}" +
            $"&appid={appId.ToString(CultureInfo.InvariantCulture)}&l=english&format=json";

        PlayerAchievementsResponse? response =
            await GetJsonAsync<PlayerAchievementsResponse>(url, cancellationToken)
                .ConfigureAwait(false);
        if (response?.PlayerStats?.Achievements is null)
        {
            return null;
        }

        var states = response.PlayerStats.Achievements
            .Where(a => !string.IsNullOrWhiteSpace(a.ApiName))
            .Select(a => new AchievementState(
                a.ApiName!,
                a.Achieved,
                a.UnlockTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(a.UnlockTime).ToLocalTime()
                    : null))
            .ToList();

        return new GameAchievements(appId, Array.Empty<AchievementDefinition>(), states);
    }

    public async Task<IReadOnlyList<AchievementDefinition>?> GetSchemaForGameAsync(
        string apiKey,
        uint appId,
        CancellationToken cancellationToken = default)
    {
        string url =
            "ISteamUserStats/GetSchemaForGame/v2/" +
            $"?key={Uri.EscapeDataString(apiKey)}" +
            $"&appid={appId.ToString(CultureInfo.InvariantCulture)}&l=english&format=json";

        SchemaForGameResponse? response =
            await GetJsonAsync<SchemaForGameResponse>(url, cancellationToken)
                .ConfigureAwait(false);
        SchemaAchievement[]? achievements = response?.Game?.AvailableGameStats?.Achievements;
        if (achievements is null)
        {
            return null;
        }

        return achievements
            .Where(a => !string.IsNullOrWhiteSpace(a.Name))
            .Select(a => new AchievementDefinition(
                a.Name!,
                string.IsNullOrWhiteSpace(a.DisplayName) ? a.Name! : a.DisplayName!,
                a.Description ?? "",
                a.Hidden,
                NullIfEmpty(a.Icon),
                NullIfEmpty(a.IconGray),
                0))
            .ToList();
    }

    public async Task<IReadOnlyList<BadgeInfo>> GetBadgesAsync(
        string apiKey,
        ulong steamId,
        CancellationToken cancellationToken = default)
    {
        string url =
            "IPlayerService/GetBadges/v1/" +
            $"?key={Uri.EscapeDataString(apiKey)}" +
            $"&steamid={steamId.ToString(CultureInfo.InvariantCulture)}&format=json";

        BadgesResponse? response = await GetJsonAsync<BadgesResponse>(url, cancellationToken)
            .ConfigureAwait(false);
        if (response?.Response?.Badges is null)
        {
            return Array.Empty<BadgeInfo>();
        }

        return response.Response.Badges
            .Where(b => b.AppId != 0)
            .Select(b => new BadgeInfo(
                b.AppId,
                b.Level,
                b.CompletionTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(b.CompletionTime).ToLocalTime()
                    : null,
                b.Xp,
                b.BorderColor == 1))
            .ToList();
    }

    private async Task<T?> GetJsonAsync<T>(string url, CancellationToken cancellationToken)
        where T : class
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using HttpResponseMessage response =
                        await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 2), cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        return null;
                    }

                    return await response.Content
                        .ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (HttpRequestException) when (attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1 + attempt), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested &&
                                                     attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1 + attempt), cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }

    private sealed record OwnedGamesResponse(
        [property: JsonPropertyName("response")] OwnedGamesPayload? Response);

    private sealed record OwnedGamesPayload(
        [property: JsonPropertyName("games")] OwnedGameEntry[]? Games);

    private sealed record OwnedGameEntry(
        [property: JsonPropertyName("appid")] uint AppId,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("playtime_forever")] int PlaytimeForever,
        [property: JsonPropertyName("rtime_last_played")] long LastPlayed,
        [property: JsonPropertyName("img_icon_url")] string? IconHash,
        [property: JsonPropertyName("has_community_visible_stats")] bool HasCommunityVisibleStats);

    private sealed record AchievementsProgressResponse(
        [property: JsonPropertyName("response")] AchievementsProgressPayload? Response);

    private sealed record AchievementsProgressPayload(
        [property: JsonPropertyName("achievement_progress")]
        AchievementProgressEntry[]? Progress);

    private sealed record AchievementProgressEntry(
        [property: JsonPropertyName("appid")] uint AppId,
        [property: JsonPropertyName("unlocked")] int Unlocked,
        [property: JsonPropertyName("total")] int Total,
        [property: JsonPropertyName("all_unlocked")] bool AllUnlocked);

    private sealed record PlayerAchievementsResponse(
        [property: JsonPropertyName("playerstats")] PlayerStatsPayload? PlayerStats);

    private sealed record PlayerStatsPayload(
        [property: JsonPropertyName("achievements")] PlayerAchievementEntry[]? Achievements);

    private sealed record PlayerAchievementEntry(
        [property: JsonPropertyName("apiname")] string? ApiName,
        [property: JsonPropertyName("achieved")] bool Achieved,
        [property: JsonPropertyName("unlocktime")] long UnlockTime);

    private sealed record SchemaForGameResponse(
        [property: JsonPropertyName("game")] GameSchemaPayload? Game);

    private sealed record GameSchemaPayload(
        [property: JsonPropertyName("availableGameStats")] AvailableGameStats? AvailableGameStats);

    private sealed record AvailableGameStats(
        [property: JsonPropertyName("achievements")] SchemaAchievement[]? Achievements);

    private sealed record SchemaAchievement(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("displayName")] string? DisplayName,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("hidden")] bool Hidden,
        [property: JsonPropertyName("icon")] string? Icon,
        [property: JsonPropertyName("icongray")] string? IconGray);

    private sealed record BadgesResponse(
        [property: JsonPropertyName("response")] BadgesPayload? Response);

    private sealed record BadgesPayload(
        [property: JsonPropertyName("badges")] BadgeEntry[]? Badges,
        [property: JsonPropertyName("player_xp")] int PlayerXp,
        [property: JsonPropertyName("player_level")] int PlayerLevel);

    private sealed record BadgeEntry(
        [property: JsonPropertyName("appid")] uint AppId,
        [property: JsonPropertyName("level")] int Level,
        [property: JsonPropertyName("completion_time")] long CompletionTime,
        [property: JsonPropertyName("xp")] int Xp,
        [property: JsonPropertyName("border_color")] int BorderColor);
}
