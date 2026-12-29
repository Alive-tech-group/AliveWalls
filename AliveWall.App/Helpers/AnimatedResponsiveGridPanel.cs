using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AliveWall.App.Helpers;

/// <summary>
/// Full-width responsive grid panel that dynamically calculates the optimal column count
/// so cards always fill 100% of the row width with zero awkward right-side margin,
/// maintains a crisp 16:9 aspect ratio, and smoothly animates (FLIP) cards when rows/columns reflow.
/// </summary>
public sealed class AnimatedResponsiveGridPanel : Panel
{
    private static readonly IEasingFunction QuintOut = new QuinticEase { EasingMode = EasingMode.EaseOut };

    private readonly Dictionary<UIElement, Point> _lastPositions = new();
    private readonly Dictionary<UIElement, TranslateTransform> _layoutTransforms = new();

    public double MinItemWidth { get; set; } = 250.0;
    public double MaxItemWidth { get; set; } = 360.0;
    public double AspectRatio { get; set; } = 16.0 / 9.0;
    public double Spacing { get; set; } = 16.0;

    public void ResetTracking()
    {
        _lastPositions.Clear();
        _layoutTransforms.Clear();
    }

    private (int Cols, double ItemW, double ItemH) ComputeGrid(double availableWidth)
    {
        if (double.IsNaN(availableWidth) || double.IsInfinity(availableWidth) || availableWidth <= 0)
            availableWidth = 960;

        int cols = Math.Max(1, (int)Math.Floor((availableWidth + Spacing) / (MinItemWidth + Spacing)));
        double itemW = (availableWidth - Spacing * (cols - 1)) / cols;

        // If cards would become overly wide on ultrawide monitors, add columns until within MaxItemWidth
        while (itemW > MaxItemWidth && cols < 8)
        {
            cols++;
            itemW = (availableWidth - Spacing * (cols - 1)) / cols;
        }

        itemW = Math.Max(140, itemW);
        double itemH = Math.Round(itemW / AspectRatio);
        return (cols, itemW, itemH);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int visibleCount = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility != Visibility.Collapsed)
                visibleCount++;
        }

        double availW = double.IsInfinity(availableSize.Width) ? 960 : availableSize.Width;
        if (visibleCount == 0)
            return new Size(availW, 0);

        var (cols, itemW, itemH) = ComputeGrid(availW);
        var cellSize = new Size(itemW, itemH);

        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility != Visibility.Collapsed)
                child.Measure(cellSize);
        }

        int rows = (int)Math.Ceiling((double)visibleCount / cols);
        double totalH = rows * itemH + Math.Max(0, rows - 1) * Spacing;
        return new Size(availW, totalH);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int visibleCount = 0;
        var activeChildren = new HashSet<UIElement>();
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility != Visibility.Collapsed)
            {
                visibleCount++;
                activeChildren.Add(child);
            }
        }

        // Prune removed children
        if (_lastPositions.Count > activeChildren.Count)
        {
            foreach (var stale in _lastPositions.Keys.Where(k => !activeChildren.Contains(k)).ToList())
            {
                _lastPositions.Remove(stale);
                _layoutTransforms.Remove(stale);
            }
        }

        if (visibleCount == 0)
            return new Size(finalSize.Width, 0);

        var (cols, itemW, itemH) = ComputeGrid(finalSize.Width);

        int idx = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;

            int col = idx % cols;
            int row = idx / cols;
            double x = Math.Round(col * (itemW + Spacing));
            double y = Math.Round(row * (itemH + Spacing));
            double w = col == cols - 1 ? Math.Max(1, finalSize.Width - x) : Math.Round(itemW);

            var targetRect = new Rect(x, y, w, itemH);
            child.Arrange(targetRect);

            if (_lastPositions.TryGetValue(child, out var prev))
            {
                double dx = prev.X - x;
                double dy = prev.Y - y;

                // Smoothly glide cards whenever rows reflow or columns jump noticeably
                if (Math.Abs(dy) > 2.0 || Math.Abs(dx) > 14.0)
                {
                    var tt = EnsureLayoutTranslateTransform(child);
                    double startX = dx + tt.X;
                    double startY = dy + tt.Y;

                    int durationMs = Math.Abs(dy) > 2.0 ? 320 : 240;
                    var dur = TimeSpan.FromMilliseconds(durationMs);

                    tt.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(startX, 0, dur) { EasingFunction = QuintOut });
                    tt.BeginAnimation(TranslateTransform.YProperty,
                        new DoubleAnimation(startY, 0, dur) { EasingFunction = QuintOut });
                }
            }

            _lastPositions[child] = new Point(x, y);
            idx++;
        }

        int rows = (int)Math.Ceiling((double)visibleCount / cols);
        double totalH = rows * itemH + Math.Max(0, rows - 1) * Spacing;
        return new Size(finalSize.Width, totalH);
    }

    private TranslateTransform EnsureLayoutTranslateTransform(UIElement child)
    {
        if (_layoutTransforms.TryGetValue(child, out var existing))
        {
            AttachTransformIfNeeded(child, existing);
            return existing;
        }

        var tt = new TranslateTransform();
        _layoutTransforms[child] = tt;
        AttachTransformIfNeeded(child, tt);
        return tt;
    }

    private static void AttachTransformIfNeeded(UIElement child, TranslateTransform tt)
    {
        if (ReferenceEquals(child.RenderTransform, tt)) return;

        if (child.RenderTransform is TransformGroup group)
        {
            if (!group.Children.Contains(tt))
                group.Children.Add(tt);
        }
        else if (child.RenderTransform is null || child.RenderTransform == Transform.Identity)
        {
            child.RenderTransform = tt;
        }
        else
        {
            var newGroup = new TransformGroup();
            newGroup.Children.Add(child.RenderTransform);
            newGroup.Children.Add(tt);
            child.RenderTransform = newGroup;
        }
    }
}
