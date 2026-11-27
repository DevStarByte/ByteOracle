# ByteOracle

**Knowledge Connected. Intelligence Organized.** — a private, local-first intelligence and
information management platform by **DevStarByte**.

ByteOracle is a native desktop application (no browser, no web view, no server). All data lives
in an encrypted vault on your own disk.

## Status

| Phase | Scope | State |
|---|---|---|
| 0 · Foundation | Solution, design system, app shell, encrypted vault, EN/DE localization | ✅ done (editor input prototype pending) |
| 1 · MVP | Dossiers, entities, tags, categories, editor v1, search, dashboard | next |
| 2–6 | Relationships & graph, documents, custom types, vault management, polish | planned |

## Requirements

- .NET SDK 11 (`global.json` pins the feature band)
- Linux (X11 or Wayland via XWayland), Windows 10+, or macOS 12+

## Run

```bash
dotnet run --project src/ByteOracle.Desktop
```

Portable / isolated mode: set `BYTEORACLE_HOME=/some/folder` and all app state (settings, logs)
is kept there instead of the user profile. Vault folders are always chosen explicitly.

## Demo vault

Creates a vault with a fictional investigation (13 entities, 6 dossiers, 12 relationships) and
adds it to the recent vaults on the lock screen:

```bash
dotnet run --project tools/ByteOracle.DemoSeed -- [--folder <path>] [--password <password>]
```

Default password: `nightfall-demo-2026`. All names in it are invented. Running it again replaces the
previous demo vault (add `--force` if that vault has a different password).

## Test

```bash
dotnet test                                   # all tests
dotnet test --filter "Category!=Slow"         # skip the Argon2id calibration benchmark
BYTEORACLE_SCREENSHOTS=/tmp/shots dotnet test tests/ByteOracle.Desktop.Tests   # UI screenshots
```

The Desktop tests run the real UI headlessly (create vault → recovery key → dashboard → settings →
lock → unlock) and can save a PNG of every screen.

## Repository layout

```
src/
  ByteOracle.Domain          entities and rules, no dependencies
  ByteOracle.Application     use-case contracts (vault, settings, queries)
  ByteOracle.Infrastructure  EF Core + encrypted SQLite, crypto, vault service
  ByteOracle.Editor          rich-text document model (control follows in Phase 1)
  ByteOracle.Graph           relationship graph control (Phase 2)
  ByteOracle.Desktop         Avalonia UI: themes, controls, views, view models
tests/                       one test project per source project
docs/                        architecture and format specifications
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for decisions and the security model.

## Third-party assets

- Inter (Avalonia.Fonts.Inter), JetBrains Mono and Rajdhani — SIL Open Font License
- Lucide icons — ISC License (`src/ByteOracle.Desktop/Assets/Fonts/lucide-LICENSE.txt`)
