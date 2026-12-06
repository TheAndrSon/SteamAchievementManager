using System.IO;
using System.Net.Http;
using System.Xml.Linq;
using SAM.API;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;

namespace SAM.Desktop.Services;

/// <summary>
/// API-free library source that mirrors the original SAM picker:
/// download games.xml, ask the running Steam client which apps are owned,
/// and read names through ISteamApps.
/// </summary>
public sealed class ClassicGameLibraryService : GameLibraryService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public ClassicGameLibraryService(
        LocalSteam local,
        SteamWebApiClient api,
        AppStorage storage)
        : base(local, api, storage)
    {
    }

    public override async Task<LibraryLoadResult> LoadAsync(
        string? apiKey,
        ulong steamId,
        int cacheHours,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<InstalledGame> installed = _local.GetInstalledGames();
        var installedMap = installed.ToDictionary(g => g.AppId);

        List<(uint AppId, string Type)> entries;
        string? warning = null;
        try
        {
            entries = await LoadGamesXmlAsync(forceRefresh, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warning = $"Could not load games.xml: {ex.Message}";
            entries = installed
                .Select(g => (g.AppId, "normal"))
                .ToList();
        }

        var games = new List<GameSummary>();
        try
        {
            games = await Task.Run(
                    () => ScanOwnedGames(entries, installedMap, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            warning ??= $"Could not read the Steam library: {ex.Message}";
        }

        if (games.Count == 0)
        {
            games = installed
                .Select(g => new GameSummary
                {
                    AppId = g.AppId,
                    Name = g.Name,
                    IsInstalled = g.IsFullyInstalled,
                    InstallDir = g.InstallDir,
                    LastPlayed = g.LastPlayed,
                })
                .ToList();
        }

        IReadOnlyDictionary<uint, (int PlaytimeMinutes, DateTimeOffset? LastPlayed)> playtimes =
            _local.GetLocalPlaytimes(steamId);
        Dictionary<uint, CachedProgress> cache = _storage.LoadProgressCache();
        foreach (GameSummary game in games)
        {
            game.AchievementTotal = _local.GetLocalAchievementDefinitions(game.AppId).Count;
            if (playtimes.TryGetValue(game.AppId, out var playtime))
            {
                game.PlaytimeMinutes = playtime.PlaytimeMinutes;
                game.LastPlayed ??= playtime.LastPlayed;
            }

            if (cache.TryGetValue(game.AppId, out CachedProgress? cached) &&
                cached.Total > 0)
            {
                game.AchievementTotal = cached.Total;
                game.AchievementUnlocked = Math.Clamp(cached.Unlocked, 0, cached.Total);
                game.ProgressKnown = true;
                game.ProgressFetchedAt = cached.FetchedAt;
            }
        }

        return new LibraryLoadResult(
            games
                .OrderByDescending(g => g.IsInstalled)
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            false,
            true,
            warning);
    }

    private async Task<List<(uint AppId, string Type)>> LoadGamesXmlAsync(
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        string path = _storage.GamesXmlCachePath;
        bool needDownload = forceRefresh || !File.Exists(path);
        if (!needDownload)
        {
            TimeSpan age = DateTimeOffset.Now - File.GetLastWriteTimeUtc(path);
            needDownload = age > TimeSpan.FromHours(24);
        }

        if (needDownload)
        {
            string xml = await _http.GetStringAsync(
                    "https://gib.me/sam/games.xml",
                    cancellationToken)
                .ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, xml, cancellationToken).ConfigureAwait(false);
        }

        string text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var document = XDocument.Parse(text);
        var entries = new List<(uint, string)>();
        foreach (XElement element in document.Root?.Elements("game") ??
                                     Enumerable.Empty<XElement>())
        {
            if (!uint.TryParse(element.Value.Trim(), out uint appId))
            {
                continue;
            }

            string type = (string?)element.Attribute("type") ?? "normal";
            entries.Add((appId, type));
        }

        return entries;
    }

    private static List<GameSummary> ScanOwnedGames(
        IReadOnlyList<(uint AppId, string Type)> entries,
        IReadOnlyDictionary<uint, InstalledGame> installed,
        CancellationToken cancellationToken)
    {
        using var client = new Client();
        client.Initialize(0);

        var games = new List<GameSummary>();
        int checkedCount = 0;
        foreach ((uint appId, string type) in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            checkedCount++;
            if (checkedCount % 5000 == 0)
            {
                SAM.Core.Diagnostics.Log.Write($"Classic ownership scan: {checkedCount}/{entries.Count}");
            }

            if (!client.SteamApps008.IsSubscribedApp(appId))
            {
                continue;
            }

            string name = client.SteamApps001.GetAppData(appId, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = installed.TryGetValue(appId, out InstalledGame? item)
                    ? item.Name
                    : $"App {appId}";
            }

            games.Add(new GameSummary
            {
                AppId = appId,
                Name = name,
                IsInstalled = installed.TryGetValue(appId, out InstalledGame? installedGame) &&
                              installedGame.IsFullyInstalled,
                InstallDir = installedGame?.InstallDir,
                LastPlayed = installedGame?.LastPlayed,
            });
        }

        SAM.Core.Diagnostics.Log.Write(
            $"Classic ownership scan finished: {games.Count} owned of {entries.Count}");
        return games;
    }
}
