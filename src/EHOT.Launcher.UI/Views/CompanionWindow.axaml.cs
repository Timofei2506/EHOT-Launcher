using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace EHOT.Launcher.UI.Views;

/// <summary>
/// Плавающее окно-компаньон: живёт поверх всех окон, пока Minecraft запускается,
/// показывает стадию и советы, закрывается сам, когда игра поднялась.
/// Перетаскивается мышью за карточку (BeginMove).
/// </summary>
public partial class CompanionWindow : Window
{
    public CompanionWindow()
    {
        InitializeComponent();
        DragRoot.PointerPressed += OnDragPressed;
        Opened += (_, _) => PlaceAtScreenCorner();
    }

    public void SetStage(string stage, bool busy)
    {
        StageText.Text = stage;
        StageBar.IsIndeterminate = busy;
        StageBar.IsVisible = true;
    }

    public void SetTitle(string title) => TitleText.Text = title;

    public void SetTip(string tip) => TipText.Text = tip;

    public void SetDone(string message)
    {
        TitleText.Text = message;
        StageBar.IsVisible = false;
        HintText.Text = "Скоро закроюсь сам — приятной игры!";
    }

    public event Action? CloseRequested;

    private void OnCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnDragPressed(object? sender, PointerPressedEventArgs e)
    {
        // Кнопки внутри карточки не должны начинать перетаскивание.
        if (e.Source is Visual { } source && IsInsideButton(source))
        {
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private static bool IsInsideButton(Visual source)
    {
        StyledElement? current = source as StyledElement;
        while (current is not null)
        {
            if (current is Button)
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    /// <summary>Паркуем окно в правом нижнем углу экрана — не мешает и всегда видно.</summary>
    private void PlaceAtScreenCorner()
    {
        var area = Screens.Primary?.WorkingArea;
        if (area is null)
        {
            return;
        }

        const int margin = 28;
        var width = (int)Bounds.Width;
        var height = (int)Bounds.Height;
        Position = new PixelPoint(
            Math.Max(area.Value.X, area.Value.Right - width - margin),
            Math.Max(area.Value.Y, area.Value.Bottom - height - margin));
    }
}
