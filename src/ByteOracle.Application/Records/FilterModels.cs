using System.Globalization;
using ByteOracle.Domain.Common;

namespace ByteOracle.Application.Records;

/// <summary>How a field condition compares.</summary>
public enum FieldOperator
{
    Contains,
    Is,

    /// <summary>Dates: earlier than. Numbers: less than. Text: sorts before.</summary>
    Before,

    /// <summary>Dates: later than. Numbers: greater than. Text: sorts after.</summary>
    After,
    IsEmpty,
    IsNotEmpty,
}

/// <summary>One condition on a profile field, e.g. residence contains "Vellmar" or date of birth before 1980.</summary>
public sealed record FieldCondition(string FieldKey, FieldOperator Operator, string Value = "")
{
    public bool NeedsValue => Operator is not (FieldOperator.IsEmpty or FieldOperator.IsNotEmpty);

    /// <summary>True when the values of the field satisfy the condition.</summary>
    public bool Matches(IReadOnlyList<FieldValue>? values)
    {
        var present = values?.Where(v => v.Text.Trim().Length > 0).ToList() ?? [];
        return Operator switch
        {
            FieldOperator.IsEmpty => present.Count == 0,
            FieldOperator.IsNotEmpty => present.Count > 0,
            FieldOperator.Contains => present.Any(v => Compare.IndexOf(v.Text, Value.Trim(), Options) >= 0 || (v.Label is { } l && Compare.IndexOf(l, Value.Trim(), Options) >= 0)),
            FieldOperator.Is => present.Any(v => Compare.Compare(v.Text.Trim(), Value.Trim(), Options) == 0),
            FieldOperator.Before => present.Any(v => Order(v.Text, Value) < 0),
            FieldOperator.After => present.Any(v => Order(v.Text, Value) > 0),
            _ => false,
        };
    }

    private static CompareInfo Compare => CultureInfo.InvariantCulture.CompareInfo;

    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Dates by calendar order (partial dates compare by their start), numbers by value, otherwise text order.</summary>
    private static int Order(string value, string target)
    {
        if (PartialDate.TryParse(value, out var a) && PartialDate.TryParse(target, out var b))
        {
            return (a.Year, a.Month ?? 1, a.Day ?? 1).CompareTo((b.Year, b.Month ?? 1, b.Day ?? 1));
        }

        if (TryNumber(value, out var x) && TryNumber(target, out var y))
        {
            return x.CompareTo(y);
        }

        return Compare.Compare(value.Trim(), target.Trim(), Options);
    }

    private static bool TryNumber(string text, out decimal number) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out number);
}

/// <summary>Everything the entity list can be filtered by; saved as a named view.</summary>
public sealed record EntityFilter(
    Guid? TypeId = null,
    string? Text = null,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<Sensitivity>? Sensitivities = null,
    bool? HasPhoto = null,
    IReadOnlyList<FieldCondition>? Conditions = null,
    bool IncludeArchived = false)
{
    public int Count => (Tags?.Count ?? 0) + (Sensitivities?.Count ?? 0) + (HasPhoto is null ? 0 : 1) + (Conditions?.Count ?? 0);

    public EntityQuery ToQuery() => new(Text, TypeId, null, IncludeArchived, Tags, Sensitivities, HasPhoto, Conditions);
}

/// <summary>A filter saved under a name (stored inside the vault).</summary>
public sealed record SavedEntityView(Guid Id, string Name, EntityFilter Filter);
