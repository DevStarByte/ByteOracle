namespace ByteOracle.Application.Relationships;

public interface IRelationshipService
{
    /// <summary>All relationship types with the number of links each one has.</summary>
    Task<IReadOnlyList<RelationshipTypeInfo>> ListTypesAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds a user-defined type. Throws <c>RecordValidationException</c> for an empty or duplicate label or a bad color.</summary>
    Task<RelationshipTypeInfo> CreateTypeAsync(RelationshipTypeInput input, CancellationToken cancellationToken = default);

    /// <summary>Changes a type. Built-in types keep their labels and direction; only their color changes.</summary>
    Task<RelationshipTypeInfo> UpdateTypeAsync(Guid id, RelationshipTypeInput input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a user-defined type. Its links move to <paramref name="moveLinksTo"/> (duplicates are dropped);
    /// a type that still has links needs one.
    /// </summary>
    Task DeleteTypeAsync(Guid id, Guid? moveLinksTo, CancellationToken cancellationToken = default);

    /// <summary>All links of a record, both directions, mentions included.</summary>
    Task<IReadOnlyList<RelationshipView>> ListForAsync(Guid recordId, CancellationToken cancellationToken = default);

    Task<RelationshipView> CreateAsync(RelationshipInput input, CancellationToken cancellationToken = default);

    /// <summary>Changes type, note, confidence and dates. Endpoints are fixed; delete and re-create to change them.</summary>
    Task<RelationshipView> UpdateAsync(Guid id, RelationshipInput input, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the automatic "mentioned in" links of <paramref name="recordId"/> match the records its
    /// notes mention: each mentioned record gets a link <c>mentioned → recordId</c>; stale ones are removed.
    /// </summary>
    Task SyncMentionsAsync(Guid recordId, IReadOnlyCollection<Guid> mentionedIds, CancellationToken cancellationToken = default);

    /// <summary>Breadth-first neighbourhood (or whole vault), capped at <see cref="GraphQuery.MaxNodes"/>.</summary>
    Task<GraphData> GetGraphAsync(GraphQuery query, CancellationToken cancellationToken = default);

    /// <summary>Shortest chain of links between two records (ignoring direction), or null if none within <paramref name="maxHops"/>.</summary>
    Task<GraphData?> FindPathAsync(Guid fromId, Guid toId, int maxHops = 6, CancellationToken cancellationToken = default);
}
