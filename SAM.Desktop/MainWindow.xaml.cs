using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SAM.Core.Steam;
using SAM.Core.Storage;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly AppStorage _storage;
    private readonly AppSettings _settings;
    private readonly LocalSteam _local;
    private readonly GameLibraryService _library;
    private readonly Services.CoverService _covers;
    private readonly SteamWebApiClient _api;
    private readonly Services.BulkRunner _bulkRunner;
    private readonly Services.AchievementReader _achievementReader;

    public MainWindow(
        MainViewModel viewModel,
        AppStorage storage,
        AppSettings settings,
        LocalSteam local,
        GameLibraryService library,
        Services.CoverService covers,
        SteamWebApiClient api)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _storage = storage;        _settings = settings;
        _local = local;
        _library = library;
        _covers = covers;
        _api = api;
        _bulkRunner = new Services.BulkRunner(library);
        _achievementReader = new Services.AchievementReader(library);

        DataContext = viewModel;
        Services.WindowTheme.Apply(this);
        viewModel.GameOpenRequested += OnGameOpenRequested;
        viewModel.SettingsRequested += OnSettingsRequested;
        viewModel.WarningRequested += OnWarningRequested;
        viewModel.BulkRequested += OnBulkRequested;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            SAM.Core.Diagnostics.Log.Error("OnLoaded failed", ex);
            MessageBox.Show(this, ex.ToString(), "SAM", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnGameOpenRequested(object? sender, GameItemViewModel game)
    {
        string? apiKey = _storage.GetApiKey(_settings);
        var details = new GameDetailsViewModel(
            game.Game,
            _library,
            _storage,
            _covers,
            _achievementReader,
            _bulkRunner,
            _settings,
            apiKey,
            _settings.LastSteamId);
        var window = new GameWindow(details) { Owner = this };
        window.Show();
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        var window = new SettingsWindow(_storage, _settings, _api, _local) { Owner = this };
        if (window.ShowDialog() == true)
        {
            _viewModel.OnSettingsChanged();
            _ = _viewModel.ReloadFromSettingsAsync();
        }
    }

    private void OnWarningRequested(object? sender, string message)
    {
        MessageBox.Show(this, message, "SAM", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnBulkRequested(
        object? sender,
        (BulkAction Action, IReadOnlyList<GameItemViewModel> Games) request)
    {
        string action = request.Action switch
        {
            BulkAction.LockAll => App.GetString("Action.LockAll"),
            BulkAction.ResetStats => App.GetString("Action.ResetStats"),
            _ => App.GetString("Action.UnlockSelected"),
        };

        string message = App.Format("Bulk.Body", request.Games.Count) +
                         Environment.NewLine + Environment.NewLine +
                         (request.Action == BulkAction.ResetStats
                             ? App.GetString("Bulk.ResetWarning")
                             : App.GetString("Bulk.Warning"));
        MessageBoxResult result = MessageBox.Show(
            this,
            message,
            action,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        string? apiKey = _storage.GetApiKey(_settings);
        var viewModel = new BulkViewModel(
            request.Action,
            request.Games,
            _bulkRunner,
            apiKey,
            _settings.LastSteamId);
        var window = new BulkWindow(viewModel) { Owner = this };
        window.Show();
    }

    private void OnGameListPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2)
        {
            return;
        }

        if (FindAncestor<ListBoxItem>((DependencyObject)e.OriginalSource)?.DataContext
            is GameItemViewModel game)
        {
            e.Handled = true;
            _viewModel.OpenGame(game);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
