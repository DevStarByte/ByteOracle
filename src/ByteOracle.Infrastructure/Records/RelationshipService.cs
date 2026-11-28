using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed class RelationshipService(IVaultDatabase database) : IRelationshipService
{
    public async Task<IReadOnlyList<RelationshipTypeInfo>> ListTypesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var counts = await context.Relationships.GroupBy(r => r.TypeId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return (await context.RelationshipTypes.AsNoTracking().ToListAsync(cancellationToken))
            .OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => ToInfo(t) with { LinkCount = counts.GetValueOrDefault(t.Id) })
            .ToList();
    }

    public async Task<RelationshipTypeInfo> CreateTypeAsync(RelationshipTypeInput input, CancellationToken cancellationToken = default)
    {
        var (label, inverse) = ValidateType(input);
        await using var context = database.CreateContext();
        await EnsureUniqueLabelAsync(context, label, null, cancellationToken);
        var type = new RelationshipType("custom_" + Guid.NewGuid().ToString("N")[..10], label, inverse, input.IsDirected, input.Color.ToUpperInvariant());
        context.RelationshipTypes.Add(type);
        await context.SaveChangesAsync(cancellationToken);
        return ToInfo(type);
    }

    public async Task<RelationshipTypeInfo> UpdateTypeAsync(Guid id, RelationshipTypeInput input, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var type = await context.RelationshipTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (type.IsBuiltIn)
        {
            ValidateColor(input.Color);
        }
        else
        {
            var (label, inverse) = ValidateType(input);
            await EnsureUniqueLabelAsync(context, label, id, cancellationToken);
            type.Label = label;
            type.InverseLabel = inverse;
            type.IsDirected = input.IsDirected;
        }

        type.Color = input.Color.ToUpperInvariant();
        await context.SaveChangesAsync(cancellationToken);
        var count = await context.Relationships.CountAsync(r => r.TypeId == id, cancellationToken);
        return ToInfo(type) with { LinkCount = count };
    }

    public async Task DeleteTypeAsync(Guid id, Guid? moveLinksTo, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var type = await context.RelationshipTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (type.IsBuiltIn)
        {
            throw new RecordValidationException("builtin", "Built-in relationship types cannot be deleted.");
        }

        var links = await context.Relationships.Where(r => r.TypeId == id).ToListAsync(cancellationToken);
        if (links.Count > 0)
        {
            if (moveLinksTo is not { } targetId || targetId == id)
            {
                throw new RecordValidationException("in_use", "This type still has links. Choose a type to move them to.");
            }

            var target = await context.RelationshipTypes.FirstOrDefaultAsync(t => t.Id == targetId, cancellationToken)
                         ?? throw new RecordValidationException("move", "The type to move the links to no longer exists.");
            if (target.Key is RelationshipKeys.MentionedIn or RelationshipKeys.AttachedTo)
            {
                throw new RecordValidationException("move", "Links cannot be moved to a managed type.");
            }

            var existing = (await context.Relationships.Where(r => r.TypeId == targetId)
                    .Select(r => new { r.SourceId, r.TargetId })
                    .ToListAsync(cancellationToken))
                .Select(r => (r.SourceId, r.TargetId))
                .ToHashSet();
            foreach (var link in links)
            {
                var duplicate = existing.Contains((link.SourceId, link.TargetId))
                                || (!target.IsDirected && existing.Contains((link.TargetId, link.SourceId)));
                if (duplicate)
                {
                    context.Relationships.Remove(link);
                }
                else
                {
                    link.TypeId = targetId;
                    existing.Add((link.SourceId, link.TargetId));
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        context.RelationshipTypes.Remove(type);
        await context.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RelationshipView>> ListForAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var links = await context.Relationships.AsNoTracking().Include(r => r.Type)
            .Where(r => r.SourceId == recordId || r.TargetId == recordId)
            .ToListAsync(cancellationToken);
        var refs = await LoadRefsAsync(context, links.SelectMany(l => new[] { l.SourceId, l.TargetId }), cancellationToken);
        return links
            .Select(l => ToView(l, recordId, refs))
            .OrderBy(v => v.Type.IsAutomatic)
            .ThenBy(v => v.Other.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<RelationshipView> CreateAsync(RelationshipInput input, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var type = await ValidateAsync(context, input, cancellationToken);
        if (type.Key == RelationshipKeys.MentionedIn)
        {
            throw new RecordValidationException("type", "\"Mentioned in\" links are created automatically from @-mentions.");
        }

        if (type.Key == RelationshipKeys.AttachedTo)
        {
            throw new RecordValidationException("type", "Attach files from the attachments panel.");
        }

        // An undirected link reads the same both ways, so B → A duplicates A → B.
        if (await context.Relationships.AnyAsync(r => r.TypeId == input.TypeId &&
                ((r.SourceId == input.SourceId && r.TargetId == input.TargetId) ||
                 (!type.IsDirected && r.SourceId == input.TargetId && r.TargetId == input.SourceId)), cancellationToken))
        {
            throw new RecordValidationException("duplicate", "These records are already linked this way.");
        }

        var relationship = new Relationship(input.SourceId, input.TargetId, input.TypeId);
        Apply(relationship, input);
        context.Relationships.Add(relationship);
        await LogAsync(context, ActivityAction.Linked, input.SourceId, input.TargetId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return await ViewAsync(context, relationship.Id, input.SourceId, cancellationToken);
    }

    public async Task<RelationshipView> UpdateAsync(Guid id, RelationshipInput input, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var relationship = await context.Relationships.FirstOrDefaultAsync(r => r.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        var type = await ValidateAsync(context, input with { SourceId = relationship.SourceId, TargetId = relationship.TargetId }, cancellationToken);
        if (type.Key == RelationshipKeys.MentionedIn || await IsMentionAsync(context, relationship, cancellationToken))
        {
            throw new RecordValidationException("type", "\"Mentioned in\" links follow the notes and cannot be edited.");
        }

        relationship.TypeId = input.TypeId;
        Apply(relationship, input);
        await context.SaveChangesAsync(cancellationToken);
        return await ViewAsync(context, id, input.SourceId, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var relationship = await context.Relationships.FirstOrDefaultAsync(r => r.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        await LogAsync(context, ActivityAction.Unlinked, relationship.SourceId, relationship.TargetId, cancellationToken);
        context.Relationships.Remove(relationship);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SyncMentionsAsync(Guid recordId, IReadOnlyCollection<Guid> mentionedIds, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var type = await context.RelationshipTypes.FirstAsync(t => t.Key == RelationshipKeys.MentionedIn, cancellationToken);
        var wanted = mentionedIds.Where(id => id != recordId).ToHashSet();
        var existingIds = await context.Objects.Where(o => wanted.Contains(o.Id)).Select(o => o.Id).ToListAsync(cancellationToken);
        wanted.IntersectWith(existingIds); // mentions of deleted records simply produce no link

        var current = await context.Relationships
            .Where(r => r.TypeId == type.Id && r.TargetId == recordId)
            .ToListAsync(cancellationToken);
        context.Relationships.RemoveRange(current.Where(r => !wanted.Contains(r.SourceId)));
        foreach (var id in wanted.Except(current.Select(r => r.SourceId)))
        {
            context.Relationships.Add(new Relationship(id, recordId, type.Id) { Confidence = 100 });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<GraphData> GetGraphAsync(GraphQuery query, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var (types, edges) = await LoadEdgesAsync(context, query.RelationshipTypeIds, query.IncludeMentions, cancellationToken);

        HashSet<Guid> nodeIds;
        var truncated = false;
        if (query.CenterId is { } center)
        {
            nodeIds = [center];
            var adjacency = BuildAdjacency(edges);
            var frontier = new List<Guid> { center };
            for (var depth = 0; depth < query.Depth && frontier.Count > 0; depth++)
            {
                var next = new List<Guid>();
                foreach (var node in frontier)
                {
                    foreach (var neighbour in adjacency.GetValueOrDefault(node, []))
                    {
                        if (nodeIds.Count >= query.MaxNodes)
                        {
                            truncated = true;
                            break;
                        }

                        if (nodeIds.Add(neighbour))
                        {
                            next.Add(neighbour);
                        }
                    }
                }

                frontier = next;
            }
        }
        else
        {
            // Whole vault: connected records first so a cap keeps the interesting part.
            var degree = edges.SelectMany(e => new[] { e.SourceId, e.TargetId }).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
            var all = await context.Objects.AsNoTracking()
                .Select(o => o.Id)
                .ToListAsync(cancellationToken);
            nodeIds = all.OrderByDescending(id => degree.GetValueOrDefault(id)).Take(query.MaxNodes).ToHashSet();
            truncated = all.Count > query.MaxNodes;
        }

        var refs = await LoadRefsAsync(context, nodeIds, cancellationToken);
        if (!query.IncludeArchived)
        {
            nodeIds.RemoveWhere(id => !refs.TryGetValue(id, out var r) || (r.IsArchived && id != query.CenterId));
        }

        nodeIds.RemoveWhere(id => !refs.ContainsKey(id));
        var nodes = nodeIds.Select(id => refs[id]).ToList();
        var graphEdges = edges
            .Where(e => nodeIds.Contains(e.SourceId) && nodeIds.Contains(e.TargetId))
            .Select(e => new GraphEdge(e.Id, e.SourceId, e.TargetId, types[e.TypeId], e.Confidence))
            .ToList();
        return new GraphData(nodes, graphEdges, truncated);
    }

    public async Task<GraphData?> FindPathAsync(Guid fromId, Guid toId, int maxHops = 6, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var (types, edges) = await LoadEdgesAsync(context, null, includeMentions: true, cancellationToken);
        var adjacency = new Dictionary<Guid, List<(Guid Node, EdgeRow Edge)>>();
        foreach (var e in edges)
        {
            (adjacency.TryGetValue(e.SourceId, out var a) ? a : adjacency[e.SourceId] = []).Add((e.TargetId, e));
            (adjacency.TryGetValue(e.TargetId, out var b) ? b : adjacency[e.TargetId] = []).Add((e.SourceId, e));
        }

        var previous = new Dictionary<Guid, (Guid Node, EdgeRow Edge)>();
        var visited = new HashSet<Guid> { fromId };
        var frontier = new Queue<(Guid Node, int Hops)>();
        frontier.Enqueue((fromId, 0));
        var found = fromId == toId;
        while (frontier.Count > 0 && !found)
        {
            var (node, hops) = frontier.Dequeue();
            if (hops >= maxHops)
            {
                continue;
            }

            foreach (var (next, edge) in adjacency.GetValueOrDefault(node, []))
            {
                if (!visited.Add(next))
                {
                    continue;
                }

                previous[next] = (node, edge);
                if (next == toId)
                {
                    found = true;
                    break;
                }

                frontier.Enqueue((next, hops + 1));
            }
        }

        if (!found)
        {
            return null;
        }

        var pathNodes = new List<Guid> { toId };
        var pathEdges = new List<EdgeRow>();
        var cursor = toId;
        while (cursor != fromId)
        {
            var (prior, edge) = previous[cursor];
            pathEdges.Add(edge);
            pathNodes.Add(prior);
            cursor = prior;
        }

        pathNodes.Reverse();
        pathEdges.Reverse();
        var refs = await LoadRefsAsync(context, pathNodes, cancellationToken);
        return new GraphData(
            pathNodes.Select(id => refs[id]).ToList(),
            pathEdges.Select(e => new GraphEdge(e.Id, e.SourceId, e.TargetId, types[e.TypeId], e.Confidence)).ToList(),
            false);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record EdgeRow(Guid Id, Guid SourceId, Guid TargetId, Guid TypeId, int Confidence);

    private static async Task<(Dictionary<Guid, RelationshipTypeInfo> Types, List<EdgeRow> Edges)> LoadEdgesAsync(
        ByteOracleDbContext context, IReadOnlySet<Guid>? typeFilter, bool includeMentions, CancellationToken cancellationToken)
    {
        var types = (await context.RelationshipTypes.AsNoTracking().ToListAsync(cancellationToken)).ToDictionary(t => t.Id, ToInfo);
        var edges = (await context.Relationships.AsNoTracking()
                .Select(r => new EdgeRow(r.Id, r.SourceId, r.TargetId, r.TypeId, r.Confidence))
                .ToListAsync(cancellationToken))
            .Where(e => typeFilter is null || typeFilter.Contains(e.TypeId))
            .Where(e => includeMentions || !types[e.TypeId].IsAutomatic)
            .ToList();
        return (types, edges);
    }

    private static Dictionary<Guid, List<Guid>> BuildAdjacency(IEnumerable<EdgeRow> edges)
    {
        var adjacency = new Dictionary<Guid, List<Guid>>();
        foreach (var e in edges)
        {
            (adjacency.TryGetValue(e.SourceId, out var a) ? a : adjacency[e.SourceId] = []).Add(e.TargetId);
            (adjacency.TryGetValue(e.TargetId, out var b) ? b : adjacency[e.TargetId] = []).Add(e.SourceId);
        }

        return adjacency;
    }

    internal static async Task<Dictionary<Guid, RecordRef>> LoadRefsAsync(ByteOracleDbContext context, IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var set = ids.Distinct().ToList();
        var objects = await context.Objects.AsNoTracking().Where(o => set.Contains(o.Id)).ToListAsync(cancellationToken);
        var entityTypes = await context.Entities.AsNoTracking()
            .Where(e => set.Contains(e.Id))
            .Select(e => new { e.Id, e.EntityType!.Key, e.EntityType.Color, e.EntityType.Icon, e.ProfileImageId })
            .ToDictionaryAsync(e => e.Id, cancellationToken);
        return objects.ToDictionary(o => o.Id, o =>
        {
            entityTypes.TryGetValue(o.Id, out var t);
            return new RecordRef(o.Id, o.Kind, o.RefCode, o.Title, t?.Key, t?.Color, t?.Icon, o.IsArchived, t?.ProfileImageId);
        });
    }

    private static async Task<RelationshipType> ValidateAsync(ByteOracleDbContext context, RelationshipInput input, CancellationToken cancellationToken)
    {
        if (input.SourceId == input.TargetId)
        {
            throw new RecordValidationException("target", "A record cannot be linked to itself.");
        }

        if (input.ValidFrom is { } from && input.ValidTo is { } to && to < from)
        {
            throw new RecordValidationException("dates", "The end date is before the start date.");
        }

        if (input.Note?.Length > 4000)
        {
            throw new RecordValidationException("note", "The note can have at most 4000 characters.");
        }

        var count = await context.Objects.CountAsync(o => o.Id == input.SourceId || o.Id == input.TargetId, cancellationToken);
        if (count != 2)
        {
            throw new RecordValidationException("target", "One of the linked records no longer exists.");
        }

        return await context.RelationshipTypes.FirstOrDefaultAsync(t => t.Id == input.TypeId, cancellationToken)
               ?? throw new RecordValidationException("type", "Choose a relationship type.");
    }

    private static (string Label, string Inverse) ValidateType(RelationshipTypeInput input)
    {
        var label = (input.Label ?? string.Empty).Trim();
        var inverse = (input.InverseLabel ?? string.Empty).Trim();
        if (label.Length == 0)
        {
            throw new RecordValidationException("label", "Give the relationship type a name.");
        }

        if (label.Length > 100 || inverse.Length > 100)
        {
            throw new RecordValidationException("label", "Names can have at most 100 characters.");
        }

        if (!input.IsDirected)
        {
            inverse = label;
        }
        else if (inverse.Length == 0)
        {
            throw new RecordValidationException("inverse", "A directed type needs a name for the other direction.");
        }

        ValidateColor(input.Color);
        return (label, inverse);
    }

    private static void ValidateColor(string? color)
    {
        if (color is null || !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
        {
            throw new RecordValidationException("color", "Colors are written as #RRGGBB.");
        }
    }

    private static async Task EnsureUniqueLabelAsync(ByteOracleDbContext context, string label, Guid? except, CancellationToken cancellationToken)
    {
        var labels = await context.RelationshipTypes.Where(t => t.Id != except).Select(t => t.Label).ToListAsync(cancellationToken);
        if (labels.Any(l => string.Equals(l, label, StringComparison.OrdinalIgnoreCase)))
        {
            throw new RecordValidationException("duplicate_label", "A relationship type with this name already exists.");
        }
    }

    private static async Task<bool> IsMentionAsync(ByteOracleDbContext context, Relationship relationship, CancellationToken cancellationToken) =>
        await context.RelationshipTypes.AnyAsync(t => t.Id == relationship.TypeId && t.Key == RelationshipKeys.MentionedIn, cancellationToken);

    private static void Apply(Relationship relationship, RelationshipInput input)
    {
        relationship.Note = (input.Note ?? string.Empty).Trim();
        relationship.Confidence = input.Confidence;
        relationship.ValidFrom = input.ValidFrom;
        relationship.ValidTo = input.ValidTo;
    }

    private static async Task LogAsync(ByteOracleDbContext context, ActivityAction action, Guid sourceId, Guid targetId, CancellationToken cancellationToken)
    {
        var titles = await context.Objects.Where(o => o.Id == sourceId || o.Id == targetId).ToDictionaryAsync(o => o.Id, o => o.Title, cancellationToken);
        context.Activity.Add(new ActivityEntry(action, sourceId, $"{titles.GetValueOrDefault(sourceId)} → {titles.GetValueOrDefault(targetId)}"));
    }

    private static async Task<RelationshipView> ViewAsync(ByteOracleDbContext context, Guid id, Guid perspective, CancellationToken cancellationToken)
    {
        var relationship = await context.Relationships.AsNoTracking().Include(r => r.Type).FirstAsync(r => r.Id == id, cancellationToken);
        var refs = await LoadRefsAsync(context, [relationship.SourceId, relationship.TargetId], cancellationToken);
        return ToView(relationship, perspective, refs);
    }

    private static RelationshipView ToView(Relationship r, Guid perspective, Dictionary<Guid, RecordRef> refs)
    {
        var outgoing = r.SourceId == perspective;
        return new RelationshipView(r.Id, ToInfo(r.Type!), outgoing, refs[outgoing ? r.TargetId : r.SourceId],
            r.Note, r.Confidence, r.ValidFrom, r.ValidTo, r.CreatedAtUtc);
    }

    private static RelationshipTypeInfo ToInfo(RelationshipType t) =>
        new(t.Id, t.Key, t.Label, t.InverseLabel, t.IsDirected, t.Color, t.IsBuiltIn);
}
