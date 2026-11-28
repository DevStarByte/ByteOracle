# ByteOracle progress

Last updated: 2026-11-28 (Phase 3 complete)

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

## Next: Phase 4 · Flexibility

- Custom entity types and field schemas (editor in settings, typed fields on profiles)
- Custom metadata fields on dossiers; advanced filters and saved searches
- Editor v3: tables, inline images from attachments, rich paste

## Open checks for the user

- Dead keys on the physical German keyboard in the notes editor (´ + e → é)

## Remaining phases

2 Relationships & graph (+ editor v2 mentions) · 3 Documents · 4 Custom types & advanced search
(+ editor v3) · 5 Vault management (backup/restore, export) · 6 Polish & packaging
