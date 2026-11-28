# ByteOracle progress

Last updated: 2026-11-28 (Phases 0–5 complete, plus personal relationships)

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

- **Batch of 2026-11-28** (done): video thumbnails; custom entity types and fields (Types & fields page);
  entity filters and saved views; timeline (events + profile dates, migration `Timeline`); offline map
  (Natural Earth, placing by click); editor v3 (images and tables in notes); demo seed covers all of it.
  Not wanted by the user: backup/restore and export/reports.

- **Personal relationships** (done): built-in types married to, partner, former partner, child of / parent of,
  sibling, friend, knows, rival, colleague, reports to / manages, mentor of / mentored by; German labels for all
  built-in types (they were English only before); custom relationship types on a second tab of Types & fields
  (rename, one-way or mutual, color, delete with moving links); Spouse and Parents fields on people create
  "married to" / "child of" links; Network quick filters All / Family / Personal / Work, and new types appear there
  without a restart. Undirected links can no longer be added twice in opposite directions.

## Next: Phase 6 · Polish and packaging

- Packaging for Linux, Windows and macOS (VLC engine bundled on Windows/macOS)
- Ideas, if wanted: custom fields on dossiers, filters on the Dossiers page, rich paste in the editor

## Open checks for the user

- Dead keys on the physical German keyboard in the notes editor (´ + e → é)
- Video playback of phone videos (H.264/HEVC) on Linux needs `vlc-plugin-ffmpeg` installed

## Remaining phases

6 Polish & packaging
