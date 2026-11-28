using ByteOracle.Domain.Objects;

namespace ByteOracle.Application.Search;

public enum SearchScope
{
    All,
    Dossiers,
    Entities,
    Files,
}

/// <summary>
/// One search result. <see cref="Snippet"/> marks matched terms with U+0002 (start) and U+0003 (end)
/// so the UI can highlight them without parsing HTML.
/// </summary>
public sealed record SearchHit(
    Guid Id,
    ObjectKind Kind,
    string RefCode,
    string Title,
    string Snippet,
    string? TypeKey,
    string? TypeColor,
    string? TypeIcon,
    DateTime UpdatedAtUtc);

public interface ISearchService
{
    public const char HighlightStart = '\u0002';
    public const char HighlightEnd = '\u0003';

    /// <summary>Full-text search across titles, reference codes, summaries, notes and tags. Prefix matching, diacritic-insensitive.</summary>
    Task<IReadOnlyList<SearchHit>> SearchAsync(string query, SearchScope scope = SearchScope.All, int limit = 50, bool includeArchived = false, CancellationToken cancellationToken = default);

    /// <summary>Rebuilds the index from all records (repair / after import).</summary>
    Task RebuildAsync(CancellationToken cancellationToken = default);
}
