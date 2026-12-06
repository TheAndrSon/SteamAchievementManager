using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Core.Models;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

/// <summary>
/// Farms achievements slowly: picks a few games, keeps each one "playing" for a
/// random 5-10 minutes and unlocks 1-2 random achievements at random moments.
/// Games with no achievements or with everything already unlocked are skipped.
/// </summary>
public partial class AchievementFarmerViewModel : ObservableObject
{
    private readonly AchievementReader _reader;
    private readonly BulkRunner _writer;
    private readonly AchievementCache _cache;
    private readonly string? _apiKey;
    private readonly ulong _steamId;
    private CancellationTokenSource? _cancellation;
    private int _totalUnlocked;
    private int _pass;

    public AchievementFarmerViewModel(
        IReadOnlyList<GameItemViewModel> selected,
        AchievementReader reader,
        BulkRunner writer,
        AchievementCache cache,
        string? apiKey,
        ulong steamId)
    {
        _reader = reader;
        _writer = writer;
        _cache = cache;
        _apiKey = apiKey;
        _steamId = steamId;
        foreach (GameItemViewModel game in selected)
        {
            Items.Add(new AchievementFarmerItemViewModel(game));
        }
    }

    public ObservableCollection<AchievementFarmerItemViewModel> Items { get; } = new();

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _statusText = App.GetString("Farmer.Status.Ready");

    [ObservableProperty]
    private string _currentGameText = "";

    [ObservableProperty]
    private string _remainingText = "";

    [ObservableProperty]
    private string _statsText = "";

    [ObservableProperty]
    private string _passText = "";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private int _minMinutes = 5;

    [ObservableProperty]
    private int _maxMinutes = 10;

    public string SelectedCountText
    {
        get
        {
            int count = Items.Count;
            if (App.CurrentLanguage == "en")
            {
                return count == 1 ? "1 game" : $"{count} games";
            }

            return count == 1 ? "1 игра" : $"{count} игр";
        }
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsRunning || Items.Count == 0)
        {
            return;
        }

        int minMinutes = Math.Clamp(MinMinutes, 1, 180);
        int maxMinutes = Math.Clamp(MaxMinutes, minMinutes, 240);
        MinMinutes = minMinutes;
        MaxMinutes = maxMinutes;

