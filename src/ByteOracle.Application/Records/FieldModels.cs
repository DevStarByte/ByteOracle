using System.Globalization;

namespace ByteOracle.Application.Records;

/// <summary>How a profile field is entered, shown and validated.</summary>
public enum FieldKind
{
    Text,
    MultilineText,

    /// <summary>A date that may be partial (<c>1971</c>, <c>1971-03</c>) and approximate. See <see cref="PartialDate"/>.</summary>
    Date,
    Phone,
    Email,

    /// <summary>Online handle or profile, e.g. <c>@hale_v</c>.</summary>
    Handle,
    Url,

    /// <summary>Free-text address that can also point to a location record.</summary>
    Address,

    /// <summary>Free text that can point to another record (e.g. an employer).</summary>
    Link,

    /// <summary>A number, stored in invariant form (<c>1.85</c>).</summary>
    Number,
}

/// <summary>
/// One field on a profile. <see cref="LinkTypes"/> lists the entity type keys a value may point to;
/// when <see cref="Relationship"/> is set, pointing to a record also creates that connection.
/// </summary>
public sealed record FieldDefinition(
    string Key,
    FieldKind Kind,
    bool Multiple = false,
    bool HasLabel = false,
    IReadOnlyList<string>? LinkTypes = null,
    string? Relationship = null,
    string? Label = null)
{
    /// <summary>In <see cref="LinkTypes"/>: a value may point to an entity of any type.</summary>
    public const string AnyType = "*";

    public bool CanLink => LinkTypes is { Count: > 0 };

    /// <summary>Defined by the user (shown with <see cref="Label"/> as typed, not translated).</summary>
    public bool IsCustom => Label is not null;

    public bool AcceptsLinkTo(string typeKey) => LinkTypes is { } types && (types.Contains(AnyType) || types.Contains(typeKey));
}

/// <summary>A user-defined field as stored in an entity type's schema.</summary>
public sealed record CustomField(string Key, string Label, FieldKind Kind, bool Multiple = false)
{
    /// <summary>Kinds offered for custom fields.</summary>
    public static IReadOnlyList<FieldKind> Kinds { get; } =
        [FieldKind.Text, FieldKind.MultilineText, FieldKind.Number, FieldKind.Date, FieldKind.Phone, FieldKind.Email, FieldKind.Url, FieldKind.Link];

    public FieldDefinition ToDefinition() => new(
        Key, Kind, Multiple, HasLabel: false,
        LinkTypes: Kind == FieldKind.Link ? [FieldDefinition.AnyType] : null,
        Label: Label);
}

/// <summary>A titled group of fields. <see cref="Column"/> (0 or 1) places it in the two-column fact sheet.</summary>
public sealed record FieldSection(string Key, int Column, IReadOnlyList<FieldDefinition> Fields);

/// <summary>
/// One value of a field. <paramref name="Label"/> qualifies it ("mobile", "passport");
/// <paramref name="LinkedId"/> points to another record; for links, <paramref name="Text"/> is that record's title.
/// </summary>
public sealed record FieldValue(string Text, string? Label = null, bool Approximate = false, Guid? LinkedId = null);

/// <summary>Built-in profile fields per entity type (custom fields follow in Phase 4).</summary>
public static class FieldCatalog
{
    public const string FullName = "full_name";
    public const string Aliases = "aliases";
    public const string BirthDate = "birth_date";
    public const string BirthPlace = "birth_place";
    public const string Nationality = "nationality";
    public const string Gender = "gender";
    public const string DeathDate = "death_date";
    public const string Residence = "residence";
    public const string LastSeen = "last_seen";
    public const string LastSeenDate = "last_seen_date";
    public const string Phone = "phone";
    public const string Email = "email";
    public const string Handle = "handle";
    public const string Occupation = "occupation";
    public const string Employer = "employer";
    public const string Description = "description";
    public const string IdDocument = "id_document";
    public const string Registration = "registration";
    public const string Founded = "founded";
    public const string Headquarters = "headquarters";
    public const string Website = "website";
    public const string Address = "address";
    public const string Coordinates = "coordinates";
    public const string StartDate = "start_date";
    public const string EndDate = "end_date";
    public const string Spouse = "spouse";
    public const string Parents = "parents";

