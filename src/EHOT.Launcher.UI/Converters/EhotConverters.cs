using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

namespace EHOT.Launcher.UI.Converters;

/// <summary>«Моё» сообщение → прижато вправо; чужое → влево.</summary>
public sealed class MineToHorizontalAlignmentConverter : IValueConverter
{
    public static MineToHorizontalAlignmentConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool mine && mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>«Моё» сообщение → акцентная заливка, чужое → поверхность.</summary>
public sealed class MineToBubbleBrushConverter : IValueConverter
{
    public static MineToBubbleBrushConverter Instance { get; } = new();
    private static readonly IBrush Mine = new SolidColorBrush(Color.Parse("#FF9A45"));
    private static readonly IBrush Theirs = new SolidColorBrush(Color.Parse("#1E2028"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool mine && mine ? Mine : Theirs;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Текст в акцентном пузыре тёмный, в чужом — светлый.</summary>
public sealed class MineToForegroundConverter : IValueConverter
{
    public static MineToForegroundConverter Instance { get; } = new();
    private static readonly IBrush OnMine = new SolidColorBrush(Color.Parse("#1B1B1B"));
    private static readonly IBrush OnTheirs = new SolidColorBrush(Color.Parse("#F5F5F5"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool mine && mine ? OnMine : OnTheirs;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
