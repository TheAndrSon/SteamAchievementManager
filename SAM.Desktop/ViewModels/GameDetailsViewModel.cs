using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
    private readonly AchievementCache _cache;
    private readonly BulkRunner _writer;
    private readonly string? _apiKey;
    private readonly ulong _steamId;

    public GameDetailsViewModel(
        GameSummary game,
        GameLibraryService library,
        AppStorage storage,
        CoverService covers,
        AchievementReader reader,
        AchievementCache cache,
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
        _cache = cache;
        _writer = writer;
        _apiKey = apiKey;
        _steamId = steamId;
        _ = LoadCoverAsync();
        RestoreFromCache();
    }

    public GameSummary Game { get; }
    public uint AppId => Game.AppId;
    public ulong SteamId => _steamId;
    public string Title => Game.Name;
    public string AppIdText => $"AppID {Game.AppId}";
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

    [ObservableProperty]
    private int _selectedAchievementsCount;

    [ObservableProperty]
    private bool _hasSelectedAchievements;

    public string LoadButtonText => IsLoaded
        ? App.GetString("Game.Refresh")
        : App.GetString("Action.LoadAchievements");

    partial void OnIsLoadedChanged(bool value)
    {
        OnPropertyChanged(nameof(LoadButtonText));
    }

    partial void OnSelectedAchievementsCountChanged(int value)
    {
        HasSelectedAchievements = value > 0;
    }

    private async Task LoadCoverAsync()
    {
        Cover = await _covers.GetCoverAsync(Game);
    }

    private void RestoreFromCache()
    {
        if (!_cache.TryGet(Game.AppId, out CachedAchievements? cached) || cached is null)
        {
            return;
        }

        Populate(cached.Data);
        IsLoaded = true;
        StatusText = App.Format("Game.Cached", cached.LoadedAt.LocalDateTime);
    }

    private void Populate(GameAchievements data)
    {
        foreach (AchievementItemViewModel old in Achievements)
        {
            old.PropertyChanged -= OnAchievementPropertyChanged;
        }

        Achievements.Clear();
        var states = data.States.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (AchievementDefinition definition in data.Definitions)
        {
            states.TryGetValue(definition.Id, out AchievementState? state);
            var item = new AchievementItemViewModel(Game.AppId, definition, state);
            item.PropertyChanged += OnAchievementPropertyChanged;
            Achievements.Add(item);
        }

        SelectedAchievementsCount = 0;
        Game.AchievementTotal = data.Definitions.Count;
        Game.AchievementUnlocked = data.States.Count(s => s.IsAchieved);
        Game.ProgressKnown = true;
        Game.ProgressFetchedAt = DateTimeOffset.Now;
        Game.NotifyProgressChanged();
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressValue));
    }

    private void OnAchievementPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AchievementItemViewModel.IsSelected))
        {
            SelectedAchievementsCount = Achievements.Count(a => a.IsSelected);
        }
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

            _cache.Set(Game.AppId, data);
            Populate(data);
            IsLoaded = true;
            StatusText = $"{Achievements.Count}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (IsLoaded)
            {
                StatusText = App.Format("Status.Error", ex.Message);
            }
            else
            {
                HasError = true;
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void SelectAllAchievements()
    {
        foreach (AchievementItemViewModel item in Achievements)
        {
            item.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearAchievementSelection()
    {
        foreach (AchievementItemViewModel item in Achievements)
        {
            item.IsSelected = false;
        }
    }

    [RelayCommand]
    private async Task UnlockSelectedAsync()
    {
        await RunSelectedActionAsync(BulkAction.UnlockAll).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task UnlockMissingAsync()
    {
        if (Achievements.Count == 0)
        {
            return;
        }

        if (!Dialogs.Confirm(
                App.GetString("Action.UnlockMissing"),
                App.GetString("Game.ConfirmUnlockMissing")))
        {
            return;
        }

        StatusText = App.GetString("Game.Working");
        try
        {
            BulkGameResult result = await _writer.RunGameAsync(
                Game,
                BulkAction.UnlockMissing,
                _apiKey,
                _steamId,
                false,
                CancellationToken.None).ConfigureAwait(true);
            StatusText = result.Message;
            if (result.State == BulkItemState.Success)
            {
                _cache.Invalidate(Game.AppId);
                await LoadAchievementsAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LockSelectedAsync()
    {
        await RunSelectedActionAsync(BulkAction.LockAll).ConfigureAwait(true);
    }

    private async Task RunSelectedActionAsync(BulkAction action)
    {
        List<AchievementDefinition> definitions = Achievements
            .Where(a => a.IsSelected)
            .Select(a => a.Definition)
            .ToList();
        if (definitions.Count == 0)
        {
            Dialogs.Info(App.GetString("Game.SelectHint"));
            return;
        }

        string title = action == BulkAction.LockAll
            ? App.GetString("Game.LockSelected")
            : App.GetString("Game.UnlockSelected");
        string message = App.Format(
            action == BulkAction.LockAll
                ? "Game.ConfirmLockSelected"
                : "Game.ConfirmUnlockSelected",
            definitions.Count);
        if (!Dialogs.Confirm(title, message))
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
                CancellationToken.None,
                definitions).ConfigureAwait(true);
            StatusText = result.Message;
            if (result.State == BulkItemState.Success)
            {
                _cache.Invalidate(Game.AppId);
                await LoadAchievementsAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusText = ex.Message;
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
}
