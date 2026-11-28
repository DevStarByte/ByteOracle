using System.Globalization;
using System.Text;
using ByteOracle.Application.Records;
using ByteOracle.Desktop.Localization;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>Readable lines built from profile fields, for the header of a person's profile.</summary>
public static class ProfileSummary
{
    /// <summary>"Also known as “the broker”, V. Hale", or null.</summary>
    public static string? Aliases(ProfileFieldsViewModel fields)
    {
        var aliases = fields.Values(FieldCatalog.Aliases).Select(v => v.Text.Trim()).ToList();
        return aliases.Count == 0 ? null : Loc.Format("Profile.Aka", string.Join(", ", aliases));
    }

    /// <summary>"55, born 2 March 1971 in Gdańsk. Lives in Vellmar. Married to Anna Hale." Parts that are unknown are left out.</summary>
    public static string? Life(ProfileFieldsViewModel fields, DateOnly today)
    {
        var sentences = new List<string>();
        var birth = Date(fields.First(FieldCatalog.BirthDate));
        var death = Date(fields.First(FieldCatalog.DeathDate));
        var place = fields.First(FieldCatalog.BirthPlace)?.Text.Trim();

        if (birth is { } b)
        {
            var on = death is { } d ? new DateOnly(d.Date.Year, d.Date.Month ?? 12, d.Date.Day ?? DateTime.DaysInMonth(d.Date.Year, d.Date.Month ?? 12)) : today;
            var ageValue = b.Date.AgeOn(on);
            var age = b.Approximate || b.Date.Day is null ? Loc.Format("Profile.AboutAge", ageValue) : ageValue.ToString(CultureInfo.CurrentCulture);
            sentences.Add(string.IsNullOrEmpty(place)
                ? Loc.Format("Profile.BornAge", age, b.Text)
                : Loc.Format("Profile.BornAgePlace", age, b.Text, place));
        }
        else if (!string.IsNullOrEmpty(place))
        {
            sentences.Add(Loc.Format("Profile.BornPlace", place));
        }

        if (death is { } died)
        {
            sentences.Add(Loc.Format("Profile.Died", died.Text));
        }

        if (fields.First(FieldCatalog.Residence) is { } home)
        {
            sentences.Add(Loc.Format(home.IsLinked ? "Profile.LivesIn" : "Profile.LivesAt", home.Text.Trim()));
        }

        if (fields.First(FieldCatalog.Spouse)?.Text.Trim() is { Length: > 0 } spouse)
        {
            sentences.Add(Loc.Format("Profile.MarriedTo", spouse));
        }

        return sentences.Count == 0 ? null : string.Join(' ', sentences);
    }

    /// <summary>The occupation alone, "Occupation at", or "Works for" (the employer is shown as a link after it).</summary>
    public static string? WorkPrefix(ProfileFieldsViewModel fields)
    {
        var occupation = fields.First(FieldCatalog.Occupation)?.Text.Trim();
        var employer = fields.First(FieldCatalog.Employer);
        return (occupation, employer) switch
        {
            ({ Length: > 0 }, null) => occupation,
            ({ Length: > 0 }, _) => Loc.Format("Profile.WorksAt", occupation),
            (_, not null) => Loc.Get("Profile.WorksFor"),
            _ => null,
        };
    }

    /// <summary>
    /// Two 44-character lines in the style of a passport's machine-readable zone, generated from the
    /// profile (name, nationality, date of birth, sex, reference number) with real check digits.
    /// Decorative: it identifies the record, not a real document.
    /// </summary>
    public static (string Line1, string Line2)? IdentityStrip(ProfileFieldsViewModel fields, string title, string refCode)
    {
        var name = fields.First(FieldCatalog.FullName)?.Text.Trim() is { Length: > 0 } full ? full : title.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var surname = Mrz(parts[^1]);
        var given = Mrz(string.Join(' ', parts[..^1]));
        var nation = Nationality(fields.First(FieldCatalog.Nationality)?.Text);
        var line1 = Pad($"P<{nation}{surname}<<{given}");

        var number = Pad(new string(refCode.Where(char.IsAsciiLetterOrDigit).ToArray()), 9);
        var dob = Date(fields.First(FieldCatalog.BirthDate)) is { Date: var d }
            ? string.Create(CultureInfo.InvariantCulture, $"{d.Year % 100:D2}{d.Month ?? 0:D2}{d.Day ?? 0:D2}").Replace("00", "<<", StringComparison.Ordinal)
            : "<<<<<<";
        var sex = Sex(fields.First(FieldCatalog.Gender)?.Text);
        const string expiry = "<<<<<<";
        var personal = new string('<', 14);
        var composite = $"{number}{Check(number)}{dob}{Check(dob)}{expiry}{Check(expiry)}{personal}{Check(personal)}";
        var line2 = $"{number}{Check(number)}{nation}{dob}{Check(dob)}{sex}{expiry}{Check(expiry)}{personal}{Check(personal)}{Check(composite)}";
        return (line1, line2);
    }

