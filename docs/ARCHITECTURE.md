# ByteOracle architecture

## Decisions

| # | Decision | Why |
|---|---|---|
| 1 | Native desktop app (Avalonia 12, C#/.NET 11), no browser engine anywhere | Product requirement. Avalonia renders with Skia on Linux, Windows and macOS. |
| 2 | Single-user only; no server, no accounts, no RBAC | Product requirement. Replaces the original multi-user/RBAC scope. The vault password is the only credential. |
| 3 | .NET 11 instead of .NET 10 LTS | EF Core 11 requires net11.0, and only EF Core 11 uses SQLitePCLRaw 3.x, which SQLite3 Multiple Ciphers 2.7 needs. Supported until Nov 2028; move to .NET 12 LTS when released. |
| 4 | SQLite3 Multiple Ciphers with the SQLCipher v4 scheme | Open source, maintained, ships native binaries for all target OSes (incl. Apple Silicon), includes FTS5. SQLCipher compatibility keeps vault databases readable by standard tools if you hold the key. |
| 5 | Shared `objects` base table (EF Core TPT) for dossiers, entities and files | One foreign key target for relationships, tags, activity and search. |
| 6 | Flat, block-based editor document stored as versioned JSON | Simple cross-block editing, cheap immutable undo, forward-compatible (unknown nodes preserved). See [editor-format.md](editor-format.md). |
| 7 | Avalonia runs through XWayland on Wayland desktops | Avalonia 12.2 ships no native Wayland backend. At scale 1.0 there is no visual difference. For fractional scaling on Hyprland, set `xwayland { force_zero_scaling = true }` and `AVALONIA_GLOBAL_SCALE_FACTOR` (e.g. `1.5`). |

## Layers

```
Desktop ──► Application ◄── Infrastructure
   │             │                │
   └─────────────┴──► Domain ◄────┘
Editor, Graph: standalone Avalonia libraries used by Desktop
```

- **Domain** – entities, invariants. No framework dependencies.
- **Application** – interfaces the UI talks to (`IVaultService`, `IVaultSettings`, `IDashboardQueries`, …).
- **Infrastructure** – implementations: EF Core, crypto, file storage, search.
- **Desktop** – MVVM (CommunityToolkit.Mvvm). Views never touch EF Core directly.

## Vault and key hierarchy

A vault is one folder:

```
vault.header.json      unencrypted: ids, Argon2id cost, wrapped keys (no secrets)
vault.header.json.bak  previous header, written before every header change
byteoracle.db          SQLite, encrypted (SQLCipher v4 scheme, raw 256-bit key)
files/                 encrypted attachments (Phase 3)
```

```
DEK (256-bit random, created once, never stored in plaintext)
 ├── wrapped by Argon2id(password, salt)       AES-256-GCM, AAD = vault id + slot
 ├── wrapped by HKDF(recovery secret, salt)    AES-256-GCM, AAD = vault id + slot
 ├── HKDF → database key ("byteoracle:db:v1")
 └── HKDF → files key    ("byteoracle:files:v1")
```

- **Argon2id** parameters are calibrated at vault creation to ≈1 s (floor: 64 MiB, t=3) and stored in the header.
- **Recovery key**: 160 random bits + 16-bit checksum, Crockford Base32, 9 groups of 4. Shown once.
  Input is lenient (case, spaces, O/0, I/L/1). Using it forces a new password.
- **Password change** re-wraps the DEK only; no data is re-encrypted.
- **Lock** (manual, Ctrl+L, auto-lock after inactivity, on exit) disposes all keys (pinned memory, zeroed)
  and clears SQLite connection pools. Connection pooling is disabled for vault databases.
- Passwords are Unicode-normalised (NFC) before hashing so they unlock identically on every OS.
- The vault folder is created with mode `0700` on Linux/macOS.

### Where vaults live

New vaults default to ByteOracle's private, machine-local data folder, created with mode `0700`:
`~/.local/share/ByteOracle/vaults` (Linux), `%LOCALAPPDATA%\ByteOracle\vaults` (Windows),
`~/Library/Application Support/ByteOracle/vaults` (macOS). `~/Documents` is deliberately avoided:
it is often cloud-synced, indexed by desktop search and offered in every file dialog. Any other
folder can still be chosen; the vault folder itself is always `0700`.

### What is stored outside the vault

`~/.config/ByteOracle/settings.json` (or `%APPDATA%`, `~/Library/Application Support`): UI language,
window size and the **paths and names** of recently opened vaults. Nothing else. Logs
(`~/.local/share/ByteOracle/logs`) never contain record contents, passwords or keys.

## Files, photos and video

- **Blob store:** each file is encrypted with its own key (HKDF of the file key and the blob id),
  in 64 KiB AES-256-GCM chunks whose additional data binds blob id, chunk index and the final flag,
  so reordering, swapping or truncating chunks is detected.
- **Random access:** `DecryptingStream` is a read-only, seekable stream that decrypts and verifies
  one chunk at a time. VLC reads videos through it (`StreamMediaInput`), so seeking works and no
  plaintext is written to disk.
- **Rendering:** VLC runs with video callbacks (`RV32`) and decodes into a native buffer; each frame
  is copied into a `WriteableBitmap` on the UI thread and drawn by `VideoSurface`. There is no
  native child window, so the player composes like any other Avalonia control. The buffer is wiped
  before it is freed.
- **Lifetime:** `VideoEngine` creates libvlc on first use and tracks every playback; `MediaCache` keeps
  decoded thumbnails in memory. Both release everything when the vault locks, and the media viewer closes.
- **Profile photos:** `Entity.ProfileImageId` points at an attached image file. Setting it attaches
  the file; detaching or deleting the file clears it.

## Profile fields

- `FieldCatalog` (Application) defines the built-in fields per entity type: key, kind, whether several
  values or a label are allowed, which record types a value may link to, and which relationship a link creates.
- Values live in `Entity.FieldsJson` inside the encrypted database: `{ "birth_date": [{ "T": "1971-03-02" }],
  "employer": [{ "T": "…", "Id": "<record>", "Rel": "<relationship it created>" }] }`. Dates are stored in a
  canonical partial ISO form (`1971`, `1971-03`, `1971-03-02`) with an "approximate" flag.
- Remembering the relationship id a field created means that removing or changing the field removes
  exactly that connection, never one the user made by hand.
- Field text (and labels) is added to the full-text index together with the notes.

## Custom types, filters, timeline and map

- **Custom fields** live in `EntityType.FieldSchemaJson` (`[{key, label, kind, multiple}]`); keys are generated once
  and kept across renames, so stored values stay attached. Built-in types keep their catalog fields and can gain custom
  ones. `EntityTypeInfo.Sections` merges both for the UI and validation.
- **Relationship types** are rows in `relationship_types`. Built-ins are added to every vault on unlock (new ones
  reach old vaults that way, no migration) and are translated in the UI through `RelType.<key>` /
  `RelType.<key>.Inverse`; custom types (`custom_<id>` keys) show the text the user typed. Undirected types store one
  row per link, and a link B → A counts as a duplicate of A → B. Deleting a custom type moves its links to another type
  in one transaction and drops links that would become duplicates.
- **Filters** run sensitivity, tag and photo conditions in SQL and field conditions in memory over `FieldsJson`
  (dates compare by calendar, numbers by value). Saved views are stored with `IVaultSettings` inside the vault.
- **Timeline**: `timeline_events` and `timeline_event_records` (migration `Timeline`); profile dates are derived at
  query time from date fields, so they never go stale.
- **Map**: `WorldMap` (ByteOracle.Graph) draws Natural Earth 1:50m outlines from an embedded, gzip-packed extract in
  Web Mercator, panning and zooming with a transform; no tiles and no network. Coordinates are read by `GeoPoint`.
- **Notes v3**: image blocks store only a vault file id; the editor asks the host to decode it. Table cells are plain
  strings in the block; a text box placed over the cell edits one cell at a time, and every commit is an undo step.

## Design system

Tokens live in `src/ByteOracle.Desktop/Themes/Tokens.axaml`, control styles in `Controls.axaml`.

| Role | Value | Use |
|---|---|---|
| Void / Hull / Hull+ | `#080B10` / `#101720` / `#16202B` | background / panels / raised surfaces |
| Signal | `#00E5FF` | active state, focus, key data, "secure" status — used sparingly |
| Trace | `#1677FF` | relationships, graph edges, second data series |
| Alert | `#FF3B55` | errors and destructive actions only |
| Entity types | `#3987E5 #D95926 #199E70 #C98500 #D55181 #0CA30C` | categorical, fixed order, validated against `#101720` (CVD ΔE ≥ 8.4, normal-vision ΔE ≥ 19.3, ≥ 3:1 contrast) |

Type: **Rajdhani** for display (wordmark, titles, navigation, buttons — never below 13px), **Inter** for
body and forms, **JetBrains Mono** only for real data (identifiers, timestamps, paths, counts).

Surfaces use `CyberPanel` (chamfered corners). Corner brackets mark key panels only: the access
terminal, the intelligence core and the command palette. Glow is limited to focus, primary-button
hover, the logo and the active navigation marker.

**Motion.** Continuous ambient motion (status beacons, caret, scan beam, intelligence core) is drawn by
custom controls on one shared 30 fps `AmbientClock`. XAML animations tick at the display refresh rate
(180 Hz here) and repaint the window each tick; moving to the shared clock cut idle CPU on the lock
screen from ~19% to ~2–5% of one core. Static textured layers use `BitmapCache`. Settings → General →
*Reduce motion* stops all ambient motion and transitions.

**Data honesty.** Every number on screen is real: counts, per-day activity from the activity log,
database size, process memory, session time and the auto-lock countdown. Pulses in the intelligence
core travel only along connections to entity types that have records.

## Localization

`src/ByteOracle.Desktop/Localization/Strings.resx` (English) and `Strings.de.resx` (German).
XAML uses `{l:Tr Key}`; switching language updates the UI live. Tests fail if a key is missing in
either language or referenced but undefined.

## Testing

- Infrastructure tests prove the database file is encrypted on disk, cannot be opened without the
  key, rejects wrong passwords / mistyped recovery keys / spliced key slots, and supports FTS5.
- Desktop tests drive the real views headlessly and render screenshots.

## License

Source-available under the [PolyForm Strict License 1.0.0](../LICENSE.md). Third-party components: [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md).
