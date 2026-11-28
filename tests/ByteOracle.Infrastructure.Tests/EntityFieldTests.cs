using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Records;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>Profile fields: storage, validation, linked records and the connections they create, search.</summary>
public sealed class EntityFieldTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EntityService _entities = null!;
    private RelationshipService _links = null!;
    private SearchService _search = null!;
    private Dictionary<string, EntityTypeInfo> _types = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Fields", TestVault.Password);
        _entities = new EntityService(_vault.Service, new SystemClock());
        _links = new RelationshipService(_vault.Service);
        _search = new SearchService(_vault.Service);
        _types = (await _entities.ListTypesAsync()).ToDictionary(t => t.Key);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private Task<EntityDetail> Create(string name, string type, Dictionary<string, IReadOnlyList<FieldValue>>? fields = null) =>
        _entities.CreateAsync(new EntityInput(name, "", _types[type].Id, Sensitivity.Internal, [], "", "", fields));

    private Task<EntityDetail> Update(EntityDetail e, Dictionary<string, IReadOnlyList<FieldValue>> fields) =>
        _entities.UpdateAsync(e.Id, new EntityInput(e.Title, e.Summary, e.Type.Id, e.Sensitivity, [.. e.Tags.Select(t => t.Name)], e.ContentJson, "", fields));

    [Fact]
    public async Task Values_round_trip_with_labels_and_normalized_dates()
    {
        var hale = await Create("Viktor Hale", "person", new()
        {
            [FieldCatalog.BirthDate] = [new("02.03.1971")],
            [FieldCatalog.Aliases] = [new("the broker"), new("  "), new("V. Hale")],
            [FieldCatalog.Phone] = [new("+49 151 0000000", "mobile")],
            [FieldCatalog.Occupation] = [new("Consultant", Label: "ignored: no labels here")],
            [FieldCatalog.LastSeenDate] = [new("2026-11", Approximate: true)],
        });

        var fresh = (await _entities.GetAsync(hale.Id))!.FieldValues;
        Assert.Equal("1971-03-02", fresh[FieldCatalog.BirthDate].Single().Text);
        Assert.Equal(["the broker", "V. Hale"], fresh[FieldCatalog.Aliases].Select(v => v.Text));
        Assert.Equal("mobile", fresh[FieldCatalog.Phone].Single().Label);
        Assert.Null(fresh[FieldCatalog.Occupation].Single().Label);
        Assert.True(fresh[FieldCatalog.LastSeenDate].Single().Approximate);
    }

    [Fact]
    public async Task Invalid_values_are_rejected()
    {
        await Assert.ThrowsAsync<RecordValidationException>(() => Create("A", "person", new() { [FieldCatalog.BirthDate] = [new("sometime in spring")] }));
        await Assert.ThrowsAsync<RecordValidationException>(() => Create("B", "person", new() { ["shoe_size"] = [new("44")] }));
        await Assert.ThrowsAsync<RecordValidationException>(() => Create("C", "location", new() { [FieldCatalog.Employer] = [new("Helix")] }));
    }

    [Fact]
    public async Task Linked_fields_create_and_remove_only_their_own_connections()
    {
        var northgate = await Create("Northgate Holdings", "company");
        var helix = await Create("Helix Logistics", "company");
        var vellmar = await Create("Vellmar", "location");
        var hale = await Create("Viktor Hale", "person", new()
        {
            [FieldCatalog.Employer] = [new("Northgate", LinkedId: northgate.Id)],
            [FieldCatalog.Residence] = [new("Hafenstraße 12", LinkedId: vellmar.Id)],
        });

        var links = await _links.ListForAsync(hale.Id);
        Assert.Contains(links, l => l.Type.Key == "works_for" && l.Other.Id == northgate.Id && l.Outgoing);
        Assert.Contains(links, l => l.Type.Key == "lives_in" && l.Other.Id == vellmar.Id);

        // The linked value shows the record's current title.
        Assert.Equal("Northgate Holdings", hale.FieldValues[FieldCatalog.Employer].Single().Text);
        Assert.Equal(northgate.Id, hale.FieldValues[FieldCatalog.Employer].Single().LinkedId);

        // A connection made by hand is not removed when the field changes.
        var types = (await _links.ListTypesAsync()).ToDictionary(t => t.Key);
        await _links.CreateAsync(new Application.Relationships.RelationshipInput(hale.Id, helix.Id, types["works_for"].Id, "", 70, null, null));
        hale = await Update(hale, new()
        {
            [FieldCatalog.Employer] = [new("Helix", LinkedId: helix.Id)],
            [FieldCatalog.Residence] = [],
        });
        links = await _links.ListForAsync(hale.Id);
        Assert.DoesNotContain(links, l => l.Other.Id == northgate.Id); // created by the field, removed with it
        Assert.DoesNotContain(links, l => l.Other.Id == vellmar.Id);
        Assert.Single(links, l => l.Other.Id == helix.Id && l.Type.Key == "works_for");

        hale = await Update(hale, new() { [FieldCatalog.Employer] = [] });
        Assert.Single(await _links.ListForAsync(hale.Id), l => l.Other.Id == helix.Id); // hand-made link stays
    }

    [Fact]
    public async Task Spouse_and_parents_fields_create_family_connections()
    {
        var anna = await Create("Anna Hale", "person");
        var otto = await Create("Otto Hale", "person");
        var greta = await Create("Greta Hale", "person");
        var types = (await _links.ListTypesAsync()).ToDictionary(t => t.Key);

        // Anna's profile already says she is married to Viktor; his spouse field must not add a second link.
        var viktor = await Create("Viktor Hale", "person");
        await _links.CreateAsync(new Application.Relationships.RelationshipInput(anna.Id, viktor.Id, types["married_to"].Id, "", 100, null, null));
        viktor = await Update(viktor, new()
        {
            [FieldCatalog.Spouse] = [new("Anna", LinkedId: anna.Id)],
            [FieldCatalog.Parents] = [new("Otto", LinkedId: otto.Id), new("Greta", LinkedId: greta.Id)],
        });

        var links = await _links.ListForAsync(viktor.Id);
        Assert.Single(links, l => l.Type.Key == "married_to" && l.Other.Id == anna.Id);
        Assert.Equal(2, links.Count(l => l.Type.Key == "child_of" && l.Outgoing));
        Assert.Contains(await _links.ListForAsync(otto.Id), l => l.Type.Key == "child_of" && !l.Outgoing && l.Other.Id == viktor.Id); // Otto: parent of Viktor

        viktor = await Update(viktor, new() { [FieldCatalog.Spouse] = [], [FieldCatalog.Parents] = [new("Greta", LinkedId: greta.Id)] });
        links = await _links.ListForAsync(viktor.Id);
        Assert.Single(links, l => l.Type.Key == "married_to"); // made by hand, kept
        Assert.Single(links, l => l.Type.Key == "child_of");
    }

    [Fact]
    public async Task Links_to_the_wrong_kind_of_record_stay_plain_text()
    {
        var other = await Create("Mara Lindqvist", "person");
        var hale = await Create("Viktor Hale", "person", new() { [FieldCatalog.Employer] = [new("Mara's firm", LinkedId: other.Id)] });

        var value = hale.FieldValues[FieldCatalog.Employer].Single();
        Assert.Null(value.LinkedId);
        Assert.Equal("Mara's firm", value.Text);
        Assert.Empty(await _links.ListForAsync(hale.Id));
    }

    [Fact]
    public async Task Field_values_are_searchable_and_kept_when_switching_type()
    {
        var hale = await Create("Viktor Hale", "person", new()
        {
            [FieldCatalog.BirthPlace] = [new("Gdańsk")],
            [FieldCatalog.Handle] = [new("@harbour_broker", "telegram")],
        });

        Assert.Equal(hale.Id, Assert.Single(await _search.SearchAsync("gdansk")).Id);
        Assert.Equal(hale.Id, Assert.Single(await _search.SearchAsync("harbour_broker")).Id);

        // Switch to a company and back: person fields are not lost.
        var asCompany = await _entities.UpdateAsync(hale.Id, new EntityInput(hale.Title, "", _types["company"].Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [FieldCatalog.Founded] = [new("1998")] }));
        Assert.Equal("Gdańsk", asCompany.FieldValues[FieldCatalog.BirthPlace].Single().Text);
        Assert.Equal("1998", asCompany.FieldValues[FieldCatalog.Founded].Single().Text);
    }

    [Fact]
    public async Task One_field_can_be_set_without_touching_the_others()
    {
        var place = await Create("Pier 41", "location", new() { [FieldCatalog.Address] = [new("Kai 41, Vellmar")] });
        await _entities.SetFieldAsync(place.Id, FieldCatalog.Coordinates, [new("54.3100 N, 13.0900 E")]);
        var fresh = (await _entities.GetAsync(place.Id))!.FieldValues;
        Assert.Equal("Kai 41, Vellmar", fresh[FieldCatalog.Address].Single().Text);
        Assert.Equal("54.3100 N, 13.0900 E", fresh[FieldCatalog.Coordinates].Single().Text);
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.SetFieldAsync(place.Id, FieldCatalog.BirthDate, [new("1971")]));
    }
}
