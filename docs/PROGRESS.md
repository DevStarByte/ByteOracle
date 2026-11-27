# ByteOracle progress

Last updated: 2026-11-27 (Phase 1 complete)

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

## Next: Phase 2 · Relationships & graph

- Relationship CRUD in the record views (typed links, confidence, dates, notes)
- Network page: interactive graph (custom SkiaSharp/Avalonia control), expand neighbourhoods,
  filter by type, find path between two records
- Editor v2: @-mentions that create "mentioned in" relationships; quote/divider insertion
- Intelligence Core: show relationship density

## Open checks for the user

- Dead keys on the physical German keyboard in the notes editor (´ + e → é)

## Remaining phases

2 Relationships & graph (+ editor v2 mentions) · 3 Documents · 4 Custom types & advanced search
(+ editor v3) · 5 Vault management (backup/restore, export) · 6 Polish & packaging
