<div align="center">

<img src="AliveWall.App/Assets/AliveWall.png" width="108" alt="AliveWall Logo" />

# AliveWall

### *A Living Space Beyond the Desktop.*

**AliveWall** is a dynamic visual environment crafted for Windows 11 — uniting real-time WebGL/3D scenes, hardware-accelerated video, interactive shaders, and deep Windows shell integration inside a native Fluent Design experience.

<p>
  <a href="https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable">
    <img alt="Download Windows Stable" src="https://img.shields.io/badge/Windows-Stable%20v1.0.1-6366F1?style=for-the-badge&logo=windows11&logoColor=white" />
  </a>
  <a href="https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable">
    <img alt="Download Android Stable" src="https://img.shields.io/badge/Android-Stable%20v1.0.2-10B981?style=for-the-badge&logo=android&logoColor=white" />
  </a>
  <a href="https://t.me/mas_7er">
    <img alt="Developer Mas_7er" src="https://img.shields.io/badge/Dev-Mas__7er-26A5E4?style=for-the-badge&logo=telegram&logoColor=white" />
  </a>
  <a href="releases-android.txt">
    <img alt="SHA-256 Verified" src="https://img.shields.io/badge/Releases-SHA--256%20Verified-10B981?style=for-the-badge&logo=shield&logoColor=white" />
  </a>
</p>

<p>
  <img alt="Platforms" src="https://img.shields.io/badge/Platforms-Windows%2011%20%7C%20Android-1E293B?style=flat-square" />
  <img alt="Runtime" src="https://img.shields.io/badge/.NET-8.0%20Self--Contained-512BD4?style=flat-square" />
  <img alt="Built-in Scenes" src="https://img.shields.io/badge/Built--In%20Scenes-58%20Curated-8B5CF6?style=flat-square" />
  <img alt="License" src="https://img.shields.io/badge/License-All%20Rights%20Reserved-EF4444?style=flat-square" />
</p>

<br/>

<img width="1919" height="1079" alt="Screenshot 2026-12-29 115605" src="https://github.com/user-attachments/assets/9793920d-1595-4a84-acac-82b508538db0" />


</div>

---

## Vision & Philosophy

A wallpaper should not be limited to a static image or a continuously looping video. It can be an environment, a simulation, an interactive canvas, or an experience that responds to its surroundings.

