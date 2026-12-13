using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace EHOT.Launcher.UI.Converters;

/// <summary>Выбран ли пункт навигации → фон, рамка и цвет текста.</summary>
public sealed class SelectedBackgroundConverter : IValueConverter
{
    private static readonly IBrush Selected = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#FF9A45"), 0),
            new GradientStop(Color.Parse("#EC3B13"), 1),
        },
    };
    private static readonly IBrush SelectedBorder = Brushes.Transparent;
    private static readonly IBrush Normal = Brushes.Transparent;
    private static readonly IBrush NormalBorder = Brushes.Transparent;
    private static readonly IBrush SelectedText = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush NormalText = new SolidColorBrush(Color.Parse("#AC9C8E"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isSelected = value is bool b && b;
        var mode = parameter as string;

        if (string.Equals(mode, "text", StringComparison.OrdinalIgnoreCase))
        {
            return isSelected ? SelectedText : NormalText;
        }

        if (string.Equals(mode, "border", StringComparison.OrdinalIgnoreCase))
        {
            return isSelected ? SelectedBorder : NormalBorder;
        }

        return isSelected ? Selected : Normal;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
