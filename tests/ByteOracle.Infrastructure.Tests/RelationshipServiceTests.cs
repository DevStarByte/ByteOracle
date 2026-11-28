using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Records;

namespace ByteOracle.Infrastructure.Tests;

public sealed class RelationshipServiceTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private RelationshipService _links = null!;
    private EntityService _entities = null!;
    private DossierService _dossiers = null!;
    private Dictionary<string, RelationshipTypeInfo> _types = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Links", TestVault.Password);
        _links = new RelationshipService(_vault.Service);
        _entities = new EntityService(_vault.Service, new SystemClock());
        _dossiers = new DossierService(_vault.Service, new SystemClock());
        _types = (await _links.ListTypesAsync()).ToDictionary(t => t.Key);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<Guid> Person(string name)
    {
        var type = (await _entities.ListTypesAsync()).Single(t => t.Key == "person");
        return (await _entities.CreateAsync(new EntityInput(name, "", type.Id, Sensitivity.Internal, [], "", ""))).Id;
    }

    private async Task<Guid> DossierId(string title) =>
        (await _dossiers.CreateAsync(new DossierInput(title, "", Domain.Objects.DossierStatus.Open, Sensitivity.Internal, null, [], "", ""))).Id;

    private Task<RelationshipView> Link(Guid a, Guid b, string type = "associated", int confidence = 50) =>
        _links.CreateAsync(new RelationshipInput(a, b, _types[type].Id, "", confidence, null, null));

    [Fact]
    public async Task Links_are_visible_from_both_ends_with_direction()
    {
        var hale = await Person("Hale");
        var lindqvist = await Person("Lindqvist");
        await Link(lindqvist, hale, "works_for", 80);

        var fromLindqvist = Assert.Single(await _links.ListForAsync(lindqvist));
        Assert.True(fromLindqvist.Outgoing);
        Assert.Equal("Hale", fromLindqvist.Other.Title);
        Assert.Equal("works for", fromLindqvist.Type.Label);

        var fromHale = Assert.Single(await _links.ListForAsync(hale));
        Assert.False(fromHale.Outgoing);
        Assert.Equal("employs", fromHale.Type.InverseLabel);
    }

    [Fact]
    public async Task Invalid_links_are_rejected()
    {
        var a = await Person("A");
        var b = await Person("B");
        await Assert.ThrowsAsync<RecordValidationException>(() => Link(a, a));
        await Link(a, b);
        await Assert.ThrowsAsync<RecordValidationException>(() => Link(a, b));                       // duplicate
        await Assert.ThrowsAsync<RecordValidationException>(() => Link(a, b, "mentioned_in"));       // automatic only
        await Assert.ThrowsAsync<RecordValidationException>(() =>
            _links.CreateAsync(new RelationshipInput(a, b, _types["owns"].Id, "", 50, new DateOnly(2026, 5, 1), new DateOnly(2026, 1, 1))));
    }

    [Fact]
    public async Task Update_changes_details_and_delete_removes()
    {
        var a = await Person("A");
        var b = await Person("B");
        var link = await Link(a, b);
        var updated = await _links.UpdateAsync(link.Id, new RelationshipInput(a, b, _types["owns"].Id, "Registry 2024", 120, new DateOnly(2024, 1, 1), null));
        Assert.Equal("owns", updated.Type.Key);
        Assert.Equal(100, updated.Confidence); // clamped
        Assert.Equal("Registry 2024", updated.Note);

        await _links.DeleteAsync(link.Id);
        Assert.Empty(await _links.ListForAsync(a));
    }

    [Fact]
    public async Task Mentions_sync_adds_and_removes_automatic_links()
    {
        var dossier = await DossierId("Harbour");
        var hale = await Person("Hale");
        var brandt = await Person("Brandt");

        await _links.SyncMentionsAsync(dossier, [hale, brandt, Guid.NewGuid()]); // unknown id ignored
        var links = await _links.ListForAsync(dossier);
        Assert.Equal(2, links.Count);
        Assert.All(links, l => Assert.True(l.Type.IsAutomatic && !l.Outgoing));

        await _links.SyncMentionsAsync(dossier, [brandt]);
        Assert.Equal("Brandt", Assert.Single(await _links.ListForAsync(dossier)).Other.Title);

        var mention = (await _links.ListForAsync(dossier)).Single();
        await Assert.ThrowsAsync<RecordValidationException>(() =>
            _links.UpdateAsync(mention.Id, new RelationshipInput(brandt, dossier, _types["associated"].Id, "", 50, null, null)));
    }

    [Fact]
    public async Task Neighbourhood_respects_depth_filters_and_cap()
    {
        var a = await Person("A");
        var b = await Person("B");
        var c = await Person("C");
        var d = await Person("D");
        await Link(a, b);
        await Link(b, c, "owns");
        await Link(c, d);

        Assert.Equal(2, (await _links.GetGraphAsync(new GraphQuery(a, Depth: 1))).Nodes.Count);
        var depth2 = await _links.GetGraphAsync(new GraphQuery(a, Depth: 2));
        Assert.Equal(3, depth2.Nodes.Count);
        Assert.Equal(2, depth2.Edges.Count);

        var onlyAssociated = await _links.GetGraphAsync(new GraphQuery(a, Depth: 3, RelationshipTypeIds: new HashSet<Guid> { _types["associated"].Id }));
        Assert.Equal(2, onlyAssociated.Nodes.Count); // blocked at the "owns" link

        var capped = await _links.GetGraphAsync(new GraphQuery(a, Depth: 3, MaxNodes: 2));
        Assert.True(capped.Truncated);
        Assert.Equal(2, capped.Nodes.Count);

        var whole = await _links.GetGraphAsync(new GraphQuery());
        Assert.Equal(4, whole.Nodes.Count);
        Assert.Equal(3, whole.Edges.Count);
    }

    [Fact]
    public async Task Shortest_path_ignores_direction()
    {
        var a = await Person("A");
        var b = await Person("B");
        var c = await Person("C");
        var lonely = await Person("Lonely");
        await Link(a, b);
        await Link(c, b); // points "backwards"

        var path = await _links.FindPathAsync(a, c);
        Assert.NotNull(path);
        Assert.Equal(["A", "B", "C"], path.Nodes.Select(n => n.Title));
        Assert.Equal(2, path.Edges.Count);
        Assert.Null(await _links.FindPathAsync(a, lonely));
    }

    [Fact]
    public async Task Archived_records_are_left_out_of_the_graph_unless_requested()
    {
        var a = await Person("A");
        var b = await Person("B");
        await Link(a, b);
        await _entities.SetArchivedAsync(b, true);

        Assert.Single((await _links.GetGraphAsync(new GraphQuery(a))).Nodes);
        Assert.Equal(2, (await _links.GetGraphAsync(new GraphQuery(a, IncludeArchived: true))).Nodes.Count);
    }

    [Fact]
    public async Task Deleting_a_record_removes_its_links()
    {
        var a = await Person("A");
        var b = await Person("B");
        await Link(a, b);
        await _entities.DeleteAsync(b);
        Assert.Empty(await _links.ListForAsync(a));
    }

    [Fact]
    public async Task Personal_built_in_types_exist_and_undirected_links_cannot_be_doubled_the_other_way()
    {
        Assert.False(_types["married_to"].IsDirected);
        Assert.True(_types["child_of"].IsDirected);
        Assert.Equal("parent of", _types["child_of"].InverseLabel);
        Assert.All(new[] { "partner_of", "sibling_of", "friend_of", "knows", "colleague_of", "reports_to", "mentor_of" }, k => Assert.True(_types[k].IsBuiltIn));

        var anna = await Person("Anna");
        var viktor = await Person("Viktor");
        await Link(anna, viktor, "married_to");
        var duplicate = await Assert.ThrowsAsync<RecordValidationException>(() => Link(viktor, anna, "married_to"));
        Assert.Equal("duplicate", duplicate.Field);

        // Directed types can point both ways (A reports to B and B reports to A are different claims).
        await Link(anna, viktor, "reports_to");
        await Link(viktor, anna, "reports_to");
        Assert.Equal(3, (await _links.ListTypesAsync()).Where(t => t.Key is "married_to" or "reports_to").Sum(t => t.LinkCount));
    }

    [Fact]
    public async Task Custom_types_are_created_renamed_and_validated()
    {
        var godparent = await _links.CreateTypeAsync(new RelationshipTypeInput(" godparent of ", "godchild of", true, "#7a8cff"));
        Assert.False(godparent.IsBuiltIn);
        Assert.StartsWith("custom_", godparent.Key);
        Assert.Equal("godparent of", godparent.Label);
        Assert.Equal("#7A8CFF", godparent.Color);

        // Mutual types read the same both ways, whatever was typed for the other direction.
        var neighbour = await _links.CreateTypeAsync(new RelationshipTypeInput("neighbour of", "ignored", false, "#199E70"));
        Assert.Equal("neighbour of", neighbour.InverseLabel);

        Assert.Equal("label", (await Assert.ThrowsAsync<RecordValidationException>(() => _links.CreateTypeAsync(new("  ", "", false, "#199E70")))).Field);
        Assert.Equal("inverse", (await Assert.ThrowsAsync<RecordValidationException>(() => _links.CreateTypeAsync(new("boss of", "", true, "#199E70")))).Field);
        Assert.Equal("color", (await Assert.ThrowsAsync<RecordValidationException>(() => _links.CreateTypeAsync(new("x", "", false, "red")))).Field);
        Assert.Equal("duplicate_label", (await Assert.ThrowsAsync<RecordValidationException>(() => _links.CreateTypeAsync(new("Married To", "", false, "#199E70")))).Field);

        var renamed = await _links.UpdateTypeAsync(godparent.Id, new("sponsor of", "sponsored by", true, "#D95926"));
        Assert.Equal(("sponsor of", "sponsored by", "#D95926"), (renamed.Label, renamed.InverseLabel, renamed.Color));

        // Built-in types keep their names and direction; only the color changes.
        var married = await _links.UpdateTypeAsync(_types["married_to"].Id, new("wed to", "x", true, "#00B8D4"));
        Assert.Equal(("married to", false, "#00B8D4"), (married.Label, married.IsDirected, married.Color));
        await Assert.ThrowsAsync<RecordValidationException>(() => _links.DeleteTypeAsync(_types["married_to"].Id, null));
    }

    [Fact]
    public async Task Deleting_a_custom_type_moves_its_links_and_drops_duplicates()
    {
        var a = await Person("A");
        var b = await Person("B");
        var c = await Person("C");
        var buddy = await _links.CreateTypeAsync(new RelationshipTypeInput("buddy of", "", false, "#199E70"));
        await _links.CreateAsync(new RelationshipInput(a, b, buddy.Id, "school", 60, null, null));
        await _links.CreateAsync(new RelationshipInput(c, a, buddy.Id, "", 60, null, null));
        await Link(b, a, "friend_of"); // already friends the other way round

        var inUse = await Assert.ThrowsAsync<RecordValidationException>(() => _links.DeleteTypeAsync(buddy.Id, null));
        Assert.Equal("in_use", inUse.Field);
        await Assert.ThrowsAsync<RecordValidationException>(() => _links.DeleteTypeAsync(buddy.Id, _types["mentioned_in"].Id));

        await _links.DeleteTypeAsync(buddy.Id, _types["friend_of"].Id);
        var types = await _links.ListTypesAsync();
        Assert.DoesNotContain(types, t => t.Id == buddy.Id);
        var fromA = await _links.ListForAsync(a);
        Assert.Equal(2, fromA.Count);
        Assert.All(fromA, l => Assert.Equal("friend_of", l.Type.Key));

        // An unused custom type is deleted without a target.
        var unused = await _links.CreateTypeAsync(new RelationshipTypeInput("pen pal of", "", false, "#199E70"));
        await _links.DeleteTypeAsync(unused.Id, null);
    }
}
