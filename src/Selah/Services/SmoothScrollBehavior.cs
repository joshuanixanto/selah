using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Selah.Services;

/// <summary>
/// Adds frame-synchronized, eased mouse-wheel scrolling to a ScrollViewer.
/// The animation is driven by WPF's render cycle rather than a DispatcherTimer.
/// </summary>
public static class SmoothScrollBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly Dictionary<ScrollViewer, ScrollState> States = new();

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not ScrollViewer viewer)
            return;

        if ((bool)e.NewValue)
        {
            viewer.PreviewMouseWheel += Viewer_PreviewMouseWheel;
            viewer.Unloaded += Viewer_Unloaded;
        }
        else
        {
            viewer.PreviewMouseWheel -= Viewer_PreviewMouseWheel;
            viewer.Unloaded -= Viewer_Unloaded;
            Stop(viewer);
        }
    }

    private static void Viewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer || viewer.ScrollableHeight <= 0)
            return;

        var state = GetState(viewer);
        var currentOffset = viewer.VerticalOffset;

        if (!state.IsAnimating)
            state.TargetOffset = currentOffset;

        // A standard wheel notch is 120 units. Use a moderate 42-DIP step,
        // independent of Windows' configured number of text lines per notch.
        state.TargetOffset = Math.Clamp(
            state.TargetOffset - (e.Delta / 120d * 42d),
            0,
            viewer.ScrollableHeight);

        if (Math.Abs(state.TargetOffset - currentOffset) < 0.1)
            return;

        state.LastFrameTimestamp = Stopwatch.GetTimestamp();
        if (!state.IsAnimating)
        {
            state.IsAnimating = true;
            CompositionTarget.Rendering += OnRendering;
        }

        e.Handled = true;
    }

    private static ScrollState GetState(ScrollViewer viewer)
    {
        if (!States.TryGetValue(viewer, out var state))
        {
            state = new ScrollState();
            States.Add(viewer, state);
        }

        return state;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var finished = new List<ScrollViewer>();

        foreach (var pair in States)
        {
            var viewer = pair.Key;
            var state = pair.Value;

            if (!state.IsAnimating)
                continue;

            if (!viewer.IsLoaded)
            {
                finished.Add(viewer);
                continue;
            }

            var elapsed = Math.Clamp(
                (timestamp - state.LastFrameTimestamp) / (double)Stopwatch.Frequency,
                0,
                0.05);
            state.LastFrameTimestamp = timestamp;

            // Exponential easing is frame-rate independent. At 60 Hz this
            // converges smoothly without depending on a fixed 16 ms timer.
            var blend = 1 - Math.Exp(-18 * elapsed);
            var current = viewer.VerticalOffset;
            var next = current + (state.TargetOffset - current) * blend;

            if (Math.Abs(state.TargetOffset - next) < 0.35)
            {
                viewer.ScrollToVerticalOffset(state.TargetOffset);
                finished.Add(viewer);
            }
            else
            {
                viewer.ScrollToVerticalOffset(next);
            }
        }

        foreach (var viewer in finished)
            Stop(viewer);
    }

    private static void Viewer_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer viewer)
            Stop(viewer);
    }

    private static void Stop(ScrollViewer viewer)
    {
        if (!States.TryGetValue(viewer, out var state))
            return;

        state.IsAnimating = false;
        States.Remove(viewer);

        if (!States.Values.Any(item => item.IsAnimating))
            CompositionTarget.Rendering -= OnRendering;
    }

    private sealed class ScrollState
    {
        public double TargetOffset { get; set; }
        public long LastFrameTimestamp { get; set; }
        public bool IsAnimating { get; set; }
    }
}
