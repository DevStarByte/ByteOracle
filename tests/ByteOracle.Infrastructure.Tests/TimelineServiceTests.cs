using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Application.Timeline;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Records;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>Timeline events and dates taken from profiles.</summary>
public sealed class TimelineServiceTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EntityService _entities = null!;
    private TimelineService _timeline = null!;
    private EntityDetail _hale = null!;
    private EntityDetail _pier = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Timeline", TestVault.Password);
        _entities = new EntityService(_vault.Service, new SystemClock());
        _timeline = new TimelineService(_vault.Service, new SystemClock());
        var types = (await _entities.ListTypesAsync()).ToDictionary(t => t.Key);
        _pier = await _entities.CreateAsync(new EntityInput("Pier 41", "", types["location"].Id, Sensitivity.Internal, [], "", ""));
        _hale = await _entities.CreateAsync(new EntityInput("Viktor Hale", "", types["person"].Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>>
            {
                [FieldCatalog.BirthDate] = [new("1971-03-02")],
                [FieldCatalog.LastSeen] = [new("x", LinkedId: _pier.Id)],
                [FieldCatalog.LastSeenDate] = [new("2026-11-14")],
            }));
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private Task<TimelineEntry> Event(string title, string date, string? time = null, params Guid[] records) =>
        _timeline.CreateAsync(new TimelineEventInput(title, date, time, false, "", "", null, records));

    [Fact]
    public async Task Events_and_profile_dates_come_out_in_order()
    {
        await Event("Envelope handed over", "14.11.2026", "22:47", _hale.Id);
        await Event("Courier arrives", "2026-11-14", "22:41");
        await Event("Investigation opened", "2026-09");

        var entries = await _timeline.ListAsync(new TimelineQuery());
        Assert.Equal(
            ["1971-03-02 Viktor Hale", "2026-09 Investigation opened", "2026-11-14 Viktor Hale", "2026-11-14 Courier arrives", "2026-11-14 Envelope handed over"],
            entries.Select(e => $"{e.Date} {e.Title}"));

        var lastSeen = entries.Single(e => e.FieldKey == FieldCatalog.LastSeenDate);
        Assert.Equal(TimelineSource.ProfileDate, lastSeen.Source);
        Assert.Equal(_pier.Id, lastSeen.PlaceRecord!.Id);
        Assert.Equal("Pier 41", lastSeen.Place);
    }

    [Fact]
    public async Task A_record_sees_its_own_events_and_dates()
    {
        await Event("Envelope handed over", "2026-11-14", "22:47", _hale.Id);
        await Event("Unrelated", "2026-10-01");
        await _timeline.CreateAsync(new TimelineEventInput("Meeting at the pier", "2026-11-20", null, true, "", "", _pier.Id, []));

        var forHale = await _timeline.ListAsync(new TimelineQuery(_hale.Id));
        Assert.Equal(["Viktor Hale", "Viktor Hale", "Envelope handed over"], forHale.Select(e => e.Title));

        var forPier = await _timeline.ListAsync(new TimelineQuery(_pier.Id, IncludeProfileDates: false));
        var meeting = Assert.Single(forPier);
        Assert.Equal("Pier 41", meeting.Place); // a linked place shows the record's title
        Assert.True(meeting.IsApproximate);
    }

    [Fact]
    public async Task Events_are_validated_edited_searched_and_deleted()
    {
        await Assert.ThrowsAsync<RecordValidationException>(() => Event(" ", "2026"));
        await Assert.ThrowsAsync<RecordValidationException>(() => Event("x", "soon"));
        await Assert.ThrowsAsync<RecordValidationException>(() => Event("x", "2026", "25:00"));

        var e = await Event("Courier arrives", "2026-11-14", "9.05");
        Assert.Equal("09:05", e.Time);
        var edited = await _timeline.UpdateAsync(e.EventId!.Value, new TimelineEventInput("Courier arrives", "2026-11-14", "22:41", false, "Grey backpack", "Tram stop", null, [_hale.Id]));
        Assert.Equal("Viktor Hale", Assert.Single(edited.Records).Title);
        Assert.Single(await _timeline.ListAsync(new TimelineQuery(Text: "backpack")));
        Assert.Single(await _timeline.ListAsync(new TimelineQuery(Text: "tram")));

        await _timeline.DeleteAsync(e.EventId.Value);
        Assert.Empty(await _timeline.ListAsync(new TimelineQuery(IncludeProfileDates: false)));
    }

    [Fact]
    public async Task Deleting_a_record_removes_it_from_events()
    {
        var e = await Event("Envelope handed over", "2026-11-14", null, _hale.Id);
        await _entities.DeleteAsync(_hale.Id);
        var left = Assert.Single(await _timeline.ListAsync(new TimelineQuery()));
        Assert.Equal(e.EventId, left.EventId);
        Assert.Empty(left.Records);
    }
}
