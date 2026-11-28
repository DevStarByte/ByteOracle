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
| Natural Earth 1:50m countries, lakes, populated places (map data) | Public domain | https://www.naturalearthdata.com (packed into `src/ByteOracle.Graph/Assets/world.bin.gz`) |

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
| LibVLCSharp | LGPL 2.1 or later |
| VLC / libvlc (VideoLAN.LibVLC.Windows, VideoLAN.LibVLC.Mac; on Linux the system's VLC) | LGPL 2.1 or later (some plugins GPL 2.0 or later) |

### LGPL components (video playback)

LibVLCSharp and libvlc are used as separate, dynamically loaded libraries and are not modified.
Their source code is available from VideoLAN (https://code.videolan.org/videolan/LibVLCSharp,
https://code.videolan.org/videolan/vlc). As the LGPL requires, you may replace these libraries
with your own modified versions, and the restrictions of ByteOracle's license do not prevent the
reverse engineering needed to debug such replacements. On Linux, ByteOracle uses the VLC installed
by your distribution.

Test-only dependencies (xUnit, Microsoft.NET.Test.Sdk, Avalonia.Headless) are not part of the application.
The demo vault's portraits, camera stills and CCTV clip are generated placeholders, not real people or footage.
