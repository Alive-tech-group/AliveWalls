using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AliveWall.App.Helpers;

/// <summary>
/// Provides smooth 60fps Windows 11 Fluent Design 2 motion primitives
/// (Drill-In page entrance, staggered card reveal, hover zoom, sliding nav pill,
/// sidebar collapse, and toast/overlay transitions).
/// </summary>
public static class MotionHelper
{
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
    private static readonly IEasingFunction QuintOut = new QuinticEase { EasingMode = EasingMode.EaseOut };

    public static void AnimatePageEnter(FrameworkElement element)
    {
        var translate = new TranslateTransform(0, 18);
        element.RenderTransform = translate;
        element.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = EaseOut
        };
        var slide = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = QuintOut
        };

        element.BeginAnimation(UIElement.OpacityProperty, fade);
        translate.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    public static void AnimateCardStagger(FrameworkElement element, int index)
    {
        var delay = TimeSpan.FromMilliseconds(Math.Min(index * 32, 260));
        var scale = new ScaleTransform(0.96, 0.96);
        var translate = new TranslateTransform(0, 16);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
        element.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
        {
            BeginTime = delay,
            EasingFunction = EaseOut
        };
        var slide = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = delay,
            EasingFunction = QuintOut
        };
        var sx = new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = delay,
            EasingFunction = EaseOut
        };
        var sy = new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = delay,
            EasingFunction = EaseOut
        };

        element.BeginAnimation(UIElement.OpacityProperty, fade);
        translate.BeginAnimation(TranslateTransform.YProperty, slide);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
    }

    public static void AttachCardHoverEffects(
        Border card,
        FrameworkElement? zoomTarget,
        FrameworkElement? hoverOverlay,
        Brush? normalBorder,
        Brush? hoverBorder,
        Thickness normalThickness,
        Thickness hoverThickness)
    {
        ScaleTransform? imgScale = null;
        if (zoomTarget is not null)
        {
            imgScale = new ScaleTransform(1.0, 1.0);
            zoomTarget.RenderTransformOrigin = new Point(0.5, 0.5);
            zoomTarget.RenderTransform = imgScale;
        }

        TranslateTransform? overlaySlide = null;
        if (hoverOverlay is not null)
        {
            overlaySlide = new TranslateTransform(0, 8);
            hoverOverlay.RenderTransform = overlaySlide;
            hoverOverlay.Opacity = 0;
        }

        card.MouseEnter += (_, _) =>
        {
            if (imgScale is not null)
            {
                var anim = new DoubleAnimation(1.045, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut };
                imgScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                imgScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            if (hoverOverlay is not null && overlaySlide is not null)
            {
                hoverOverlay.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
                overlaySlide.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = QuintOut });
            }
        };

        card.MouseLeave += (_, _) =>
        {
            if (imgScale is not null)
            {
                var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = EaseOut };
                imgScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                imgScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            if (hoverOverlay is not null && overlaySlide is not null)
            {
                hoverOverlay.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseOut });
                overlaySlide.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(8, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseOut });
            }
        };
    }

    public static void AnimateSlideY(TranslateTransform transform, double targetY, int ms = 240)
    {
        var anim = new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = QuintOut
        };
        transform.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    public static void AnimateWidth(FrameworkElement element, double targetWidth, int ms = 220)
    {
        var anim = new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = EaseInOut
        };
        element.BeginAnimation(FrameworkElement.WidthProperty, anim);
    }

    public static void AnimateDropOverlay(FrameworkElement overlay, bool show)
    {
        if (overlay.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1.0, 1.0);
            overlay.RenderTransformOrigin = new Point(0.5, 0.5);
            overlay.RenderTransform = scale;
        }

        if (show)
        {
            if (overlay.Visibility == Visibility.Visible) return;
            overlay.Visibility = Visibility.Visible;
            overlay.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.97, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = QuintOut });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.97, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = QuintOut });
        }
        else
        {
            if (overlay.Visibility != Visibility.Visible) return;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseOut };
            fade.Completed += (_, _) => overlay.Visibility = Visibility.Collapsed;
            overlay.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    public static void StartPulseAnimation(UIElement target, double minOpacity = 0.45, double maxOpacity = 1.0, int periodMs = 1100)
    {
        var anim = new DoubleAnimation(maxOpacity, minOpacity, TimeSpan.FromMilliseconds(periodMs))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        target.BeginAnimation(UIElement.OpacityProperty, anim);
    }
}