        IsRunning = true;
        _totalUnlocked = 0;
        _pass = 0;
        foreach (AchievementFarmerItemViewModel item in Items)
        {
            item.Status = App.GetString("Farmer.Status.Waiting");
            item.Unlocked = 0;
            item.Total = 0;
            item.IsActive = false;
            item.IsFinished = false;
        }

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        CancellationToken token = _cancellation.Token;
        StatsText = App.Format("Farmer.TotalUnlocked", 0);
        try
        {
            while (!token.IsCancellationRequested)
            {
                _pass++;
                PassText = App.Format("Farmer.Pass", _pass);
                StatusText = App.GetString("Farmer.Status.Working");
                List<AchievementFarmerItemViewModel> candidates = Items
                    .Where(i => !i.IsFinished)
                    .OrderBy(_ => Random.Shared.Next())
                    .ToList();
                if (candidates.Count == 0)
                {
                    break;
                }

                bool progressThisPass = false;
                for (int index = 0; index < candidates.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    AchievementFarmerItemViewModel item = candidates[index];
                    progressThisPass |= await RunGameAsync(
                        item,
                        minMinutes,
                        maxMinutes,
                        token).ConfigureAwait(true);

                    bool hasNext = index < candidates.Count - 1;
                    if (hasNext)
                    {
                        await PauseBetweenGamesAsync(token).ConfigureAwait(true);
                    }
                }

                if (!progressThisPass)
                {
                    break;
                }
            }

            StatusText = App.GetString("Farmer.Status.AllDone");
            CurrentGameText = "";
            RemainingText = "";
            ProgressValue = 100;
        }
        catch (OperationCanceledException)
        {
            StatusText = App.GetString("Farmer.Status.Stopped");
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
        finally
        {
            foreach (AchievementFarmerItemViewModel item in Items)
            {
                if (item.IsActive)
                {
                    item.Status = App.GetString("Farmer.Status.Stopped");
                }

                item.IsActive = false;
            }

            IsRunning = false;
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    private async Task<bool> RunGameAsync(
        AchievementFarmerItemViewModel item,
        int minMinutes,
        int maxMinutes,
        CancellationToken token)
    {
        CurrentGameText = item.Name;
        item.Status = App.GetString("Farmer.Status.Checking");
        GameAchievements? data;
        try
        {
            data = await _reader
                .ReadAsync(item.Game.Game, _apiKey, _steamId, token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            item.Status = ex.Message;
            return false;
        }

        if (data is null || data.Definitions.Count == 0)
        {
            item.Status = App.GetString("Farmer.Status.NoAchievements");
            item.IsFinished = true;
            return false;
        }

        var states = data.States.ToDictionary(s => s.Id, StringComparer.Ordinal);
        item.Total = data.Definitions.Count;
        item.Unlocked = data.States.Count(s => s.IsAchieved);
        UpdateGameProgress(item);

        List<AchievementDefinition> missing = data.Definitions
            .Where(d => !d.IsProtected)
            .Where(d => !states.TryGetValue(d.Id, out AchievementState? state) ||
                        !state.IsAchieved)
            .ToList();
        if (missing.Count == 0)
        {
            item.Status = App.GetString("Farmer.Status.Complete");
            item.IsFinished = true;
            return false;
        }

        int durationSeconds = Random.Shared.Next(minMinutes * 60, maxMinutes * 60 + 1);
        int perSessionLimit = durationSeconds >= 240 ? 2 : 1;
        int count = missing.Count == 1 || perSessionLimit == 1
            ? 1
            : Random.Shared.Next(1, perSessionLimit + 1);
        List<AchievementDefinition> chosen = missing
            .OrderBy(_ => Random.Shared.Next())
            .Take(count)
            .ToList();

        List<int> unlockOffsets = BuildUnlockSchedule(durationSeconds, chosen.Count);
        item.Status = App.GetString("Farmer.Status.Playing");
        item.IsActive = true;
        CurrentGameText = item.Name;

        using var session = new PlaytimeSession();
        session.Start(item.Game.AppId, _steamId);

        DateTime started = DateTime.UtcNow;
        int unlockedThisGame = 0;
        bool failed = false;
        for (int index = 0; index < chosen.Count; index++)
        {
            await WaitAsync(
                started,
                durationSeconds,
                unlockOffsets[index],
                token).ConfigureAwait(true);

            BulkGameResult result = await _writer.RunGameAsync(
                item.Game.Game,
                BulkAction.UnlockAll,
                _apiKey,
                _steamId,
                false,
                token,
                new[] { chosen[index] }).ConfigureAwait(true);
            if (result.State == BulkItemState.Success)
            {
                unlockedThisGame++;
                item.Unlocked++;
                _totalUnlocked++;
                _cache.Invalidate(item.Game.AppId);
                StatsText = App.Format("Farmer.TotalUnlocked", _totalUnlocked);
                UpdateGameProgress(item);
            }
            else
            {
                item.Status = result.Message;
                failed = true;
                break;
            }
        }

        if (!failed)
        {
            item.Status = App.GetString("Farmer.Status.Done");
        }

        await WaitAsync(started, durationSeconds, durationSeconds, token).ConfigureAwait(true);
        item.IsActive = false;
        if (!failed && unlockedThisGame == 0)
        {
            item.Status = App.GetString("Farmer.Status.NothingUnlocked");
        }

        return unlockedThisGame > 0;
    }

    private async Task WaitAsync(
        DateTime started,
        int durationSeconds,
        int targetSeconds,
        CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            double elapsed = (DateTime.UtcNow - started).TotalSeconds;
            if (elapsed >= targetSeconds)
            {
                break;
            }

            double left = Math.Max(0, durationSeconds - elapsed);
            RemainingText = TimeSpan.FromSeconds(left).ToString(@"mm\:ss");
            ProgressValue = Math.Clamp(100.0 * elapsed / durationSeconds, 0, 100);
            await Task.Delay(500, token).ConfigureAwait(true);
        }
    }

    private async Task PauseBetweenGamesAsync(CancellationToken token)
    {
        int seconds = Random.Shared.Next(20, 91);
        StatusText = App.GetString("Farmer.Status.Pause");
        CurrentGameText = "";
        DateTime started = DateTime.UtcNow;
        while ((DateTime.UtcNow - started).TotalSeconds < seconds)
        {
            token.ThrowIfCancellationRequested();
            double left = seconds - (DateTime.UtcNow - started).TotalSeconds;
            RemainingText = TimeSpan.FromSeconds(Math.Max(0, left)).ToString(@"mm\:ss");
            await Task.Delay(500, token).ConfigureAwait(true);
        }

        StatusText = App.GetString("Farmer.Status.Working");
        RemainingText = "";
    }

    private static List<int> BuildUnlockSchedule(int durationSeconds, int count)
    {
        int latest = Math.Max(60, durationSeconds - 30);
        if (count <= 1)
        {
            return new List<int> { Random.Shared.Next(60, latest + 1) };
        }

        int firstLatest = Math.Max(61, latest - 60);
        int first = Random.Shared.Next(60, firstLatest);
        int second = Random.Shared.Next(Math.Min(first + 60, latest), latest + 1);
        var result = new List<int> { first, second };
        result.Sort();
        return result;
    }

    private static void UpdateGameProgress(AchievementFarmerItemViewModel item)
    {
        item.Game.Game.AchievementTotal = item.Total;
        item.Game.Game.AchievementUnlocked = item.Unlocked;
        item.Game.Game.ProgressKnown = true;
        item.Game.Game.ProgressFetchedAt = DateTimeOffset.Now;
        item.Game.Game.NotifyProgressChanged();
    }

    [RelayCommand]
    private void Stop()
    {
        _cancellation?.Cancel();
        StatusText = App.GetString("Farmer.Status.Stopped");
    }

    public void Dispose()
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
    }
}