    /// <summary>Relationship type created by residence links ("lives in" / "residence of").</summary>
    public const string LivesIn = "lives_in";

    private static readonly string[] Places = ["location"];
    private static readonly string[] People = ["person"];
    private static readonly string[] Employers = ["company", "organization", "group"];

    private static readonly IReadOnlyList<FieldSection> Person =
    [
        new("identity", 0,
        [
            new(FullName, FieldKind.Text),
            new(Aliases, FieldKind.Text, Multiple: true),
            new(BirthDate, FieldKind.Date),
            new(BirthPlace, FieldKind.Link, LinkTypes: Places),
            new(Nationality, FieldKind.Text, Multiple: true),
            new(Gender, FieldKind.Text),
            new(DeathDate, FieldKind.Date),
        ]),
        new("whereabouts", 1,
        [
            new(Residence, FieldKind.Address, LinkTypes: Places, Relationship: LivesIn),
            new(LastSeen, FieldKind.Link, LinkTypes: Places),
            new(LastSeenDate, FieldKind.Date),
        ]),
        new("contact", 1,
        [
            new(Phone, FieldKind.Phone, Multiple: true, HasLabel: true),
            new(Email, FieldKind.Email, Multiple: true, HasLabel: true),
            new(Handle, FieldKind.Handle, Multiple: true, HasLabel: true),
        ]),
        new("family", 0,
        [
            new(Spouse, FieldKind.Link, LinkTypes: People, Relationship: "married_to"),
            new(Parents, FieldKind.Link, Multiple: true, LinkTypes: People, Relationship: "child_of"),
        ]),
        new("work", 0,
        [
            new(Occupation, FieldKind.Text),
            new(Employer, FieldKind.Link, LinkTypes: Employers, Relationship: "works_for"),
        ]),
        new("documents", 0,
        [
            new(IdDocument, FieldKind.Text, Multiple: true, HasLabel: true),
        ]),
        new("description", 1,
        [
            new(Description, FieldKind.MultilineText),
        ]),
    ];

    private static readonly IReadOnlyList<FieldSection> Company =
    [
        new("registry", 0,
        [
            new(Registration, FieldKind.Text, Multiple: true, HasLabel: true),
            new(Founded, FieldKind.Date),
        ]),
        new("contact", 1,
        [
            new(Headquarters, FieldKind.Address, LinkTypes: Places, Relationship: "located_at"),
            new(Website, FieldKind.Url, Multiple: true),
            new(Phone, FieldKind.Phone, Multiple: true, HasLabel: true),
            new(Email, FieldKind.Email, Multiple: true, HasLabel: true),
        ]),
    ];

    private static readonly IReadOnlyList<FieldSection> Organization =
    [
        new("registry", 0,
        [
            new(Founded, FieldKind.Date),
        ]),
        new("contact", 1,
        [
            new(Headquarters, FieldKind.Address, LinkTypes: Places, Relationship: "located_at"),
            new(Website, FieldKind.Url, Multiple: true),
            new(Email, FieldKind.Email, Multiple: true, HasLabel: true),
        ]),
    ];

    private static readonly IReadOnlyList<FieldSection> Location =
    [
        new("place", 0,
        [
            new(Address, FieldKind.Address),
            new(Coordinates, FieldKind.Text),
        ]),
    ];

    private static readonly IReadOnlyList<FieldSection> Group =
    [
        new("registry", 0,
        [
            new(Founded, FieldKind.Date),
        ]),
    ];

    private static readonly IReadOnlyList<FieldSection> Project =
    [
        new("period", 0,
        [
            new(StartDate, FieldKind.Date),
            new(EndDate, FieldKind.Date),
        ]),
    ];

    /// <summary>Section key holding a type's custom fields.</summary>
    public const string CustomSection = "custom";

