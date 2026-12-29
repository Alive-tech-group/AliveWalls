# Third-Party Notices & Open-Source Attributions

AliveWall is an independent project developed by **Alive Tech Group** ([github.com/Alive-tech-group/AliveWalls](https://github.com/Alive-tech-group/AliveWalls)) and is **not** affiliated with or endorsed by Lively Wallpaper.

While AliveWall's own original source code is **All Rights Reserved** (source-available, no public reuse license granted — see `LICENSE`), this project includes or interoperates with the following third-party open-source projects, specifications, and community artworks. Each third-party component remains strictly under its own original license. All trademarks and copyrights belong to their respective owners.

---

## 1. Community Wallpaper Packs & Specification Interoperability

- **Project**: [Lively Wallpaper](https://github.com/rocksdanister/lively)
- **Author**: Dani John (`rocksdanister`) and contributors
- **License**: GNU General Public License v3.0 (GPL-3.0)
- **Usage in AliveWall**:
  - Interoperability with the open `LivelyInfo.json` / `LivelyProperties.json` manifest and property schema as well as compatible web-wallpaper JavaScript bridge callbacks (`livelyPropertyListener`, `livelyAudioListener`, `livelySystemInformation`, `livelyCurrentTrack`).
  - Inclusion of open-source community wallpaper packs (`lively-*` folders under `AliveWall.App/Assets/BuiltInWallpapers/`). Individual artists remain credited in each wallpaper's `LivelyInfo.json` metadata (`Author` field), including Dre, PavelDoGreat, Teodor Vasile, and other contributors.

---

## 2. Engines & Libraries

### mpv
- **Project**: [mpv.io](https://mpv.io/)
- **License**: GPL-2.0+ / LGPL-2.1+
- **Usage**: Hardware-accelerated video wallpaper playback engine (`AliveWall.App/Assets/Plugins/mpv/`).

### WPF-UI
- **Project**: [lepoco/wpfui](https://github.com/lepoco/wpfui)
- **License**: MIT License
- **Usage**: Windows 11 Fluent Design controls, icons, theming, and Tabbed/Mica/Acrylic backdrop integration.

### NAudio
- **Project**: [naudio/NAudio](https://github.com/naudio/NAudio)
- **License**: MIT License
- **Usage**: WASAPI audio loopback capture feeding real-time audio-reactive wallpaper visualizers.

### CommunityToolkit.Mvvm
- **Project**: [CommunityToolkit/dotnet](https://github.com/CommunityToolkit/dotnet)
- **License**: MIT License
- **Usage**: Lightweight MVVM utilities.

### Microsoft Edge WebView2
- **Project**: [Microsoft Edge WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)
- **License**: Microsoft Edge WebView2 Runtime License
- **Usage**: Modern Chromium/WebGL runtime for interactive web wallpapers and 3D depth scenes.

---

*If you are an author of a bundled community asset and would like an attribution corrected or an asset removed, please open an issue at https://github.com/Alive-tech-group/AliveWalls.*
