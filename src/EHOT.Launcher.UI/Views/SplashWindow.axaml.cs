using Avalonia.Controls;

namespace EHOT.Launcher.UI.Views;

/// <summary>Экран запуска: прогресс и стадии подготовки лаунчера (2.0).</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        VersionText.Text = $"версия {AppVersionText}";
    }

    public static string AppVersionText =>
        typeof(SplashWindow).Assembly.GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : "2.0";

    /// <summary>Обновить стадию и прогресс (0..1).</summary>
    public void Report(double progress, string stage)
    {
        BootBar.Value = Math.Clamp(progress, 0d, 1d);
        StageText.Text = stage;
    }
}
