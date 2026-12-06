using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Core.Storage;

namespace SAM.Desktop;

public partial class SettingsWindow : Window
{
    private readonly AppStorage _storage;
    private readonly AppSettings _settings;
    private readonly SteamWebApiClient _api;
    private readonly LocalSteam _local;

    public bool RefreshAfterClose { get; private set; }

    public SettingsWindow(
        AppStorage storage,
        AppSettings settings,
        SteamWebApiClient api,
        LocalSteam local)
    {
        InitializeComponent();
        _storage = storage;
        _settings = settings;
        _api = api;
        _local = local;
        Services.WindowTheme.Apply(this);

        ApiKeyBox.Password = storage.GetApiKey(settings) ?? "";
        SelectByTag(LanguageCombo, settings.Language);
        SelectByTag(PatternCombo, settings.Pattern);
        CacheIntervalBox.Text = settings.CacheRefreshInterval;
        AutoRefreshCheck.IsChecked = settings.AutoRefreshCache;
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (object item in combo.Items)
        {
            if (item is ComboBoxItem { Tag: string value } && value == tag)
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static string GetSelectedTag(ComboBox combo, string fallback)
    {
        return combo.SelectedItem is ComboBoxItem { Tag: string value } ? value : fallback;
    }

    private async void OnTestKey(object sender, RoutedEventArgs e)
    {
        TestResult.Text = "";
        string key = ApiKeyBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            TestResult.Text = App.GetString("Settings.TestFail");
            return;
        }

        ulong steamId = _local.GetActiveUser()?.SteamId ?? _settings.LastSteamId;
        if (steamId == 0)
        {
            TestResult.Text = App.GetString("Settings.TestFail");
            return;
        }

        try
        {
            IReadOnlyList<OwnedGame> games = await _api.GetOwnedGamesAsync(key, steamId);
            TestResult.Text = games.Count > 0
                ? App.Format("Settings.TestOk", games.Count)
                : App.GetString("Settings.TestFail");
        }
        catch
        {
            TestResult.Text = App.GetString("Settings.TestFail");
        }
    }

    private void ApplyFields()
    {
        _storage.SetApiKey(_settings, ApiKeyBox.Password);
        _settings.Language = GetSelectedTag(LanguageCombo, "ru");
        _settings.Pattern = GetSelectedTag(PatternCombo, "BlueprintGrid");
        _settings.CacheRefreshInterval = NormalizeInterval(CacheIntervalBox.Text);
        _settings.AutoRefreshCache = AutoRefreshCheck.IsChecked == true;
    }

    private static string NormalizeInterval(string? value)
    {
        if (TimeSpan.TryParseExact(
                value?.Trim(),
                @"hh\:mm",
                CultureInfo.InvariantCulture,
                out TimeSpan parsed) ||
            TimeSpan.TryParse(value?.Trim(), CultureInfo.InvariantCulture, out parsed))
        {
            int minutes = Math.Clamp((int)Math.Round(parsed.TotalMinutes), 1, 24 * 60);
            return TimeSpan.FromMinutes(minutes).ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        }

        return "00:30";
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        ApplyFields();
        await _storage.SaveSettingsAsync(_settings);
        App.ApplyLanguage(_settings.Language);
        App.ApplyPattern(_settings.Pattern);
        DialogResult = true;
        Close();
    }

    private async void OnRefreshNow(object sender, RoutedEventArgs e)
    {
        ApplyFields();
        await _storage.SaveSettingsAsync(_settings);
        App.ApplyLanguage(_settings.Language);
        App.ApplyPattern(_settings.Pattern);
        RefreshAfterClose = true;
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
