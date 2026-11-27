using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;

namespace ByteOracle.Desktop.Localization;

/// <summary>XAML: <c>Text="{l:Tr Nav.Dashboard}"</c>. Updates live when the language changes.</summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    /// <summary>Renders the text in upper case (Avalonia has no CSS-style text-transform).</summary>
    public bool Upper { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]")
        {
            Source = Loc.Instance,
            Mode = BindingMode.OneWay,
            Converter = Upper ? UpperCaseConverter.Instance : null,
        };
}

/// <summary>Culture-aware upper-casing for overline labels.</summary>
public sealed class UpperCaseConverter : IValueConverter
{
    public static UpperCaseConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value as string)?.ToUpper(Loc.Instance.Culture);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
