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


/// <summary>Фильтр выбран (значение == ConverterParameter) → 1.0, иначе — приглушённый 0.45.</summary>
public sealed class FilterOpacityConverter : IValueConverter
{
    public static FilterOpacityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var current = value as string ?? string.Empty;
        var target = parameter as string ?? string.Empty;
        return string.Equals(current, target, StringComparison.OrdinalIgnoreCase) ? 1.0 : 0.45;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>«Установлена» → зелёный; нет → серый «скачается».</summary>
public sealed class InstalledBadgeBrushConverter : IValueConverter
{
    public static InstalledBadgeBrushConverter Instance { get; } = new();
    private static readonly IBrush Installed = new SolidColorBrush(Color.Parse("#3DD68C"));
    private static readonly IBrush Pending = new SolidColorBrush(Color.Parse("#9B9DA8"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? Installed : Pending;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Открытое достижение — яркое, закрытое — приглушённое.</summary>
public sealed class UnlockedToOpacityConverter : IValueConverter
{
    public static UnlockedToOpacityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool unlocked && unlocked ? 1.0 : 0.38;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
