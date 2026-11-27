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
}
