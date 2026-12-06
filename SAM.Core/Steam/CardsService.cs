using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using SAM.Core.Storage;

namespace SAM.Core.Steam;

/// <summary>
/// Reads the public badge pages and extracts app ids that have a trading-card
/// badge. Exact "card drops remaining" is only visible to the signed-in owner
/// and is a separate feature.
/// </summary>
public sealed class CardsService
{
    private static readonly Regex CardLink = new(
        @"gamecards/(\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly AppStorage _storage;
    private readonly HttpClient _http;

    public CardsService(AppStorage storage, HttpClient? http = null)
    {
        _storage = storage;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SAM-Studio/8.0");
    }

    public async Task<IReadOnlySet<uint>> GetCardAppIdsAsync(
        ulong steamId,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (steamId == 0)
        {
            return new HashSet<uint>();
        }

        if (!force)
        {
            CardsCache? cached = ReadCache();
            if (cached is not null &&
                cached.SteamId == steamId &&
                cached.FetchedAt.AddHours(24) > DateTimeOffset.Now)
            {
                return cached.AppIds.ToHashSet();
            }
        }

        var appIds = new HashSet<uint>();
        for (int page = 1; page <= 30; page++)
        {
            string url =
                $"https://steamcommunity.com/profiles/{steamId.ToString(CultureInfo.InvariantCulture)}" +
                $"/badges/?p={page.ToString(CultureInfo.InvariantCulture)}&l=english";
            string html;
            try
            {
                html = await _http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            var matches = CardLink.Matches(html);
            if (matches.Count == 0)
            {
                break;
            }

            foreach (Match match in matches)
            {
                if (uint.TryParse(match.Groups[1].Value, out uint appId))
                {
                    appIds.Add(appId);
                }
            }
        }

        WriteCache(new CardsCache
        {
            SteamId = steamId,
            FetchedAt = DateTimeOffset.Now,
            AppIds = appIds.OrderBy(id => id).ToList(),
        });
        return appIds;
    }

    private CardsCache? ReadCache()
    {
        try
        {
            if (!File.Exists(_storage.CardsCachePath))
            {
                return null;
            }

            return JsonSerializer.Deserialize<CardsCache>(
                File.ReadAllText(_storage.CardsCachePath));
        }
        catch
        {
            return null;
        }
    }

    private void WriteCache(CardsCache cache)
    {
        try
        {
            File.WriteAllText(
                _storage.CardsCachePath,
                JsonSerializer.Serialize(cache, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // cache is optional
        }
    }

    private sealed class CardsCache
    {
        public ulong SteamId { get; set; }
        public DateTimeOffset FetchedAt { get; set; }
        public List<uint> AppIds { get; set; } = new();
    }
}
