using Avalonia.Media;
using ByteOracle.Application.Relationships;
using ByteOracle.Desktop.Localization;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;

namespace ByteOracle.Desktop.ViewModels.Records;

/// <summary>Non-generic view of a <see cref="Choice{T}"/> for XAML item templates.</summary>
public interface IChoice
{
    string Label { get; }

    IBrush Brush { get; }
}

/// <summary>A choosable enum value with its localized label and signal color.</summary>
public sealed record Choice<T>(T Value, string Label, IBrush Brush) : IChoice;

/// <summary>Localized labels and colors for record enums, shared by lists and detail views.</summary>
public static class RecordLabels
{
    private static readonly IBrush Signal = new SolidColorBrush(Color.Parse("#00E5FF"));
    private static readonly IBrush Trace = new SolidColorBrush(Color.Parse("#1677FF"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush Alert = new SolidColorBrush(Color.Parse("#FF3B55"));
    private static readonly IBrush Slate = new SolidColorBrush(Color.Parse("#5F6F82"));

    public static IBrush StatusBrush(DossierStatus status) => status switch
    {
        DossierStatus.Open => Signal,
        DossierStatus.Active => Trace,
        DossierStatus.Dormant => Amber,
        _ => Slate,
    };

    public static IBrush SensitivityBrush(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Restricted => Alert,
        Sensitivity.Confidential => Amber,
        Sensitivity.Internal => Trace,
        _ => Slate,
    };

    public static string Status(DossierStatus status) => Loc.Get($"Status.{status}");

    public static string SensitivityLabel(Sensitivity sensitivity) => Loc.Get($"Sensitivity.{sensitivity}");

    public static IReadOnlyList<Choice<DossierStatus>> Statuses() =>
        Enum.GetValues<DossierStatus>().Select(s => new Choice<DossierStatus>(s, Status(s), StatusBrush(s))).ToList();

    public static IReadOnlyList<Choice<Sensitivity>> Sensitivities() =>
        Enum.GetValues<Sensitivity>().Select(s => new Choice<Sensitivity>(s, SensitivityLabel(s), SensitivityBrush(s))).ToList();

    public static string EntityType(string key, string fallback)
    {
        var label = Loc.Instance[$"EntityType.{key}"];
        return label.StartsWith('[') ? fallback : label;
    }

    /// <summary>
    /// How a relationship reads from its source (<paramref name="inverse"/> false) or target. Built-in
    /// types are translated; custom types show what the user typed.
    /// </summary>
    public static string Relationship(RelationshipTypeInfo type, bool inverse = false)
    {
        var useInverse = inverse && type.IsDirected;
        if (type.IsBuiltIn)
        {
            var label = Loc.Instance[useInverse ? $"RelType.{type.Key}.Inverse" : $"RelType.{type.Key}"];
            if (!label.StartsWith('['))
            {
                return label;
            }
        }

        return useInverse ? type.InverseLabel : type.Label;
    }

    /// <summary>"just now", "5 min ago", "yesterday", or a date.</summary>
    public static string Relative(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        return span.TotalMinutes switch
        {
            < 1 => Loc.Get("Time.JustNow"),
            < 60 => Loc.Format("Time.MinutesAgo", (int)span.TotalMinutes),
            < 60 * 24 => Loc.Format("Time.HoursAgo", (int)span.TotalHours),
            < 60 * 48 => Loc.Get("Time.Yesterday"),
            _ => utc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
