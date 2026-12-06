using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public partial class GameDetailsViewModel : ObservableObject
{
    private readonly GameLibraryService _library;
    private readonly AppStorage _storage;
    private readonly CoverService _covers;
    private readonly AchievementReader _reader;
    private readonly BulkRunner _writer;
    private readonly string? _apiKey;
    private readonly ulong _steamId;

    public GameDetailsViewModel(
        GameSummary game,
        GameLibraryService library,
        AppStorage storage,
        CoverService covers,
        AchievementReader reader,
        BulkRunner writer,
        AppSettings settings,
        string? apiKey,
        ulong steamId)
    {
        Game = game;
        _library = library;
        _storage = storage;
        _covers = covers;
        _reader = reader;
        _writer = writer;
        _apiKey = apiKey;
        _steamId = steamId;
        _ = LoadCoverAsync();
    }

    public GameSummary Game { get; }
    public string Title => Game.Name;
    public string AppIdText => $"AppID {Game.AppId}";
    public bool HasApiKey => !string.IsNullOrWhiteSpace(_apiKey);
    public string PlaytimeText => Game.PlaytimeMinutes <= 0
        ? "—"
        : $"{Game.PlaytimeMinutes / 60.0:0.0} h";
    public string LastPlayedText => Game.LastPlayed is null
        ? "—"
        : Game.LastPlayed.Value.ToString("dd MMM yyyy");
    public string ProgressText => Game.AchievementTotal <= 0
        ? "—"
        : $"{Game.AchievementUnlocked}/{Game.AchievementTotal}";
    public double ProgressValue => Game.AchievementTotal <= 0
        ? 0
        : Math.Clamp(Game.AchievementUnlocked * 100.0 / Game.AchievementTotal, 0, 100);

    public ObservableCollection<AchievementItemViewModel> Achievements { get; } = new();

    [ObservableProperty]
    private ImageSource? _cover;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorMessage = "";

    private async Task LoadCoverAsync()
    {
        Cover = await _covers.GetCoverAsync(Game);
    }

    [RelayCommand]
    private async Task LoadAchievementsAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        HasError = false;
        ErrorMessage = "";
        StatusText = App.GetString("Game.Loading");
        try
        {
            GameAchievements? data = await _reader
                .ReadAsync(Game, _apiKey, _steamId)
                .ConfigureAwait(true);

            if (data is null || data.Definitions.Count == 0)
            {
                HasError = true;
                ErrorMessage = App.GetString("Game.NoAchievements");
                return;
            }

            var states = data.States.ToDictionary(s => s.Id, StringComparer.Ordinal);
            Achievements.Clear();
            foreach (AchievementDefinition definition in data.Definitions)
            {
                states.TryGetValue(definition.Id, out AchievementState? state);
                Achievements.Add(new AchievementItemViewModel(Game.AppId, definition, state));
            }

            if (data.States.Count == 0)
            {
                HasError = true;
                ErrorMessage = App.GetString("Game.NoProgress");
            }

            IsLoaded = true;
            Game.AchievementTotal = data.Definitions.Count;
            Game.AchievementUnlocked = data.States.Count(s => s.IsAchieved);
            Game.ProgressKnown = true;
            Game.ProgressFetchedAt = DateTimeOffset.Now;
            OnPropertyChanged(nameof(ProgressText));
            OnPropertyChanged(nameof(ProgressValue));
            StatusText = $"{Achievements.Count}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HasError = true;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenStore()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Game.StoreUrl) { UseShellExecute = true });
        }
        catch
        {
            // ignore shell failures
        }
    }

    [RelayCommand]
    private async Task UnlockAllAsync()
    {
        await RunSingleGameActionAsync(BulkAction.UnlockAll).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LockAllAsync()
    {
        await RunSingleGameActionAsync(BulkAction.LockAll).ConfigureAwait(true);
    }

    private async Task RunSingleGameActionAsync(BulkAction action)
    {
        string title = action == BulkAction.LockAll
            ? App.GetString("Action.LockAll")
            : App.GetString("Action.UnlockAll");
        string warning = action == BulkAction.LockAll
            ? App.GetString("Game.ConfirmLock")
            : App.GetString("Game.ConfirmUnlock");
        MessageBoxResult confirmation = MessageBox.Show(
            warning,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        StatusText = App.GetString("Game.Working");
        try
        {
            BulkGameResult result = await _writer.RunGameAsync(
                Game,
                action,
                _apiKey,
                _steamId,
                false,
                CancellationToken.None).ConfigureAwait(true);
            StatusText = result.Message;
            if (result.State == BulkItemState.Success)
            {
                await LoadAchievementsAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private void Store()
    {
        StatusText = App.GetString("Game.StatsHint");
    }
}
