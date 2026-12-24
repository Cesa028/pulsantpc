using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PulsantPC.App.Services;

/// <summary>Quando l'elemento appare sfuma; con Rise sale anche di poco. Rispetta l'opzione di Windows che disattiva le animazioni.</summary>
public static class Fade
{
    /// <summary>Curva di uscita comune (token "motion").</summary>
    public static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static readonly DependencyProperty OnShowProperty =
        DependencyProperty.RegisterAttached("OnShow", typeof(bool), typeof(Fade), new PropertyMetadata(false, Attach));
    public static readonly DependencyProperty RiseProperty =
        DependencyProperty.RegisterAttached("Rise", typeof(bool), typeof(Fade), new PropertyMetadata(false));

    public static bool GetOnShow(DependencyObject target) => (bool)target.GetValue(OnShowProperty);
    public static void SetOnShow(DependencyObject target, bool value) => target.SetValue(OnShowProperty, value);
    public static bool GetRise(DependencyObject target) => (bool)target.GetValue(RiseProperty);
    public static void SetRise(DependencyObject target, bool value) => target.SetValue(RiseProperty, value);

    private static void Attach(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        element.IsVisibleChanged += (_, _) =>
        {
            if (!element.IsVisible || !SystemParameters.ClientAreaAnimation) return;
            var time = (Duration)element.FindResource("MotionMedium");
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });
            if (!GetRise(element)) return;
            var move = new TranslateTransform();
            element.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, time) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });
        };
    }
}
