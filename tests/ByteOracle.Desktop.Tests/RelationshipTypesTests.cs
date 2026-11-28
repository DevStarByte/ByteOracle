using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>
/// Relationship types tab: a custom type is created and offered in the connections panel; built-in
/// labels are translated; the Network page's quick filters; deleting a type moves its links.
/// </summary>
public sealed class RelationshipTypesTests
{
    [AvaloniaFact]
    public async Task Custom_relationship_types_family_links_and_quick_filters()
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
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "reltypes-" + Guid.NewGuid().ToString("N")), "Rel", "correct horse battery staple");
        Pump();
        var shell = Assert.IsType<ShellViewModel>(main.Content);

        // A one-way custom type on the second tab.
        shell.Navigate("Types");
        var page = Assert.IsType<EntityTypesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        page.Tab = page.Tabs[1];
        Assert.True(page.ShowRelationships);
        var rel = page.Relationships;
        Assert.Contains(rel.Types, t => t.Info.Key == "married_to");
        Assert.DoesNotContain(rel.Types, t => t.Info.IsManaged);
        rel.NewCommand.Execute(null);
        rel.Name = "godparent of";
        rel.IsDirected = true;
        await rel.SaveCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Get("RelTypes.Error.inverse"), rel.ErrorMessage);
        rel.InverseName = "godchild of";
        Assert.Equal("A godparent of B · B godchild of A", rel.Example);
        await rel.SaveCommand.ExecuteAsync(null);
        Assert.Null(rel.ErrorMessage);
        Assert.Equal("godparent of ⇄ godchild of", rel.Selected!.Reading);
        Pump();
        Snap(window, "40-relationship-types");

        // Built-in types: only color can change.
        rel.Selected = rel.Types.Single(t => t.Info.Key == "child_of");
        Assert.True(rel.IsBuiltIn);
        Assert.False(rel.CanRename);
        Assert.False(rel.CanDelete);

        // The connections panel offers both readings of the new type, and German labels for built-ins.
        var entities = services.GetRequiredService<IEntityService>();
        var person = (await entities.ListTypesAsync()).Single(t => t.Key == "person").Id;
        var anna = await entities.CreateAsync(new EntityInput("Anna", "", person, Sensitivity.Internal, [], "", ""));
        var tom = await entities.CreateAsync(new EntityInput("Tom", "", person, Sensitivity.Internal, [], "", ""));
        var links = services.GetRequiredService<IRelationshipService>();
        var connections = new ConnectionsViewModel(anna.Id, links, services.GetRequiredService<ByteOracle.Application.Search.ISearchService>(),
            services.GetRequiredService<RecordNavigator>(), services.GetRequiredService<INotifier>());
        await connections.LoadAsync();
        Assert.Contains(connections.Phrases, p => p.Label == "godparent of");
        Assert.Contains(connections.Phrases, p => p.Label == "godchild of");
        Assert.Contains(connections.Phrases, p => p.Label == "married to");
        Assert.Contains(connections.Phrases, p => p.Label == "parent of");

        var types = (await links.ListTypesAsync()).ToDictionary(t => t.Key);
        await links.CreateAsync(new RelationshipInput(anna.Id, tom.Id, types["married_to"].Id, "", 100, null, null));
        await links.CreateAsync(new RelationshipInput(anna.Id, tom.Id, types["colleague_of"].Id, "", 100, null, null));
        Loc.Instance.Culture = System.Globalization.CultureInfo.GetCultureInfo("de");
        try
        {
            Assert.Equal("verheiratet mit", RecordLabels.Relationship(types["married_to"]));
            Assert.Equal("Elternteil von", RecordLabels.Relationship(types["child_of"], inverse: true));
            Assert.Equal("godchild of", RecordLabels.Relationship((await links.ListTypesAsync()).Single(t => t.Label == "godparent of"), inverse: true));
        }
        finally
        {
            Loc.Instance.Culture = System.Globalization.CultureInfo.GetCultureInfo("en");
        }

        // Network: the new type shows up as a filter; "Family" keeps only family ties.
        shell.Navigate("Graph");
        var network = Assert.IsType<NetworkViewModel>(shell.CurrentPage);
        await network.ActivateAsync();
        Assert.Contains(network.TypeFilters, t => t.Label == "godparent of");
        await network.ApplyPresetCommand.ExecuteAsync(network.Presets.Single(p => p.Name == "family"));
        Assert.True(network.TypeFilters.Single(t => t.Type.Key == "married_to").IsOn);
        Assert.False(network.TypeFilters.Single(t => t.Type.Key == "colleague_of").IsOn);
        Assert.Single(network.GraphEdges);
        await network.ApplyPresetCommand.ExecuteAsync(network.Presets.Single(p => p.Name == "all"));
        Assert.Equal(2, network.GraphEdges.Count);

        // Deleting the custom type moves its links.
        var godparent = types.Values.Single(t => t.Label == "godparent of");
        await links.CreateAsync(new RelationshipInput(anna.Id, tom.Id, godparent.Id, "", 100, null, null));
        shell.Navigate("Types");
        await page.ActivateAsync();
        rel.Selected = rel.Types.Single(t => t.Info.Id == godparent.Id);
        Assert.True(rel.NeedsMoveTarget);
        await rel.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Get("RelTypes.ChooseMoveTarget"), rel.ErrorMessage);
        rel.MoveTarget = rel.MoveTargets.Single(t => t.Info.Key == "knows");
        var deleting = rel.DeleteCommand.ExecuteAsync(null);
        Pump();
        services.GetRequiredService<DialogService>().Current!.ConfirmCommand.Execute(null);
        await deleting;
        Assert.DoesNotContain(rel.Types, t => t.Info.Id == godparent.Id);
        Assert.Contains(await links.ListForAsync(anna.Id), l => l.Type.Key == "knows");

        vault.Lock();
        Pump();
        window.Close();
    }
}
