using System.Windows;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop.Behaviors;

public static class CoverLoader
{
    public static readonly DependencyProperty LoadProperty = DependencyProperty.RegisterAttached(
        "Load",
        typeof(bool),
        typeof(CoverLoader),
        new PropertyMetadata(false, OnLoadChanged));

    public static bool GetLoad(DependencyObject element) =>
        (bool)element.GetValue(LoadProperty);

    public static void SetLoad(DependencyObject element, bool value) =>
        element.SetValue(LoadProperty, value);

    private static void OnLoadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            element.Loaded += OnLoaded;
            element.DataContextChanged += OnDataContextChanged;
            TryLoad(element);
        }
        else
        {
            element.Loaded -= OnLoaded;
            element.DataContextChanged -= OnDataContextChanged;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            TryLoad(element);
        }
    }

    private static void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            TryLoad(element);
        }
    }

    private static void TryLoad(FrameworkElement element)
    {
        if (element.DataContext is GameItemViewModel game)
        {
            _ = game.EnsureCoverAsync();
        }
    }
}
