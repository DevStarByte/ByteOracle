<div align="center">

<img src="docs/logo.svg" width="96" alt="ByteOracle logo" />

# ByteOracle

**Knowledge Connected. Intelligence Organized.**

A private, encrypted, native desktop workspace for building dossiers, profiling people and organisations,<br/>
and mapping how everything connects. Runs entirely on your machine. No accounts, no cloud, no browser.

![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?style=flat-square)
![Avalonia 12](https://img.shields.io/badge/UI-Avalonia%2012-00E5FF?style=flat-square)
![Platforms](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-1677FF?style=flat-square)
![Encryption](https://img.shields.io/badge/vault-SQLCipher%204%20%2B%20Argon2id-101720?style=flat-square)
![License](https://img.shields.io/badge/license-PolyForm%20Strict%201.0.0-FF3B55?style=flat-square)

<img src="docs/screenshots/dashboard.png" alt="ByteOracle command overview with the Intelligence Core network view" width="900" />

</div>

---

## What it is

ByteOracle is an investigation notebook built like intelligence software. You keep **dossiers**
(case files with rich notes), **entities** (people, organisations, companies, locations, groups,
projects), and the **connections** between them, all inside an encrypted vault on your own disk.
A live network view shows how records relate, and full-text search finds anything in a keystroke.

It is a native application: the interface is drawn with Avalonia and Skia, not a web view. It works
offline, keeps no telemetry, and makes no network connections.

> **Status:** early development (phases 0–5 of 6 complete). It is usable, but the security design
> has not been independently audited. Keep backups of anything that matters.

## Features

**Encrypted vaults**
- Every vault is a folder with an encrypted SQLite database (SQLCipher 4 scheme, AES-256).
- Your master password unlocks a random data key via Argon2id, calibrated to about a second on your machine.
- A one-time recovery key restores access if the password is forgotten.
- Auto-lock after inactivity, `Ctrl+L` to lock instantly; keys are wiped from memory on lock.
- Closing the app always locks the vault (pending edits are saved first), also on Ctrl+C, `kill`, or logout.
- Multiple vaults; remove them from the list or delete them permanently (password required).

**Dossiers and entities**
- Case reference codes (`DOS-2026-0001`, `ENT-2026-0001`), status, sensitivity labels, categories, tags, pinning, archive.
- Six built-in entity types with profile pages, plus **your own types** (e.g. Vehicle, Bank account) with their
  own icon and color, and **custom fields** on any type: text, long text, number, date, phone, email, web address,
  or a link to another record.
- **Profile fields** for each type. People have date of birth (partial dates like `1971` or `1971-03` allowed, age
  calculated), place of birth, nationality, aliases, spouse, parents, residence, last seen, phone numbers, email,
  online handles, occupation, employer, ID numbers and a description. Companies and organisations have registration, founding date,
  headquarters and website; locations have an address.
- Fields can point to other records: choosing an employer, a spouse, a parent or a place of residence links the record
  and creates the connection ("works for", "married to", "child of", "lives in") automatically. All field values are searchable.
- The person header sums the profile up in a sentence ("55, born 2 March 1971 in Gdańsk. Lives in Vellmar.") and shows
  a passport-style identity line generated from the profile.
- A native rich-text editor: headings, lists, checklists, quotes, dividers, inline code, highlights, links,
  undo/redo, Markdown shortcuts (`# `, `- `, `1. `, `[] `, `> `, `---`), **tables** (edit cells in place, Tab to
  move on) and **images** from the record's attachments.
- **@-mentions**: type `@` to reference another record; it appears as a chip and links the records automatically.
- Autosave that only writes real changes and always finishes before the vault locks or the app closes.

**Connections and network**
- Typed links with confidence, validity dates and notes, read naturally from either side (“Hale *employs*
  Lindqvist”, “Erik *parent of* Viktor”). Built in: personal and family ties (married to, partner, former partner,
  parent/child, sibling, friend, knows, rival), work (works for, colleague, reports to/manages, mentor, member of,
  owns) and places (lives in, located at). Labels are translated into German.
- **Your own relationship types** on the Types & fields page: a name, a name for the other direction (or mutual),
  and a color. Deleting one moves its links to another type.
- An interactive network graph: neighbourhood or whole vault, type filters with quick presets (Family, Personal,
  Work), expand by double-click,
  drag, zoom, and **shortest path** between any two records.

**Documents**
- Add files by button or drag and drop; each file is encrypted with its own key (AES-256-GCM, chunked,
  tamper-evident) inside the vault.
- Native previews for images and PDF pages, text extraction from PDF, Word and text files into search.
- Attach documents to dossiers and entities; identical files are stored once.
- "Open with system app" uses a private decrypted copy that is wiped when the vault locks or the app closes.

**Photos and videos**
- Images and videos attached to a person or dossier appear as a gallery on the profile.
- Profile photos on entity profiles, in the entity list and on the person's node in the network graph.
  The first photo you attach to someone becomes their profile photo; change it any time.
- Full-window viewer with previous/next (`←` `→`), a filmstrip, and an **in-app video player**
  (play/pause with `Space`, seek, volume, mute with `M`). Built on VLC: videos are decrypted
  on the fly in memory, never written to disk, and playback stops when the vault locks.

**Timeline and map**
- A **timeline** of events (partial dates, times, places, people involved) together with dates from profiles:
  births, “last seen”, founding dates, custom date fields. Filter by text or by one person; open it from any profile.
- An **offline world map** of locations with coordinates, sized by connected records; select a place to see who is
  connected and where else they turn up. Place locations by clicking on the map. Map data from Natural Earth,
  bundled with the app: no tiles are downloaded.

**Find anything**
- Full-text search across titles, notes, tags, reference codes, profile fields and the text inside documents,
  accent-insensitive (“koln” finds “Köln”), with highlighted snippets.
- **Filters and saved views** on the Entities page: sensitivity, tags, profile photo, and conditions on any field
  (“residence contains Vellmar”, “born before 1980”), saved by name inside the vault.
- `Ctrl+K` command palette for navigation, actions and record lookup.

**Interface**
- Dark cyber-intelligence design with an animated Intelligence Core on the dashboard.
- English and German, switchable at runtime.
- *Reduce motion* setting; idle animations run on a shared 30 fps clock to stay light on CPU.

## Screenshots

| | |
|---|---|
| <img src="docs/screenshots/lock-screen.png" alt="Lock screen with access terminal" /> | <img src="docs/screenshots/dossier.png" alt="Dossier with notes, tags and status" /> |
| **Lock screen.** Choose, create, unlock or recover a vault. | **Dossiers.** Rich notes, status, sensitivity, categories and tags. |
| <img src="docs/screenshots/connections.png" alt="Entity profile with connections panel" /> | <img src="docs/screenshots/network-path.png" alt="Network graph highlighting a path" /> |
| **Connections.** Links read from the record's side; @-mentions link automatically. | **Network.** The shortest path between two records, highlighted. |
| <img src="docs/screenshots/documents.png" alt="Documents page with a PDF preview" /> | <img src="docs/screenshots/search.png" alt="Full-text search results" /> |
| **Documents.** Encrypted files with native PDF and image previews. | **Search.** Prefix and accent-insensitive, including text inside files. |
| <img src="docs/screenshots/person-profile.png" alt="Person profile with fact sheet and identity line" /> | <img src="docs/screenshots/notes-table.png" alt="Notes with an image and a table" /> |
| **People.** Profile fields, a summary sentence, and links that create connections. | **Notes.** Images from attachments and tables inside notes. |
| <img src="docs/screenshots/timeline.png" alt="Timeline grouped by year and month" /> | <img src="docs/screenshots/map.png" alt="Offline map with a selected location" /> |
| **Timeline.** Events and profile dates in order. | **Map.** Locations on an offline world map. |
| <img src="docs/screenshots/filters.png" alt="Entity filters with a field condition" /> | <img src="docs/screenshots/types.png" alt="Types and fields editor" /> |
| **Filters.** Conditions on any field, saved as views. | **Types & fields.** Your own record types and custom fields. |
| <img src="docs/screenshots/media-profile.png" alt="Entity profile with photo and media gallery" /> | <img src="docs/screenshots/media-viewer.png" alt="Media viewer playing a video" /> |
| **Photos.** Profile photo and a gallery of attached images and videos. | **Viewer.** Full-window photos and in-app video playback, decrypted in memory. |
| <img src="docs/screenshots/settings-german.png" alt="Settings in German" /> | |
| **Settings.** Language, auto-lock, password, reduce motion. | |

## Getting started

### Requirements

- [.NET SDK 11](https://dotnet.microsoft.com/download) (the repository's `global.json` selects it)
- Linux (X11, or Wayland through XWayland), Windows 10 or later, or macOS 12 or later
- For video playback on Linux: VLC from your distribution (`vlc`; on Arch Linux also `vlc-plugin-ffmpeg`
  for H.264/HEVC videos, e.g. from phones). Windows and macOS builds include VLC's engine.
  Everything else works without it.

### Run

```bash
git clone <this repository>
cd ByteOracle
dotnet run --project src/ByteOracle.Desktop
```

On first start, choose **Create new vault**, set a master password, and store the recovery key
somewhere safe and offline. It is shown only once.

### Try it with demo data

A fictional investigation is one command away: 17 entities with filled-in profiles (including a custom “Vehicle”
type), 6 dossiers, documents (PDF, Word, text), placeholder portraits, camera stills, a CCTV clip, timeline events,
places on the map, a saved view, and the connections between them:

```bash
dotnet run --project tools/ByteOracle.DemoSeed
```

It appears under recent vaults on the lock screen. Password: `nightfall-demo-2026`.
Running the command again replaces the previous demo vault (it refuses while the vault is open in the app).
All names in it are invented.

### Where data is stored

| | Linux | Windows | macOS |
|---|---|---|---|
| Decrypted copies (“open with system app” only; previews and videos stay in memory) | system temp, `byteoracle-open-*`, wiped on lock and exit | `%TEMP%`, same | `$TMPDIR`, same |
| Vaults (default) | `~/.local/share/ByteOracle/vaults` | `%LOCALAPPDATA%\ByteOracle\vaults` | `~/Library/Application Support/ByteOracle/vaults` |
| App settings | `~/.config/ByteOracle` | `%APPDATA%\ByteOracle` | `~/Library/Application Support/ByteOracle` |

Outside a vault, ByteOracle stores only the UI language, window size, and the names and paths of
recently opened vaults. Set `BYTEORACLE_HOME=/some/folder` to keep all app state in one place (portable use).

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+K` | Command palette: navigate, create, find records |
| `Ctrl+L` | Lock the vault |
| `Ctrl+B` / `Ctrl+I` / `Ctrl+U` | Bold / italic / underline |
| `Ctrl+E` | Inline code |
| `Ctrl+Shift+X` / `Ctrl+Shift+H` | Strikethrough / highlight |
| `Ctrl+Shift+7` / `8` / `9` | Numbered list / bullet list / checklist |
| `Ctrl+Alt+1` / `2` / `3` / `0` | Heading 1–3 / normal text |
| `Tab` / `Shift+Tab` | Indent / outdent list items |
| `@` | Mention a record |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo |
| `Ctrl+Click` | Open a link in notes |
| `Tab` / `Shift+Tab` / `Enter` / `Esc` | Table cell: next / previous / finish / cancel |
| Wheel / drag / `+` `−` `0` | Map: zoom / pan / zoom in, out, show all |
| `←` / `→` / `Esc` | Media viewer: previous / next / close |
| `Space` / `M` | Media viewer: play or pause video / mute |

## Security model

- **Key hierarchy:** a random 256-bit data key is wrapped (AES-256-GCM) once with a key derived from your
  password (Argon2id) and once with a key derived from the recovery key (HKDF). Database and file keys are
  HKDF sub-keys of the data key, so changing the password never re-encrypts your data.
- **At rest:** the database file is unreadable without the key; tests check that it carries no plaintext.
- **In memory:** keys live in pinned buffers that are zeroed on lock (best effort in a managed runtime).
- **On disk:** vault folders are created with owner-only permissions (`0700`) on Linux and macOS.
- **Media:** thumbnails, previews and video frames are decrypted into memory only and released on lock;
  VLC reads videos through a decrypting stream, with network lookups and its media library disabled.
- **No network:** ByteOracle opens no connections and contains no telemetry or update checks.

Details: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Building and testing

```bash
dotnet build
dotnet test --filter "Category!=Slow"        # skip the Argon2id calibration benchmark
BYTEORACLE_SCREENSHOTS=/tmp/shots dotnet test tests/ByteOracle.Desktop.Tests
```

The desktop tests run the real interface headlessly, from vault creation through dossiers, search,
connections and the network graph, and can save a screenshot of each screen.

## Project layout

```
src/
  ByteOracle.Domain          records, relationships, rules (no dependencies)
  ByteOracle.Application     use-case contracts: vault, records, search, relationships
  ByteOracle.Infrastructure  encrypted SQLite (EF Core), crypto, services, full-text search
  ByteOracle.Editor          native rich-text editor control and document model
  ByteOracle.Graph           network graph and offline world map controls
  ByteOracle.Desktop         Avalonia application: theme, views, view models
tools/ByteOracle.DemoSeed    demo vault generator
tools/convert-world-map.py   packs Natural Earth data into the embedded map file
tests/                       unit, service and headless UI tests
docs/                        architecture, editor format, progress
```

## Roadmap

- [x] **Phase 0:** foundation, encrypted vault, app shell, English/German
- [x] **Phase 1:** dossiers, entities, notes editor, tags, categories, full-text search
- [x] **Phase 2:** connections, network graph, path finding, @-mentions
- [x] **Phase 3:** encrypted documents and attachments, previews, search inside files, photos and in-app video
- [x] **Phase 4:** profile fields, custom entity types and fields, filters and saved views, tables and images in notes
- [x] **Phase 5:** timeline and offline map
- [ ] **Phase 6:** polish, packaging for Linux, Windows and macOS

## Responsible use

ByteOracle organises information you already hold. It does not collect data from anywhere, and it has
no scraping, tracking or account-access features. Use it only for information you are entitled to keep,
and follow the privacy and data-protection laws that apply to you.

## License

ByteOracle is **source-available, not open source.** It is licensed under the
[PolyForm Strict License 1.0.0](LICENSE.md). In short (the license text is what counts):

- ✅ You may use it for **noncommercial** purposes: personal use, study, research, hobby projects,
  and use by charities, schools, public research, health, safety and government organisations.
- ❌ You may **not** modify it or build new works based on it.
- ❌ You may **not** redistribute it, sell it, or use it commercially.

For commercial use or any other permission, contact the author.

Third-party components keep their own licenses; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

<div align="center">
<sub>© 2026 DevStarByte · ByteOracle</sub>
</div>
