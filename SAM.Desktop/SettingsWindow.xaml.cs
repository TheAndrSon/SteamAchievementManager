using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    private bool _updatingInterval;

    public SettingsWindow(
        AppStorage storage,
        AppSettings settings,
        SteamWebApiClient api,
        LocalSteam local,
        bool isClassic = false)
    {
        InitializeComponent();
        _storage = storage;
        _settings = settings;
        _api = api;
        _local = local;
        Services.WindowTheme.Apply(this);
        if (isClassic)
        {
            ApiKeyPanel.Visibility = Visibility.Collapsed;
        }

        ApiKeyBox.Password = storage.GetApiKey(settings) ?? "";
        SelectByTag(LanguageCombo, settings.Language);
        SelectByTag(PatternCombo, settings.Pattern);
        _updatingInterval = true;
        CacheIntervalBox.Text = string.IsNullOrWhiteSpace(settings.CacheRefreshInterval) ||
                                settings.CacheRefreshInterval == "00:00"
            ? "00:30"
            : settings.CacheRefreshInterval;
        _updatingInterval = false;
        AutoRefreshCheck.IsChecked = settings.AutoRefreshCache;
        ScrollSpeedSlider.Value = Math.Clamp(settings.ScrollSpeed, 0.5, 3.0);
        UpdateScrollSpeedText();
    }

    private void OnScrollSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateScrollSpeedText();
    }

    private void UpdateScrollSpeedText()
    {
        if (ScrollSpeedText is null)
        {
            return;
        }

        double percent = Math.Round(ScrollSpeedSlider.Value * 100);
        ScrollSpeedText.Text = Math.Abs(percent - 100) < 0.1
            ? $"100% · {App.GetString("Settings.ScrollDefaultLabel")}"
            : $"{percent:0}%";
    }

    private void OnIntervalPreviewTextInput(object sender, TextCompositionEventArgs e)    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private void OnIntervalTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingInterval || sender is not TextBox box)
        {
            return;
        }

        string digits = new string(box.Text.Where(char.IsDigit).ToArray());
        if (digits.Length > 4)
        {
            digits = digits[..4];
        }

        string formatted = digits.Length <= 2
            ? digits
            : digits[..2] + ":" + digits[2..];
        if (formatted == box.Text)
        {
            return;
        }

        _updatingInterval = true;
        box.Text = formatted;
        box.CaretIndex = formatted.Length;
        _updatingInterval = false;
    }

    private void OnIntervalLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box &&
            !Regex.IsMatch(box.Text, @"^\d{2}:\d{2}$"))
        {
            box.Text = _settings.CacheRefreshInterval;
        }
    }

    private static void SelectByTag(ComboBox combo, string tag)    {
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
        _settings.ScrollSpeed = Math.Clamp(ScrollSpeedSlider.Value, 0.5, 3.0);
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
        App.ApplyScrollSpeed(_settings.ScrollSpeed);
        DialogResult = true;
        Close();
    }

    private async void OnRefreshNow(object sender, RoutedEventArgs e)
    {
        ApplyFields();
        await _storage.SaveSettingsAsync(_settings);
        App.ApplyLanguage(_settings.Language);
        App.ApplyPattern(_settings.Pattern);
        App.ApplyScrollSpeed(_settings.ScrollSpeed);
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
