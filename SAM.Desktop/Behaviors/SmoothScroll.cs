using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SAM.Desktop.Behaviors;

public static class SmoothScroll
{
    public static double SpeedMultiplier { get; set; } = 1.0;
    private sealed class State
    {
        public required ScrollViewer Viewer { get; init; }
        public DispatcherTimer Timer { get; } = new() { Interval = TimeSpan.FromMilliseconds(15) };
        public double From { get; set; }
        public double To { get; set; }
        public DateTime Started { get; set; }
    }

    private static readonly ConditionalWeakTable<ScrollViewer, State> States = new();

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(SmoothScroll),
        new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control control)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            control.PreviewMouseWheel += OnPreviewMouseWheel;
        }
        else
        {
            control.PreviewMouseWheel -= OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject control)
        {
            return;
        }

        ScrollViewer? viewer = FindScrollViewer(control);
        if (viewer is null || viewer.ScrollableHeight <= 0)
        {
            return;
        }

        double step = 198.0 * Math.Clamp(SpeedMultiplier, 0.5, 3.0);
        State state = States.GetValue(viewer, v => CreateState(v));
        double baseOffset = state.Timer.IsEnabled ? state.To : viewer.VerticalOffset;
        double target = Math.Clamp(
            baseOffset - (e.Delta / 120.0) * step,
            0,
            viewer.ScrollableHeight);

        state.From = viewer.VerticalOffset;
        state.To = target;
        state.Started = DateTime.UtcNow;
        state.Timer.Stop();
        state.Timer.Start();
        e.Handled = true;
    }

    private static State CreateState(ScrollViewer viewer)
    {
        var state = new State { Viewer = viewer };
        state.Timer.Tick += (_, _) =>
        {
            double elapsed = (DateTime.UtcNow - state.Started).TotalMilliseconds;
            double progress = Math.Clamp(elapsed / 220.0, 0, 1);
            double eased = 1 - Math.Pow(1 - progress, 4);
            double offset = state.From + (state.To - state.From) * eased;
            state.Viewer.ScrollToVerticalOffset(offset);
            if (progress >= 1)
            {
                state.Timer.Stop();
            }
        };
        return state;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject current)
    {
        if (current is ScrollViewer viewer)
        {
            return viewer;
        }

        int count = VisualTreeHelper.GetChildrenCount(current);
        for (int i = 0; i < count; i++)
        {
            ScrollViewer? result = FindScrollViewer(VisualTreeHelper.GetChild(current, i));
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }
}
