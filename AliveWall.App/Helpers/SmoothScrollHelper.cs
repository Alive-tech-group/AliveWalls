using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AliveWall.App.Helpers;

/// <summary>
/// Global VSync-locked inertial smooth scrolling engine for all ScrollViewers
/// (vertical pages, floating windows, and horizontal pill tracks).
/// - Frame-rate independent exponential damping (silky on 60Hz, 120Hz, 144Hz, 240Hz).
/// - Automatically routes mouse wheel to horizontal-only ScrollViewers (e.g. category pill bar).
/// - Subscribes to CompositionTarget.Rendering ONLY while animating (0% CPU when idle).
/// - Zero memory leaks via WeakReference + ConditionalWeakTable.
/// </summary>
public static class SmoothScrollHelper
{
    private const double VerticalStepPerNotch = 115.0;
    private const double HorizontalStepPerNotch = 135.0;
    private const double Damping = 14.0;
    private const double SnapThreshold = 0.35;

    private sealed class ScrollState
    {
        public double TargetVerticalOffset;
        public bool VerticalActive;
        public double TargetHorizontalOffset;
        public bool HorizontalActive;
    }

    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();
    private static readonly List<WeakReference<ScrollViewer>> ActiveViewers = [];
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double _lastTime;
    private static bool _renderingHooked;
    private static bool _initialized;

    public static void EnableGlobally()
    {
        if (_initialized) return;
        _initialized = true;

        EventManager.RegisterClassHandler(
            typeof(ScrollViewer),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel));