    /// <summary>Built-in sections of the type plus a section with its custom fields (if any).</summary>
    public static IReadOnlyList<FieldSection> Sections(string? typeKey, IReadOnlyList<CustomField>? custom)
    {
        var builtIn = For(typeKey);
        if (custom is not { Count: > 0 })
        {
            return builtIn;
        }

        var column = builtIn.Count(s => s.Column == 0) <= builtIn.Count(s => s.Column == 1) ? 0 : 1;
        return [.. builtIn, new FieldSection(CustomSection, column, [.. custom.Select(c => c.ToDefinition())])];
    }

    public static FieldDefinition? Find(IReadOnlyList<FieldSection> sections, string fieldKey) =>
        sections.SelectMany(s => s.Fields).FirstOrDefault(f => f.Key == fieldKey);

    /// <summary>The field sections for an entity type key; empty for types without built-in fields.</summary>
    public static IReadOnlyList<FieldSection> For(string? typeKey) => typeKey switch
    {
        "person" => Person,
        "company" => Company,
        "organization" => Organization,
        "location" => Location,
        "group" => Group,
        "project" => Project,
        _ => [],
    };

    public static FieldDefinition? Find(string? typeKey, string fieldKey) =>
        For(typeKey).SelectMany(s => s.Fields).FirstOrDefault(f => f.Key == fieldKey);
}

/// <summary>
/// A date that may be known only to the year or month, as people record them in investigations:
/// <c>1971</c>, <c>1971-03</c> or <c>1971-03-02</c>. Also accepts <c>02.03.1971</c> and <c>03.1971</c>.
/// </summary>
public readonly record struct PartialDate(int Year, int? Month = null, int? Day = null)
{
    public static bool TryParse(string? text, out PartialDate date)
    {
        date = default;
        var s = text?.Trim() ?? string.Empty;
        if (s.Length == 0)
        {
            return false;
        }

        string[] iso = ["yyyy-MM-dd", "yyyy-M-d"];
        string[] dotted = ["d.M.yyyy", "dd.MM.yyyy", "d/M/yyyy"];
        if (DateTime.TryParseExact(s, [.. iso, .. dotted], CultureInfo.InvariantCulture, DateTimeStyles.None, out var full))
        {
            date = new PartialDate(full.Year, full.Month, full.Day);
            return Valid(date);
        }

        if (DateTime.TryParseExact(s, ["yyyy-MM", "yyyy-M", "MM.yyyy", "M.yyyy", "M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            date = new PartialDate(month.Year, month.Month);
            return Valid(date);
        }

        if (s.Length == 4 && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            date = new PartialDate(year);
            return Valid(date);
        }

        return false;
    }

    /// <summary>Canonical stored form: <c>yyyy</c>, <c>yyyy-MM</c> or <c>yyyy-MM-dd</c>.</summary>
    public string ToIso() => Day is { } d
        ? string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{Month:D2}-{d:D2}")
        : Month is { } m ? string.Create(CultureInfo.InvariantCulture, $"{Year:D4}-{m:D2}") : Year.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>Readable form in <paramref name="culture"/>: "2 March 1971", "March 1971" or "1971".</summary>
    public string Format(CultureInfo culture) => Day is { } d
        ? new DateTime(Year, Month!.Value, d).ToString(culture.TwoLetterISOLanguageName == "de" ? "d. MMMM yyyy" : "d MMMM yyyy", culture)
        : Month is { } m ? new DateTime(Year, m, 1).ToString("MMMM yyyy", culture) : Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>Completed years on <paramref name="on"/>; with only a year or month known, the lower bound.</summary>
    public int AgeOn(DateOnly on)
    {
        var age = on.Year - Year;
        var month = Month ?? 12;
        var day = Day ?? DateTime.DaysInMonth(Year, month);
        if (on.Month < month || (on.Month == month && on.Day < day))
        {
            age--;
        }

        return Math.Max(0, age);
    }

    private static bool Valid(PartialDate date) => date.Year is >= 1 and <= 9999;
}
