# ByteOracle progress

Last updated: 2026-11-28 (Phase 3 complete, plus photos and videos)

## Done

- **Phase 0 · Foundation**: solution, encrypted vault (Argon2id, AES-GCM key slots, recovery key,
  SQLCipher 4 via SQLite3MC), app shell, EN/DE localization, settings, auto-lock.
- **Cyber redesign**: Rajdhani/Inter/JetBrains Mono, CyberPanel, Intelligence Core, activity chart,
  shared 30 fps AmbientClock, Reduce motion, toast notifications.
- **Phase 1, step 1 · Editor input test** (done): `EditorOps`, `UndoHistory`, native `EditorView`,
  `EditorImeClient`. Headless tests cover umlauts, emoji, Markdown shortcuts, lists, undo, IME
  preedit/commit. *Still to check by hand:* dead keys on the physical German keyboard (´ + e → é).

- **Phase 1 · MVP** (done):
  - Services: dossiers, entities, tags, categories; FTS5 search (prefix, accent-insensitive, bm25,
    highlighted snippets, operator-safe); self-healing reference codes; merged edit history
  - Dossiers and Entities pages (list + detail, filters, pin, archive, delete with confirmation),
    notes editor with toolbar, debounced autosave that only writes real changes and is flushed
    before lock/auto-lock/exit
  - Search page, record results in the command palette, dashboard quick access, EN/DE strings

- **Phase 2 · Relationships & graph** (done):
  - Relationship service: typed links (note, confidence, validity dates), validation, neighbourhood
    and whole-vault graph, shortest path, automatic "mentioned in" links from @-mentions
  - Connections panel in dossiers/entities (read from the record's perspective, add/edit/remove)
  - `ByteOracle.Graph`: force layout that settles and stops, `NetworkGraph` control (zoom, pan,
    drag, select, expand, neighbour and path highlighting)
  - Network page: neighbourhood/whole vault, type filters, path finding, show-in-network
  - Editor v2: @-mention popup and chips, divider button and `---` shortcut
  - Intelligence Core chords for relationship density between entity types

- **Phase 3 · Documents** (done):
  - Encrypted blob store: per-file keys, chunked AES-256-GCM, tamper/truncation/swap detection
  - File service: content-based type detection, dedup by SHA-256, text extraction (PDF via PDFium,
    DOCX, text/HTML) into search, attach/detach, export, archive, delete
  - Documents page (filters, image and PDF previews, metadata, attachments), attachments panel in
    records, drag and drop, files in search/palette/graph
  - "Open with system app" via marked private temp folder, wiped on lock/exit/startup
  - Fixes found by tests: temp cleanup limited to marked folders; type-ahead timers never crash
    when the vault locks

- **Photos and videos on profiles** (done):
  - Video type detection (MP4/MOV, WebM/MKV, AVI); seekable `DecryptingStream` (random access, one
    64 KiB chunk at a time, every chunk authenticated)
  - Profile photo per entity (`ProfileImageId`, auto-attached, cleared on detach/delete), shown in
    the profile header, entity list and network graph nodes; first attached photo becomes the profile photo
  - Media gallery in the attachments panel, full-window viewer (filmstrip, ←/→, set/remove profile photo)
  - In-app video player: LibVLCSharp core with video callbacks into a `WriteableBitmap`, reading
    through `StreamMediaInput` (no plaintext on disk); in the viewer and on the Documents page;
    all playback and decoded thumbnails released on lock
  - Found by tests: VLC on Arch needs `vlc-plugin-ffmpeg` for H.264/HEVC; the player now says so
    instead of staying black
  - Demo vault: placeholder portraits and a generated CCTV clip

- **Person profile and profile fields** (done, first part of Phase 4):
  - `FieldCatalog`: built-in typed fields per entity type (person, company, organization, location,
    group, project); kinds: text, multiline, partial date, phone, email, handle, URL, address, record link
  - Values stored in `Entity.FieldsJson` (inside the encrypted database), validated, indexed for search;
    values of other types are kept when the type changes
  - Linked fields create their connection (employer → works for, residence → lives in, headquarters →
    located at) and remove only connections they created
  - Redesigned profile: ID-photo portrait, summary sentence (EN/DE), passport-style identity line,
    two-column fact sheet (one column when narrow), notes below
  - Found by tests: video frames padded by the decoder are cropped to the visible size; the record
    header no longer fails to look up brushes while detached

- **Vault in use** (done): an unlocked vault holds `vault.lock`; a second window, "delete vault" and
  the demo seed refuse while it is open. Autosave reports database write errors ("Could not save")
  instead of crashing. Found when the demo seed replaced a vault the app had open.

- **Lock on exit** (done): closing the window saves pending edits, then locks (keys wiped, decrypted
  copies deleted, playback stopped). App exit, process exit and SIGINT/SIGTERM/SIGHUP/SIGQUIT lock too.
  Before, locking on exit depended on Avalonia's ShutdownRequested event, which a normal window
  close does not raise.

- **Requested batch (2026-11-28)**: user asked for Timeline, Filters, Map, video thumbnails, editor v3
  (images and tables in notes), custom entity types and fields; then push. Not wanted: backup,
  export/reports. Done so far: video thumbnails, custom types and fields (Types & fields page),
  entity filters and saved views, timeline, map. Still to do: editor v3 (images and tables in notes), demo seed, docs. Push after all.

## Next: Phase 4 · Flexibility

- Custom entity types and field schemas (editor in settings; built-in fields exist, see `FieldCatalog`)
- Custom metadata fields on dossiers; advanced filters and saved searches
- Editor v3: tables, inline images from attachments, rich paste

## Open checks for the user

- Dead keys on the physical German keyboard in the notes editor (´ + e → é)
- Video playback of phone videos (H.264/HEVC) on Linux needs `vlc-plugin-ffmpeg` installed
- Video tiles have no thumbnail yet (film icon); frame thumbnails could come from VLC later

## Remaining phases

2 Relationships & graph (+ editor v2 mentions) · 3 Documents · 4 Custom types & advanced search
(+ editor v3) · 5 Vault management (backup/restore, export) · 6 Polish & packaging
