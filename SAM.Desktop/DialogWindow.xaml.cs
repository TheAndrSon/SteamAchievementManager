using System.Windows;
using System.Windows.Controls;
using SAM.Desktop.Services;

namespace SAM.Desktop;

public partial class DialogWindow : Window
{
    public DialogWindow(
        string title,
        string message,
        string? yesText,
        string? noText,
        bool warning,
        bool danger)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        YesText.Text = string.IsNullOrWhiteSpace(yesText) ? App.GetString("Common.Ok") : yesText;
        IconText.Text = warning ? "\uE7BA" : "\uE946";
        IconText.Foreground = FindResource(danger
            ? "SamDanger"
            : warning
                ? "SamWarning"
                : "SamAccent") as System.Windows.Media.Brush;

        if (string.IsNullOrWhiteSpace(noText))
        {
            NoButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            NoButton.Content = new TextBlock
            {
                Text = noText,
                FontSize = 11,
            };
        }

        if (danger)
        {
            YesButton.Style = FindResource("SamDangerButton") as Style;
        }

        WindowTheme.Apply(this);
    }

    private void OnYes(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnNo(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
