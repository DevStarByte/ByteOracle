using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>Timeline page: profile dates, adding and editing events, filtering by record from a profile.</summary>
public sealed class TimelineTests
{
    [AvaloniaFact]
    public async Task Events_are_added_grouped_and_filtered_by_record()
    {
        using var services = App.ConfigureServices(new FilePlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 900,
        };
        window.Show();
        var vault = services.GetRequiredService<IVaultService>();
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "timeline-" + Guid.NewGuid().ToString("N")), "Timeline", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);
        var pier = await entities.CreateAsync(new EntityInput("Pier 41", "", types["location"].Id, Sensitivity.Internal, [], "", ""));
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", types["person"].Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [FieldCatalog.BirthDate] = [new("1971-03-02")] }));
        await entities.CreateAsync(new EntityInput("Unknown courier", "", types["person"].Id, Sensitivity.Internal, [], "", ""));

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Timeline");
        var timeline = Assert.IsType<TimelineViewModel>(shell.CurrentPage);
        await timeline.ActivateAsync();
        var born = Assert.Single(timeline.Items);
        Assert.True(born.IsProfileDate);
        Assert.Equal("Date of birth", born.Subtitle);

        async Task Settle()
        {
            await Task.Delay(300);
            Pump();
        }

        // New event with a time, a linked place and two people.
        timeline.NewEventCommand.Execute(null);
        timeline.EditTitle = "Envelope handed over";
        timeline.EditDate = "14.11.2026";
        timeline.EditTime = "22:47";
        timeline.EditNotes = "Grey backpack, arrived on foot.";
        timeline.EditPlace = "Pier";
        await Settle();
        timeline.PickPlaceCommand.Execute(Assert.Single(timeline.PlaceCandidates));
        foreach (var name in new[] { "Hale", "courier" })
        {
            timeline.InvolvedQuery = name;
            await Settle();
            timeline.AddInvolvedCommand.Execute(timeline.InvolvedCandidates.First(c => c.Hit.Kind == Domain.Objects.ObjectKind.Entity));
        }

        await timeline.SaveCommand.ExecuteAsync(null);
        Assert.False(timeline.IsEditorOpen);

        timeline.NewEventCommand.Execute(null);
        timeline.EditTitle = "Investigation opened";
        timeline.EditDate = "2026-09";
        await timeline.SaveCommand.ExecuteAsync(null);

        timeline.NewEventCommand.Execute(null);
        timeline.EditTitle = "Bad time";
        timeline.EditDate = "2026-11-15";
        timeline.EditTime = "25:99";
        await timeline.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(timeline.ErrorMessage);
        timeline.CloseEditorCommand.Execute(null);

        Assert.Equal(["Viktor Hale", "Investigation opened", "Envelope handed over"], timeline.Items.Select(i => i.Title));
        Assert.True(timeline.Items[0].ShowYear);
        Assert.True(timeline.Items[1].ShowYear);
        Assert.False(timeline.Items[2].ShowYear);
        Assert.True(timeline.Items[2].ShowMonth);
        var handover = timeline.Items[2];
        Assert.Equal("Pier 41", handover.Entry.Place);
        Assert.Equal(2, handover.Records.Count);
        Assert.Equal("22:47", handover.TimeLabel);
        Snap(window, "35-timeline");

        // Editing an event opens it in the editor.
        await timeline.OpenItemCommand.ExecuteAsync(handover);
        Assert.True(timeline.IsEditingExisting);
        Assert.Equal("Envelope handed over", timeline.EditTitle);
        timeline.CloseEditorCommand.Execute(null);

        // From Hale's profile: the timeline shows only what involves him.
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        await page.Detail!.Connections!.ShowInTimelineCommand.ExecuteAsync(null);
        Pump();
        Assert.Same(timeline, shell.CurrentPage);
        Assert.Equal("Viktor Hale", timeline.RecordFilter!.Ref.Title);
        Assert.Equal(["Viktor Hale", "Envelope handed over"], timeline.Items.Select(i => i.Title));

        // Text filter and hiding profile dates.
        await timeline.ClearRecordFilterCommand.ExecuteAsync(null);
        timeline.IncludeProfileDates = false;
        timeline.FilterText = "backpack";
        await Settle();
        Assert.Equal(["Envelope handed over"], timeline.Items.Select(i => i.Title));

        vault.Lock();
        Pump();
        window.Close();
    }
}
