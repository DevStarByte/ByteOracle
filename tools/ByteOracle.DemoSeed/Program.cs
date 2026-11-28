// Creates a demo vault with a fictional investigation so ByteOracle can be explored without typing data in.
//
//   dotnet run --project tools/ByteOracle.DemoSeed -- [--folder <path>] [--password <password>] [--force]
//
// An existing vault in the target folder is deleted first (password-verified, vault files only).
// --force removes it even if its password differs, as long as the folder holds only vault files.
// All people, companies and places are invented. Uses the same services as the desktop app.
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using ByteOracle.Application.Records;
using ByteOracle.Application.Search;
using ByteOracle.Application.Vault;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Editor.Model;
using ByteOracle.Infrastructure;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var options = ParseArgs(args);
var home = Environment.GetEnvironmentVariable("BYTEORACLE_HOME");
var dataDir = home is { Length: > 0 } ? Path.Combine(home, "data") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ByteOracle");
var configDir = home is { Length: > 0 } ? Path.Combine(home, "config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ByteOracle");
var folder = Path.GetFullPath(options.GetValueOrDefault("folder") ?? Path.Combine(dataDir, "vaults", "Demo - Operation Nightfall"));
var password = options.GetValueOrDefault("password") ?? "nightfall-demo-2026";

var services = new ServiceCollection()
    .AddLogging()
    .AddByteOracleInfrastructure()
    .BuildServiceProvider();

var vault = services.GetRequiredService<IVaultService>();

// Replace an existing demo vault: same safe deletion as the app (password-verified, vault files only).
if (vault.IsVault(folder) && vault.IsInUse(folder))
{
    // Replacing a vault that ByteOracle has open would pull the database out from under it.
    Console.Error.WriteLine("The demo vault is open in ByteOracle. Lock it there (Ctrl+L) or close the app, then run this again.");
    return 1;
}

if (vault.IsVault(folder))
{
    Console.WriteLine($"Deleting existing vault at {folder}…");
    try
    {
        await vault.DeleteAsync(folder, password);
    }
    catch (InvalidCredentialsException) when (options.ContainsKey("force"))
    {
        if (!ForceDelete(folder))
        {
            Console.Error.WriteLine("The folder contains files that are not part of a vault; not deleting it.");
            return 1;
        }
    }
    catch (InvalidCredentialsException)
    {
        Console.Error.WriteLine("The existing vault has a different password. Pass it with --password, or add --force to remove it anyway.");
        return 1;
    }
}
else if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
{
    Console.Error.WriteLine($"{folder} is not empty and is not a vault; choose another --folder.");
    return 1;
}

Console.WriteLine("Creating vault (calibrating Argon2id, a few seconds)…");
var created = await vault.CreateAsync(folder, "Demo - Operation Nightfall", password);

var dossiers = services.GetRequiredService<IDossierService>();
var entities = services.GetRequiredService<IEntityService>();
var taxonomy = services.GetRequiredService<ITaxonomyService>();
var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);

// ------------------------------------------------------------------ entities
var e = new Dictionary<string, Guid>();

async Task Entity(string key, string name, string type, string summary, Sensitivity sensitivity, string[] tags, EditorDocument? notes = null, bool pinned = false)
{
    notes ??= new EditorDocument([Block.Paragraph(summary)]);
    var r = await entities.CreateAsync(new EntityInput(name, summary, types[type].Id, sensitivity, tags,
        EditorDocumentSerializer.Serialize(notes), EditorDocumentSerializer.ToPlainText(notes)));
    if (pinned)
    {
        await entities.SetPinnedAsync(r.Id, true);
    }

    e[key] = r.Id;
}

await Entity("hale", "Viktor Hale", "person", "Suspected organiser of the harbour network. Never signs anything himself.", Sensitivity.Restricted, ["suspect", "smuggling"],
    Doc(H2("Profile"),
        P(T("Born 1971. Former shipping broker, now listed as "), B("consultant"), T(" for Northgate Holdings.")),
        Bullet("Drives a dark grey sedan, plate partially known: VL-7…"),
        Bullet("Meets contacts at Café Brücke, usually Tuesdays before 09:00"),
        H3("Open questions"),
        Check("Confirm link to Blue Lantern", true),
        Check("Identify second phone number", false)),
    pinned: true);
