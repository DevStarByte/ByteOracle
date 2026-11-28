using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Records;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>Advanced entity filters: tags, sensitivity, photo, field conditions.</summary>
public sealed class EntityFilterTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EntityService _entities = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Filters", TestVault.Password);
        _entities = new EntityService(_vault.Service, new SystemClock());
        var person = (await _entities.ListTypesAsync()).Single(t => t.Key == "person").Id;
        Task Add(string name, Sensitivity s, string[] tags, Dictionary<string, IReadOnlyList<FieldValue>> fields) =>
            _entities.CreateAsync(new EntityInput(name, "", person, s, tags, "", "", fields));
        await Add("Viktor Hale", Sensitivity.Restricted, ["suspect", "smuggling"], new()
        {
            [FieldCatalog.BirthDate] = [new("1971-03-02")],
            [FieldCatalog.Residence] = [new("Hafenstraße 12, Vellmar")],
            [FieldCatalog.Phone] = [new("+49 151 0000", "mobile")],
        });
        await Add("Mara Lindqvist", Sensitivity.Confidential, ["logistics"], new()
        {
            [FieldCatalog.BirthDate] = [new("1984-07")],
            [FieldCatalog.Residence] = [new("Vellmar")],
        });
        await Add("Jonas Brandt", Sensitivity.Restricted, ["suspect"], new()
        {
            [FieldCatalog.BirthDate] = [new("1979", Approximate: true)],
        });
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<string[]> Names(EntityFilter filter) =>
        [.. (await _entities.ListAsync(filter.ToQuery())).Select(e => e.Title).Order()];

    [Fact]
    public async Task Tags_and_sensitivity_narrow_the_list()
    {
        Assert.Equal(["Jonas Brandt", "Viktor Hale"], await Names(new EntityFilter(Tags: ["Suspect"])));
        Assert.Equal(["Viktor Hale"], await Names(new EntityFilter(Tags: ["suspect", "smuggling"])));
        Assert.Equal(["Mara Lindqvist"], await Names(new EntityFilter(Sensitivities: [Sensitivity.Confidential])));
        Assert.Empty(await Names(new EntityFilter(HasPhoto: true)));
    }

    [Fact]
    public async Task Field_conditions_compare_text_dates_and_emptiness()
    {
        Assert.Equal(["Mara Lindqvist", "Viktor Hale"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.Residence, FieldOperator.Contains, "vellmar")])));
        Assert.Equal(["Mara Lindqvist"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.Residence, FieldOperator.Is, "VELLMAR")])));
        Assert.Equal(["Jonas Brandt", "Viktor Hale"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.BirthDate, FieldOperator.Before, "1980")])));
        Assert.Equal(["Mara Lindqvist"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.BirthDate, FieldOperator.After, "31.12.1979")])));
        Assert.Equal(["Jonas Brandt"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.Residence, FieldOperator.IsEmpty)])));
        Assert.Equal(["Viktor Hale"], await Names(new EntityFilter(Conditions: [new(FieldCatalog.Phone, FieldOperator.Contains, "mobile")])));

        // All conditions must hold.
        Assert.Equal(["Viktor Hale"], await Names(new EntityFilter(
            Tags: ["suspect"],
            Conditions: [new(FieldCatalog.Residence, FieldOperator.IsNotEmpty), new(FieldCatalog.BirthDate, FieldOperator.Before, "1980")])));
    }

    [Theory]
    [InlineData("5", FieldOperator.Before, "12", true)]
    [InlineData("1,85", FieldOperator.After, "1.8", true)]
    [InlineData("Köln", FieldOperator.Is, "koln", true)]
    [InlineData("1980-05", FieldOperator.After, "1980", true)]
    [InlineData("1979", FieldOperator.After, "1980", false)]
    public void Conditions_compare_by_kind(string value, FieldOperator op, string target, bool expected) =>
        Assert.Equal(expected, new FieldCondition("x", op, target).Matches([new FieldValue(value)]));
}
