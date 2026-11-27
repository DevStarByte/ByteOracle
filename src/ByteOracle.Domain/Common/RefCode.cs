using System.Globalization;
using System.Text.RegularExpressions;

using ByteOracle.Domain.Objects;

namespace ByteOracle.Domain.Common;

/// <summary>
/// Human-readable case reference such as <c>DOS-2026-0042</c>: a kind prefix, the year of creation
/// and a per-prefix, per-year sequence number.
/// </summary>
public readonly partial record struct RefCode(string Prefix, int Year, int Sequence)
{
    public const string DossierPrefix = "DOS";
    public const string EntityPrefix = "ENT";
    public const string FilePrefix = "FIL";

    public static string PrefixFor(ObjectKind kind) => kind switch
    {
        ObjectKind.Dossier => DossierPrefix,
        ObjectKind.Entity => EntityPrefix,
        ObjectKind.File => FilePrefix,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}-{Year:D4}-{Sequence:D4}");

    public static bool TryParse(string? value, out RefCode code)
    {
        code = default;
        if (value is null)
        {
            return false;
        }

        var match = Pattern().Match(value);
        if (!match.Success)
        {
            return false;
        }

        code = new RefCode(
            match.Groups["p"].Value,
            int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture));
        return true;
    }

    [GeneratedRegex(@"^(?<p>[A-Z]{3})-(?<y>\d{4})-(?<n>\d{4,})$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