await Entity("lindqvist", "Mara Lindqvist", "person", "Logistics manager at Helix; signs the night manifests.", Sensitivity.Confidential, ["logistics"]);
await Entity("brandt", "Jonas Brandt", "person", "Customs officer on the Pier 41 night shift. Possible insider.", Sensitivity.Restricted, ["customs", "insider"]);
await Entity("sokolova", "Elena Sokolova", "person", "External accountant for Northgate Holdings and two of its subsidiaries.", Sensitivity.Confidential, ["finance"]);
await Entity("anna", "Anna Hale", "person", "Viktor Hale's wife. Runs a gallery in Vellmar; no known role in the business.", Sensitivity.Confidential, ["family"]);
await Entity("erik", "Erik Hale", "person", "Viktor Hale's father. Retired harbour pilot, knows everyone at the docks.", Sensitivity.Internal, ["family"]);
await Entity("courier", "Unknown courier", "person", "Delivers envelopes to Pier 41 every second Thursday. Identity unconfirmed.", Sensitivity.Internal, ["unverified"]);
await Entity("helix", "Helix Logistics GmbH", "company", "Freight forwarder operating warehouse 41. Ownership via Northgate.", Sensitivity.Internal, ["logistics", "shell-company"]);
await Entity("northgate", "Northgate Holdings Ltd.", "company", "Holding company with three subsidiaries and no visible operations.", Sensitivity.Confidential, ["shell-company", "finance"], pinned: true);
await Entity("aurora", "Aurora Maritime", "company", "Operator of the vessel MV Aurora, regular caller at Vellmar harbour.", Sensitivity.Internal, ["maritime"]);
await Entity("portauthority", "Vellmar Port Authority", "organization", "Public body managing berths, customs liaison and security at Vellmar harbour.", Sensitivity.Unrestricted, ["harbour"]);
await Entity("pier41", "Pier 41 warehouse", "location", "Bonded warehouse in the Vellmar harbour district, leased to Helix Logistics.", Sensitivity.Internal, ["harbour"]);
await Entity("vellmar", "Vellmar", "location", "Harbour town on the north coast. Most of the people in this case live here.", Sensitivity.Unrestricted, ["harbour"]);
await Entity("cafe", "Café Brücke", "location", "Café opposite the harbour gate. Used for meetings.", Sensitivity.Internal, ["meeting-point"]);
await Entity("lantern", "Blue Lantern", "group", "Loose network of dock workers and drivers moving goods off the books.", Sensitivity.Restricted, ["smuggling", "suspect"]);
await Entity("nightfall", "Operation Nightfall", "project", "Umbrella investigation into undeclared cargo at Vellmar harbour.", Sensitivity.Confidential, ["smuggling"]);

// ------------------------------------------------------------------ dossiers
Mention M(string key, string label) => new(e[key], label);

var crime = await taxonomy.CreateCategoryAsync("Organised crime");
var finance = await taxonomy.CreateCategoryAsync("Financial");
var logistics = await taxonomy.CreateCategoryAsync("Logistics");
var d = new Dictionary<string, Guid>();

async Task Dossier(string key, string title, string summary, DossierStatus status, Sensitivity sensitivity, Guid? category, string[] tags, EditorDocument notes, bool pinned = false, bool archived = false)
{
    var r = await dossiers.CreateAsync(new DossierInput(title, summary, status, sensitivity, category, tags,
        EditorDocumentSerializer.Serialize(notes), EditorDocumentSerializer.ToPlainText(notes)));
    if (pinned)
    {
        await dossiers.SetPinnedAsync(r.Id, true);
    }

    if (archived)
    {
        await dossiers.SetArchivedAsync(r.Id, true);
    }

    d[key] = r.Id;
}

await Dossier("harbour", "Harbour smuggling network", "Undeclared cargo moved through Pier 41 at night, relabelled before customs inspection.",
    DossierStatus.Active, Sensitivity.Confidential, crime.Id, ["smuggling", "harbour", "Vellmar"],
    Doc(H1("Harbour smuggling network"),
        P(T("Containers arriving on "), B("MV Aurora"), T(" are moved into "), M("pier41", "Pier 41 warehouse"), T(" between 01:00 and 04:00 and relabelled before the morning customs check.")),
        H2("Findings"),
        NumberedRich(T("Night manifests are signed by "), M("lindqvist", "Mara Lindqvist"), T(", not the shift supervisor.")),
        NumberedRich(T("Customs scans for these containers are logged by "), M("brandt", "Jonas Brandt"), T(" only.")),
        Numbered("Weight on arrival and departure differs by 8–12 %."),
        H2("Next steps"),
        Check("Obtain manifest copies for the last six arrivals", true),
        Check("Compare berth logs with customs scan times", false),
        Check("Interview the port authority duty manager", false),
        Q("“Nothing moves at the pier without Hale knowing.” — anonymous source, 14 Nov"),
        P(T("Reference: "), Link("harbour registry", "https://example.org/registry"), T(" (public berth records)."))),
    pinned: true);

