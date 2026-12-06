using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Core.Diagnostics;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public enum BulkAction
{
    UnlockAll,
    UnlockMissing,
    LockAll,
    ResetStats,
}

public partial class MainViewModel : ObservableObject
{
    private readonly AppStorage _storage;
    private readonly AppSettings _settings;
    private readonly LocalSteam _local;
    private readonly SteamWebApiClient _api;
    private readonly GameLibraryService _library;
    private readonly CoverService _covers;
    private readonly AchievementReader _reader;
    private readonly AchievementCache _cache;
    private readonly CardsService _cards;
    private readonly bool _isClassic;
    private readonly DispatcherTimer _autoRefreshTimer;
    private string? _apiKey;
    private ulong _steamId;
    private bool _initialized;
    private int _scanTotal;
    private int _scanDone;
    private CancellationTokenSource? _scanCancellation;

    public MainViewModel(
        AppStorage storage,
        AppSettings settings,
        LocalSteam local,
        SteamWebApiClient api,
        GameLibraryService library,
        CoverService covers,
        AchievementReader reader,
        AchievementCache cache,
        CardsService cards,
        bool isClassic = false)
    {
        _storage = storage;
        _settings = settings;
        _local = local;
        _api = api;
        _library = library;
        _covers = covers;
        _reader = reader;
        _cache = cache;
        _cards = cards;
        _isClassic = isClassic;

        GamesView = CollectionViewSource.GetDefaultView(Games);
        GamesView.Filter = FilterGame;

        Filters = new ObservableCollection<FilterOption>
        {
            new(LibraryFilter.All, ""),
            new(LibraryFilter.Unearned, ""),
            new(LibraryFilter.Completed, ""),
        };
        if (!isClassic)
        {
            Filters.Add(new FilterOption(LibraryFilter.Cards, ""));
        }

        Filters.Add(new FilterOption(LibraryFilter.Installed, ""));
        _selectedFilter = Filters[0];
        _hideEmptyGames = settings.HideEmptyGames;

        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += OnAutoRefreshTick;
        RefreshLocalization();
    }

    public ObservableCollection<GameItemViewModel> Games { get; } = new();
    public ICollectionView GamesView { get; }
    public ObservableCollection<FilterOption> Filters { get; }
    public bool IsClassic => _isClassic;

    public event EventHandler? SettingsRequested;
    public event EventHandler<string>? WarningRequested;
    public event EventHandler<GameItemViewModel>? GameOpenRequested;
    public event EventHandler<(BulkAction Action, IReadOnlyList<GameItemViewModel> Games)>? BulkRequested;
    public event EventHandler<IReadOnlyList<GameItemViewModel>>? OpenSelectedRequested;
    public event EventHandler<IReadOnlyList<GameItemViewModel>>? IdleRequested;
    public event EventHandler<IReadOnlyList<GameItemViewModel>>? AchievementFarmerRequested;

    [ObservableProperty]
    private FilterOption? _selectedFilter;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _isCompact;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private string _noticeText = "";

    [ObservableProperty]
    private string _steamUserName = "";

    [ObservableProperty]
    private string _steamIdText = "";

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private string _activeFilterTitle = "";

    [ObservableProperty]
    private bool _isSelectionMode;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private double _scanProgress;

    [ObservableProperty]
    private string _scanStatus = "";

    [ObservableProperty]
    private bool _needsProgressRefresh;

    [ObservableProperty]
    private bool _hideEmptyGames;

    public string VisibleCountText => VisibleCount.ToString("N0");
    public string SelectedCountText => SelectedCount.ToString("N0");
    public string LanguageButtonText => App.CurrentLanguage == "ru" ? "EN" : "RU";
    public bool SelectionControlsVisible => IsSelectionMode;
    public string SelectionModeButtonText => IsSelectionMode
        ? App.GetString("Action.Done")
        : App.GetString("Action.SelectGames");
    public bool ShowSelectionBar => IsSelectionMode && HasSelection;
    public string ScanPercentText => $"{ScanProgress:0}%";

    public int CacheIntervalMinutes =>
        ParseIntervalMinutes(_settings.CacheRefreshInterval, 30);

    public int SafeAutoMinutes =>
        Math.Max(1, (int)Math.Ceiling(Games.Count * 0.018));

