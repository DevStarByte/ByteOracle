using System.Globalization;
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

/// <summary>The person profile: typed fields, linked records, summary sentence, identity strip, both languages.</summary>
public sealed class ProfileFieldsTests
{
    private const string Password = "correct horse battery staple";

    [AvaloniaFact]
    public async Task Person_fields_are_edited_linked_summarized_and_saved()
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
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "profile-" + Guid.NewGuid().ToString("N")), "Profiles", Password);
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);
        var northgate = await entities.CreateAsync(new EntityInput("Northgate Holdings", "", types["company"].Id, Sensitivity.Internal, [], "", ""));
        var vellmar = await entities.CreateAsync(new EntityInput("Vellmar", "", types["location"].Id, Sensitivity.Internal, [], "", ""));
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", types["person"].Id, Sensitivity.Restricted, [], "", ""));

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        Pump();
        var detail = page.Detail!;
        Assert.True(detail.IsPerson);
        Assert.True(detail.Fields.HasFields);
        Assert.Null(detail.LifeLine);
        Snap(window, "29-person-empty");

        FieldViewModel Field(string key) => detail.Fields.Fields.Single(f => f.Definition.Key == key);
        void Type(string key, string text) => Field(key).Values[^1].Text = text;

        // Plain fields, a partial-date-aware birthday, several aliases and a labelled phone number.
        Type(FieldCatalog.BirthDate, "02.03.1971");
        Type(FieldCatalog.BirthPlace, "Gdańsk");
        Type(FieldCatalog.Nationality, "Polish");
        Type(FieldCatalog.Gender, "male");
        Type(FieldCatalog.Occupation, "Logistics consultant");
        Type(FieldCatalog.Aliases, "the broker");
        Field(FieldCatalog.Aliases).AddValueCommand.Execute(null);
        Type(FieldCatalog.Aliases, "V. Hale");
        Type(FieldCatalog.Phone, "+49 151 0000000");
        Field(FieldCatalog.Phone).Values[0].Label = "mobile";

        var birthday = Field(FieldCatalog.BirthDate).Values[0];
        var age = new PartialDate(1971, 3, 2).AgeOn(DateOnly.FromDateTime(DateTime.Today));
        Assert.Equal($"2 March 1971, {age} years old", birthday.Hint);

        // Linked fields: typing offers matching records of the right type; picking links them.
        await PickAsync(Field(FieldCatalog.Residence).Values[0], "Vell", vellmar.Id);
        await PickAsync(Field(FieldCatalog.Employer).Values[0], "North", northgate.Id);

        Assert.Equal("Also known as the broker, V. Hale", detail.AliasesLine);
        Assert.Equal($"{age}, born 2 March 1971 in Gdańsk. Lives in Vellmar.", detail.LifeLine);
        Assert.Equal("Logistics consultant at", detail.WorkPrefix);
        Assert.True(detail.Employer!.IsLinked);
        Assert.StartsWith("P<POLHALE<<VIKTOR<<<", detail.MrzLine1, StringComparison.Ordinal);
        Assert.Equal(44, detail.MrzLine1!.Length);
        Assert.Equal(44, detail.MrzLine2!.Length);
        Assert.Contains("POL710302", detail.MrzLine2, StringComparison.Ordinal);

        // A date that cannot be read is explained and not saved; everything else is.
        Type(FieldCatalog.DeathDate, "someday");
        Assert.True(Field(FieldCatalog.DeathDate).Values[0].IsInvalid);
        await detail.FlushAsync();
        Assert.Equal(SaveState.Saved, detail.SaveState);
        var saved = (await entities.GetAsync(hale.Id))!.FieldValues;
        Assert.Equal("1971-03-02", saved[FieldCatalog.BirthDate].Single().Text);
        Assert.Equal(["the broker", "V. Hale"], saved[FieldCatalog.Aliases].Select(v => v.Text));
        Assert.Equal("mobile", saved[FieldCatalog.Phone].Single().Label);
        Assert.Equal(vellmar.Id, saved[FieldCatalog.Residence].Single().LinkedId);
        Assert.False(saved.ContainsKey(FieldCatalog.DeathDate));

        // Linked fields made connections, so the network and the connections panel show them.
        var links = await services.GetRequiredService<IRelationshipService>().ListForAsync(hale.Id);
        Assert.Contains(links, l => l.Type.Key == "works_for" && l.Other.Id == northgate.Id);
        Assert.Contains(links, l => l.Type.Key == "lives_in" && l.Other.Id == vellmar.Id);
        Assert.False(detail.Connections!.IsEmpty); // the panel picked up the new connections
        Type(FieldCatalog.DeathDate, string.Empty);
        await detail.FlushAsync();
        Snap(window, "30-person-profile");

        // German: labels, hints and the sentence follow the language.
        try
        {
            Loc.Instance.Culture = CultureInfo.GetCultureInfo("de");
            Pump();
            Assert.Equal("Geburtsdatum", Field(FieldCatalog.BirthDate).Label);
            Assert.Equal($"{age}, geb. 2. März 1971 in Gdańsk. Wohnt in Vellmar.", detail.LifeLine);
            Snap(window, "31-person-profile-de");
        }
        finally
        {
            Loc.Instance.Culture = CultureInfo.GetCultureInfo("en");
            Pump();
        }

        // Reopening shows what was saved; the record was not touched by opening it.
        var updated = (await entities.GetAsync(hale.Id))!.UpdatedAtUtc;
        await page.OpenAsync(northgate.Id);
        await page.OpenAsync(hale.Id);
        Pump();
        Assert.Equal($"{age}, born 2 March 1971 in Gdańsk. Lives in Vellmar.", page.Detail!.LifeLine);
        Assert.Equal(SaveState.Saved, page.Detail.SaveState);
        await page.FlushAsync();
        Assert.Equal(updated, (await entities.GetAsync(hale.Id))!.UpdatedAtUtc);

        // Companies get their own fields; switching type keeps the person's values on record.
        Assert.Contains(page.Rows, r => r.Id == northgate.Id);
        await page.OpenAsync(northgate.Id);
        Assert.False(page.Detail!.IsPerson);
        Assert.Contains(page.Detail.Fields.Fields, f => f.Definition.Key == FieldCatalog.Headquarters);
        Assert.False(page.Detail.HasMrz);

        vault.Lock();
        Pump();
        window.Close();
    }

    private static async Task PickAsync(FieldValueViewModel value, string typed, Guid expected)
    {
        value.IsEditing = true;
        value.Text = typed;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!value.HasSuggestions && DateTime.UtcNow < deadline)
        {
            await Task.Delay(30);
            Pump();
        }

        var suggestion = Assert.Single(value.Suggestions);
        Assert.Equal(expected, suggestion.Candidate.Hit.Id);
        value.PickCommand.Execute(suggestion.Candidate);
        value.IsEditing = false;
        Assert.Equal(expected, value.LinkedId);
    }
}