await Dossier("northgate", "Northgate Holdings – ownership structure", "Who actually owns Helix Logistics? Three layers of holding companies.",
    DossierStatus.Active, Sensitivity.Restricted, finance.Id, ["finance", "shell-company"],
    Doc(H2("Ownership layers"),
        Numbered("Helix Logistics GmbH — 100 % owned by Northgate Holdings Ltd."),
        NumberedIndented("Northgate Holdings Ltd. — registered agent only, no employees"),
        NumberedIndented("Beneficial owner — not disclosed"),
        P(T("Elena Sokolova prepares the accounts for all three entities. Board minutes mention a "), Hl("consultancy fee"), T(" paid monthly to Viktor Hale.")),
        H3("To verify"),
        Check("Registry extract for Northgate", false),
        Check("Consultancy contract amount", false)),
    pinned: true);

await Dossier("payments", "Payment trail Q3", "Transfers between Northgate, Helix and a private account.",
    DossierStatus.Open, Sensitivity.Confidential, finance.Id, ["finance"],
    Doc(P(T("Monthly transfers of "), Code("EUR 14,500"), T(" labelled as consultancy. Recipient account opened three weeks before the first Aurora arrival.")),
        Bullet("July: 1 transfer"), Bullet("August: 2 transfers (one reversed)"), Bullet("September: 1 transfer")));

await Dossier("customs", "Customs irregularities at Pier 41", "Scan times logged after containers had already left the pier.",
    DossierStatus.Dormant, Sensitivity.Internal, logistics.Id, ["customs", "harbour"],
    Doc(P(T("Paused until the berth logs arrive from the port authority.")),
        Check("Request berth logs (sent 02 Nov)", true),
        Check("Receive berth logs", false)));

await Dossier("debrief", "Source debrief: courier sightings", "Notes from an anonymous source about the Thursday deliveries.",
    DossierStatus.Open, Sensitivity.Restricted, crime.Id, ["source", "unverified"],
    Doc(P(I("Unverified. Single source. Treat with caution.")),
        Bullet("Courier arrives on foot from the tram stop, around 22:40"),
        Bullet("Hands a sealed envelope to the night supervisor"),
        Bullet("Leaves towards Café Brücke")));

await Dossier("aurora", "Aurora fuel invoices", "Inflated fuel invoices — resolved, no criminal relevance.",
    DossierStatus.Closed, Sensitivity.Internal, logistics.Id, ["maritime"],
    Doc(P(T("Closed: the difference was a currency conversion error by the bunkering supplier."))),
    archived: true);

// ------------------------------------------------------------------ @-mentions -> automatic "mentioned in" links
var relationshipService = services.GetRequiredService<ByteOracle.Application.Relationships.IRelationshipService>();
foreach (var (key, id) in d)
{
    var stored = await dossiers.GetAsync(id);
    var mentions = EditorDocumentSerializer.GetMentions(EditorDocumentSerializer.Deserialize(stored!.ContentJson));
    if (mentions.Count > 0)
    {
        await relationshipService.SyncMentionsAsync(id, [.. mentions]);
    }
}

// ------------------------------------------------------------------ relationships
var database = services.GetRequiredService<IVaultDatabase>();
await using (var db = database.CreateContext())
{
    var rt = await db.RelationshipTypes.ToDictionaryAsync(t => t.Key);
    void Relate(Guid from, Guid to, string type, int confidence, string note = "")
        => db.Relationships.Add(new Relationship(from, to, rt[type].Id) { Confidence = confidence, Note = note });

    Relate(e["northgate"], e["helix"], "owns", 95, "Registry extract 2024");
    Relate(e["lindqvist"], e["helix"], "works_for", 100);
    Relate(e["sokolova"], e["northgate"], "works_for", 80, "External accountant");
    Relate(e["hale"], e["northgate"], "associated", 70, "Paid consultancy fees");
    Relate(e["hale"], e["lantern"], "member_of", 55, "Source report");
    Relate(e["helix"], e["pier41"], "located_at", 100);
    Relate(e["brandt"], e["pier41"], "associated", 60, "Night-shift customs officer");
    Relate(e["aurora"], e["pier41"], "associated", 90);
    Relate(e["courier"], e["cafe"], "associated", 40, "Seen walking there");
    Relate(e["hale"], d["harbour"], "subject_of", 85);
    Relate(e["northgate"], d["northgate"], "subject_of", 100);
    Relate(e["nightfall"], d["harbour"], "related_to", 100);
    Relate(e["hale"], e["brandt"], "knows", 55, "Met at Café Brücke at least twice");
    Relate(e["anna"], e["sokolova"], "friend_of", 70, "Same rowing club");
    Relate(e["erik"], e["brandt"], "mentor_of", 40, "Trained him on harbour procedures, according to a former colleague");
    db.Activity.Add(new ByteOracle.Domain.Activity.ActivityEntry(ByteOracle.Domain.Activity.ActivityAction.Linked, null, "15 relationships"));
    await db.SaveChangesAsync();
}

