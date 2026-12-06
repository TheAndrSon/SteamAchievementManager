namespace SAM.Core.Models;

public sealed record SteamUser(ulong SteamId, string AccountName, string PersonaName);

public sealed record InstalledGame(
    uint AppId,
    string Name,
    string InstallDir,
    bool IsFullyInstalled,
    DateTimeOffset? LastPlayed);

public sealed record OwnedGame(
    uint AppId,
    string Name,
    int PlaytimeMinutes,
    DateTimeOffset? LastPlayed,
    string? IconHash,
    bool HasCommunityStats);

public sealed record AchievementDefinition(
    string Id,
    string Name,
    string Description,
    bool IsHidden,
    string? IconNormal,
    string? IconLocked,
    int Permission)
{
    public bool IsProtected => (Permission & 3) != 0;
}

public sealed record AchievementState(string Id, bool IsAchieved, DateTimeOffset? UnlockTime);

public sealed record GameAchievements(
    uint AppId,
    IReadOnlyList<AchievementDefinition> Definitions,
    IReadOnlyList<AchievementState> States);

public sealed record AchievementProgress(uint AppId, int Unlocked, int Total, bool AllUnlocked);

public sealed record BadgeInfo(
    uint AppId,
    int Level,
    DateTimeOffset? CompletionTime,
    int Xp,
    bool IsFoil);

public sealed class GameSummary
{
    public event EventHandler? ProgressChanged;

    public required uint AppId { get; init; }
    public string Name { get; set; } = "";
    public bool IsInstalled { get; set; }
    public string? InstallDir { get; set; }
    public int PlaytimeMinutes { get; set; }
    public DateTimeOffset? LastPlayed { get; set; }
    public string? IconHash { get; set; }
    public int AchievementTotal { get; set; }
    public int AchievementUnlocked { get; set; }
    public bool ProgressKnown { get; set; }
    public DateTimeOffset? ProgressFetchedAt { get; set; }
    public int? CardDropsRemaining { get; set; }
    public bool HasTradingCards { get; set; }
    public int BadgeLevel { get; set; }
    public int? CardsOwned { get; set; }
    public int? CardsInSet { get; set; }

    public bool HasUnearnedAchievements => AchievementTotal > 0 && AchievementUnlocked < AchievementTotal;
    public bool IsCompleted => AchievementTotal > 0 && AchievementUnlocked >= AchievementTotal;

    public string HeaderImageUrl =>
        $"https://cdn.cloudflare.steamstatic.com/steam/apps/{AppId}/header.jpg";

    public string PortraitImageUrl =>
        $"https://cdn.cloudflare.steamstatic.com/steam/apps/{AppId}/library_600x900.jpg";

    public string IconImageUrl => string.IsNullOrEmpty(IconHash)
        ? HeaderImageUrl
        : $"https://cdn.steamstatic.com/steamcommunity/public/images/apps/{AppId}/{IconHash}.jpg";

    public string StoreUrl => $"https://store.steampowered.com/app/{AppId}/";

    public void NotifyProgressChanged()
    {
        ProgressChanged?.Invoke(this, EventArgs.Empty);
    }
}