        EventManager.RegisterClassHandler(
            typeof(ScrollViewer),
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnPreviewMouseDown));
    }

    public static void ScrollHorizontalBy(ScrollViewer sv, double deltaOffset)
    {
        if (sv.ScrollableWidth <= 0) return;

        var state = States.GetOrCreateValue(sv);
        if (!state.HorizontalActive)
        {
            state.TargetHorizontalOffset = sv.HorizontalOffset;
            state.HorizontalActive = true;
            TrackActive(sv);
        }

        state.TargetHorizontalOffset = Math.Clamp(state.TargetHorizontalOffset + deltaOffset, 0, sv.ScrollableWidth);
        EnsureRenderingHook();
    }

    public static void ScrollHorizontalTo(ScrollViewer sv, double targetOffset)
    {
        if (sv.ScrollableWidth <= 0) return;

        var state = States.GetOrCreateValue(sv);
        state.TargetHorizontalOffset = Math.Clamp(targetOffset, 0, sv.ScrollableWidth);
        state.HorizontalActive = true;
        TrackActive(sv);
        EnsureRenderingHook();
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv || e.Delta == 0)
            return;

        // Leave ComboBox/Menu popups using native scroll behavior
        if (IsInsidePopupControl(sv))
            return;

        // Because PreviewMouseWheel tunnels from outer to inner, let an inner horizontal-only
        // ScrollViewer (like the category pill strip) claim the wheel before the page scrolls vertically.
        if (e.OriginalSource is DependencyObject orig && HasNestedHorizontalScrollViewer(orig, sv))
            return;

        bool isHorizontalOnly = sv.ScrollableHeight <= 0 && sv.ScrollableWidth > 0;
        bool shiftHorizontal = Keyboard.Modifiers == ModifierKeys.Shift && sv.ScrollableWidth > 0;

        if (isHorizontalOnly || shiftHorizontal)
        {
            var state = States.GetOrCreateValue(sv);
            if (!state.HorizontalActive)
            {
                state.TargetHorizontalOffset = sv.HorizontalOffset;
                state.HorizontalActive = true;
                TrackActive(sv);
            }

            double delta = (e.Delta / 120.0) * HorizontalStepPerNotch;
            state.TargetHorizontalOffset = Math.Clamp(state.TargetHorizontalOffset - delta, 0, sv.ScrollableWidth);
            e.Handled = true;
            EnsureRenderingHook();
            return;
        }

        if (sv.ScrollableHeight <= 0)
            return;

        var vState = States.GetOrCreateValue(sv);
        if (!vState.VerticalActive)
        {
            vState.TargetVerticalOffset = sv.VerticalOffset;
            vState.VerticalActive = true;
            TrackActive(sv);
        }

        double vDelta = (e.Delta / 120.0) * VerticalStepPerNotch;
        vState.TargetVerticalOffset = Math.Clamp(vState.TargetVerticalOffset - vDelta, 0, sv.ScrollableHeight);
        e.Handled = true;
        EnsureRenderingHook();
    }

    private static bool HasNestedHorizontalScrollViewer(DependencyObject source, ScrollViewer outerSv)
    {
        DependencyObject? cur = source;
        while (cur is not null && !ReferenceEquals(cur, outerSv))
        {
            if (cur is ScrollViewer inner && inner.ScrollableHeight <= 0 && inner.ScrollableWidth > 0)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (States.TryGetValue(sv, out var state) && (state.VerticalActive || state.HorizontalActive))
        {
            if (e.OriginalSource is DependencyObject dep && IsScrollbarInteraction(dep))
            {
                state.VerticalActive = false;
                state.TargetVerticalOffset = sv.VerticalOffset;
                state.HorizontalActive = false;
                state.TargetHorizontalOffset = sv.HorizontalOffset;
            }
        }
    }

    private static void TrackActive(ScrollViewer sv)
    {
        for (int i = 0; i < ActiveViewers.Count; i++)
        {
            if (ActiveViewers[i].TryGetTarget(out var existing) && ReferenceEquals(existing, sv))
                return;
        }
        ActiveViewers.Add(new WeakReference<ScrollViewer>(sv));
    }

    private static void EnsureRenderingHook()
    {
        if (_renderingHooked) return;
        _lastTime = Clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
        _renderingHooked = true;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        double now = Clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTime, 0.004, 0.05);
        _lastTime = now;

        double factor = 1.0 - Math.Exp(-Damping * dt);

        for (int i = ActiveViewers.Count - 1; i >= 0; i--)
        {
            if (!ActiveViewers[i].TryGetTarget(out var sv) ||
                !States.TryGetValue(sv, out var state) ||
                (!state.VerticalActive && !state.HorizontalActive) ||
                !sv.IsLoaded)
            {
                ActiveViewers.RemoveAt(i);
                continue;
            }

            if (state.VerticalActive)
            {
                state.TargetVerticalOffset = Math.Clamp(state.TargetVerticalOffset, 0, sv.ScrollableHeight);
                double currentV = sv.VerticalOffset;
                double diffV = state.TargetVerticalOffset - currentV;
                if (Math.Abs(diffV) < SnapThreshold)
                {
                    sv.ScrollToVerticalOffset(state.TargetVerticalOffset);
                    state.VerticalActive = false;
                }
                else
                {
                    sv.ScrollToVerticalOffset(currentV + diffV * factor);
                }
            }

            if (state.HorizontalActive)
            {
                state.TargetHorizontalOffset = Math.Clamp(state.TargetHorizontalOffset, 0, sv.ScrollableWidth);
                double currentH = sv.HorizontalOffset;
                double diffH = state.TargetHorizontalOffset - currentH;
                if (Math.Abs(diffH) < SnapThreshold)
                {
                    sv.ScrollToHorizontalOffset(state.TargetHorizontalOffset);
                    state.HorizontalActive = false;
                }
                else
                {
                    sv.ScrollToHorizontalOffset(currentH + diffH * factor);
                }
            }

            if (!state.VerticalActive && !state.HorizontalActive)
                ActiveViewers.RemoveAt(i);
        }

        if (ActiveViewers.Count == 0 && _renderingHooked)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderingHooked = false;
        }
    }

    private static bool IsInsidePopupControl(ScrollViewer sv)
    {
        if (sv.TemplatedParent is ComboBox or System.Windows.Controls.Primitives.MenuBase or ContextMenu)
            return true;

        DependencyObject? cur = sv;
        int depth = 0;
        while (cur is not null && depth < 6)
        {
            if (cur is ComboBox or System.Windows.Controls.Primitives.Popup or ContextMenu)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
            depth++;
        }
        return false;
    }

    private static bool IsScrollbarInteraction(DependencyObject dep)
    {
        DependencyObject? cur = dep;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.Primitives.ScrollBar or System.Windows.Controls.Primitives.Thumb)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }
}