// ------------------------------------------------------------------ profile fields (all invented)
async Task Fields(string key, params (string Field, FieldValue[] Values)[] values)
{
    var current = (await entities.GetAsync(e[key]))!;
    await entities.UpdateAsync(current.Id, new EntityInput(current.Title, current.Summary, current.Type.Id, current.Sensitivity,
        [.. current.Tags.Select(t => t.Name)], current.ContentJson, EditorDocumentSerializer.ToPlainText(EditorDocumentSerializer.Deserialize(current.ContentJson)),
        values.ToDictionary(v => v.Field, v => (IReadOnlyList<FieldValue>)v.Values)));
}

FieldValue V(string text, string? label = null, bool approx = false) => new(text, label, approx);
FieldValue Ln(string key) => new(string.Empty, LinkedId: e[key]);

await Fields("hale",
    (FieldCatalog.FullName, [V("Viktor Aleksander Hale")]),
    (FieldCatalog.Aliases, [V("the broker"), V("V. Hale")]),
    (FieldCatalog.BirthDate, [V("1971-03-02")]),
    (FieldCatalog.BirthPlace, [V("Gdańsk")]),
    (FieldCatalog.Nationality, [V("Polish"), V("German")]),
    (FieldCatalog.Gender, [V("male")]),
    (FieldCatalog.Residence, [Ln("vellmar")]),
    (FieldCatalog.LastSeen, [Ln("cafe")]),
    (FieldCatalog.LastSeenDate, [V("2026-11-24")]),
    (FieldCatalog.Phone, [V("+49 151 5550 1971", "mobile"), V("+49 40 5550 7700", "office")]),
    (FieldCatalog.Email, [V("v.hale@northgate.example", "work")]),
    (FieldCatalog.Occupation, [V("Consultant")]),
    (FieldCatalog.Employer, [Ln("northgate")]),
    (FieldCatalog.Spouse, [Ln("anna")]),
    (FieldCatalog.Parents, [Ln("erik")]),
    (FieldCatalog.Description, [V("About 1.85 m, grey hair, reading glasses. Drives a dark grey sedan (VL-7…).")]));
await Fields("anna",
    (FieldCatalog.FullName, [V("Anna Maria Hale")]),
    (FieldCatalog.BirthDate, [V("1975-09-18")]),
    (FieldCatalog.Gender, [V("female")]),
    (FieldCatalog.Residence, [Ln("vellmar")]),
    (FieldCatalog.Occupation, [V("Gallery owner")]),
    (FieldCatalog.Spouse, [Ln("hale")]));
await Fields("erik",
    (FieldCatalog.BirthDate, [V("1944", approx: true)]),
    (FieldCatalog.Gender, [V("male")]),
    (FieldCatalog.Residence, [Ln("vellmar")]),
    (FieldCatalog.Occupation, [V("Harbour pilot (retired)")]));
await Fields("lindqvist",
    (FieldCatalog.BirthDate, [V("1984-07")]),
    (FieldCatalog.Nationality, [V("Swedish")]),
    (FieldCatalog.Gender, [V("female")]),
    (FieldCatalog.Occupation, [V("Logistics manager")]),
    (FieldCatalog.Employer, [Ln("helix")]),
    (FieldCatalog.Residence, [Ln("vellmar")]),
    (FieldCatalog.Email, [V("m.lindqvist@helix-logistics.example", "work")]),
    (FieldCatalog.Handle, [V("@mara.moves", "instagram")]));
await Fields("brandt",
    (FieldCatalog.BirthDate, [V("1979", approx: true)]),
    (FieldCatalog.BirthPlace, [Ln("vellmar")]),
    (FieldCatalog.Residence, [Ln("vellmar")]),
    (FieldCatalog.Nationality, [V("German")]),
    (FieldCatalog.Occupation, [V("Customs officer, night shift")]),
    (FieldCatalog.Employer, [Ln("portauthority")]),
    (FieldCatalog.LastSeen, [Ln("pier41")]),
    (FieldCatalog.LastSeenDate, [V("2026-11-14")]),
    (FieldCatalog.IdDocument, [V("VPA-0412", "service badge")]));
