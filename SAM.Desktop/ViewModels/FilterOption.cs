using CommunityToolkit.Mvvm.ComponentModel;

namespace SAM.Desktop.ViewModels;

public enum LibraryFilter
{
    All,
    Unearned,
    Completed,
    Cards,
    Installed,
}

public partial class FilterOption : ObservableObject
{
    public FilterOption(LibraryFilter key, string title)
    {
        Key = key;
        _title = title;
    }

    public LibraryFilter Key { get; }

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private int _count;

    partial void OnCountChanged(int value)
    {
        OnPropertyChanged(nameof(CountText));
    }

    public string CountText => Count.ToString("N0");
}
