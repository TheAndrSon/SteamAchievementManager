using System.IO;
using System.Windows;
using System.Windows.Threading;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;
using SAM.Desktop.Services;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class App : Application
{
    private SteamWebApiClient? _api;
    private CoverService? _covers;

    public static string CurrentLanguage { get; private set; } = "ru";
    public static double ScrollSpeed { get; private set; } = 1.0;

    public static event EventHandler? LanguageChanged;

    public static string GetString(string key)
    {
        return Current?.TryFindResource(key) as string ?? key;
    }

    public static string Format(string key, params object[] args)
    {
        return string.Format(GetString(key), args);
    }

    public static void ApplyLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            language = "ru";
        }

        if (Current is null)
        {
            return;
        }

        var replacement = new ResourceDictionary
        {
            Source = new Uri($"Themes/Strings.{language}.xaml", UriKind.Relative),
        };

        var dictionaries = Current.Resources.MergedDictionaries;
        for (int i = 0; i < dictionaries.Count; i++)
        {
            string? source = dictionaries[i].Source?.OriginalString;
            if (source is not null && source.Contains("Strings.", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries.RemoveAt(i);
                dictionaries.Insert(i, replacement);
                CurrentLanguage = language;
                LanguageChanged?.Invoke(null, EventArgs.Empty);
                return;
            }
        }

        dictionaries.Add(replacement);
        CurrentLanguage = language;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyPattern(string pattern)    {
        if (Current is null)
        {
            return;
        }

        string key = pattern switch
        {
            "Diagonal" => "DiagonalHatchBrush",
            "Dots" => "DotMatrixBrush",
            _ => "BlueprintGridBrush",
        };

        if (Current.TryFindResource(key) is System.Windows.Media.Brush brush)
        {
            Current.Resources["AppPatternBrush"] = brush;
        }
    }

    public static void ApplyScrollSpeed(double speed)
    {
        ScrollSpeed = Math.Clamp(speed, 0.5, 3.0);
        Behaviors.SmoothScroll.SpeedMultiplier = ScrollSpeed;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        if (e.Args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            _ = RunSelfTestAsync();
            return;
        }

        if (TryGetArgument(e.Args, "--open-appid", out string? appIdText) &&
            uint.TryParse(appIdText, out uint previewAppId))
        {
            OpenPreview(previewAppId, e.Args.Contains("--auto-load", StringComparer.OrdinalIgnoreCase));
            return;
        }

        if (TryGetArgument(e.Args, "--bulk-preview", out string? bulkAppIdText) &&
            uint.TryParse(bulkAppIdText, out uint bulkAppId))
        {
            OpenBulkPreview(bulkAppId);
            return;
        }

        var storage = new AppStorage();
        AppSettings settings = storage.LoadSettings();
        ApplyLanguage(settings.Language);
        ApplyPattern(settings.Pattern);
        ApplyScrollSpeed(settings.ScrollSpeed);

        var local = new LocalSteam();
        _api = new SteamWebApiClient();
        _covers = new CoverService(storage);
        bool isClassic = IsClassicMode(e.Args);
        GameLibraryService library = isClassic
            ? new ClassicGameLibraryService(local, _api, storage)
            : new GameLibraryService(local, _api, storage);
        var cache = new AchievementCache();
        var reader = new AchievementReader(library);
        var cards = new CardsService(storage);
        var viewModel = new MainViewModel(
            storage,
            settings,
            local,
            _api,
            library,
            _covers,
            reader,
            cache,
            cards,
            isClassic);

        var window = new MainWindow(
            viewModel,
            storage,
            settings,
            local,
            library,
            _covers,
            _api,
            reader,
            cache,
            isClassic);
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Services.Dialogs.Error(e.Exception.ToString());
        }
        catch
        {
            MessageBox.Show(
                e.Exception.ToString(),
                "SAM error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        e.Handled = true;
    }

    private void OpenPreview(uint appId, bool autoLoad)
    {
        var storage = new AppStorage();
        var settings = storage.LoadSettings();
        var local = new LocalSteam();
        SteamUser? user = local.GetActiveUser();
        InstalledGame? installed = local.GetInstalledGames().FirstOrDefault(g => g.AppId == appId);
        var game = new GameSummary
        {
            AppId = appId,
            Name = installed?.Name ?? $"App {appId}",
            IsInstalled = installed is not null,
        };

        _api = new SteamWebApiClient();
        var covers = new CoverService(storage);
        var library = new GameLibraryService(local, _api, storage);
        var cache = new AchievementCache();
        var reader = new AchievementReader(library);
        var writer = new BulkRunner(library, cache);
        var details = new GameDetailsViewModel(
            game,
            library,
            storage,
            covers,
            reader,
            cache,
            writer,
            settings,
            storage.GetApiKey(settings),
            user?.SteamId ?? settings.LastSteamId);
        var window = new GameWindow(details);
        MainWindow = window;
        window.Show();
        if (autoLoad)
        {
            details.LoadAchievementsCommand.Execute(null);
        }
    }

    private void OpenBulkPreview(uint appId)
    {
        var storage = new AppStorage();
        var settings = storage.LoadSettings();
        var local = new LocalSteam();
        SteamUser? user = local.GetActiveUser();
        InstalledGame? installed = local.GetInstalledGames().FirstOrDefault(g => g.AppId == appId);
        var summary = new GameSummary
        {
            AppId = appId,
            Name = installed?.Name ?? $"App {appId}",
            IsInstalled = installed is not null,
        };

        _api = new SteamWebApiClient();
        var covers = new CoverService(storage);
        var library = new GameLibraryService(local, _api, storage);
        var cache = new AchievementCache();
        var item = new GameItemViewModel(summary, covers);
        var viewModel = new BulkViewModel(
            BulkAction.UnlockAll,
            new[] { item },
            new BulkRunner(library, cache),
            storage.GetApiKey(settings),
            user?.SteamId ?? settings.LastSteamId)
        {
            DryRun = true,
        };
        var window = new BulkWindow(viewModel);
        MainWindow = window;
        window.Show();
    }

    private static bool IsClassicMode(string[] args)
    {
        if (args.Contains("--classic", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        string? name = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
        return name?.Contains("Classic", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool TryGetArgument(string[] args, string name, out string? value)    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                value = args[i + 1];
                return true;
            }
        }

        value = null;
        return false;
    }

    private static async Task RunSelfTestAsync()    {
        try
        {
            var storage = new AppStorage();
            var settings = storage.LoadSettings();
            var local = new LocalSteam();
            SteamUser? user = local.GetActiveUser();
            if (user is null)
            {
                throw new InvalidOperationException("No active Steam user found.");
            }

            var api = new SteamWebApiClient();
            var library = new GameLibraryService(local, api, storage);
            var runner = new BulkRunner(library);

            InstalledGame? candidate = local.GetInstalledGames()
                .FirstOrDefault(g => local.GetLocalAchievementDefinitions(g.AppId).Count > 0);
            if (candidate is null)
            {
                throw new InvalidOperationException("No installed game with achievement definitions found.");
            }

            var game = new GameSummary
            {
                AppId = candidate.AppId,
                Name = candidate.Name,
                IsInstalled = true,
            };
            BulkGameResult result = await runner.RunGameAsync(
                game,
                BulkAction.UnlockAll,
                storage.GetApiKey(settings),
                user.SteamId,
                true,
                CancellationToken.None);
            SAM.Core.Diagnostics.Log.Write(
                $"SelfTest {candidate.AppId} '{candidate.Name}': {result.State} / {result.Message}");

            var reader = new AchievementReader(library);
            GameAchievements? read = await reader.ReadAsync(
                game,
                storage.GetApiKey(settings),
                user.SteamId,
                CancellationToken.None);
            SAM.Core.Diagnostics.Log.Write(
                $"SelfTest read: {read?.Definitions.Count ?? 0} definitions, " +
                $"{read?.States.Count(s => s.IsAchieved) ?? 0} achieved.");
            api.Dispose();
        }
        catch (Exception ex)
        {
            SAM.Core.Diagnostics.Log.Error("SelfTest failed", ex);
        }
        finally
        {
            Current?.Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _covers?.Dispose();
        _api?.Dispose();
        base.OnExit(e);
    }
}