await Fields("sokolova",
    (FieldCatalog.BirthDate, [V("1988-11-03")]),
    (FieldCatalog.BirthPlace, [V("Riga")]),
    (FieldCatalog.Nationality, [V("Latvian")]),
    (FieldCatalog.Gender, [V("female")]),
    (FieldCatalog.Occupation, [V("Accountant")]),
    (FieldCatalog.Residence, [V("Ostring 4, 18055 Vellmar")]),
    (FieldCatalog.Employer, [Ln("northgate")]),
    (FieldCatalog.Email, [V("sokolova@ledger-partners.example", "work")]));
await Fields("courier",
    (FieldCatalog.LastSeen, [Ln("pier41")]),
    (FieldCatalog.LastSeenDate, [V("2026-11-28")]),
    (FieldCatalog.Description, [V("Male, about 30, grey backpack. Arrives on foot from the tram stop around 22:40.")]));
await Fields("helix",
    (FieldCatalog.Registration, [V("HRB 48112", "trade register")]),
    (FieldCatalog.Founded, [V("2009")]),
    (FieldCatalog.Headquarters, [Ln("pier41")]),
    (FieldCatalog.Website, [V("helix-logistics.example")]));
await Fields("northgate",
    (FieldCatalog.Registration, [V("12 345 678", "company number")]),
    (FieldCatalog.Founded, [V("2014-05")]),
    (FieldCatalog.Website, [V("northgate.example")]));
await Fields("aurora",
    (FieldCatalog.Registration, [V("IMO 9341152", "vessel"), V("HRB 30219", "trade register")]),
    (FieldCatalog.Founded, [V("2003")]),
    (FieldCatalog.Website, [V("aurora-maritime.example")]));
await Fields("portauthority",
    (FieldCatalog.Founded, [V("1898")]),
    (FieldCatalog.Headquarters, [Ln("vellmar")]),
    (FieldCatalog.Website, [V("port-vellmar.example")]),
    (FieldCatalog.Email, [V("security@port-vellmar.example", "security desk")]));
await Fields("lantern",
    (FieldCatalog.Founded, [V("2019", approx: true)]));
await Fields("nightfall",
    (FieldCatalog.StartDate, [V("2026-09-01")]));
await Fields("vellmar",
    (FieldCatalog.Coordinates, [V("54.3100 N, 13.0900 E")]));
await Fields("pier41",
    (FieldCatalog.Address, [V("Kai 41, 18055 Vellmar")]),
    (FieldCatalog.Coordinates, [V("54.3049 N, 13.1123 E")]));
await Fields("cafe",
    (FieldCatalog.Address, [V("Hafentor 3, 18055 Vellmar")]),
    (FieldCatalog.Coordinates, [V("54.3071 N, 13.0985 E")]));

// ------------------------------------------------------------------ documents (encrypted in the vault)
var files = services.GetRequiredService<ByteOracle.Application.Files.IFileService>();
await files.ImportAsync(new MemoryStream(DemoPdf(
    ["VELLMAR PORT AUTHORITY - NIGHT MANIFEST", "Vessel: MV Aurora   Berth: Pier 41", "Container MSKU 7741 - declared: machine parts",
     "Weight on arrival: 18,400 kg   Weight at departure: 16,520 kg", "Signed: M. Lindqvist (Helix Logistics)"])),
    "night-manifest-aurora.pdf", d["harbour"]);
await files.ImportAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
    "Courier sightings (unverified)\n\n14 Nov 22:41  arrives on foot from tram stop\n14 Nov 22:47  envelope handed to night supervisor\n" +
    "28 Nov 22:39  same route, grey backpack\n")), "courier-log.txt", e["courier"]);

// ------------------------------------------------------------------ photos and video (placeholder art, no real people)
async Task Portrait(string key, string fileName, uint tint)
{
    var photo = await files.ImportAsync(new MemoryStream(PortraitPng(tint)), fileName, e[key]);
    await entities.SetProfileImageAsync(e[key], photo.File.Id);
}

await Portrait("hale", "hale-portrait.png", 0x5A6E8C);
await Portrait("lindqvist", "lindqvist-badge-photo.png", 0x3E8C7A);
await Portrait("brandt", "brandt-id-card.png", 0x8C6A3E);
await Portrait("sokolova", "sokolova-portrait.png", 0x7A4E8C);
await Portrait("anna", "anna-hale-portrait.png", 0x8C5A6E);
await Portrait("erik", "erik-hale-portrait.png", 0x6E7A5A);
// Camera stills and the clip, attached to several records so profiles and dossiers show galleries.
async Task<Guid> Embedded(string name, Guid attachTo, params Guid[] alsoAttachTo)
{
    await using var stream = typeof(Program).Assembly.GetManifestResourceStream(name)!;
    var file = (await files.ImportAsync(stream, name, attachTo)).File.Id;
    foreach (var record in alsoAttachTo)
    {
        await files.AttachAsync(file, record);
    }

    return file;
}

