using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ByteOracle.Desktop.Converters;

/// <summary>Colors one segment of the 4-part password strength meter.</summary>
public sealed class StrengthSegmentConverter : IValueConverter
{
    private static readonly IBrush Off = new SolidColorBrush(Color.Parse("#232B36"));
    private static readonly IBrush[] Levels =
    [
        Off,
        new SolidColorBrush(Color.Parse("#E5484D")),
        new SolidColorBrush(Color.Parse("#D4A35F")),
        new SolidColorBrush(Color.Parse("#3FB8D4")),
        new SolidColorBrush(Color.Parse("#4FB87A")),
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var level = value is int i ? i : 0;
        var segment = int.Parse(parameter as string ?? "1", CultureInfo.InvariantCulture);
        return level >= segment ? Levels[Math.Clamp(level, 0, 4)] : Off;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a boolean "is error" flag to the danger or success brush.</summary>
public sealed class MessageBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new SolidColorBrush(Color.Parse(value is true ? "#E5484D" : "#4FB87A"));

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