    private static (PartialDate Date, string Text, bool Approximate)? Date(FieldValueViewModel? value)
    {
        if (value is null || !PartialDate.TryParse(value.Text, out var date))
        {
            return null;
        }

        var text = date.Format(Loc.Instance.Culture);
        return (date, value.Approximate ? Loc.Format("Profile.Around", text) : text, value.Approximate);
    }

    private static string Nationality(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 3 && text.All(char.IsAsciiLetter))
        {
            return text.ToUpperInvariant();
        }

        if (text.Length == 2 && text.All(char.IsAsciiLetter))
        {
            try
            {
                return new RegionInfo(text).ThreeLetterISORegionName;
            }
            catch (ArgumentException)
            {
                return "XXX";
            }
        }

        if (Demonyms.TryGetValue(text, out var known))
        {
            return known;
        }

        if (text.Length >= 4)
        {
            // "Poland", "Polish", "Polen", "German", "Deutsch": match the first letters of a region's name.
            var stem = text[..4];
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            {
                RegionInfo region;
                try
                {
                    region = new RegionInfo(culture.Name);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                if (region.EnglishName.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                    || region.NativeName.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                    || region.DisplayName.StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                {
                    return region.ThreeLetterISORegionName;
                }
            }
        }

        return "XXX"; // the code passports use for "unspecified"
    }

    /// <summary>Nationality adjectives (English and German) that do not start like the country's name.</summary>
    private static readonly Dictionary<string, string> Demonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Polish"] = "POL", ["polnisch"] = "POL", ["German"] = "DEU", ["deutsch"] = "DEU", ["French"] = "FRA", ["französisch"] = "FRA",
        ["British"] = "GBR", ["English"] = "GBR", ["britisch"] = "GBR", ["American"] = "USA", ["amerikanisch"] = "USA",
        ["Dutch"] = "NLD", ["niederländisch"] = "NLD", ["Swiss"] = "CHE", ["schweizerisch"] = "CHE", ["Austrian"] = "AUT", ["österreichisch"] = "AUT",
        ["Italian"] = "ITA", ["italienisch"] = "ITA", ["Spanish"] = "ESP", ["spanisch"] = "ESP", ["Russian"] = "RUS", ["russisch"] = "RUS",
        ["Ukrainian"] = "UKR", ["ukrainisch"] = "UKR", ["Turkish"] = "TUR", ["türkisch"] = "TUR", ["Swedish"] = "SWE", ["schwedisch"] = "SWE",
        ["Danish"] = "DNK", ["dänisch"] = "DNK", ["Norwegian"] = "NOR", ["norwegisch"] = "NOR", ["Finnish"] = "FIN", ["finnisch"] = "FIN",
        ["Czech"] = "CZE", ["tschechisch"] = "CZE", ["Greek"] = "GRC", ["griechisch"] = "GRC", ["Chinese"] = "CHN", ["chinesisch"] = "CHN",
        ["Japanese"] = "JPN", ["japanisch"] = "JPN", ["Belgian"] = "BEL", ["belgisch"] = "BEL", ["Portuguese"] = "PRT", ["portugiesisch"] = "PRT",
        ["Irish"] = "IRL", ["irisch"] = "IRL", ["Hungarian"] = "HUN", ["ungarisch"] = "HUN", ["Romanian"] = "ROU", ["rumänisch"] = "ROU",
        ["Serbian"] = "SRB", ["serbisch"] = "SRB", ["Croatian"] = "HRV", ["kroatisch"] = "HRV", ["Lithuanian"] = "LTU", ["litauisch"] = "LTU",
        ["Latvian"] = "LVA", ["lettisch"] = "LVA", ["Estonian"] = "EST", ["estnisch"] = "EST", ["Slovak"] = "SVK", ["slowakisch"] = "SVK",
    };

    private static char Sex(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "M" or "MALE" or "MAN" or "MÄNNLICH" => 'M',
        "F" or "W" or "FEMALE" or "WOMAN" or "WEIBLICH" => 'F',
        _ => '<',
    };

    /// <summary>Upper-case A–Z only: diacritics removed (ß → SS), separators become &lt;.</summary>
    private static string Mrz(string text)
    {
        var b = new StringBuilder();
        foreach (var c in text.Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetter(c))
            {
                b.Append(char.ToUpperInvariant(c));
            }
            else if (c is ' ' or '-' or '\'')
            {
                b.Append('<');
            }
        }

        return b.ToString();
    }

    private static string Pad(string text, int length = 44) => text.Length >= length ? text[..length] : text.PadRight(length, '<');

    /// <summary>ICAO 9303 check digit (weights 7, 3, 1).</summary>
    private static char Check(string text)
    {
        int[] weights = [7, 3, 1];
        var sum = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var value = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'Z' => c - 'A' + 10,
                _ => 0,
            };
            sum += value * weights[i % 3];
        }

        return (char)('0' + (sum % 10));
    }
}
