# Third-party notices

ByteOracle itself is licensed under the [PolyForm Strict License 1.0.0](LICENSE.md). It uses the
following third-party components, which remain under their own licenses. Those licenses apply to
those components only.

## Bundled assets

| Component | License | Source |
|---|---|---|
| JetBrains Mono (font) | SIL Open Font License 1.1 | `src/ByteOracle.Desktop/Assets/Fonts/JetBrainsMono-OFL.txt` |
| Rajdhani (font) | SIL Open Font License 1.1 | `src/ByteOracle.Desktop/Assets/Fonts/Rajdhani-OFL.txt` |
| Lucide (icon font) | ISC License | `src/ByteOracle.Desktop/Assets/Fonts/lucide-LICENSE.txt` |
| Inter (font, via Avalonia.Fonts.Inter) | SIL Open Font License 1.1 (package: MIT) | https://github.com/rsms/inter |

## Libraries (NuGet packages)

| Component | License |
|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter | MIT |
| CommunityToolkit.Mvvm | MIT |
| Microsoft.EntityFrameworkCore.Sqlite.Core, Microsoft.Data.Sqlite | MIT |
| Microsoft.Extensions.Hosting and related Microsoft.Extensions packages | MIT |
| SQLite3 Multiple Ciphers (SQLite3MC.PCLRaw.bundle) | MIT |
| SQLite | Public domain |
| SQLitePCLRaw | Apache License 2.0 |
| Konscious.Security.Cryptography.Argon2 | MIT |
| Docnet.Core (bundles PDFium) | MIT; PDFium: BSD-3-Clause / Apache 2.0 |
| DocumentFormat.OpenXml | MIT |
| Serilog.Extensions.Hosting, Serilog.Sinks.File | Apache License 2.0 |

Test-only dependencies (xUnit, Microsoft.NET.Test.Sdk, Avalonia.Headless) are not part of the application.