await Embedded("pier41-cam03.webm", e["courier"], e["pier41"], d["harbour"]);
await Embedded("pier41-cam03-still.png", e["courier"], e["pier41"], d["debrief"]);
var cafeStill = await Embedded("cafe-cam01-still.png", e["hale"], e["cafe"], d["debrief"]);

// A Word document, so text extraction from .docx shows up in search ("consultancy fee").
await files.ImportAsync(new MemoryStream(DemoDocx(
    "Northgate Holdings Ltd. - minutes of the board meeting, 12 June 2026",
    "Present: directors A. Feld and R. Monk; E. Sokolova (accounts).",
    "Item 4: the board approves the monthly consultancy fee to V. Hale for 'harbour relations'.",
    "Item 5: Helix Logistics to remain the sole tenant of warehouse 41.")),
    "northgate-board-minutes.docx", d["northgate"]);

await services.GetRequiredService<ISearchService>().RebuildAsync();
// ------------------------------------------------------------------ custom type: vehicles
var vehicleType = await entities.CreateTypeAsync(new EntityTypeInput("Vehicle", "car", "#7A8CFF",
[
    new(null, "Licence plate", FieldKind.Text),
    new(null, "Colour", FieldKind.Text),
    new(null, "Registered owner", FieldKind.Link),
    new(null, "Sighted", FieldKind.Date, Multiple: true),
]));
var vehicleKey = vehicleType.Fields.ToDictionary(f => f.Label, f => f.Key);
var sedan = await entities.CreateAsync(new EntityInput("Dark grey sedan", "Seen near Café Brücke and the harbour gate.", vehicleType.Id, Sensitivity.Restricted, ["vehicle"], "", "",
    new Dictionary<string, IReadOnlyList<FieldValue>>
    {
        [vehicleKey["Licence plate"]] = [V("VL-7 4411")],
        [vehicleKey["Colour"]] = [V("dark grey")],
        [vehicleKey["Registered owner"]] = [Ln("northgate")],
        [vehicleKey["Sighted"]] = [V("2026-11-14"), V("2026-11-24")],
    }));
e["sedan"] = sedan.Id;
var relationshipTypes = (await relationshipService.ListTypesAsync()).ToDictionary(t => t.Key);
await relationshipService.CreateAsync(new ByteOracle.Application.Relationships.RelationshipInput(e["hale"], sedan.Id, relationshipTypes["associated"].Id, "Drives it", 75, null, null));

// ------------------------------------------------------------------ timeline (invented events)
var timeline = services.GetRequiredService<ByteOracle.Application.Timeline.ITimelineService>();
async Task Event(string title, string date, string? time, string? placeKey, string notes, params Guid[] records) =>
    await timeline.CreateAsync(new ByteOracle.Application.Timeline.TimelineEventInput(
        title, date, time, false, notes, string.Empty, placeKey is null ? null : e[placeKey], records));
await Event("Board approves consultancy fee to V. Hale", "2026-06-12", null, null, "Minutes of the Northgate board meeting.", e["northgate"], e["hale"], e["sokolova"], d["northgate"]);
await Event("Operation Nightfall opened", "2026-09-01", null, null, "Undeclared cargo reported at Vellmar harbour.", e["nightfall"], d["harbour"]);
await Event("Courier arrives on foot", "2026-11-14", "22:41", "pier41", "From the tram stop, grey backpack.", e["courier"], d["debrief"]);
await Event("Envelope handed to the night supervisor", "2026-11-14", "22:47", "pier41", "Brandt on shift; scan logged at 23:05.", e["courier"], e["brandt"], d["customs"]);
await Event("Hale meets a contact at Café Brücke", "2026-11-24", "08:47", "cafe", "CAM 01 still attached.", e["hale"], e["sedan"]);
await Event("Courier seen again", "2026-11-28", "22:39", "pier41", "Same route as on 14 November.", e["courier"]);

