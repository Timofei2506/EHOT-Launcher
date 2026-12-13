using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Styling;

namespace EHOT.Launcher.UI.Controls;

/// <summary>
/// Хост страниц с аккуратной анимацией смены: новая страница плавно проявляется (260 мс, cubic ease-out).
///
/// Важная деталь Avalonia: keyframe-<see cref="Animation"/> умеет анимировать только свойства
/// с зарегистрированным аниматором (double/Opacity — да, RenderTransform — нет). Поэтому здесь
/// анимируем лишь Opacity; движения через RenderTransform живут в transitions (см. Controls.axaml).
/// Чисто декоративный слой: при <see cref="AnimatePages"/>=false — обычный ContentControl.
/// </summary>
public sealed class PageHost : ContentControl
{
    public static readonly StyledProperty<bool> AnimatePagesProperty =
        AvaloniaProperty.Register<PageHost, bool>(nameof(AnimatePages), true);

    public bool AnimatePages
    {
        get => GetValue(AnimatePagesProperty);
        set => SetValue(AnimatePagesProperty, value);
    }

    static PageHost()
    {
        ContentProperty.Changed.AddClassHandler<PageHost>((host, e) =>
        {
            if (e.NewValue is not null)
            {
                host.PlayEnterAnimation();
            }
        });
    }

    private void PlayEnterAnimation()
    {
        if (!AnimatePages)
        {
            return;
        }

        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(260),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(OpacityProperty, 1d) } },
            },
        };

        _ = animation.RunAsync(this);
    }
}
