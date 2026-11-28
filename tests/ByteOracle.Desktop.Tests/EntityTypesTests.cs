using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>Types &amp; fields page: a new type with custom fields, used on a record; custom fields on a built-in type; deleting a type.</summary>
public sealed class EntityTypesTests
{
    [AvaloniaFact]
    public async Task Custom_types_and_fields_are_created_used_and_deleted()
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
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "types-" + Guid.NewGuid().ToString("N")), "Types", "correct horse battery staple");
        Pump();
        var shell = Assert.IsType<ShellViewModel>(main.Content);

        // A new type "Vehicle" with three fields; an empty extra row is ignored.
        shell.Navigate("Types");
        var types = Assert.IsType<EntityTypesViewModel>(shell.CurrentPage);
        await types.ActivateAsync();
        Assert.Equal(6, types.Types.Count);
        types.NewCommand.Execute(null);
        types.Name = "Vehicle";
        types.PickIconCommand.Execute(types.IconChoices.Single(i => i.Kind == "car"));
        types.Fields[0].Label = "Licence plate";
        types.AddFieldCommand.Execute(null);
        types.Fields[1].Label = "Seats";
        types.Fields[1].Kind = types.Kinds.Single(k => k.Value == FieldKind.Number);
        types.AddFieldCommand.Execute(null);
        types.Fields[2].Label = "Sighted";
        types.Fields[2].Kind = types.Kinds.Single(k => k.Value == FieldKind.Date);
        types.Fields[2].Multiple = true;
        types.AddFieldCommand.Execute(null);
        await types.SaveCommand.ExecuteAsync(null);
        Assert.Null(types.ErrorMessage);
        Assert.Equal("Vehicle", types.Selected!.Label);
        Assert.Equal(3, types.Selected.Info.Fields.Count);
        Snap(window, "32-types-editor");

        // A field of our own on the built-in Person type.
        types.Selected = types.Types.Single(t => t.Info.Key == "person");
        Assert.False(types.CanRename);
        types.AddFieldCommand.Execute(null);
        types.Fields[^1].Label = "Shoe size";
        types.Fields[^1].Kind = types.Kinds.Single(k => k.Value == FieldKind.Number);
        await types.SaveCommand.ExecuteAsync(null);

        // Use it: a Vehicle record gets the custom fields on its profile.
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        var vehicleFilter = page.Filters.Single(f => f.Label == "Vehicle");
        await page.SelectFilterCommand.ExecuteAsync(vehicleFilter);
        await page.CreateCommand.ExecuteAsync(null);
        var detail = page.Detail!;
        Assert.Equal("Vehicle", detail.Type!.Label);
        var fields = detail.Fields.Fields.ToDictionary(f => f.Label);
        Assert.Equal(["Licence plate", "Seats", "Sighted"], fields.Keys);
        detail.Title = "Grey sedan";
        fields["Licence plate"].Values[0].Text = "VL-7 4411";
        fields["Seats"].Values[0].Text = "five";
        Assert.True(fields["Seats"].Values[0].IsInvalid);
        fields["Seats"].Values[0].Text = "5";
        fields["Sighted"].Values[0].Text = "2026-11-14";
        fields["Sighted"].AddValueCommand.Execute(null);
        fields["Sighted"].Values[1].Text = "24.11.2026";
        await detail.FlushAsync();
        Assert.Equal(SaveState.Saved, detail.SaveState);
        var saved = (await services.GetRequiredService<IEntityService>().GetAsync(detail.Id))!;
        Assert.Equal(["2026-11-14", "2026-11-24"], saved.FieldValues.Values.Single(v => v.Count == 2).Select(v => v.Text));
        Snap(window, "33-custom-type-profile");

        await page.SelectFilterCommand.ExecuteAsync(page.Filters[0]);
        await page.CreateCommand.ExecuteAsync(null);
        page.Detail!.Type = page.Detail.Types.Single(t => t.Info.Key == "person");
        Assert.Contains(page.Detail.Fields.Fields, f => f.Label == "Shoe size");

        // Delete Vehicle: its record has to move somewhere first.
        shell.Navigate("Types");
        await types.ActivateAsync();
        types.Selected = types.Types.Single(t => t.Label == "Vehicle");
        Assert.True(types.NeedsMoveTarget);
        await types.DeleteCommand.ExecuteAsync(null);
        Assert.NotNull(types.ErrorMessage);
        types.MoveTarget = types.MoveTargets.Single(t => t.Info.Key == "company");
        var deleting = types.DeleteCommand.ExecuteAsync(null);
        Pump();
        services.GetRequiredService<DialogService>().Current!.ConfirmCommand.Execute(null);
        await deleting;
        Assert.DoesNotContain(types.Types, t => t.Label == "Vehicle");
        Assert.Equal("company", (await services.GetRequiredService<IEntityService>().GetAsync(detail.Id))!.Type.Key);

        vault.Lock();
        Pump();
        window.Close();
    }
}
