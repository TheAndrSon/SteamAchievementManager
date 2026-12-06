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
    }

    public GameSummary Game { get; }
    public uint AppId => Game.AppId;
    public string Name => Game.Name;
    public bool IsInstalled => Game.IsInstalled;
    public string AppIdText => AppId.ToString(CultureInfo.InvariantCulture);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();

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
    public string CardDropsText => Game.CardDropsRemaining is > 0
        ? Game.CardDropsRemaining.Value.ToString()
        : "";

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
