using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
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

/// <summary>Map page: placed and unplaced locations, connected records, placing by click, lines between places.</summary>
public sealed class MapTests
{
    [AvaloniaFact]
    public async Task Locations_appear_on_the_map_and_can_be_placed_by_clicking()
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
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "map-" + Guid.NewGuid().ToString("N")), "Map", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);
        var vellmar = await entities.CreateAsync(new EntityInput("Vellmar", "", types["location"].Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [FieldCatalog.Coordinates] = [new("54.31 N, 13.09 E")] }));
        var pier = await entities.CreateAsync(new EntityInput("Pier 41", "", types["location"].Id, Sensitivity.Internal, [], "", ""));
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", types["person"].Id, Sensitivity.Internal, [], "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [FieldCatalog.Residence] = [new("x", LinkedId: vellmar.Id)] }));
        var links = services.GetRequiredService<IRelationshipService>();
        var associated = (await links.ListTypesAsync()).Single(t => t.Key == "associated");
        await links.CreateAsync(new RelationshipInput(hale.Id, pier.Id, associated.Id, "", 60, null, null));

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Map");
        var map = Assert.IsType<MapViewModel>(shell.CurrentPage);
        await map.ActivateAsync();
        Pump();
        var marker = Assert.Single(map.Markers);
        Assert.Equal(54.31, marker.Latitude, 3);
        Assert.Equal(1, marker.Count); // Hale lives there
        Assert.Equal("Pier 41", Assert.Single(map.Unplaced).Title);

        // Place Pier 41 by clicking on the map.
        map.StartPlacingCommand.Execute(map.Unplaced[0]);
        Assert.True(map.IsPlacing);
        await map.MapClickedAsync(54.3049, 13.1123);
        Assert.False(map.IsPlacing);
        Assert.Equal(2, map.Markers.Count);
        Assert.Empty(map.Unplaced);
        Assert.Equal("54.3049 N, 13.1123 E", (await entities.GetAsync(pier.Id))!.FieldValues[FieldCatalog.Coordinates].Single().Text);

        // Selecting Vellmar lists Hale and draws a line to Pier 41, where Hale is connected too.
        map.SelectedId = vellmar.Id;
        Assert.Equal("Viktor Hale", Assert.Single(map.Selected!.Connected).Ref.Title);
        var line = Assert.Single(map.Links);
        Assert.Equal(pier.Id, line.ToId);
        Snap(window, "36-map");

        vault.Lock();
        Pump();
        window.Close();
    }
}
