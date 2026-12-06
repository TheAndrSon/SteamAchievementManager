using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public partial class IdleViewModel : ObservableObject
{
    private readonly IReadOnlyList<GameItemViewModel> _selected;
    private readonly ulong _steamId;
    private readonly List<PlaytimeSession> _sessions = new();
    private CancellationTokenSource? _cancellation;

    public IdleViewModel(IReadOnlyList<GameItemViewModel> selected, ulong steamId)
    {
        _selected = selected;
        _steamId = steamId;
        foreach (GameItemViewModel game in selected)
        {
            Items.Add(new IdleItemViewModel(game));
        }
    }

    public ObservableCollection<IdleItemViewModel> Items { get; } = new();

    [ObservableProperty]
    private int _concurrency = 5;

    [ObservableProperty]
    private int _minutesPerBatch = 30;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _statusText = "Готово к запуску";

    [ObservableProperty]
    private string _batchText = "";

    [ObservableProperty]
    private string _remainingText = "";

    [ObservableProperty]
    private string _cycleText = "";

    [ObservableProperty]
    private double _progressValue;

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

        Concurrency = Math.Clamp(Concurrency, 1, 20);
        MinutesPerBatch = Math.Clamp(MinutesPerBatch, 1, 24 * 60);
        IsRunning = true;
        _cancellation = new CancellationTokenSource();
        CancellationToken token = _cancellation.Token;
        try
        {
            int index = 0;
            int cycle = 1;
            while (!token.IsCancellationRequested)
            {
                if (index >= Items.Count)
                {
                    index = 0;
                    cycle++;
                    foreach (IdleItemViewModel item in Items)
                    {
                        item.Status = "Ожидание";
                    }
                }

                List<IdleItemViewModel> batch = Items
                    .Skip(index)
                    .Take(Concurrency)
                    .ToList();
                if (batch.Count == 0)
                {
                    break;
                }

                CycleText = $"Цикл {cycle}";
                await RunBatchAsync(batch, token).ConfigureAwait(true);
                index += batch.Count;
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Остановлено";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
        finally
        {
            DisposeSessions();
            IsRunning = false;
        }
    }

    private async Task RunBatchAsync(
        IReadOnlyList<IdleItemViewModel> batch,
        CancellationToken token)
    {
        DisposeSessions();
        StatusText = "Запускаем пачку";
        BatchText = string.Join(", ", batch.Select(i => i.Name));
        foreach (IdleItemViewModel item in batch)
        {
            var session = new PlaytimeSession();
            if (session.Start(item.Game.AppId, _steamId))
            {
                _sessions.Add(session);
                item.IsActive = true;
                item.Status = "Играет";
            }
            else
            {
                item.Status = "Не удалось запустить";
            }
        }

        DateTime started = DateTime.UtcNow;
        TimeSpan duration = TimeSpan.FromMinutes(MinutesPerBatch);
        while (DateTime.UtcNow - started < duration)
        {
            token.ThrowIfCancellationRequested();
            TimeSpan left = duration - (DateTime.UtcNow - started);
            RemainingText = $"{left:mm\\:ss}";
            ProgressValue = Math.Clamp(
                100.0 * (DateTime.UtcNow - started).TotalSeconds / duration.TotalSeconds,
                0,
                100);
            StatusText = $"Играет: {batch.Count(i => i.IsActive)} из {batch.Count}";
            await Task.Delay(500, token).ConfigureAwait(true);
        }

        DisposeSessions();
        foreach (IdleItemViewModel item in batch)
        {
            item.IsActive = false;
            if (item.Status == "Играет")
            {
                item.Status = "Готово";
            }
        }

        ProgressValue = 100;
        RemainingText = "";
        StatusText = "Пачка завершена";
    }

    [RelayCommand]
    private void Stop()
    {
        _cancellation?.Cancel();
        DisposeSessions();
    }

    public void Dispose()
    {
        _cancellation?.Cancel();
        DisposeSessions();
        _cancellation?.Dispose();
        _cancellation = null;
    }

    private void DisposeSessions()
    {
        foreach (PlaytimeSession session in _sessions)
        {
            session.Dispose();
        }

        _sessions.Clear();
    }

    partial void OnConcurrencyChanged(int value)
    {
        if (value < 1)
        {
            Concurrency = 1;
        }
        else if (value > 20)
        {
            Concurrency = 20;
        }
    }

    partial void OnMinutesPerBatchChanged(int value)
    {
        if (value < 1)
        {
            MinutesPerBatch = 1;
        }
        else if (value > 24 * 60)
        {
            MinutesPerBatch = 24 * 60;
        }
    }
}
