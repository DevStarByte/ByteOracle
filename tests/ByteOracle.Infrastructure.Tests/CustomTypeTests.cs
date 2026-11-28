using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Records;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>User-defined entity types and custom fields.</summary>
public sealed class CustomTypeTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EntityService _entities = null!;
    private SearchService _search = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Types", TestVault.Password);
        _entities = new EntityService(_vault.Service, new SystemClock());
        _search = new SearchService(_vault.Service);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private Task<EntityTypeInfo> Vehicle() => _entities.CreateTypeAsync(new EntityTypeInput("Vehicle", "briefcase", "#7A8CFF",
    [
        new(null, "Plate", FieldKind.Text),
        new(null, "Seats", FieldKind.Number),
        new(null, "Registered owner", FieldKind.Link),
        new(null, "Sightings", FieldKind.Date, Multiple: true),
    ]));

    [Fact]
    public async Task Custom_types_carry_custom_fields_that_validate_link_and_search()
    {
        var vehicle = await Vehicle();
        Assert.False(vehicle.IsBuiltIn);
        Assert.Equal(["Plate", "Seats", "Registered owner", "Sightings"], vehicle.Fields.Select(f => f.Label));
        var section = Assert.Single(vehicle.Sections);
        Assert.Equal(FieldCatalog.CustomSection, section.Key);

        var types = (await _entities.ListTypesAsync()).ToDictionary(t => t.Key);
        var hale = await _entities.CreateAsync(new EntityInput("Viktor Hale", "", types["person"].Id, Sensitivity.Internal, [], "", ""));
        var key = vehicle.Fields.ToDictionary(f => f.Label, f => f.Key);
        var sedan = await _entities.CreateAsync(new EntityInput("Grey sedan", "", vehicle.Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>>
            {
                [key["Plate"]] = [new("VL-7 4411")],
                [key["Seats"]] = [new("5")],
                [key["Registered owner"]] = [new("x", LinkedId: hale.Id)], // links accept any entity type
                [key["Sightings"]] = [new("2026-11-14"), new("2026-11-24")],
            }));

        Assert.Equal("Viktor Hale", sedan.FieldValues[key["Registered owner"]].Single().Text);
        Assert.Equal(2, sedan.FieldValues[key["Sightings"]].Count);
        Assert.Equal(sedan.Id, Assert.Single(await _search.SearchAsync("VL-7 4411")).Id);
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.UpdateAsync(sedan.Id, new EntityInput("Grey sedan", "", vehicle.Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [key["Seats"]] = [new("five")] })));
        Assert.Equal(1, (await _entities.ListTypesAsync()).Single(t => t.Id == vehicle.Id).EntityCount);
    }

    [Fact]
    public async Task Editing_keeps_field_keys_and_removed_fields_keep_their_values()
    {
        var vehicle = await Vehicle();
        var plate = vehicle.Fields.Single(f => f.Label == "Plate");
        var sedan = await _entities.CreateAsync(new EntityInput("Grey sedan", "", vehicle.Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [plate.Key] = [new("VL-7 4411")] }));

        // Rename "Plate", drop the other fields, add "Colour".
        var edited = await _entities.UpdateTypeAsync(vehicle.Id, new EntityTypeInput("Car", "briefcase", "#7A8CFF",
            [new(plate.Key, "Licence plate", FieldKind.Text), new(null, "Colour", FieldKind.Text)]));
        Assert.Equal("Car", edited.Label);
        Assert.Equal(plate.Key, edited.Fields[0].Key);
        Assert.Equal("VL-7 4411", (await _entities.GetAsync(sedan.Id))!.FieldValues[plate.Key].Single().Text);

        // Removing the field hides it but does not delete what was typed.
        await _entities.UpdateTypeAsync(vehicle.Id, new EntityTypeInput("Car", "briefcase", "#7A8CFF", []));
        await _entities.UpdateTypeAsync(vehicle.Id, new EntityTypeInput("Car", "briefcase", "#7A8CFF", [new(plate.Key, "Plate", FieldKind.Text)]));
        Assert.Equal("VL-7 4411", (await _entities.GetAsync(sedan.Id))!.FieldValues[plate.Key].Single().Text);
    }

    [Fact]
    public async Task Built_in_types_get_custom_fields_but_keep_their_name_and_cannot_be_deleted()
    {
        var person = (await _entities.ListTypesAsync()).Single(t => t.Key == "person");
        var edited = await _entities.UpdateTypeAsync(person.Id, new EntityTypeInput("Human", "user", "#3987E5", [new(null, "Shoe size", FieldKind.Number)]));
        Assert.Equal("Person", edited.Label);
        Assert.Equal(FieldCatalog.CustomSection, edited.Sections[^1].Key);
        Assert.Contains(edited.Sections, s => s.Key == "identity");
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.DeleteTypeAsync(person.Id, null));
    }

    [Fact]
    public async Task Deleting_a_type_moves_its_entities()
    {
        var vehicle = await Vehicle();
        var company = (await _entities.ListTypesAsync()).Single(t => t.Key == "company");
        var sedan = await _entities.CreateAsync(new EntityInput("Grey sedan", "", vehicle.Id, Sensitivity.Internal, [], "", ""));

        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.DeleteTypeAsync(vehicle.Id, null));
        await _entities.DeleteTypeAsync(vehicle.Id, company.Id);

        Assert.Equal("company", (await _entities.GetAsync(sedan.Id))!.Type.Key);
        Assert.DoesNotContain(await _entities.ListTypesAsync(), t => t.Id == vehicle.Id);
    }

    [Fact]
    public async Task Invalid_type_input_is_rejected()
    {
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.CreateTypeAsync(new EntityTypeInput(" ", "user", "#123456", [])));
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.CreateTypeAsync(new EntityTypeInput("Person", "user", "#123456", [])));
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.CreateTypeAsync(new EntityTypeInput("Boat", "user", "blue", [])));
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.CreateTypeAsync(new EntityTypeInput("Boat", "user", "#123456",
            [new(null, "Name", FieldKind.Text), new(null, "name", FieldKind.Text)])));
        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.CreateTypeAsync(new EntityTypeInput("Boat", "user", "#123456",
            [new(null, "Home", FieldKind.Address)])));
    }
}