    partial void OnSelectedFilterChanged(FilterOption? value)
    {
        if (value is not null)
        {
            ApplyFilter();
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        ClearSelection();
        RefreshView();
    }

    partial void OnVisibleCountChanged(int value)
    {
        OnPropertyChanged(nameof(VisibleCountText));
    }

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedCountText));
        HasSelection = value > 0;
    }

    partial void OnHasSelectionChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowSelectionBar));
    }

    partial void OnScanProgressChanged(double value)
    {
        OnPropertyChanged(nameof(ScanPercentText));
    }

    partial void OnHideEmptyGamesChanged(bool value)
    {
        _settings.HideEmptyGames = value;
        _ = _storage.SaveSettingsAsync(_settings);
        ClearSelection();
        RefreshView();
    }

    partial void OnIsSelectionModeChanged(bool value)
    {
        OnPropertyChanged(nameof(SelectionControlsVisible));
        OnPropertyChanged(nameof(SelectionModeButtonText));
        OnPropertyChanged(nameof(ShowSelectionBar));
        if (!value)
        {
            ClearSelection();
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        Log.Write("InitializeAsync start");
        SteamUser? user = _local.GetActiveUser();
        Log.Write($"Active user: {user?.PersonaName ?? "<none>"} / {user?.SteamId ?? 0}");
        _steamId = user?.SteamId ?? _settings.LastSteamId;
        SteamUserName = string.IsNullOrWhiteSpace(user?.PersonaName)
            ? "Steam user"
            : user!.PersonaName;
        SteamIdText = _steamId == 0 ? "" : _steamId.ToString(CultureInfo.InvariantCulture);
        _apiKey = _isClassic ? null : _storage.GetApiKey(_settings);

        if (user is not null && _settings.LastSteamId != user.SteamId)
        {
            _settings.LastSteamId = user.SteamId;
            await _storage.SaveSettingsAsync(_settings).ConfigureAwait(true);
        }

        await ReloadAsync(false).ConfigureAwait(true);
        await LoadCardDataAsync(false).ConfigureAwait(true);
        StartAutoRefresh();
        Log.Write("InitializeAsync end");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await ReloadAsync(true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LoadAllAchievementsAsync()
    {
        await RefreshProgressAsync(true, false, true).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CancelScan()
    {
        _scanCancellation?.Cancel();
    }

    private async Task ReloadAsync(bool force)
    {
        if (IsBusy || IsScanning)
        {
            return;
        }

        IsBusy = true;
        StatusText = App.GetString("Status.LoadingLibrary");
        Log.Write($"ReloadAsync start apiKey={(_apiKey is null ? "no" : "yes")} steamId={_steamId}");
        try
        {
            LibraryLoadResult result = await _library
                .LoadAsync(_apiKey, _steamId, _settings.CacheHours, force)
                .ConfigureAwait(true);
            Log.Write(
                $"ReloadAsync result games={result.Games.Count} usedApi={result.UsedWebApi} warning={result.Warning}");

            MergeLibrary(result.Games, result.IsComplete);
            await LoadCardDataAsync(false).ConfigureAwait(true);
            UpdateCounts();
            RefreshView();
            SelectedCount = Games.Count(g => g.IsSelected);
            StatusText = Games.Count == 0
                ? App.GetString("Empty.NoGames")
                : App.Format("Status.Loaded", Games.Count);
            NoticeText = result.UsedWebApi
                ? ""
                : _isClassic
                    ? App.GetString("Status.Classic")
                    : App.GetString("Status.NoApiKey");
            NeedsProgressRefresh = ComputeNeedsRefresh();
            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                WarningRequested?.Invoke(this, result.Warning);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("ReloadAsync failed", ex);
            StatusText = App.Format("Status.Error", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void MergeLibrary(IReadOnlyList<GameSummary> incoming, bool removeMissing)
    {
        var existing = Games.ToDictionary(g => g.AppId);
        var seen = new HashSet<uint>();
        foreach (GameSummary summary in incoming)
        {
            seen.Add(summary.AppId);
            if (existing.TryGetValue(summary.AppId, out GameItemViewModel? item))
            {
                item.UpdateFrom(summary);
            }
            else
            {
                item = new GameItemViewModel(summary, _covers);
                item.PropertyChanged += OnGamePropertyChanged;
                Games.Add(item);
            }
        }

        if (!removeMissing)
        {
            return;
        }

        foreach (GameItemViewModel item in Games.ToList())
        {
            if (!seen.Contains(item.AppId))
            {
                item.PropertyChanged -= OnGamePropertyChanged;
                Games.Remove(item);
            }
        }
    }

    private async Task RefreshProgressAsync(bool force, bool silent, bool fullLoad = false)
    {
        if (IsScanning || IsBusy || Games.Count == 0)
        {
            if (!silent && Games.Count == 0)
            {
                StatusText = App.GetString("Scan.Empty");
            }

            return;
        }

        IsScanning = true;
        ScanProgress = 0;
        ScanStatus = App.GetString("Scan.Loading");
        _scanTotal = Games.Count;
        _scanDone = 0;
        _scanCancellation?.Dispose();
        _scanCancellation = new CancellationTokenSource();
        CancellationToken token = _scanCancellation.Token;
        Log.Write($"Progress scan start: {_scanTotal} games, api={_apiKey is not null}, full={fullLoad}");

        try
        {
            DateTimeOffset now = DateTimeOffset.Now;
            if (!string.IsNullOrWhiteSpace(_apiKey) && _steamId != 0)
            {
                if (fullLoad)
                {
                    var progress = new Progress<(int Done, int Total)>(p =>
                    {
                        _scanDone = p.Done;
                        UpdateScanProgress();
                    });
                    IReadOnlyList<GameAchievements> all = await _library
                        .GetAllAchievementsAsync(
                            _apiKey,
                            _steamId,
                            Games.Select(g => g.AppId).ToList(),
                            progress,
                            token)
                        .ConfigureAwait(true);

                    foreach (GameAchievements data in all)
                    {
                        GameItemViewModel? item = Games.FirstOrDefault(g => g.AppId == data.AppId);
                        if (item is null)
                        {
                            continue;
                        }

                        _cache.Set(data.AppId, data);
                        item.ApplyProgress(
                            data.States.Count(s => s.IsAchieved),
                            data.Definitions.Count,
                            now);
                    }
                }
                else
                {
                    foreach (GameItemViewModel[] batch in Games.Chunk(100))
                    {
                        IReadOnlyList<AchievementProgress> progress = await _api
                            .GetAchievementsProgressAsync(
                                _apiKey,
                                _steamId,
                                batch.Select(g => g.AppId).ToList(),
                                token)
                            .ConfigureAwait(true);

                        var byId = progress.ToDictionary(p => p.AppId);
                        foreach (GameItemViewModel item in batch)
                        {
                            if (byId.TryGetValue(item.AppId, out AchievementProgress? entry) &&
                                entry.Total > 0)
                            {
                                item.ApplyProgress(entry.Unlocked, entry.Total, now);
                            }
                        }

                        _scanDone += batch.Length;
                        UpdateScanProgress();
                        await Task.Delay(80, token).ConfigureAwait(true);
                    }
                }
            }
            else
            {
                foreach (GameItemViewModel item in Games.Where(g => g.IsInstalled).ToList())
                {
                    try
                    {
                        GameAchievements? data = await _reader
                            .ReadAsync(item.Game, _apiKey, _steamId, token)
                            .ConfigureAwait(true);
                        if (data is not null && data.Definitions.Count > 0)
                        {
                            _cache.Set(item.AppId, data);
                            item.ApplyProgress(
                                data.States.Count(s => s.IsAchieved),
                                data.Definitions.Count,
                                now);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Local progress failed for {item.AppId}", ex);
                    }

                    _scanDone++;
                    UpdateScanProgress();
                }
            }

            await SaveProgressCacheAsync(now).ConfigureAwait(true);
            await LoadCardDataAsync(false).ConfigureAwait(true);
            UpdateCounts();
            RefreshView();
            SelectedCount = Games.Count(g => g.IsSelected);
            ScanProgress = 100;
            ScanStatus = App.Format("Scan.Done", _scanTotal);
            StatusText = ScanStatus;
            NeedsProgressRefresh = false;
        }
        catch (OperationCanceledException)
        {
            ScanStatus = App.GetString("Scan.Cancelled");
            StatusText = ScanStatus;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Progress scan failed", ex);
            StatusText = App.Format("Status.Error", ex.Message);
        }
        finally
        {
            IsScanning = false;
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            if (!string.IsNullOrWhiteSpace(_apiKey))
            {
                StartAutoRefresh();
            }
        }
    }

    private void UpdateScanProgress()
    {
        ScanProgress = _scanTotal == 0 ? 0 : Math.Clamp(_scanDone * 100.0 / _scanTotal, 0, 100);
        ScanStatus = App.Format("Scan.Batch", _scanDone, _scanTotal);
    }

    private async Task SaveProgressCacheAsync(DateTimeOffset now)
    {
        Dictionary<uint, CachedProgress> cache = _storage.LoadProgressCache();
        foreach (GameItemViewModel item in Games)
        {
            if (!item.ProgressKnown || item.AchievementTotal <= 0)
            {
                continue;
            }

            cache[item.AppId] = new CachedProgress
            {
                Unlocked = item.AchievementUnlocked,
                Total = item.AchievementTotal,
                AllUnlocked = item.AchievementUnlocked >= item.AchievementTotal,
                FetchedAt = item.Game.ProgressFetchedAt ?? now,
            };
        }

        await _storage.SaveProgressCacheAsync(cache).ConfigureAwait(true);
    }

    private bool ComputeNeedsRefresh()
    {
        DateTimeOffset? last = Games
            .Where(g => g.Game.ProgressFetchedAt is not null)
            .Select(g => g.Game.ProgressFetchedAt)
            .Max();
        if (last is null)
        {
            return Games.Count > 0;
        }

        return last.Value.AddMinutes(Math.Max(1, CacheIntervalMinutes)) < DateTimeOffset.Now;
    }

    private void StartAutoRefresh()
    {
        _autoRefreshTimer.Stop();
        if (!_settings.AutoRefreshCache)
        {
            return;
        }

        int minutes = Math.Max(1, CacheIntervalMinutes);
        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            minutes = Math.Max(minutes, SafeAutoMinutes);
        }

        _autoRefreshTimer.Interval = TimeSpan.FromMinutes(minutes);
        _autoRefreshTimer.Start();
    }

    private async void OnAutoRefreshTick(object? sender, EventArgs e)
    {
        if (IsBusy || IsScanning || Games.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            return;
        }

        await RefreshProgressAsync(false, true).ConfigureAwait(true);
    }

    private void ApplyFilter()
    {
        ActiveFilterTitle = SelectedFilter?.Title ?? "";
        ClearSelection();
        RefreshView();
    }

    private void RefreshView()
    {
        GamesView.Refresh();
        VisibleCount = GamesView.Cast<object>().Count();
        OnPropertyChanged(nameof(VisibleCountText));
    }

    private bool FilterGame(object item)
    {
        if (item is not GameItemViewModel game)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string search = SearchText.Trim();
            if (!game.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) &&
                !game.AppIdText.Contains(search, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (HideEmptyGames && game.AchievementTotal <= 0 && !game.Game.HasTradingCards)
        {
            return false;
        }

        return SelectedFilter?.Key switch
        {
            LibraryFilter.Unearned => game.HasUnearned,
            LibraryFilter.Completed => game.IsCompleted,
            LibraryFilter.Cards => game.Game.HasTradingCards,
            LibraryFilter.Installed => game.IsInstalled,
            _ => true,
        };
    }

    private void UpdateCounts()
    {
        foreach (FilterOption filter in Filters)
        {
            filter.Count = filter.Key switch
            {
                LibraryFilter.Unearned => Games.Count(g => g.HasUnearned),
                LibraryFilter.Completed => Games.Count(g => g.IsCompleted),
                LibraryFilter.Cards => Games.Count(g => g.Game.HasTradingCards),
                LibraryFilter.Installed => Games.Count(g => g.IsInstalled),
                _ => Games.Count,
            };
        }
    }

    private async Task LoadCardDataAsync(bool force)
    {
        if (_isClassic || _steamId == 0)
        {
            return;
        }

        try
        {
            IReadOnlySet<uint> cardIds = await _cards
                .GetCardAppIdsAsync(_steamId, force)
                .ConfigureAwait(true);
            foreach (GameItemViewModel game in Games)
            {
                game.Game.HasTradingCards = cardIds.Contains(game.AppId);
            }

            UpdateCounts();
            RefreshView();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Card data failed", ex);
        }
    }

    private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameItemViewModel.IsSelected))
        {
            SelectedCount = Games.Count(g => g.IsSelected);
        }
    }

    [RelayCommand]
    private void ToggleSelectionMode()
    {
        IsSelectionMode = !IsSelectionMode;
    }

    [RelayCommand]
    private void SelectAllFiltered()
    {
        if (!IsSelectionMode)
        {
            return;
        }

        foreach (GameItemViewModel game in GamesView.Cast<GameItemViewModel>())
        {
            game.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (GameItemViewModel game in Games)
        {
            game.IsSelected = false;
        }

        SelectedCount = 0;
    }

    [RelayCommand]
    private void OpenSelected()
    {
        List<GameItemViewModel> selected = Games.Where(g => g.IsSelected).ToList();
        if (selected.Count > 0)
        {
            OpenSelectedRequested?.Invoke(this, selected);
        }
    }

    [RelayCommand]
    private void OpenIdle()
    {
        List<GameItemViewModel> selected = Games.Where(g => g.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Services.Dialogs.Info("Сначала выберите игры в библиотеке.");
            return;
        }

        IdleRequested?.Invoke(this, selected);
    }

    [RelayCommand]
    private void OpenAchievementFarmer()
    {
        List<GameItemViewModel> selected = Games.Where(g => g.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Services.Dialogs.Info("Сначала выберите игры в библиотеке.");
            return;
        }

        AchievementFarmerRequested?.Invoke(this, selected);
    }

    [RelayCommand]
    private void BulkUnlock()
    {
        RequestBulk(BulkAction.UnlockAll);
    }

    [RelayCommand]
    private void BulkUnlockMissing()
    {
        List<GameItemViewModel> games = Games.Where(g => g.HasUnearned).ToList();
        if (games.Count == 0)
        {
            return;
        }

        BulkRequested?.Invoke(this, (BulkAction.UnlockMissing, games));
    }

    [RelayCommand]
    private void BulkLock()
    {
        RequestBulk(BulkAction.LockAll);
    }

    [RelayCommand]
    private void BulkResetStats()
    {
        RequestBulk(BulkAction.ResetStats);
    }

    private void RequestBulk(BulkAction action)
    {
        List<GameItemViewModel> selected = Games.Where(g => g.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        BulkRequested?.Invoke(this, (action, selected));
    }

    public void OpenGame(GameItemViewModel game)
    {
        GameOpenRequested?.Invoke(this, game);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleView()
    {
        IsCompact = !IsCompact;
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        string next = App.CurrentLanguage == "ru" ? "en" : "ru";
        App.ApplyLanguage(next);
        _settings.Language = next;
        _ = _storage.SaveSettingsAsync(_settings);
        RefreshLocalization();
        OnPropertyChanged(nameof(LanguageButtonText));
    }

    public void RefreshLocalization()
    {
        foreach (FilterOption filter in Filters)
        {
            filter.Title = filter.Key switch
            {
                LibraryFilter.Unearned => App.GetString("Nav.Unearned"),
                LibraryFilter.Completed => App.GetString("Nav.Completed"),
                LibraryFilter.Cards => App.GetString("Nav.Cards"),
                LibraryFilter.Installed => App.GetString("Nav.Installed"),
                _ => App.GetString("Nav.All"),
            };
        }

        if (SelectedFilter is not null)
        {
            ActiveFilterTitle = SelectedFilter.Title;
        }

        foreach (GameItemViewModel game in Games)
        {
            game.RefreshLocalization();
        }

        if (string.IsNullOrWhiteSpace(NoticeText))
        {
            NoticeText = _isClassic
                ? App.GetString("Status.Classic")
                : _apiKey is null
                    ? App.GetString("Status.NoApiKey")
                    : "";
        }

        OnPropertyChanged(nameof(LanguageButtonText));
        OnPropertyChanged(nameof(SelectionModeButtonText));
    }

    public void OnSettingsChanged()
    {
        _apiKey = _isClassic ? null : _storage.GetApiKey(_settings);
        NoticeText = _isClassic
            ? App.GetString("Status.Classic")
            : _apiKey is null
                ? App.GetString("Status.NoApiKey")
                : "";
        RefreshLocalization();
        StartAutoRefresh();
        NeedsProgressRefresh = ComputeNeedsRefresh();
    }

    public Task ReloadFromSettingsAsync()
    {
        return ReloadAsync(true);
    }

    public async Task RefreshFromSettingsAsync()
    {
        await RefreshProgressAsync(true, false).ConfigureAwait(true);
    }

    public async Task PromptStartupCacheAsync()
    {
        if (!NeedsProgressRefresh || Games.Count == 0)
        {
            return;
        }

        bool confirmed = Dialogs.Confirm(
            App.GetString("Scan.ConfirmTitle"),
            App.Format("Scan.ConfirmBody", Games.Count),
            App.GetString("Scan.Now"),
            App.GetString("Scan.Later"));
        if (confirmed)
        {
            await RefreshProgressAsync(true, false).ConfigureAwait(true);
        }
    }

    private static int ParseIntervalMinutes(string? value, int fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (TimeSpan.TryParseExact(
                value.Trim(),
                @"hh\:mm",
                CultureInfo.InvariantCulture,
                out TimeSpan parsed) ||
            TimeSpan.TryParse(value.Trim(), CultureInfo.InvariantCulture, out parsed))
        {
            int minutes = (int)Math.Round(parsed.TotalMinutes);
            return Math.Clamp(minutes, 1, 24 * 60);
        }

        return fallback;
    }
}