// ------------------------------------------------------------------ Hale's notes: a sightings table and the camera still
var haleNow = (await entities.GetAsync(e["hale"]))!;
var haleNotes = EditorDocumentSerializer.Deserialize(haleNow.ContentJson);
var sightings = TableBlock.With(Block.Create(BlockType.Table),
[
    ["Date", "Place", "Source"],
    ["14 Nov, 22:47", "Pier 41", "Customs scan log"],
    ["24 Nov, 08:47", "Café Brücke", "CAM 01"],
]);
haleNotes = haleNotes with { Blocks = haleNotes.Blocks.AddRange([H2("Sightings"), sightings, ImageBlock.Create(cafeStill, "CAM 01, Café Brücke, 24 Nov 08:47"), Block.Paragraph()]) };
await entities.UpdateAsync(haleNow.Id, new EntityInput(haleNow.Title, haleNow.Summary, haleNow.Type.Id, haleNow.Sensitivity, [.. haleNow.Tags.Select(t => t.Name)],
    EditorDocumentSerializer.Serialize(haleNotes), EditorDocumentSerializer.ToPlainText(haleNotes)));

// ------------------------------------------------------------------ a saved view on the Entities page
await services.GetRequiredService<ByteOracle.Application.Settings.IVaultSettings>().SetAsync(ByteOracle.Application.Settings.VaultSettingKeys.SavedEntityViews,
[
    new SavedEntityView(Guid.NewGuid(), "Restricted, lives in Vellmar", new EntityFilter(
        Sensitivities: [Sensitivity.Restricted],
        Conditions: [new FieldCondition(FieldCatalog.Residence, FieldOperator.Contains, "Vellmar")])),
]);

string summary;
await using (var db = database.CreateContext())
{
    summary = $"{await db.Entities.CountAsync()} entities, {await db.Dossiers.CountAsync()} dossiers, {await db.Files.CountAsync()} files, " +
              $"{await db.Relationships.CountAsync()} links (incl. attachments and mentions), {await db.TimelineEvents.CountAsync()} timeline events";
}

vault.Lock();
RememberVault(configDir, created.Vault.FolderPath, created.Vault.Name);

Console.WriteLine();
Console.WriteLine("Demo vault ready.");
Console.WriteLine($"  Contents      {summary}");
Console.WriteLine($"  Folder        {created.Vault.FolderPath}");
Console.WriteLine($"  Password      {password}");
Console.WriteLine($"  Recovery key  {created.RecoveryKey}");
Console.WriteLine("It is listed under recent vaults on the ByteOracle lock screen.");
return 0;

// ------------------------------------------------------------------ helpers
static Dictionary<string, string> ParseArgs(string[] args)
{
    // --name value pairs; a flag without a value (e.g. --force) maps to "true".
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        var key = args[i].TrimStart('-');
        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            result[key] = args[++i];
        }
        else
        {
            result[key] = "true";
        }
    }

    return result;
}

/// <summary>--force: removes the folder only if it holds nothing but vault files.</summary>
static bool ForceDelete(string folder)
{
    var vaultEntries = new HashSet<string>(StringComparer.Ordinal)
    {
        "vault.header.json", "vault.header.json.bak", "vault.header.json.tmp",
        "byteoracle.db", "byteoracle.db-wal", "byteoracle.db-shm", "byteoracle.db-journal", "files", "vault.lock",
    };
    if (Directory.EnumerateFileSystemEntries(folder).Any(e => !vaultEntries.Contains(Path.GetFileName(e))))
    {
        return false;
    }

    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    Directory.Delete(folder, recursive: true);
    return true;
}

static void RememberVault(string configDir, string path, string name)
{
    // Same file and shape the desktop app uses (camelCase AppSettingsData).
    Directory.CreateDirectory(configDir);
    var file = Path.Combine(configDir, "settings.json");
    var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? [] : [];
    var recent = root["recentVaults"] as JsonArray ?? [];
    foreach (var existing in recent.Where(v => v?["path"]?.GetValue<string>() == path).ToList())
    {
        recent.Remove(existing);
    }

    recent.Insert(0, new JsonObject { ["path"] = path, ["name"] = name, ["lastOpenedUtc"] = DateTime.UtcNow });
    root["recentVaults"] = recent;
    File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
}

