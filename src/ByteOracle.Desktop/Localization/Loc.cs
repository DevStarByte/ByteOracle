using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace ByteOracle.Desktop.Localization;

/// <summary>
/// Runtime-switchable string table. XAML binds to the indexer (<c>Loc.Instance[Key]</c>); changing
/// <see cref="Culture"/> raises a change notification for every key so the UI re-renders in place.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static readonly IReadOnlyList<CultureInfo> SupportedCultures =
        [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de")];

    private static readonly ResourceManager Resources = new("ByteOracle.Desktop.Localization.Strings", typeof(Loc).Assembly);

    private CultureInfo _culture = CultureInfo.GetCultureInfo("en");

    private Loc()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? CultureChanged;

    public static Loc Instance { get; } = new();

    public CultureInfo Culture
    {
        get => _culture;
        set
        {
            if (Equals(_culture, value))
            {
                return;
            }

            _culture = value;
            CultureInfo.CurrentUICulture = value;
            CultureInfo.CurrentCulture = value;
            CultureInfo.DefaultThreadCurrentCulture = value;
            CultureInfo.DefaultThreadCurrentUICulture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
            CultureChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Returns the localized string, or <c>[key]</c> so missing entries are visible during development.</summary>
    public string this[string key] => Resources.GetString(key, _culture) ?? $"[{key}]";

    public static string Get(string key) => Instance[key];

    public static string Format(string key, params object?[] args) =>
        string.Format(Instance._culture, Instance[key], args);

    /// <summary>Picks the closest supported culture for a stored or OS language code.</summary>
    public static CultureInfo Resolve(string? languageCode)
    {
        var code = string.IsNullOrWhiteSpace(languageCode) ? CultureInfo.InstalledUICulture.TwoLetterISOLanguageName : languageCode;
        return SupportedCultures.FirstOrDefault(c => c.TwoLetterISOLanguageName.Equals(code[..Math.Min(2, code.Length)], StringComparison.OrdinalIgnoreCase))
               ?? SupportedCultures[0];
    }
}
