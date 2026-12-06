using System.ComponentModel;
using System.Windows;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class BulkWindow : Window
{
    private readonly BulkViewModel _viewModel;

    public BulkWindow(BulkViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Title = viewModel.Title;
        Services.WindowTheme.Apply(this);
        viewModel.CloseRequested += (_, _) => Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsRunning)
        {
            _viewModel.CancelCommand.Execute(null);
        }

        base.OnClosing(e);
    }
}
