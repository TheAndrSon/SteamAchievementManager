using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public partial class BulkViewModel : ObservableObject
{
    private readonly BulkRunner _runner;
    private readonly string? _apiKey;
    private readonly ulong _steamId;
    private readonly CancellationTokenSource _cancellation = new();

    public BulkViewModel(
        BulkAction action,
        IReadOnlyList<GameItemViewModel> games,
        BulkRunner runner,
        string? apiKey,
        ulong steamId)
    {
        Action = action;
        _runner = runner;
        _apiKey = apiKey;
        _steamId = steamId;
        _title = action switch
        {
            BulkAction.LockAll => App.GetString("Action.LockAll"),
            BulkAction.ResetStats => App.GetString("Action.ResetStats"),
            BulkAction.UnlockMissing => App.GetString("Action.UnlockMissing"),
            _ => App.GetString("Action.UnlockSelected"),
        };

        foreach (GameItemViewModel game in games)
        {
            Items.Add(new BulkItemViewModel(game));
        }

        _total = Items.Count;
        _summary = App.Format("Bulk.Body", _total);
    }

    public BulkAction Action { get; }
    public ObservableCollection<BulkItemViewModel> Items { get; } = new();
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _summary;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isFinished;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _dryRun;

    private int _total;
    private int _completed;

    public async Task StartAsync()
    {
        if (IsRunning || IsFinished)
        {
            return;
        }

        IsRunning = true;
        try
        {
            foreach (BulkItemViewModel item in Items)
            {
                _cancellation.Token.ThrowIfCancellationRequested();
                item.State = null;
                item.Status = App.GetString("Bulk.Status.Running");
                StatusText = item.Name;

                BulkGameResult result = await _runner.RunGameAsync(
                    item.Game.Game,
                    Action,
                    _apiKey,
                    _steamId,
                    DryRun,
                    _cancellation.Token).ConfigureAwait(true);

                item.State = result.State;
                item.Message = result.Message;
                _completed++;
                ProgressValue = _total == 0 ? 0 : _completed * 100.0 / _total;

                if (result.State != BulkItemState.Failed)
                {
                    await Task.Delay(400).ConfigureAwait(true);
                }
            }

            IsFinished = true;
            StatusText = App.GetString("Bulk.Complete");
        }
        catch (OperationCanceledException)
        {
            StatusText = App.GetString("Bulk.Cancelled");
            IsFinished = true;
        }
        catch (Exception ex)
        {
            StatusText = App.Format("Status.Error", ex.Message);
            IsFinished = true;
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand]
    private async Task Start()
    {
        await StartAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsRunning)
        {
            _cancellation.Cancel();
        }
    }

    [RelayCommand]
    private void Close()
    {
        _cancellation.Cancel();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
