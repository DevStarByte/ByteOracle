using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Application.Search;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Infrastructure.Records;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Tests;

public sealed class RecordServiceTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private readonly FakeClock _clock = new(new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc));
    private DossierService _dossiers = null!;
    private EntityService _entities = null!;
    private TaxonomyService _taxonomy = null!;
    private SearchService _search = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Records", TestVault.Password);
        _dossiers = new DossierService(_vault.Service, _clock);
        _entities = new EntityService(_vault.Service, _clock);
        _taxonomy = new TaxonomyService(_vault.Service);
        _search = new SearchService(_vault.Service);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private static DossierInput Dossier(string title, string body = "", params string[] tags) =>
        new(title, string.Empty, DossierStatus.Open, Sensitivity.Internal, null, tags, string.Empty, body);

    private async Task<EntityInput> Person(string name, string body = "")
    {
        var types = await _entities.ListTypesAsync();
        return new EntityInput(name, string.Empty, types.Single(t => t.Key == "person").Id, Sensitivity.Internal, [], string.Empty, body);
    }

    [Fact]
    public async Task Reference_codes_are_sequential_per_kind_and_year()
    {
        var a = await _dossiers.CreateAsync(Dossier("Alpha"));
        var b = await _dossiers.CreateAsync(Dossier("Bravo"));
        var p = await _entities.CreateAsync(await Person("Jane Doe"));

        Assert.Equal("DOS-2026-0001", a.RefCode);
        Assert.Equal("DOS-2026-0002", b.RefCode);
        Assert.Equal("ENT-2026-0001", p.RefCode);

        _clock.UtcNow = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("DOS-2027-0001", (await _dossiers.CreateAsync(Dossier("Charlie"))).RefCode);
    }

    [Fact]
    public async Task Tags_are_shared_case_insensitively_and_replaced_on_update()
    {
        var a = await _dossiers.CreateAsync(Dossier("A", "", "Harbour", "smuggling", " harbour "));
        var b = await _dossiers.CreateAsync(Dossier("B", "", "HARBOUR"));
        Assert.Equal(["Harbour", "smuggling"], a.Tags.Select(t => t.Name));
        Assert.Equal(a.Tags[0].Id, b.Tags[0].Id);

        var updated = await _dossiers.UpdateAsync(a.Id, Dossier("A", "", "finance"));
        Assert.Equal(["finance"], updated.Tags.Select(t => t.Name));

        var usage = await _taxonomy.ListTagsAsync();
        Assert.Equal(1, usage.Single(t => t.Name == "Harbour").Count);
        Assert.Equal(0, usage.Single(t => t.Name == "smuggling").Count);
    }

    [Fact]
    public async Task Title_is_required()
    {
        var ex = await Assert.ThrowsAsync<RecordValidationException>(() => _dossiers.CreateAsync(Dossier("   ")));
        Assert.Equal("title", ex.Field);
    }

    [Fact]
    public async Task Archived_records_are_hidden_unless_requested_and_restorable()
    {
        var d = await _dossiers.CreateAsync(Dossier("Old case", "warehouse lease"));
        await _dossiers.SetArchivedAsync(d.Id, true);

        Assert.Empty(await _dossiers.ListAsync(new DossierQuery()));
        Assert.Single(await _dossiers.ListAsync(new DossierQuery(IncludeArchived: true)));
        Assert.Empty(await _search.SearchAsync("warehouse"));
        Assert.Single(await _search.SearchAsync("warehouse", includeArchived: true));

        await _dossiers.SetArchivedAsync(d.Id, false);
        Assert.Single(await _dossiers.ListAsync(new DossierQuery()));
    }

    [Fact]
    public async Task Delete_removes_record_and_index_but_keeps_history()
    {
        var p = await _entities.CreateAsync(await Person("Viktor Hale", "known associate"));
        await _entities.DeleteAsync(p.Id);

        Assert.Null(await _entities.GetAsync(p.Id));
        Assert.Empty(await _search.SearchAsync("Viktor"));
        await using var db = _vault.Service.CreateContext();
        Assert.Contains(await db.Activity.ToListAsync(), a => a.Action == ActivityAction.Deleted && a.ObjectTitle == "Viktor Hale");
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM search_index").SingleAsync());
    }

    [Fact]
    public async Task Repeated_updates_merge_into_one_history_entry()
    {
        var d = await _dossiers.CreateAsync(Dossier("Draft"));
        for (var i = 0; i < 5; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await _dossiers.UpdateAsync(d.Id, Dossier($"Draft v{i}"));
        }

        await using var db = _vault.Service.CreateContext();
        var updates = await db.Activity.Where(a => a.ObjectId == d.Id && a.Action == ActivityAction.Updated).ToListAsync();
        var single = Assert.Single(updates);
        Assert.Equal("Draft v4", single.ObjectTitle);
    }

    [Fact]
    public async Task Search_matches_prefixes_accents_reference_codes_and_tags()
    {
        var d = await _dossiers.CreateAsync(Dossier("Operation Nightfall", "Meeting in Köln near the harbour warehouse", "smuggling"));
        await _entities.CreateAsync(await Person("Mara Lindqvist", "Owns a café in Malmö"));

        Assert.Equal(d.Id, Assert.Single(await _search.SearchAsync("nightf")).Id);          // prefix
        Assert.Equal(d.Id, Assert.Single(await _search.SearchAsync("koln")).Id);            // accent-insensitive
        Assert.Equal(d.Id, Assert.Single(await _search.SearchAsync(d.RefCode)).Id);         // reference code
        Assert.Equal(d.Id, Assert.Single(await _search.SearchAsync("smugg")).Id);           // tag
        Assert.Single(await _search.SearchAsync("cafe malmo"));                              // both terms, accents folded
        Assert.Empty(await _search.SearchAsync("harbour Malmö"));                            // terms are ANDed
    }

    [Fact]
    public async Task Search_ranks_title_matches_first_and_highlights_snippets()
    {
        await _dossiers.CreateAsync(Dossier("Shipping ledger", "Mentions the courier twice: courier, courier."));
        var titled = await _dossiers.CreateAsync(Dossier("The courier", "Unrelated body."));

        var hits = await _search.SearchAsync("courier");
        Assert.Equal(titled.Id, hits[0].Id);
        Assert.Contains(ISearchService.HighlightStart, hits[1].Snippet);
        Assert.Contains(ISearchService.HighlightEnd, hits[1].Snippet);
    }

    [Fact]
    public async Task Search_scope_and_entity_type_metadata()
    {
        await _dossiers.CreateAsync(Dossier("Hale file"));
        await _entities.CreateAsync(await Person("Viktor Hale"));

        var entityHit = Assert.Single(await _search.SearchAsync("hale", SearchScope.Entities));
        Assert.Equal(ObjectKind.Entity, entityHit.Kind);
        Assert.Equal("person", entityHit.TypeKey);
        Assert.Single(await _search.SearchAsync("hale", SearchScope.Dossiers));
        Assert.Equal(2, (await _search.SearchAsync("hale")).Count);
    }

    [Theory]
    [InlineData("\"; DROP TABLE objects; --")]
    [InlineData("NEAR(a b) OR title:x")]
    [InlineData("*")]
    [InlineData("   ")]
    public async Task Search_treats_operators_and_quotes_as_plain_text(string hostile)
    {
        await _dossiers.CreateAsync(Dossier("Something"));
        var ex = await Record.ExceptionAsync(() => _search.SearchAsync(hostile));
        Assert.Null(ex);
        await using var db = _vault.Service.CreateContext();
        Assert.Equal(1, await db.Dossiers.CountAsync());
    }

    [Fact]
    public async Task Rebuild_restores_a_wiped_index()
    {
        await _dossiers.CreateAsync(Dossier("Pier 41", "warehouse"));
        await using (var db = _vault.Service.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM search_index");
        }

        Assert.Empty(await _search.SearchAsync("warehouse"));
        await _search.RebuildAsync();
        Assert.Single(await _search.SearchAsync("warehouse"));
    }

    [Fact]
    public async Task Categories_are_deduplicated_and_validated_on_save()
    {
        var c1 = await _taxonomy.CreateCategoryAsync("Organised crime");
        var c2 = await _taxonomy.CreateCategoryAsync("organised CRIME");
        Assert.Equal(c1.Id, c2.Id);

        var d = await _dossiers.CreateAsync(Dossier("X") with { CategoryId = c1.Id });
        Assert.Equal("Organised crime", Assert.Single(await _dossiers.ListAsync(new DossierQuery(CategoryId: c1.Id))).CategoryName);
        await Assert.ThrowsAsync<RecordValidationException>(() => _dossiers.UpdateAsync(d.Id, Dossier("X") with { CategoryId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task List_filter_and_pinned_ordering()
    {
        await _dossiers.CreateAsync(Dossier("Alpha"));
        var b = await _dossiers.CreateAsync(Dossier("Beta 50% done"));
        await _dossiers.SetPinnedAsync(b.Id, true);

        Assert.Equal(b.Id, (await _dossiers.ListAsync(new DossierQuery()))[0].Id);
        Assert.Single(await _dossiers.ListAsync(new DossierQuery(Text: "50%")));
        Assert.Single(await _dossiers.ListAsync(new DossierQuery(Text: "DOS-2026-0001")));
    }

    private sealed class FakeClock(DateTime start) : IClock
    {
        public DateTime UtcNow { get; set; } = start;
    }
}

public sealed class RefCodeRecoveryTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();

    public async ValueTask InitializeAsync() => await _vault.Service.CreateAsync(_vault.Folder, "Imported", TestVault.Password);

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Codes_continue_after_existing_records_without_a_counter()
    {
        // Simulates imported/restored data: records carry codes but no counter row exists.
        await using (var db = _vault.Service.CreateContext())
        {
            var type = await db.EntityTypes.FirstAsync();
            foreach (var n in new[] { 1, 2, 7 })
            {
                var e = new Domain.Objects.Entity($"Imported {n}", type.Id);
                e.AssignRefCode(new Domain.Common.RefCode("ENT", DateTime.UtcNow.Year, n));
                db.Entities.Add(e);
            }

            await db.SaveChangesAsync();
        }

        var service = new EntityService(_vault.Service, new Application.Abstractions.SystemClock());
        var types = await service.ListTypesAsync();
        var created = await service.CreateAsync(new EntityInput("New", string.Empty, types[0].Id, Domain.Common.Sensitivity.Internal, [], string.Empty, string.Empty));
        Assert.EndsWith("-0008", created.RefCode, StringComparison.Ordinal);
    }
}
