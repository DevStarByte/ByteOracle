using System.Globalization;
using System.Text.RegularExpressions;
using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Timeline;
using ByteOracle.Domain.Timeline;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed partial class TimelineService(IVaultDatabase database, IClock clock) : ITimelineService
{
    public async Task<IReadOnlyList<TimelineEntry>> ListAsync(TimelineQuery query, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var events = await context.TimelineEvents.AsNoTracking().Include(e => e.Records)
            .Where(e => query.RecordId == null || e.PlaceId == query.RecordId || e.Records.Any(r => r.RecordId == query.RecordId))
            .ToListAsync(cancellationToken);

        var derived = query.IncludeProfileDates ? await ProfileDatesAsync(context, query.RecordId, cancellationToken) : [];

        var ids = events.SelectMany(e => e.Records.Select(r => r.RecordId).Append(e.PlaceId ?? Guid.Empty))
            .Concat(derived.SelectMany(d => d.RecordIds.Append(d.PlaceId ?? Guid.Empty)))
            .Where(id => id != Guid.Empty);
        var refs = await RelationshipService.LoadRefsAsync(context, ids, cancellationToken);

        var entries = events.Select(e => ToEntry(e, refs))
            .Concat(derived.Select(d => new TimelineEntry(
                null, TimelineSource.ProfileDate, d.Date, null, d.Approximate, d.Title, string.Empty, d.Place,
                d.PlaceId is { } p ? refs.GetValueOrDefault(p) : null,
                [.. d.RecordIds.Select(refs.GetValueOrDefault).OfType<RecordRef>()], d.FieldKey, d.FieldLabel)));

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var text = query.Text.Trim();
            var compare = CultureInfo.InvariantCulture.CompareInfo;
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            bool Has(string? s) => s is not null && compare.IndexOf(s, text, options) >= 0;
            entries = entries.Where(e => Has(e.Title) || Has(e.Notes) || Has(e.Place) || Has(e.FieldLabel) || e.Records.Any(r => Has(r.Title)));
        }

        return [.. entries.OrderBy(e => SortKey(e.Date, e.Time), StringComparer.Ordinal).ThenBy(e => e.Title, StringComparer.CurrentCulture)];
    }

    public async Task<TimelineEntry> CreateAsync(TimelineEventInput input, CancellationToken cancellationToken = default)
    {
        var (title, date, time) = Validate(input);
        await using var context = database.CreateContext();
        var now = clock.UtcNow;
        var e = new TimelineEvent(title, date) { CreatedAtUtc = now };
        await ApplyAsync(context, e, input, date, time, cancellationToken);
        context.TimelineEvents.Add(e);
        await context.SaveChangesAsync(cancellationToken);
        return await LoadAsync(context, e.Id, cancellationToken);
    }

    public async Task<TimelineEntry> UpdateAsync(Guid id, TimelineEventInput input, CancellationToken cancellationToken = default)
    {
        var (title, date, time) = Validate(input);
        await using var context = database.CreateContext();
        var e = await context.TimelineEvents.Include(x => x.Records).FirstOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        e.Title = title;
        await ApplyAsync(context, e, input, date, time, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return await LoadAsync(context, e.Id, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var e = await context.TimelineEvents.FirstOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        context.TimelineEvents.Remove(e);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Sorts partial dates at the start of their period and untimed entries before timed ones that day.</summary>
    internal static string SortKey(string date, string? time) =>
        PartialDate.TryParse(date, out var d)
            ? string.Create(CultureInfo.InvariantCulture, $"{d.Year:D4}-{d.Month ?? 0:D2}-{d.Day ?? 0:D2} {time ?? "     "}")
            : "9999";

    private static (string Title, string Date, string? Time) Validate(TimelineEventInput input)
    {
        var title = input.Title.Trim();
        if (title.Length is 0 or > 300)
        {
            throw new RecordValidationException("title", "Give the event a title (up to 300 characters).");
        }

        if (!PartialDate.TryParse(input.Date, out var date))
        {
            throw new RecordValidationException("date", "Enter a date such as 2026, 2026-11 or 14.11.2026.");
        }

        string? time = null;
        if (!string.IsNullOrWhiteSpace(input.Time))
        {
            var match = TimePattern().Match(input.Time.Trim());
            if (!match.Success || int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) > 23 || int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) > 59)
            {
                throw new RecordValidationException("time", "Enter the time as HH:mm, e.g. 22:41.");
            }

            time = string.Create(CultureInfo.InvariantCulture, $"{int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture):D2}:{match.Groups[2].Value}");
        }

        return (title, date.ToIso(), time);
    }

    private async Task ApplyAsync(ByteOracleDbContext context, TimelineEvent e, TimelineEventInput input, string date, string? time, CancellationToken cancellationToken)
    {
        var wanted = input.RecordIds.Distinct().ToList();
        var existing = await context.Objects.Where(o => wanted.Contains(o.Id)).Select(o => o.Id).ToListAsync(cancellationToken);
        e.Date = date;
        e.Time = time;
        e.IsApproximate = input.IsApproximate;
        e.Notes = input.Notes.Trim();
        e.Place = input.Place.Trim();
        e.PlaceId = input.PlaceId is { } place && await context.Entities.AnyAsync(x => x.Id == place, cancellationToken) ? place : null;
        if (e.PlaceId is { } linked)
        {
            e.Place = (await context.Objects.FirstAsync(o => o.Id == linked, cancellationToken)).Title;
        }

        e.UpdatedAtUtc = clock.UtcNow;
        e.Records.RemoveAll(r => !existing.Contains(r.RecordId));
        foreach (var id in existing.Where(id => e.Records.All(r => r.RecordId != id)))
        {
            e.Records.Add(new TimelineEventRecord(e.Id, id));
        }
    }

    private static async Task<TimelineEntry> LoadAsync(ByteOracleDbContext context, Guid id, CancellationToken cancellationToken)
    {
        var e = await context.TimelineEvents.AsNoTracking().Include(x => x.Records).FirstAsync(x => x.Id == id, cancellationToken);
        var refs = await RelationshipService.LoadRefsAsync(context, e.Records.Select(r => r.RecordId).Append(e.PlaceId ?? Guid.Empty), cancellationToken);
        return ToEntry(e, refs);
    }

    private static TimelineEntry ToEntry(TimelineEvent e, Dictionary<Guid, RecordRef> refs) => new(
        e.Id, TimelineSource.Event, e.Date, e.Time, e.IsApproximate, e.Title, e.Notes, e.Place,
        e.PlaceId is { } p ? refs.GetValueOrDefault(p) : null,
        [.. e.Records.Select(r => refs.GetValueOrDefault(r.RecordId)).OfType<RecordRef>().OrderBy(r => r.Title, StringComparer.CurrentCulture)]);

    /// <summary>Date fields on profiles become timeline entries (with "last seen" taking its place from the matching field).</summary>
    private static async Task<List<DerivedDate>> ProfileDatesAsync(ByteOracleDbContext context, Guid? recordId, CancellationToken cancellationToken)
    {
        var entities = await context.Entities.AsNoTracking().Include(e => e.EntityType)
            .Where(e => e.ArchivedAtUtc == null && (recordId == null || e.Id == recordId))
            .ToListAsync(cancellationToken);
        var result = new List<DerivedDate>();
        foreach (var entity in entities)
        {
            var values = EntityFields.Read(entity.FieldsJson);
            foreach (var field in EntityFields.SectionsOf(entity.EntityType!).SelectMany(s => s.Fields).Where(f => f.Kind == FieldKind.Date))
            {
                foreach (var value in values.GetValueOrDefault(field.Key) ?? [])
                {
                    if (!PartialDate.TryParse(value.T, out _))
                    {
                        continue;
                    }

                    var (place, placeId) = field.Key == FieldCatalog.LastSeenDate && values.GetValueOrDefault(FieldCatalog.LastSeen) is [{ } seen, ..]
                        ? (seen.T, seen.Id)
                        : (string.Empty, (Guid?)null);
                    result.Add(new DerivedDate(value.T, value.A, entity.Title, place, placeId, [entity.Id], field.Key, field.Label));
                }
            }
        }

        return result;
    }

    [GeneratedRegex(@"^(\d{1,2})[:.](\d{2})$")]
    private static partial Regex TimePattern();

    private sealed record DerivedDate(string Date, bool Approximate, string Title, string Place, Guid? PlaceId, IReadOnlyList<Guid> RecordIds, string FieldKey, string? FieldLabel);
}
