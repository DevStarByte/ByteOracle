using System.Globalization;
using System.Text;
using ByteOracle.Application.Search;
using ByteOracle.Domain.Objects;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed class SearchService(IVaultDatabase database) : ISearchService
{
    // bm25 weights per column: object_id, kind, ref_code, title, summary, body, tags
    private const string Sql =
        "SELECT object_id, snippet(search_index, -1, char(2), char(3), '…', 14) " +
        "FROM search_index WHERE search_index MATCH $q " +
        "ORDER BY bm25(search_index, 0, 0, 8.0, 10.0, 4.0, 1.0, 6.0) LIMIT $limit";

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, SearchScope scope = SearchScope.All, int limit = 50, bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        var match = ToMatchExpression(query);
        if (match is null)
        {
            return [];
        }

        await using var context = database.CreateContext();
        var connection = context.Database.GetDbConnection();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Over-fetch so scope and archive filtering still leave enough hits.
        var ranked = new List<(Guid Id, string Snippet)>();
        await using (var command = RecordSupport.Command(connection, Sql, ("$q", match), ("$limit", limit * 3)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                if (Guid.TryParse(reader.GetString(0), out var id))
                {
                    ranked.Add((id, reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
                }
            }
        }

        if (ranked.Count == 0)
        {
            return [];
        }

        var ids = ranked.Select(r => r.Id).ToList();
        var objects = await context.Objects.AsNoTracking()
            .Where(o => ids.Contains(o.Id) && (includeArchived || o.ArchivedAtUtc == null))
            .ToDictionaryAsync(o => o.Id, cancellationToken);
        var entityTypes = await context.Entities.AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.EntityType!.Key, e.EntityType.Color, e.EntityType.Icon })
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var hits = new List<SearchHit>();
        foreach (var (id, snippet) in ranked)
        {
            if (!objects.TryGetValue(id, out var record) || !InScope(record.Kind, scope))
            {
                continue;
            }

            entityTypes.TryGetValue(id, out var type);
            hits.Add(new SearchHit(id, record.Kind, record.RefCode, record.Title, snippet, type?.Key, type?.Color, type?.Icon, record.UpdatedAtUtc));
            if (hits.Count == limit)
            {
                break;
            }
        }

        return hits;
    }

    public async Task RebuildAsync(CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("DELETE FROM search_index", cancellationToken);
        foreach (var dossier in await context.Dossiers.Include(d => d.Tags).ToListAsync(cancellationToken))
        {
            await RecordSupport.IndexAsync(context, dossier, dossier.ContentText, cancellationToken);
        }

        foreach (var entity in await context.Entities.Include(e => e.Tags).ToListAsync(cancellationToken))
        {
            await RecordSupport.IndexAsync(context, entity, EntityService.IndexBody(entity), cancellationToken);
        }

        foreach (var file in await context.Files.Include(f => f.Tags).ToListAsync(cancellationToken))
        {
            await RecordSupport.IndexAsync(context, file, Files.FileService.IndexBody(file), cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Turns free text into a safe FTS5 expression: every term is quoted (so operators and
    /// punctuation typed by the user have no special meaning) and prefix-matched; terms are ANDed.
    /// </summary>
    internal static string? ToMatchExpression(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var terms = new List<string>();
        var current = new StringBuilder();
        foreach (var c in query)
        {
            if (char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                current.Append(c);
            }
            else if (current.Length > 0)
            {
                terms.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            terms.Add(current.ToString());
        }

        return terms.Count == 0 ? null : string.Join(' ', terms.Select(t => $"\"{t}\"*"));
    }

    private static bool InScope(ObjectKind kind, SearchScope scope) => scope switch
    {
        SearchScope.Dossiers => kind == ObjectKind.Dossier,
        SearchScope.Entities => kind == ObjectKind.Entity,
        SearchScope.Files => kind == ObjectKind.File,
        _ => true,
    };
}
