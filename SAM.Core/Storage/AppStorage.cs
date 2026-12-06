using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SAM.Core.Models;

namespace SAM.Core.Storage;

public sealed class AppSettings
{
    public string? ProtectedApiKey { get; set; }
    public string Language { get; set; } = "ru";
    public string Accent { get; set; } = "SteamBlue";
    public string Pattern { get; set; } = "BlueprintGrid";
    public int CacheHours { get; set; } = 24;
    public string CacheRefreshInterval { get; set; } = "00:30";
    public bool AutoRefreshCache { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool AutoScanProgress { get; set; } = true;
    public bool HideEmptyGames { get; set; }
    public double ScrollSpeed { get; set; } = 1.0;
    public ulong LastSteamId { get; set; }
}

public sealed class CachedProgress
{
    public int Unlocked { get; set; }
    public int Total { get; set; }
    public bool AllUnlocked { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
}

public sealed class AppStorage
{
    private readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SemaphoreSlim _ioGate = new(1, 1);

    public string RootDirectory { get; }
    public string CoversDirectory { get; }
    public string SchemasDirectory { get; }
    public string SettingsPath { get; }
    public string ProgressCachePath { get; }
    public string CardsCachePath { get; }
    public string GamesXmlCachePath { get; }

    public AppStorage(string? root = null)
    {
        RootDirectory = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SAM-Studio");
        CoversDirectory = Path.Combine(RootDirectory, "cache", "covers");
        SchemasDirectory = Path.Combine(RootDirectory, "cache", "schemas");
        SettingsPath = Path.Combine(RootDirectory, "settings.json");
        ProgressCachePath = Path.Combine(RootDirectory, "cache", "progress.json");
        CardsCachePath = Path.Combine(RootDirectory, "cache", "cards.json");
        GamesXmlCachePath = Path.Combine(RootDirectory, "cache", "games.xml");

        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(CoversDirectory);
        Directory.CreateDirectory(SchemasDirectory);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(SettingsPath);
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, _json) ?? new AppSettings();
            if (string.IsNullOrWhiteSpace(settings.CacheRefreshInterval) ||
                settings.CacheRefreshInterval == "00:00")
            {
                settings.CacheRefreshInterval = "00:30";
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await WriteJsonAsync(SettingsPath, settings, cancellationToken).ConfigureAwait(false);
    }

    public string? GetApiKey(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ProtectedApiKey))
        {
            return null;
        }

        try
        {
            byte[] protectedBytes = Convert.FromBase64String(settings.ProtectedApiKey);
            byte[] bytes = ProtectedData.Unprotect(
                protectedBytes,
                null,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    public void SetApiKey(AppSettings settings, string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            settings.ProtectedApiKey = null;
            return;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(apiKey.Trim());
        byte[] protectedBytes = ProtectedData.Protect(
            bytes,
            null,
            DataProtectionScope.CurrentUser);
        settings.ProtectedApiKey = Convert.ToBase64String(protectedBytes);
    }

    public Dictionary<uint, CachedProgress> LoadProgressCache()
    {
        try
        {
            if (!File.Exists(ProgressCachePath))
            {
                return new Dictionary<uint, CachedProgress>();
            }

            string json = File.ReadAllText(ProgressCachePath);
            return JsonSerializer.Deserialize<Dictionary<uint, CachedProgress>>(json, _json)
                   ?? new Dictionary<uint, CachedProgress>();
        }
        catch
        {
            return new Dictionary<uint, CachedProgress>();
        }
    }

    public async Task SaveProgressCacheAsync(
        IReadOnlyDictionary<uint, CachedProgress> cache,
        CancellationToken cancellationToken = default)
    {
        await WriteJsonAsync(ProgressCachePath, cache, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyList<AchievementDefinition>? LoadSchemaCache(uint appId)
    {
        string path = GetSchemaCachePath(appId);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<List<AchievementDefinition>>(
                File.ReadAllText(path),
                _json);
        }
        catch
        {
            return null;
        }
    }

    public async Task SaveSchemaCacheAsync(
        uint appId,
        IReadOnlyList<AchievementDefinition> definitions,
        CancellationToken cancellationToken = default)
    {
        await WriteJsonAsync(GetSchemaCachePath(appId), definitions, cancellationToken)
            .ConfigureAwait(false);
    }

    public string GetSchemaCachePath(uint appId) =>
        Path.Combine(SchemasDirectory, $"{appId}.json");

    private async Task WriteJsonAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken)
    {
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string temp = path + ".tmp";
            string json = JsonSerializer.Serialize(value, _json);
            await File.WriteAllTextAsync(temp, json, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, true);
        }
        finally
        {
            _ioGate.Release();
        }
    }
}
