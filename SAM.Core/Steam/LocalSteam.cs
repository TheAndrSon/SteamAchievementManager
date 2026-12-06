using System.Globalization;
using Microsoft.Win32;
using SAM.Core.Models;
using SAM.Core.Valve;

namespace SAM.Core.Steam;

/// <summary>
/// Reads the locally installed Steam client: registry paths, login users,
/// library folders, app manifests and the achievement schema cache.
/// </summary>
public sealed class LocalSteam
{
    public string? SteamPath { get; }
    public string? ActiveUserConfigPath => SteamPath is null
        ? null
        : Path.Combine(SteamPath, "config", "loginusers.vdf");

    public LocalSteam(string? steamPath = null)
    {
        SteamPath = steamPath ?? FindSteamPath();
    }

    public static string? FindSteamPath()
    {
        foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(@"Software\Valve\Steam");
                if (key?.GetValue("InstallPath") is string path && Directory.Exists(path))
                {
                    return Path.GetFullPath(path);
                }
            }
            catch
            {
                // ignore and try the next location
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path && Directory.Exists(path))
            {
                return Path.GetFullPath(path);
            }
        }
        catch
        {
            // ignore
        }

        foreach (string candidate in new[]
                 {
                     @"C:\Program Files (x86)\Steam",
                     @"C:\Program Files\Steam",
                     @"D:\Steam",
                     @"E:\Steam",
                 })
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public SteamUser? GetActiveUser()
    {
        string? path = ActiveUserConfigPath;
        if (path is null)
        {
            return null;
        }

        KeyValue? root = KeyValue.LoadAsText(path);
        KeyValue? users = root?["users"];
        if (users?.Children is null)
        {
            return null;
        }

        SteamUser? best = null;
        long bestTimestamp = -1;
        foreach (KeyValue user in users.Children)
        {
            if (!ulong.TryParse(user.Name, out ulong steamId))
            {
                continue;
            }

            bool mostRecent = user["MostRecent"].AsBoolean(false);
            long timestamp = user["Timestamp"].AsInteger(0);
            var candidate = new SteamUser(
                steamId,
                user["AccountName"].AsString(""),
                user["PersonaName"].AsString(""));

            if (mostRecent || timestamp > bestTimestamp)
            {
                best = candidate;
                bestTimestamp = timestamp;
            }
        }

        return best;
    }

    public IReadOnlyList<string> GetLibraryFolders()
    {
        if (SteamPath is null)
        {
            return Array.Empty<string>();
        }

        var result = new List<string> { SteamPath };
        string path = Path.Combine(SteamPath, "steamapps", "libraryfolders.vdf");
        KeyValue? root = KeyValue.LoadAsText(path);
        KeyValue? folders = root?["libraryfolders"];
        if (folders?.Children is not null)
        {
            foreach (KeyValue folder in folders.Children)
            {
                string candidate = folder["path"].AsString("");
                if (string.IsNullOrWhiteSpace(candidate) || !Directory.Exists(candidate))
                {
                    continue;
                }

                string full = Path.GetFullPath(candidate);
                if (!result.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(full);
                }
            }
        }

        return result;
    }

    public IReadOnlyList<InstalledGame> GetInstalledGames()
    {
        var games = new List<InstalledGame>();
        foreach (string library in GetLibraryFolders())
        {
            string steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps))
            {
                continue;
            }

            foreach (string manifest in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                KeyValue? root = KeyValue.LoadAsText(manifest);
                KeyValue? state = root?["AppState"];
                if (state is null || !state.Valid)
                {
                    continue;
                }

                uint appId = (uint)state["appid"].AsInteger(0);
                if (appId == 0)
                {
                    continue;
                }

                long lastPlayed = state["LastPlayed"].AsInteger(0);
                string name = state["name"].AsString("");
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = $"App {appId}";
                }

                int stateFlags = state["StateFlags"].AsInteger(0);
                games.Add(new InstalledGame(
                    appId,
                    name,
                    state["installdir"].AsString(""),
                    (stateFlags & 4) != 0,
                    lastPlayed > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(lastPlayed).ToLocalTime()
                        : null));
            }
        }

        return games
            .GroupBy(g => g.AppId)
            .Select(g => g.First())
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public string? GetSchemaPath(uint appId)
    {
        if (SteamPath is null)
        {
            return null;
        }

        string path = Path.Combine(
            SteamPath,
            "appcache",
            "stats",
            string.Create(CultureInfo.InvariantCulture, $"UserGameStatsSchema_{appId}.bin"));
        return File.Exists(path) ? path : null;
    }

    public IReadOnlyDictionary<uint, (int PlaytimeMinutes, DateTimeOffset? LastPlayed)>
        GetLocalPlaytimes(ulong steamId)
    {
        var result = new Dictionary<uint, (int, DateTimeOffset?)>();
        if (SteamPath is null || steamId == 0)
        {
            return result;
        }

        string path = Path.Combine(
            SteamPath,
            "userdata",
            steamId.ToString(CultureInfo.InvariantCulture),
            "config",
            "localconfig.vdf");
        if (!File.Exists(path))
        {
            // Steam stores userdata under the 32-bit account id, not SteamID64.
            const ulong SteamId64Base = 76561197960265728UL;
            if (steamId > SteamId64Base)
            {
                string accountId = (steamId - SteamId64Base).ToString(CultureInfo.InvariantCulture);
                path = Path.Combine(
                    SteamPath,
                    "userdata",
                    accountId,
                    "config",
                    "localconfig.vdf");
            }
        }
        KeyValue? root = KeyValue.LoadAsText(path);
        KeyValue? apps = root?["UserLocalConfigStore"]?["Software"]?["Valve"]?["Steam"]?["apps"];
        if (apps?.Children is null)
        {
            return result;
        }

        foreach (KeyValue app in apps.Children)
        {
            if (!uint.TryParse(app.Name, out uint appId))
            {
                continue;
            }

            int minutes = app["Playtime"].AsInteger(0);
            long lastPlayed = app["LastPlayed"].AsInteger(0);
            if (minutes <= 0 && lastPlayed <= 0)
            {
                continue;
            }

            result[appId] = (
                minutes,
                lastPlayed > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(lastPlayed).ToLocalTime()
                    : null);
        }

        return result;
    }

    public IReadOnlyList<AchievementDefinition> GetLocalAchievementDefinitions(uint appId)
    {
        string? path = GetSchemaPath(appId);
        if (path is null)
        {
            return Array.Empty<AchievementDefinition>();
        }

        KeyValue? root = KeyValue.LoadAsBinary(path);
        KeyValue? stats = root?[appId.ToString(CultureInfo.InvariantCulture)]?["stats"];
        if (stats?.Children is null)
        {
            return Array.Empty<AchievementDefinition>();
        }

        var definitions = new List<AchievementDefinition>();
        foreach (KeyValue stat in stats.Children)
        {
            int type = GetStatType(stat);
            if (type is not (4 or 5))
            {
                continue;
            }

            KeyValue? bits = stat.Children?.FirstOrDefault(
                c => string.Equals(c.Name, "bits", StringComparison.OrdinalIgnoreCase));
            if (bits?.Children is null)
            {
                continue;
            }

            foreach (KeyValue bit in bits.Children)
            {
                string id = bit["name"].AsString("");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                string name = GetLocalizedString(bit["display"]["name"], "english", id);
                string description = GetLocalizedString(bit["display"]["desc"], "english", "");
                definitions.Add(new AchievementDefinition(
                    id,
                    name,
                    description,
                    bit["display"]["hidden"].AsBoolean(false),
                    NullIfEmpty(bit["display"]["icon"].AsString("")),
                    NullIfEmpty(bit["display"]["icon_gray"].AsString("")),
                    bit["permission"].AsInteger(0)));
            }
        }

        return definitions;
    }

    private static int GetStatType(KeyValue stat)
    {
        KeyValue typeNode = stat["type"];
        if (typeNode.Valid && typeNode.Type == KeyValueType.String &&
            Enum.TryParse(typeNode.AsString(""), true, out LocalStatType parsed) &&
            parsed != LocalStatType.Invalid)
        {
            return (int)parsed;
        }

        KeyValue legacy = stat["type_int"];
        return legacy.Valid ? legacy.AsInteger(0) : typeNode.AsInteger(0);
    }

    private static string GetLocalizedString(KeyValue node, string language, string fallback)
    {
        string value = node[language].AsString("");
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private enum LocalStatType
    {
        Invalid = 0,
        Integer = 1,
        Float = 2,
        AverageRate = 3,
        Achievements = 4,
        GroupAchievements = 5,
    }
}
