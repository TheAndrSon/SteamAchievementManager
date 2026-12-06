using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SAM.Core.Models;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public partial class GameItemViewModel : ObservableObject
{
    private readonly CoverService _covers;
    private bool _coverRequested;

    public GameItemViewModel(GameSummary game, CoverService covers)
    {
        Game = game;
        _covers = covers;
        Game.ProgressChanged += OnGameProgressChanged;
    }

    private void OnGameProgressChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(string.Empty);
    }

    public GameSummary Game { get; }
    public uint AppId => Game.AppId;
    public string Name => Game.Name;
    public bool IsInstalled => Game.IsInstalled;
    public string AppIdText => AppId.ToString(CultureInfo.InvariantCulture);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();

    public void UpdateFrom(GameSummary updated)
    {
        Game.Name = updated.Name;
        Game.IsInstalled = updated.IsInstalled;
        Game.InstallDir = updated.InstallDir;
        Game.PlaytimeMinutes = updated.PlaytimeMinutes;
        Game.LastPlayed = updated.LastPlayed;
        Game.IconHash = updated.IconHash;
        Game.AchievementTotal = updated.AchievementTotal;
        Game.AchievementUnlocked = updated.AchievementUnlocked;
        Game.ProgressKnown = updated.ProgressKnown;
        Game.ProgressFetchedAt = updated.ProgressFetchedAt;
        if (updated.HasTradingCards)
        {
            Game.HasTradingCards = true;
        }

        if (updated.CardDropsRemaining is not null)
        {
            Game.CardDropsRemaining = updated.CardDropsRemaining;
        }

        if (updated.BadgeLevel > 0)
        {
            Game.BadgeLevel = updated.BadgeLevel;
        }

        if (updated.CardsOwned is not null)
        {
            Game.CardsOwned = updated.CardsOwned;
        }

        if (updated.CardsInSet is not null)
        {
            Game.CardsInSet = updated.CardsInSet;
        }

        OnPropertyChanged(string.Empty);
    }

    public int AchievementTotal => Game.AchievementTotal;
    public int AchievementUnlocked => Game.AchievementUnlocked;
    public bool ProgressKnown => Game.ProgressKnown;
    public bool HasUnearned => Game.ProgressKnown && Game.AchievementTotal > 0 &&
                               Game.AchievementUnlocked < Game.AchievementTotal;
    public bool IsCompleted => Game.ProgressKnown && Game.AchievementTotal > 0 &&
                               Game.AchievementUnlocked >= Game.AchievementTotal;

    public string ProgressText => Game.AchievementTotal <= 0
        ? "—"
        : Game.ProgressKnown
            ? $"{Game.AchievementUnlocked}/{Game.AchievementTotal}"
            : $"–/{Game.AchievementTotal}";

    public double ProgressValue => Game.AchievementTotal <= 0
        ? 0
        : Math.Clamp(Game.AchievementUnlocked * 100.0 / Game.AchievementTotal, 0, 100);

    public string PlaytimeText
    {
        get
        {
            if (Game.PlaytimeMinutes <= 0)
            {
                return "—";
            }

            double hours = Game.PlaytimeMinutes / 60.0;
            return hours >= 10
                ? $"{hours:0} h"
                : $"{hours:0.0} h";
        }
    }

    public string LastPlayedText => Game.LastPlayed is null
        ? "—"
        : Game.LastPlayed.Value.ToString("dd MMM yyyy", CultureInfo.CurrentCulture);

    public string CardsText => Game.CardDropsRemaining is > 0
        ? $"{Game.CardDropsRemaining} cards"
        : "";

    public bool HasCardDrops => Game.CardDropsRemaining is > 0;
    public bool HasTradingCards => Game.HasTradingCards;
    public string CardDropsText => Game.CardDropsRemaining is > 0
        ? Game.CardDropsRemaining.Value.ToString()
        : "";

    public string CardsBadgeText => Game.CardDropsRemaining is > 0
        ? Game.CardDropsRemaining.Value.ToString()
        : App.GetString("Game.CardsShort");

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(CardsBadgeText));
    }

    public void ApplyProgress(int unlocked, int total, DateTimeOffset fetchedAt)
    {
        if (total <= 0)
        {
            return;
        }

        Game.AchievementTotal = total;
        Game.AchievementUnlocked = Math.Clamp(unlocked, 0, total);
        Game.ProgressKnown = true;
        Game.ProgressFetchedAt = fetchedAt;
        Game.NotifyProgressChanged();
        OnPropertyChanged(string.Empty);
    }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private ImageSource? _cover;

    [ObservableProperty]
    private bool _isCoverLoading;

    public async Task EnsureCoverAsync()
    {
        if (_coverRequested || Cover is not null)
        {
            return;
        }

        _coverRequested = true;
        IsCoverLoading = true;
        try
        {
            Cover = await _covers.GetCoverAsync(Game);
        }
        finally
        {
            IsCoverLoading = false;
        }
    }
}
