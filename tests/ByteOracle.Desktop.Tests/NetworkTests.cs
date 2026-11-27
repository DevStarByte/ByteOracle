using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Graph;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.Tests;

/// <summary>Network page: whole vault, neighbourhood, filters, expand, path finding, show-in-network.</summary>
public sealed class NetworkTests
{
    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(TestEnvironment.Home, "screenshots");

    [AvaloniaFact]
    public async Task Network_page_shows_filters_expands_and_finds_paths()
    {
        MotionPreference.Reduced = true; // layout computed in one go, so positions are final for the screenshot
        try
        {
            await RunAsync();
        }
        finally
        {
            MotionPreference.Reduced = false;
        }
    }

    private static async Task RunAsync()
    {
        using var services = App.ConfigureServices(new TestPlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 900,
        };
        window.Show();
        await services.GetRequiredService<IVaultService>().CreateAsync(Path.Combine(TestEnvironment.Home, "net-" + Guid.NewGuid().ToString("N")), "Network", "correct horse battery staple");
        Pump();

        // A chain Hale - Northgate - Helix - Pier 41, plus Lindqvist works for Helix, a dossier about Hale, and a loner.
        var entities = services.GetRequiredService<IEntityService>();
        var links = services.GetRequiredService<IRelationshipService>();
        var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);
        var rtypes = (await links.ListTypesAsync()).ToDictionary(t => t.Key);
        async Task<Guid> Make(string name, string type) =>
            (await entities.CreateAsync(new EntityInput(name, "", types[type].Id, Sensitivity.Internal, [], "", ""))).Id;
        var hale = await Make("Viktor Hale", "person");
        var northgate = await Make("Northgate Holdings", "company");
        var helix = await Make("Helix Logistics", "company");
        var pier = await Make("Pier 41", "location");
        var lindqvist = await Make("Mara Lindqvist", "person");
        var loner = await Make("Unknown courier", "person");
        var dossier = (await services.GetRequiredService<IDossierService>().CreateAsync(
            new DossierInput("Harbour network", "", DossierStatus.Active, Sensitivity.Confidential, null, [], "", ""))).Id;
        async Task Link(Guid a, Guid b, string type, int confidence = 70) =>
            await links.CreateAsync(new RelationshipInput(a, b, rtypes[type].Id, "", confidence, null, null));
        await Link(hale, northgate, "associated", 60);
        await Link(northgate, helix, "owns", 95);
        await Link(helix, pier, "located_at", 100);
        await Link(lindqvist, helix, "works_for", 85);
        await Link(hale, dossier, "subject_of", 90);

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Graph");
        var network = Assert.IsType<NetworkViewModel>(shell.CurrentPage);
        await network.ActivateAsync();
        Pump();

        // Whole vault: every record, five links.
        Assert.Equal(7, network.Nodes.Count);
        Assert.Equal(5, network.GraphEdges.Count);
        var graph = window.GetVisualDescendants().OfType<NetworkGraph>().Single();
        Assert.False(graph.IsSimulating); // reduced motion: laid out immediately
        Snap(window, "19-network-vault");

        // Neighbourhood of Hale, one step: Hale, Northgate, dossier.
        network.Mode = network.Modes.Single(m => !m.WholeVault);
        network.Depth = network.Depths.Single(d => d.Depth == 1);
        await network.ShowAsync(hale);
        Pump();
        Assert.Equal(3, network.Nodes.Count);
        Assert.Equal(hale, network.SelectedId);

        // Expand Northgate adds Helix.
        await network.ExpandCommand.ExecuteAsync(northgate);
        Assert.Contains(network.Nodes, n => n.Id == helix);

        // Filtering out "owns" removes that link from the next load.
        network.TypeFilters.Single(t => t.Type.Key == "owns").IsOn = false;
        await Task.Delay(50);
        Pump();
        Assert.DoesNotContain(network.GraphEdges, e => e.Label == "owns");
        network.TypeFilters.Single(t => t.Type.Key == "owns").IsOn = true;
        await Task.Delay(50);
        Pump();

        // Path from Hale to Pier 41 runs over three links and is highlighted.
        network.SelectedId = hale;
        var target = (await services.GetRequiredService<ISearchService>().SearchAsync("Pier 41", SearchScope.All, 1)).Single();
        await network.FindPathCommand.ExecuteAsync(new LinkCandidate(target));
        Pump();
        Assert.Equal(3, network.PathEdges.Count);
        Assert.Contains(network.Nodes, n => n.Id == pier);
        Snap(window, "20-network-path");

        // No path to the loner.
        var lonely = (await services.GetRequiredService<ISearchService>().SearchAsync("courier", SearchScope.All, 1)).Single();
        await network.FindPathCommand.ExecuteAsync(new LinkCandidate(lonely));
        Assert.Empty(network.PathEdges);
        Assert.NotNull(network.PathMessage);

        // "Show in network" from a record's connections panel.
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(lindqvist);
        await page.Detail!.Connections!.ShowInNetworkCommand.ExecuteAsync(null);
        Pump();
        Assert.IsType<NetworkViewModel>(shell.CurrentPage);
        Assert.Equal(lindqvist, network.SelectedId);

        window.Close();
        services.GetRequiredService<IVaultService>().Lock();
    }

    private static void Pump()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Snap(MainWindow window, string name)
    {
        Pump();
        Directory.CreateDirectory(ShotDir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(ShotDir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