/// <summary>A one-page PDF with the given lines, built by hand (no PDF library needed).</summary>
static byte[] DemoPdf(string[] lines)
{
    var text = string.Join(" ", lines.Select((l, i) => $"BT /F1 {(i == 0 ? 16 : 12)} Tf 60 {730 - i * 26} Td ({l}) Tj ET"));
    var objects = new[]
    {
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
        $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    };
    var b = new System.Text.StringBuilder("%PDF-1.4\n");
    var offsets = new List<int>();
    for (var i = 0; i < objects.Length; i++)
    {
        offsets.Add(b.Length);
        b.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
    }

    var xref = b.Length;
    b.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
    foreach (var o in offsets)
    {
        b.Append(System.Globalization.CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
    }

    b.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    return System.Text.Encoding.ASCII.GetBytes(b.ToString());
}

/// <summary>A 256x256 placeholder portrait (head-and-shoulders silhouette on a tinted gradient), encoded as PNG.</summary>
static byte[] PortraitPng(uint tint)
{
    const int size = 256;
    var (tr, tg, tb) = ((tint >> 16) & 0xFF, (tint >> 8) & 0xFF, tint & 0xFF);
    var raw = new byte[size * ((size * 3) + 1)];
    for (var y = 0; y < size; y++)
    {
        var row = y * ((size * 3) + 1);
        raw[row] = 0; // filter: none
        for (var x = 0; x < size; x++)
        {
            var shade = 0.25 + (0.55 * (1 - (y / (double)size)));
            var head = Math.Pow((x - 128) / 46.0, 2) + Math.Pow((y - 104) / 56.0, 2) <= 1;
            var shoulders = y > 168 && Math.Pow((x - 128) / 104.0, 2) + Math.Pow((y - 262) / 96.0, 2) <= 1;
            var figure = head || shoulders;
            var scan = y % 4 == 0 ? 0.92 : 1.0;
            double r = tr * shade, g = tg * shade, b = tb * shade;
            if (figure)
            {
                (r, g, b) = (16, 24, 32);
            }

            var i = row + 1 + (x * 3);
            raw[i] = (byte)Math.Clamp(r * scan, 0, 255);
            raw[i + 1] = (byte)Math.Clamp(g * scan, 0, 255);
            raw[i + 2] = (byte)Math.Clamp(b * scan, 0, 255);
        }
    }

    using var png = new MemoryStream();
    png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    var header = new byte[13];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, size);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
    header[8] = 8; // bit depth
    header[9] = 2; // RGB
    PngChunk(png, "IHDR", header);
    using (var compressed = new MemoryStream())
    {
        using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(raw);
        }

        PngChunk(png, "IDAT", compressed.ToArray());
    }

    PngChunk(png, "IEND", []);
    return png.ToArray();
}

static void PngChunk(Stream output, string type, byte[] data)
{
    Span<byte> word = stackalloc byte[4];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
    output.Write(word);
    var typed = new byte[4 + data.Length];
    System.Text.Encoding.ASCII.GetBytes(type, typed);
    data.CopyTo(typed, 4);
    output.Write(typed);
    var crc = 0xFFFFFFFFu;
    foreach (var value in typed)
    {
        crc ^= value;
        for (var k = 0; k < 8; k++)
        {
            crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
    }

    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
    output.Write(word);
}

/// <summary>A minimal Word document with one paragraph per line.</summary>
static byte[] DemoDocx(params string[] paragraphs)
{
    using var stream = new MemoryStream();
    using (var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
    {
        var main = doc.AddMainDocumentPart();
        main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new DocumentFormat.OpenXml.Wordprocessing.Body(
            paragraphs.Select(text => new DocumentFormat.OpenXml.Wordprocessing.Paragraph(
                new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text(text))))));
    }

    return stream.ToArray();
}

static EditorDocument Doc(params Block[] blocks) => new([.. blocks]);
static TextRun T(string text) => new(text, []);
static TextRun B(string text) => new(text, [new Mark(Mark.Bold)]);
static TextRun I(string text) => new(text, [new Mark(Mark.Italic)]);
static TextRun Code(string text) => new(text, [new Mark(Mark.Code)]);
static TextRun Hl(string text) => new(text, [new Mark(Mark.Highlight)]);
static TextRun Link(string text, string url) => new(text, [Mark.LinkTo(url)]);
static Block P(params Inline[] inlines) => Block.Create(BlockType.Paragraph, inlines);
static Block H1(string text) => Block.Create(BlockType.Heading1, T(text));
static Block H2(string text) => Block.Create(BlockType.Heading2, T(text));
static Block H3(string text) => Block.Create(BlockType.Heading3, T(text));
static Block Q(string text) => Block.Create(BlockType.Quote, T(text));
static Block Bullet(string text) => Block.Create(BlockType.BulletItem, T(text));
static Block Numbered(string text) => Block.Create(BlockType.NumberedItem, T(text));
static Block NumberedRich(params Inline[] inlines) => Block.Create(BlockType.NumberedItem, inlines);
static Block NumberedIndented(string text) => Block.Create(BlockType.NumberedItem, T(text)) with { Indent = 1 };
static Block Check(string text, bool done) => Block.Create(BlockType.CheckItem, T(text)) with
{
    Attributes = ImmutableDictionary<string, string>.Empty.Add("checked", done ? "true" : "false"),
};
