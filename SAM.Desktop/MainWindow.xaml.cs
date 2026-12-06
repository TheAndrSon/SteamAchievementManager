using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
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
    private readonly Services.AchievementCache _achievementCache;
    private readonly bool _isClassic;
    private bool _dragSelecting;
    private bool _dragSelectValue;
    private ScrollViewer? _listScrollViewer;
    private AchievementFarmerWindow? _achievementFarmerWindow;

    public MainWindow(
        MainViewModel viewModel,
        AppStorage storage,
        AppSettings settings,
        LocalSteam local,
        GameLibraryService library,
        Services.CoverService covers,
        SteamWebApiClient api,
        Services.AchievementReader achievementReader,
        Services.AchievementCache achievementCache,
        bool isClassic = false)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _isClassic = isClassic;
        _storage = storage;
        _settings = settings;
        _local = local;
        _library = library;
        _covers = covers;
        _api = api;
        _achievementReader = achievementReader;
        _achievementCache = achievementCache;
        _bulkRunner = new Services.BulkRunner(library, achievementCache);

        DataContext = viewModel;
        Services.WindowTheme.Apply(this);
        if (_isClassic)
        {
            Title = "Steam Achievement Manager — Classic";
        }
        viewModel.GameOpenRequested += OnGameOpenRequested;
        viewModel.SettingsRequested += OnSettingsRequested;
        viewModel.WarningRequested += OnWarningRequested;
        viewModel.BulkRequested += OnBulkRequested;
        viewModel.OpenSelectedRequested += OnOpenSelectedRequested;
        viewModel.IdleRequested += OnIdleRequested;
        viewModel.AchievementFarmerRequested += OnAchievementFarmerRequested;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.InitializeAsync();
            await _viewModel.PromptStartupCacheAsync();
            await Dispatcher.InvokeAsync(InitializeOverlayScroll, DispatcherPriority.Loaded);
            if (Environment.GetCommandLineArgs().Contains("--dump-scroll"))
            {
                await Task.Delay(1500);
                DumpScroll();
            }
        }
        catch (Exception ex)
        {
            SAM.Core.Diagnostics.Log.Error("OnLoaded failed", ex);
            Services.Dialogs.Error(ex.ToString());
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
            _achievementCache,
            _bulkRunner,
            _settings,
            apiKey,
            _settings.LastSteamId);
        var window = new GameWindow(details) { Owner = this };
        window.Show();
    }

    private async void OnSettingsRequested(object? sender, EventArgs e)
    {
        var window = new SettingsWindow(_storage, _settings, _api, _local, _isClassic) { Owner = this };
        if (window.ShowDialog() == true)
        {
            _viewModel.OnSettingsChanged();
            if (window.RefreshAfterClose)
            {
                await _viewModel.RefreshFromSettingsAsync();
            }
            else
            {
                await _viewModel.ReloadFromSettingsAsync();
            }
        }
    }

    private void OnWarningRequested(object? sender, string message)
    {
        Services.Dialogs.Info(message);
    }

    private void OnBulkRequested(
        object? sender,
        (BulkAction Action, IReadOnlyList<GameItemViewModel> Games) request)    {
        string action = request.Action switch
        {
            BulkAction.LockAll => App.GetString("Action.LockAll"),
            BulkAction.ResetStats => App.GetString("Action.ResetStats"),
            BulkAction.UnlockMissing => App.GetString("Action.UnlockMissing"),
            _ => App.GetString("Action.UnlockSelected"),
        };

        string message = App.Format("Bulk.Body", request.Games.Count) +
                         Environment.NewLine + Environment.NewLine +
                         (request.Action == BulkAction.ResetStats
                             ? App.GetString("Bulk.ResetWarning")
                             : App.GetString("Bulk.Warning"));
        if (!Services.Dialogs.Confirm(
                action,
                message,
                App.GetString("Common.Yes"),
                App.GetString("Common.No"),
                request.Action == BulkAction.ResetStats))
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

    private void OnOpenSelectedRequested(object? sender, IReadOnlyList<GameItemViewModel> games)
    {        if (games.Count > 50)
        {
            if (!Services.Dialogs.Confirm(
                    App.GetString("Action.Open"),
                    App.Format("Bulk.OpenMany", games.Count),
                    App.GetString("Common.Yes"),
                    App.GetString("Common.No")))
            {
                return;
            }
        }

        foreach (GameItemViewModel game in games)
        {
            _viewModel.OpenGame(game);
        }
    }

    private void OnIdleRequested(object? sender, IReadOnlyList<GameItemViewModel> games)
    {
        var viewModel = new IdleViewModel(games, _settings.LastSteamId);
        var window = new IdleWindow(viewModel) { Owner = this };
        window.Show();
    }

    private void OnAchievementFarmerRequested(
        object? sender,
        IReadOnlyList<GameItemViewModel> games)
    {
        if (_achievementFarmerWindow is not null)
        {
            _achievementFarmerWindow.Activate();
            return;
        }

        string? apiKey = _storage.GetApiKey(_settings);
        var viewModel = new AchievementFarmerViewModel(
            games,
            _achievementReader,
            _bulkRunner,
            _achievementCache,
            apiKey,
            _settings.LastSteamId);
        var window = new AchievementFarmerWindow(viewModel) { Owner = this };
        window.Closed += (_, _) => _achievementFarmerWindow = null;
        _achievementFarmerWindow = window;
        window.Show();
    }

    private void OnGameListPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>((DependencyObject)e.OriginalSource)?.DataContext
            is not GameItemViewModel game)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            e.Handled = true;
            _viewModel.OpenGame(game);
            return;
        }

        if (!_viewModel.IsSelectionMode)
        {
            e.Handled = true;
            return;
        }

        _dragSelecting = true;
        _dragSelectValue = !game.IsSelected;
        game.IsSelected = _dragSelectValue;
        GameList.CaptureMouse();
        e.Handled = true;
    }

    private void OnGameListPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragSelecting || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var hit = GameList.InputHitTest(e.GetPosition(GameList)) as DependencyObject;
        if (FindAncestor<ListBoxItem>(hit)?.DataContext is GameItemViewModel game &&
            game.IsSelected != _dragSelectValue)
        {
            game.IsSelected = _dragSelectValue;
        }

        e.Handled = true;
    }

    private void OnGameListPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragSelecting)
        {
            return;
        }

        _dragSelecting = false;
        GameList.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnGameListLostMouseCapture(object sender, MouseEventArgs e)
    {
        _dragSelecting = false;
    }

    private void InitializeOverlayScroll()
    {
        _listScrollViewer = FindVisualChild<ScrollViewer>(GameList);
        if (_listScrollViewer is null)
        {
            return;
        }

        _listScrollViewer.ScrollChanged -= OnListScrollChanged;
        _listScrollViewer.ScrollChanged += OnListScrollChanged;
        UpdateOverlayScroll();
    }

    private void OnListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateOverlayScroll();
    }

    private void OnScrollAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateOverlayScroll();
    }

    private void UpdateOverlayScroll()
    {
        if (_listScrollViewer is null)
        {
            return;
        }

        double track = ScrollOverlay.ActualHeight;
        double scrollable = _listScrollViewer.ScrollableHeight;
        double extent = _listScrollViewer.ExtentHeight;
        if (track <= 0 || scrollable <= 0 || extent <= 0)
        {
            ScrollThumb.Visibility = Visibility.Collapsed;
            return;
        }

        ScrollThumb.Visibility = Visibility.Visible;
        double thumbHeight = Math.Clamp(track * _listScrollViewer.ViewportHeight / extent, 48, track);
        ScrollThumb.Height = thumbHeight;
        double maxTop = Math.Max(0, track - thumbHeight);
        double top = maxTop * (_listScrollViewer.VerticalOffset / scrollable);
        ScrollThumb.Margin = new Thickness(0, Math.Clamp(top, 0, maxTop), 2, 0);
    }

    private void OnScrollThumbDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_listScrollViewer is null)
        {
            return;
        }

        double track = ScrollOverlay.ActualHeight;
        double scrollable = _listScrollViewer.ScrollableHeight;
        double maxTop = Math.Max(0, track - ScrollThumb.Height);
        if (maxTop <= 0 || scrollable <= 0)
        {
            return;
        }

        double next = _listScrollViewer.VerticalOffset + e.VerticalChange * (scrollable / maxTop);
        _listScrollViewer.ScrollToVerticalOffset(Math.Clamp(next, 0, scrollable));
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            T? nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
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

    private void DumpScroll()
    {
        SAM.Core.Diagnostics.Log.Write(
            $"ListBox {GameList.ActualWidth:0}x{GameList.ActualHeight:0}");
        SAM.Core.Diagnostics.Log.Write(
            $"  Overlay {ScrollOverlay.ActualWidth:0}x{ScrollOverlay.ActualHeight:0} " +
            $"thumb={ScrollThumb.ActualHeight:0} margin={ScrollThumb.Margin} " +
            $"visible={ScrollThumb.Visibility}");
        var hit = GameList.InputHitTest(new Point(GameList.ActualWidth - 8, 8));
        if (hit is FrameworkElement element)
        {
            SAM.Core.Diagnostics.Log.Write(
                $"  Hit: {element.GetType().FullName} {element.ActualWidth:0}x{element.ActualHeight:0} " +
                $"parent={VisualTreeHelper.GetParent(element)?.GetType().Name}");
        }
        else
        {
            SAM.Core.Diagnostics.Log.Write("  Hit: <null>");
        }
        DumpScrollChildren(GameList, 0);
    }

    private static void DumpScrollChildren(DependencyObject parent, int depth)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollBar bar)
            {
                var track = bar.Template.FindName("PART_Track", bar) as Track;
                var thumb = track?.Thumb;
                SAM.Core.Diagnostics.Log.Write(
                    $"  ScrollBar {bar.Orientation} {bar.ActualWidth:0}x{bar.ActualHeight:0} " +
                    $"viewport={bar.ViewportSize:0} max={bar.Maximum:0} " +
                    $"track={track?.ActualWidth:0}x{track?.ActualHeight:0} " +
                    $"thumb={thumb?.ActualWidth:0}x{thumb?.ActualHeight:0}");
            }

            DumpScrollChildren(child, depth + 1);
        }
    }
}
