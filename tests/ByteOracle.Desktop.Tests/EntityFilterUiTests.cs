using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Settings;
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

/// <summary>Entity filters on the page: conditions, tags, sensitivity, saved views stored in the vault.</summary>
public sealed class EntityFilterUiTests
{
    [AvaloniaFact]
    public async Task Filters_narrow_the_list_and_views_are_saved_in_the_vault()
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
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "filters-" + Guid.NewGuid().ToString("N")), "Filters", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var person = (await entities.ListTypesAsync()).Single(t => t.Key == "person").Id;
        Task Add(string name, Sensitivity s, string[] tags, string residence, string born) => entities.CreateAsync(new EntityInput(name, "", person, s, tags, "", "",
            new Dictionary<string, IReadOnlyList<FieldValue>> { [FieldCatalog.Residence] = [new(residence)], [FieldCatalog.BirthDate] = [new(born)] }));
        await Add("Viktor Hale", Sensitivity.Restricted, ["suspect"], "Hafenstraße 12, Vellmar", "1971-03-02");
        await Add("Mara Lindqvist", Sensitivity.Confidential, ["logistics"], "Vellmar", "1984-07");
        await Add("Jonas Brandt", Sensitivity.Restricted, ["suspect"], "Rostock", "1979");

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        Assert.Equal(3, page.Rows.Count);

        async Task Settle()
        {
            await Task.Delay(300);
            Pump();
        }

        var filter = page.Filter;
        filter.ToggleCommand.Execute(null);
        filter.AddConditionCommand.Execute(null);
        var condition = filter.Conditions[0];
        condition.Field = condition.Fields.Single(f => f.Key == FieldCatalog.Residence);
        condition.Value = "vellmar";
        await Settle();
        Assert.Equal(["Mara Lindqvist", "Viktor Hale"], page.Rows.Select(r => r.Item.Title).Order());

        filter.TagToAdd = "suspect";
        await Settle();
        Assert.Equal(["Viktor Hale"], page.Rows.Select(r => r.Item.Title));
        Assert.Equal(2, filter.ActiveCount);
        Snap(window, "34-entity-filters");

        filter.ViewName = "Vellmar suspects";
        await page.SaveViewCommand.ExecuteAsync(null);
        Assert.Single(filter.Views);

        filter.ClearCommand.Execute(null);
        await Settle();
        Assert.Equal(3, page.Rows.Count);

        // Born before 1980 and restricted.
        filter.AddConditionCommand.Execute(null);
        filter.Conditions[0].Field = filter.Conditions[0].Fields.Single(f => f.Key == FieldCatalog.BirthDate);
        filter.Conditions[0].Operator = filter.Conditions[0].Operators.Single(o => o.Value == FieldOperator.Before);
        filter.Conditions[0].Value = "1980";
        filter.Sensitivities.Single(s => s.Choice.Value == Sensitivity.Restricted).IsOn = true;
        await Settle();
        Assert.Equal(["Jonas Brandt", "Viktor Hale"], page.Rows.Select(r => r.Item.Title).Order());

        // The saved view restores its own filter, and it is stored (encrypted) in the vault.
        await page.ApplyViewCommand.ExecuteAsync(filter.Views[0]);
        await Settle();
        Assert.Equal(["Viktor Hale"], page.Rows.Select(r => r.Item.Title));
        var stored = await services.GetRequiredService<IVaultSettings>().GetAsync(VaultSettingKeys.SavedEntityViews);
        Assert.Equal("Vellmar suspects", Assert.Single(stored).Name);

        vault.Lock();
        Pump();
        window.Close();
    }
}
