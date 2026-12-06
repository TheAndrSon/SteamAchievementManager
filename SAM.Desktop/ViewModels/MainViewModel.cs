using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;
using SAM.Desktop.Services;
using SAM.Core.Diagnostics;

namespace SAM.Desktop.ViewModels;

public enum BulkAction
{
    UnlockAll,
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
    private string? _apiKey;
    private ulong _steamId;
    private bool _initialized;

    public MainViewModel(
        AppStorage storage,
        AppSettings settings,
        LocalSteam local,
        SteamWebApiClient api,
        GameLibraryService library,
        CoverService covers)
    {
        _storage = storage;
        _settings = settings;
        _local = local;
        _api = api;
        _library = library;
        _covers = covers;

        GamesView = CollectionViewSource.GetDefaultView(Games);
        GamesView.Filter = FilterGame;

        Filters = new ObservableCollection<FilterOption>
        {
            new(LibraryFilter.All, ""),
            new(LibraryFilter.Unearned, ""),
            new(LibraryFilter.Completed, ""),
            new(LibraryFilter.Cards, ""),
            new(LibraryFilter.Installed, ""),
        };
        _selectedFilter = Filters[0];
        RefreshLocalization();
    }

    public ObservableCollection<GameItemViewModel> Games { get; } = new();
    public ICollectionView GamesView { get; }
    public ObservableCollection<FilterOption> Filters { get; }

    public event EventHandler? SettingsRequested;
    public event EventHandler<string>? WarningRequested;
    public event EventHandler<GameItemViewModel>? GameOpenRequested;
    public event EventHandler<(BulkAction Action, IReadOnlyList<GameItemViewModel> Games)>? BulkRequested;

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

    public string VisibleCountText => VisibleCount.ToString("N0");
    public string SelectedCountText => SelectedCount.ToString("N0");
    public string LanguageButtonText => App.CurrentLanguage == "ru" ? "EN" : "RU";

    partial void OnSelectedFilterChanged(FilterOption? value)
    {
        if (value is not null)
        {
            ApplyFilter();
        }
    }

    partial void OnSearchTextChanged(string value)
    {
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
        SteamIdText = _steamId == 0 ? "" : _steamId.ToString();
        _apiKey = _storage.GetApiKey(_settings);

        if (user is not null && _settings.LastSteamId != user.SteamId)
        {
            _settings.LastSteamId = user.SteamId;
            await _storage.SaveSettingsAsync(_settings).ConfigureAwait(true);
        }

        await ReloadAsync(false).ConfigureAwait(true);
        Log.Write("InitializeAsync end");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await ReloadAsync(true).ConfigureAwait(true);
    }

    private async Task ReloadAsync(bool force)
    {
        if (IsBusy)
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
            Log.Write($"ReloadAsync result games={result.Games.Count} usedApi={result.UsedWebApi} warning={result.Warning}");

            foreach (GameItemViewModel old in Games)
            {
                old.PropertyChanged -= OnGamePropertyChanged;
            }

            Games.Clear();
            foreach (GameSummary game in result.Games)
            {
                var item = new GameItemViewModel(game, _covers);
                item.PropertyChanged += OnGamePropertyChanged;
                Games.Add(item);
            }

            UpdateCounts();
            RefreshView();
            SelectedCount = 0;

            if (Games.Count == 0)
            {
                StatusText = App.GetString("Empty.NoGames");
            }
            else
            {
                StatusText = App.Format("Status.Loaded", Games.Count);
            }

            NoticeText = result.UsedWebApi ? "" : App.GetString("Status.NoApiKey");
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

    private void ApplyFilter()
    {
        ActiveFilterTitle = SelectedFilter?.Title ?? "";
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

        return SelectedFilter?.Key switch
        {
            LibraryFilter.Unearned => game.HasUnearned,
            LibraryFilter.Completed => game.IsCompleted,
            LibraryFilter.Cards => game.Game.CardDropsRemaining is > 0,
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
                LibraryFilter.Cards => Games.Count(g => g.Game.CardDropsRemaining is > 0),
                LibraryFilter.Installed => Games.Count(g => g.IsInstalled),
                _ => Games.Count,
            };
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
    private void SelectAllFiltered()
    {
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
    }

    [RelayCommand]
    private void BulkUnlock()
    {
        RequestBulk(BulkAction.UnlockAll);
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

        if (string.IsNullOrWhiteSpace(NoticeText))
        {
            NoticeText = _apiKey is null ? App.GetString("Status.NoApiKey") : "";
        }

        OnPropertyChanged(nameof(LanguageButtonText));
    }

    public void OnSettingsChanged()
    {
        _apiKey = _storage.GetApiKey(_settings);
        NoticeText = _apiKey is null ? App.GetString("Status.NoApiKey") : "";
        RefreshLocalization();
    }

    public Task ReloadFromSettingsAsync()
    {
        return ReloadAsync(true);
    }
}
