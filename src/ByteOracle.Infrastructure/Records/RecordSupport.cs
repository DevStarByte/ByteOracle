using System.Data.Common;
using System.Globalization;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Taxonomy;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

/// <summary>Shared persistence steps for dossiers and entities: codes, tags, validation, history, search index.</summary>
internal static class RecordSupport
{
    public const int MaxTitle = 500;
    public const int MaxSummary = 4000;
    public const int MaxTag = 100;

    /// <summary>Consecutive "updated" entries for the same record within this window are merged.</summary>
    private static readonly TimeSpan UpdateCoalesceWindow = TimeSpan.FromMinutes(10);

    public static (string Title, string Summary) Validate(string? title, string? summary)
    {
        var t = (title ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            throw new RecordValidationException("title", "A title is required.");
        }

        if (t.Length > MaxTitle)
        {
            throw new RecordValidationException("title", $"The title can have at most {MaxTitle} characters.");
        }

        var s = (summary ?? string.Empty).Trim();
        if (s.Length > MaxSummary)
        {
            throw new RecordValidationException("summary", $"The summary can have at most {MaxSummary} characters.");
        }

        return (t, s);
    }

    public static async Task<RefCode> NextRefCodeAsync(ByteOracleDbContext context, ObjectKind kind, DateTime utcNow, CancellationToken cancellationToken)
    {
        var prefix = RefCode.PrefixFor(kind);
        var year = utcNow.Year;
        var counter = await context.RefCounters.FindAsync([prefix, year], cancellationToken);
        if (counter is null)
        {
            // First code of this kind this year. Records may already carry codes (imported or restored
            // data), so continue after the highest existing sequence rather than starting at 1.
            counter = new RefCounter(prefix, year);
            context.RefCounters.Add(counter);
            var stem = string.Create(CultureInfo.InvariantCulture, $"{prefix}-{year:D4}-");
            var existing = await context.Objects.AsNoTracking()
                .Where(o => o.RefCode.StartsWith(stem))
                .Select(o => o.RefCode)
                .ToListAsync(cancellationToken);
            var highest = existing.Select(c => RefCode.TryParse(c, out var parsed) ? parsed.Sequence : 0).DefaultIfEmpty(0).Max();
            for (var i = 0; i < highest; i++)
            {
                counter.Take();
            }
        }

        // Never hand out a code that is already taken, whatever state the counter is in.
        var code = counter.Take();
        while (await context.Objects.AnyAsync(o => o.RefCode == code.ToString(), cancellationToken))
        {
            code = counter.Take();
        }

        return code;
    }

    /// <summary>Finds or creates tags by name (case-insensitive, trimmed, de-duplicated).</summary>
    public static async Task<List<Tag>> ResolveTagsAsync(ByteOracleDbContext context, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        var cleaned = names
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .DistinctBy(Tag.Normalize)
            .ToList();
        if (cleaned.Any(n => n.Length > MaxTag))
        {
            throw new RecordValidationException("tags", $"Tags can have at most {MaxTag} characters.");
        }

        var keys = cleaned.Select(Tag.Normalize).ToList();
        var existing = await context.Tags.Where(t => keys.Contains(t.NormalizedName)).ToDictionaryAsync(t => t.NormalizedName, cancellationToken);
        var result = new List<Tag>();
        foreach (var name in cleaned)
        {
            if (!existing.TryGetValue(Tag.Normalize(name), out var tag))
            {
                tag = new Tag(name);
                context.Tags.Add(tag);
                existing[tag.NormalizedName] = tag;
            }

            result.Add(tag);
        }

        return result;
    }

    public static void ReplaceTags(IntelObject target, List<Tag> tags)
    {
        foreach (var removed in target.Tags.Where(t => !tags.Contains(t)).ToList())
        {
            target.Tags.Remove(removed);
        }

        foreach (var added in tags.Where(t => !target.Tags.Contains(t)))
        {
            target.Tags.Add(added);
        }
    }

    public static IReadOnlyList<TagInfo> TagInfos(IEnumerable<Tag> tags) =>
        tags.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t => new TagInfo(t.Id, t.Name, t.Color)).ToList();

    public static async Task LogAsync(ByteOracleDbContext context, ActivityAction action, IntelObject record, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (action == ActivityAction.Updated)
        {
            var last = await context.Activity.OrderByDescending(a => a.Id).FirstOrDefaultAsync(cancellationToken);
            if (last is not null && last.Action == ActivityAction.Updated && last.ObjectId == record.Id && utcNow - last.OccurredAtUtc < UpdateCoalesceWindow)
            {
                // Keep a single entry for one editing session; refresh its time and title.
                context.Activity.Remove(last);
            }
        }

        context.Activity.Add(new ActivityEntry(action, record.Id, record.Title));
    }

    /// <summary>Removes and re-adds the record's row in the FTS index. Call inside the save transaction.</summary>
    public static async Task IndexAsync(ByteOracleDbContext context, IntelObject record, string body, CancellationToken cancellationToken)
    {
        await RemoveFromIndexAsync(context, record.Id, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO search_index(object_id, kind, ref_code, title, summary, body, tags) VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6})",
            [
                record.Id.ToString("D"),
                ((int)record.Kind).ToString(CultureInfo.InvariantCulture),
                record.RefCode,
                record.Title,
                record.Summary,
                body,
                string.Join(' ', record.Tags.Select(t => t.Name)),
            ],
            cancellationToken);
    }

    public static Task RemoveFromIndexAsync(ByteOracleDbContext context, Guid id, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync("DELETE FROM search_index WHERE object_id = {0}", [id.ToString("D")], cancellationToken);

    /// <summary>Escapes a user filter for LIKE with '\' as escape character.</summary>
    public static string LikePattern(string text) =>
        "%" + text.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";

    public static DbCommand Command(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
#pragma warning disable CA2100 // SQL is a constant; values are bound parameters.
        command.CommandText = sql;
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            var p = command.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            command.Parameters.Add(p);
        }

        return command;
    }
}
