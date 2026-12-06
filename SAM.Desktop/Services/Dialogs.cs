using System.Windows;

using SAM.Desktop.ViewModels;

namespace SAM.Desktop.Services;

public static class Dialogs
{
    public static bool Confirm(
        string title,
        string message,
        string? yesText = null,
        string? noText = null,
        bool danger = false)
    {
        var dialog = new DialogWindow(
            title,
            message,
            yesText ?? App.GetString("Common.Yes"),
            noText ?? App.GetString("Common.No"),
            true,
            danger);
        Window? owner = GetOwner();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    public static void Info(string message, string? title = null)
    {
        var dialog = new DialogWindow(
            title ?? App.GetString("App.Title"),
            message,
            App.GetString("Common.Ok"),
            null,
            false,
            false);
        Window? owner = GetOwner();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    public static void Error(string message, string? title = null)
    {
        var dialog = new DialogWindow(
            title ?? "SAM",
            message,
            App.GetString("Common.Ok"),
            null,
            true,
            true);
        Window? owner = GetOwner();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    private static Window? GetOwner()
    {
        return Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsActive)
            ?? Application.Current?.MainWindow;
    }
}
