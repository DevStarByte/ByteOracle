# ByteOracle progress

Last updated: 2026-11-27

## Done

- **Phase 0 · Foundation**: solution, encrypted vault (Argon2id, AES-GCM key slots, recovery key,
  SQLCipher 4 via SQLite3MC), app shell, EN/DE localization, settings, auto-lock.
- **Cyber redesign**: Rajdhani/Inter/JetBrains Mono, CyberPanel, Intelligence Core, activity chart,
  shared 30 fps AmbientClock, Reduce motion, toast notifications.
- **Phase 1, step 1 · Editor input test** (done): `EditorOps`, `UndoHistory`, native `EditorView`,
  `EditorImeClient`. Headless tests cover umlauts, emoji, Markdown shortcuts, lists, undo, IME
  preedit/commit. *Still to check by hand:* dead keys on the physical German keyboard (´ + e → é).

## In progress: Phase 1, step 2 · Data services

Already in place:
- `IntelObject.IsPinned` + migration `AddPinnedFlag`
- Application contracts: `Records/RecordModels.cs`, `Records/IRecordServices.cs`
  (`IDossierService`, `IEntityService`, `ITaxonomyService`), `Search/ISearchService.cs`
- `DashboardSnapshot.QuickAccess` (pinned first, then recent dossiers) in `DashboardQueries`

Next, in this order:
1. Migration with the FTS5 table:
   `CREATE VIRTUAL TABLE search_index USING fts5(object_id UNINDEXED, kind UNINDEXED, ref_code, title, summary, body, tags, tokenize='unicode61 remove_diacritics 2', prefix='2 3')`
2. Infrastructure: `DossierService`, `EntityService`, `TaxonomyService`, `SearchService`
   - reference codes via `RefCounter` (DOS/ENT-year-sequence) inside the save transaction
   - tags by name, created on demand (`Tag.Normalize`)
   - search index upserted in the same transaction as the record; removed on delete
   - search: each term quoted with prefix `*`, `bm25` ranking, `snippet(search_index, -1, char(2), char(3), '…', 12)`
   - activity: Created/Updated/Archived/Restored/Deleted; repeated Updated entries for the same record
     within 10 min are merged
   - validation: title required (max 500 chars), summary max 4000 → `RecordValidationException`
   - register in `DependencyInjection.cs`; add tests in `ByteOracle.Infrastructure.Tests`
3. Desktop:
   - Dossiers page: list + detail split view; autosave (debounced); status, sensitivity,
     category (create inline), tag chips, pin, archive, delete with confirmation
   - Editor toolbar + `EditorView` themed from tokens
   - Entities page: type filter chips, profile detail
   - Search page (highlighted snippets); command palette also searches records
   - Dashboard "Quick access" panel; navigation to a record by id
   - EN/DE strings for everything new; extend `UiFlowTests`

## Remaining phases

2 Relationships & graph (+ editor v2 mentions) · 3 Documents · 4 Custom types & advanced search
(+ editor v3) · 5 Vault management (backup/restore, export) · 6 Polish & packaging
