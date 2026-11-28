using System.Globalization;
using System.Text.RegularExpressions;

namespace ByteOracle.Application.Records;

/// <summary>
/// A position in decimal degrees. Reads what people type into a coordinates field:
/// <c>54.31, 13.09</c>, <c>54.31 N, 13.09 E</c>, <c>54°18'36"N 13°5'24"E</c>, <c>-33.92 18.42</c>.
/// </summary>
public readonly partial record struct GeoPoint(double Latitude, double Longitude)
{
    public static bool TryParse(string? text, out GeoPoint point)
    {
        point = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.ToUpperInvariant().Replace(',', ' ').Replace(';', ' ');
        var axes = new List<(double Value, char Hemisphere)>();
        if (t.IndexOfAny(['\'', '"', '′', '″']) >= 0)
        {
            // Degrees, minutes, seconds: 54°18'36"N 13°5'24"E
            foreach (Match m in Dms().Matches(t))
            {
                var degrees = Value(m.Groups[1]) + (Value(m.Groups[2]) / 60) + (Value(m.Groups[3]) / 3600);
                var hemisphere = m.Groups[4].Value is { Length: 1 } h ? h[0] : ' ';
                axes.Add((hemisphere is 'S' or 'W' ? -degrees : degrees, hemisphere));
            }
        }
        else
        {
            foreach (Match m in Decimal().Matches(t))
            {
                var value = Value(m.Groups[1]);
                var hemisphere = m.Groups[2].Value is { Length: 1 } h ? h[0] : ' ';
                axes.Add((hemisphere is 'S' or 'W' ? -Math.Abs(value) : value, hemisphere));
            }
        }

        if (axes.Count != 2)
        {
            return false;
        }

        // A hemisphere letter decides the axis; without letters the order is latitude, longitude.
        var (lat, lon) = axes[0].Hemisphere is 'E' or 'W' || axes[1].Hemisphere is 'N' or 'S' ? (axes[1].Value, axes[0].Value) : (axes[0].Value, axes[1].Value);
        if (lat is < -90 or > 90 || lon is < -180 or > 180)
        {
            return false;
        }

        point = new GeoPoint(lat, lon);
        return true;
    }

    /// <summary>"54.3100 N, 13.0900 E".</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Math.Abs(Latitude):0.0000} {(Latitude >= 0 ? 'N' : 'S')}, {Math.Abs(Longitude):0.0000} {(Longitude >= 0 ? 'E' : 'W')}");

    private static double Value(Group group) =>
        group.Success && group.Value.Length > 0 ? double.Parse(group.Value, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?)\s*°?\s*([NSEW])?")]
    private static partial Regex Decimal();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*°\s*(?:(\d+(?:\.\d+)?)\s*['′]\s*)?(?:(\d+(?:\.\d+)?)\s*[""″]\s*)?([NSEW])?")]
    private static partial Regex Dms();
}