Built around a flexible rendering architecture by **Alive Tech Group** (Lead Developer: **[Mas_7er](https://t.me/mas_7er)**), **AliveWall** brings together real-time graphics, interactive scenes, multimedia experiences, and customizable visual environments under one unified platform — with tailored native experiences envisioned for both **Windows** and **Android**.

> *Designed to move. Built to respond. Made to feel alive.*

---

## Real-Time Customization & Live Effects

<img width="1919" height="1079" alt="Screenshot 2026-12-29 115648" src="https://github.com/user-attachments/assets/cd4c6a4f-d34e-4b9f-afcc-de42d87ebec6" />

- **Compact Floating Customize Window**: Adjust real-time scene sliders, styles, toggles, and color pickers directly over your live desktop — the window's translucent Windows 11 Tabbed material adapts dynamically to the active wallpaper.
- **Quick Blur & Dim Effects + Saved Presets**: Add subtle depth-of-field blur (`0–24px`) or ambient dimming (`0–80%`) to any wallpaper, and save unlimited named presets per scene.
- **Zero-Lag Color & Backdrop Sync**: AliveWall captures native monitor-resolution lossless PNG snapshots from your running scene and syncs Windows 11 accent colors & wallpaper once cleanly when you close the customization panel.

---

## Key Features

### Curated Library & Media Engines
- **58 Built-In Live Wallpapers** pre-organized into **6 curated collections**:
  `Space & Sci-Fi` • `Nature & Ambient` • `Abstract & Fluid` • `3D & Interactive` • `Audio & HUD` • `Cyber & Retro`
- **Custom Categories & Favorites**: Pick or create custom collections when importing any wallpaper, re-categorize via right-click, filter by collection/format, and sort by Name, Category, Favorites, or Recent.
- **Multi-Engine Rendering**:
  - **Interactive Web & WebGL** via Microsoft Edge WebView2
  - **Hardware-Accelerated Video** via `mpv` (DXVA/D3D11VA) with automatic WebView2 HTML5 fallback
  - **3D Depth Photo Studio** — turns any 2D photo into a mouse-reactive 3D parallax wallpaper
  - **Web URLs, Animated GIFs, High-Res Photos, `.zip` Packs & `.exe` Scenes** (with automatic YouTube & Shadertoy embed conversion)
- **Crisp True-Color Previews**: 24-bit static card thumbnails + full GIF89a delta-frame composited hover animations encoded with adaptive 256-color Median-Cut palettes.

### Deep Windows 11 Integration
- **Native Tabbed Fluent UI**: Uses Windows 11 Tabbed backdrop by default (with Mica & Acrylic options) and VSync-locked inertial smooth scrolling throughout the app.
- **System-Wide Mica → Tabbed Upgrade**: Optional toggle that upgrades other Windows 11 Mica apps to Tabbed style (automatically restored on exit).
- **Dynamic Accent Logo & Theme Sync**: AliveWall's flat vector logo across TitleBar, Taskbar, System Tray, and About automatically adapts to your wallpaper's dominant accent color.
- **Windows Lock Screen & Desktop Sync**: Keeps your Windows desktop backdrop and optional Lock Screen synced with native full-resolution frames.
- **Taskbar Styling & Ambient Tint**: Clear, Blur, and Fluent Acrylic taskbar modes with optional ambient tinting from your active wallpaper (cleanly restored on exit).
- **Click-Through Desktop Overlay**: Optional floating Fluent Clock (`12h/24h`), Date, Windows **Now Playing** media card, and live **Engine CPU/RAM** mini badge with customizable corner, scale (`75%–135%`), and opacity (`40%–100%`).
- **Desktop Icons Hide & Auto-Hide**: Hide desktop icons on demand or automatically after desktop inactivity (restored immediately on mouse movement and guaranteed restored on exit).

### Productivity, Performance & Control
- **Quick Switcher (`Ctrl+K` / `Alt+Shift+W`)**: Spotlight-style floating command palette to search and switch wallpapers in milliseconds from anywhere in Windows.
- **Focus / Zen Mode (`Alt+Shift+F`)**: One-click distraction-free mode that calmly blurs, dims, mutes, and pauses your desktop without altering saved scene settings.
- **Power & Performance Profiles**: Switch between **Eco** (battery & low GPU), **Balanced**, and **Ultra**, plus live TitleBar CPU/RAM telemetry, fullscreen/maximized auto-pause, **App Profiles** (auto-switch wallpaper per focused app), and per-app Pause/Ignore/Mute rules.
- **Customizable Global Hotkeys & Desktop Double-Click**: Rebind system-wide shortcuts right inside Settings, and trigger custom actions by double-clicking empty desktop space.
- **Smooth Audio Fade & Real-Time Visualizer**: Gentle audio fade-in/fade-out on focus changes + 128-bin WASAPI loopback spectrum feed.
- **Multi-Monitor & Screensaver**: Per-Monitor, Span Across All, and Duplicate arrangements, plus a fullscreen multi-monitor live screensaver with optional lock on resume.
- **Portable Backup & Discover**: Export/import all settings, favorites, categories, hotkeys, presets, and profiles as `.alivewall.json`, and browse community packs from `Alive-tech-group/AliveWalls`.

---

## Installation & Strict SHA-256 Verification

1. Download **`AliveWall-Setup.exe`** from [**GitHub Stable Releases**](https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable).
2. Run **`AliveWall-Setup.exe`** — a native Windows 11 Fluent installer installs AliveWall per-user (no UAC prompt required), registers Start Menu & Desktop shortcuts, adds an entry to **Windows Settings → Installed Apps**, and includes a matching Fluent uninstaller.
3. **Built-In Strict Integrity & Update Security**:
   - Every official release's exact `SHA-256` checksum is recorded in [`releases.txt`](releases.txt) (covering both `AliveWall-Setup.exe` and the installed `AliveWall.exe`).
   - AliveWall verifies both your installed build and every downloaded update strictly against GitHub's `releases.txt` — if a hash ever mismatches, installation is blocked immediately and a security warning is displayed.

### Verify Manually (PowerShell)
```powershell
Get-FileHash .\AliveWall-Setup.exe -Algorithm SHA256
```

Compare the output against the official hash listed in [`releases.txt`](releases.txt).

---

## Keyboard Shortcuts

### In-App Shortcuts
| Shortcut | Action |
| :--- | :--- |
| `Ctrl + K` | Open **Quick Switcher** palette |
| `Ctrl + F` | Jump to Library & focus search |
| `Ctrl + P` | Pause / Resume all wallpapers |
| `Ctrl + M` | Mute / Unmute wallpaper audio |
| `Esc` | Close Quick Switcher or Customize window |

### Global System-Wide Hotkeys *(customizable in Settings → Controls & Shortcuts)*
| Default Shortcut | Action |
| :--- | :--- |
| `Alt + Shift + W` | Open **Quick Switcher** from anywhere |
| `Alt + Shift + F` | Toggle **Focus / Zen Mode** |
| `Alt + Shift + P` | Pause / Resume wallpapers |
| `Alt + Shift + M` | Mute / Unmute audio |
| `Alt + Shift + R` | Shuffle random wallpaper |
| `Alt + Shift + I` | Hide / Show desktop icons |

---

## CLI Arguments

```text
AliveWall.exe --minimized          # Start hidden in the system tray
AliveWall.exe --pause              # Toggle global pause
AliveWall.exe --screensaver        # Launch fullscreen screensaver immediately
AliveWall.exe --set <filePath>     # Import and apply a wallpaper file
AliveWall.exe --exit               # Close running instance cleanly
```

---

## Project Structure & Building From Source

```text
windows/
├── AliveWall.sln
├── AliveWall.Core/        # Progman/WorkerW host, DWM sync, UpdateService (SHA-256), audio, telemetry, library
├── AliveWall.App/         # Windows 11 WPF-UI app, WebView2/mpv hosts, Quick Switcher, Customize, 58 built-in scenes
├── AliveWall.Installer/   # Native Windows 11 Fluent Setup & Uninstall application
├── AliveWall.Tests/       # xUnit automated test suite
├── build-release.ps1      # Automated Fluent installer, source ZIP & releases.txt SHA-256 builder
└── releases.txt           # Official version & SHA-256 verification manifest
```

### Prerequisites
- Windows 10 (`19041+`) or **Windows 11** (recommended)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Microsoft Edge WebView2 Runtime (pre-installed on Windows 11)

### Build, Test & Package Release
```powershell
dotnet restore AliveWall.sln
dotnet build AliveWall.sln -c Release
dotnet test AliveWall.Tests\AliveWall.Tests.csproj -c Release

# Build AliveWall-Setup.exe, clean Source ZIP, and update releases.txt SHA-256 hashes:
powershell -ExecutionPolicy Bypass -File .\build-release.ps1 -Version "1.0.0" -Notes "Initial Stable Release"
```

---

## AliveWall for Android (`v1.0.2`)

- **Unified Discover / Explore**: Browse Official GitHub wallpapers and Community wallpapers uploaded from **Windows** or **Android** via shared Firebase Firestore, with category filters, search, preview caching, and anonymous publishing from My Library or Pick File.
- **Interactive Web, Video, Photo & URL Live Wallpapers**: Full `LivelyProperties.json` support, single/multi-ZIP & backup archive import/export, direct *Open With* `.zip` integration, live hardware blur/dim effects, saved presets, Focus/Zen mode, and auto-hibernation.
- **Material 3 Expressive UI**: Essentials-inspired floating island dock, 120Hz smooth gesture navigation, predictive back, and async thumbnail caching.
- **Google HCT Monet Color Engine (`2021` / `2025` / `2026` + `CMF`)**: Extracts colors directly from your **final customized** live wallpaper and syncs Android system Material You colors via **Root (`libsu` 137-token `FabricatedOverlay`)** or **Shizuku** (including Samsung One UI `SemWT_G_MonetPalette` refresh & guard).
- **Strict SHA-256 Update Verification**: Every official Android APK release is verified strictly against [`releases-android.txt`](releases-android.txt) before installation.

Download **`AliveWall-Android.apk`** from [**GitHub Stable Releases**](https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable) and verify its hash against [`releases-android.txt`](releases-android.txt).

---

## Developer & Community

- **Lead Developer**: **Mas_7er** — [Telegram (@mas_7er)](https://t.me/mas_7er)
- **Organization**: **Alive Tech Group** — [github.com/Alive-tech-group/AliveWalls](https://github.com/Alive-tech-group/AliveWalls)

---

## Credits & Third-Party Notices

**AliveWall** is an independent project developed and maintained by **Alive Tech Group**. It is **not** affiliated with, sponsored by, or endorsed by Lively Wallpaper.

- **Community Wallpapers & Format Compatibility**: AliveWall supports the `LivelyInfo.json` / `LivelyProperties.json` web wallpaper specification for open ecosystem compatibility and bundles open-source community wallpaper packs originating from [Lively Wallpaper](https://github.com/rocksdanister/lively) (by Dani John / `rocksdanister`, GPL-3.0) with original artist attribution preserved on each scene.
- **Open-Source Engines & Libraries**: See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for full license attributions (`mpv`, `Microsoft Edge WebView2`, `WPF-UI`, `NAudio`, `CommunityToolkit.Mvvm`).

---

## License & Source Availability

Copyright © 2026 **Alive Tech Group**. **All Rights Reserved.**

AliveWall's own source code is publicly viewable on [GitHub](https://github.com/Alive-tech-group/AliveWalls) with **no license granted** for copying, redistribution, modification, or derivative works without written permission from Alive Tech Group. Third-party engines and community wallpaper packs remain under their respective licenses — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
