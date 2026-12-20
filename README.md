<div align="center">

<a href="https://github.com/Zaykus/Peel/releases/latest">
  <img src="docs/banner.webp" alt="Peel — Extract massive multi-part archives without 2x free disk space" width="100%" />
</a>

<br />

# Peel

### Unpack 100–250+ GB multi-part archives without needing 2× free disk space.

[![CI Build & Tests](https://github.com/Zaykus/Peel/actions/workflows/ci.yml/badge.svg)](https://github.com/Zaykus/Peel/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/Zaykus/Peel?style=flat&color=60CDFF&labelColor=1B1E23)](https://github.com/Zaykus/Peel/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-232730?labelColor=1B1E23)](https://github.com/Zaykus/Peel/releases/latest)
[![License: GPLv3](https://img.shields.io/badge/license-GPLv3-232730?labelColor=1B1E23)](LICENSE)

[**Download**](#download) · [**Why Peel?**](#why-peel) · [**Features**](#features) · [**Formats**](#supported-formats) · [**Screenshots**](#screenshots) · [**Shortcuts & CLI**](#keyboard-shortcuts--cli) · [**Build**](#building-from-source)

</div>

---

## Why Peel?

Standard extractors keep every `.rar` volume locked on disk until the entire archive finishes — forcing your SSD to store **both** the compressed archive parts *and* the fully unpacked files at the same time.

**Peel** unpacks sequentially through RARLAB's official `UnRAR64.dll`, writes via 64-bit Win32 `WriteFile` with **zero file pre-allocation**, and deletes each completed volume (`part1.rar` → `part2.rar` → …) the instant it unlocks. Before removing a single byte, Peel verifies CRC32 integrity and simulates exact NTFS/exFAT cluster overhead — automatically staging trailing parts onto a secondary drive with rollback protection whenever a single drive is still too tight.

| Example: 200 GB 4-Part RAR5 Archive | Standard Extractors | Peel (Live Peel Mode) |
| :--- | :--- | :--- |
| **Peak Free Space Required** | ~400 GB *(archives + unpacked files)* | **~200 GB + 1 volume** *(parts deleted as they finish)* |
| **Huge Single Files (100+ GB `.pak`/`.ucas`)** | Pre-allocates full final size upfront | **Zero pre-allocation** *(grows sequentially while space frees)* |
| **Corrupt / Missing Volume Safety** | Fails mid-unpack after filling drive | **Pre-delete CRC32 verification** + amber gap warnings upfront |
| **Drive Still Tight?** | Fails with `Not enough space` | **Auto Overflow Drive Staging** with rollback journal |

---

## Download

Grab the latest verified Windows x64 build from **[GitHub Releases](https://github.com/Zaykus/Peel/releases/latest)**:

| Package | Size | Best For |
| :--- | :--- | :--- |
| **`Peel-Setup-vX.Y.Z-win-x64.exe`** | ~66 MB | **Windows Installer (Recommended)** — zero prerequisites, Start Menu/Desktop shortcuts, optional Explorer right-click menu, clean uninstaller |
| **`Peel-vX.Y.Z-win-x64-standalone.exe`** | ~71 MB | **Portable Standalone** — single `.exe`, runs on any Windows 10/11 x64 PC with zero runtime dependencies |
| **`Peel-vX.Y.Z-win-x64.exe`** | ~5.8 MB | **Portable Slim** — lightweight `.exe` for PCs with [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) installed |
| **`SHA256SUMS.txt`** | — | Cryptographic SHA-256 checksums for verifying every release asset |

> **Built-In Auto-Updater:** Peel checks GitHub Releases silently in the background, surfaces a subtle **`Update`** pill in the title bar when a new version ships, matches your install type automatically, and verifies **SHA-256** against `SHA256SUMS.txt` before installing.

---

## Features

### Live Multi-Part Peeling & Smart Space Planner
- **On-the-Fly Volume Deletion:** Unpacks multi-volume RAR5 sets sequentially and deletes each volume immediately once unlocked, reclaiming tens of gigabytes mid-extraction.
- **Zero File Pre-Allocation:** Streams files through Win32 `WriteFile`, preventing upfront reservation failures on massive 150+ GiB game assets or datasets.
- **Cluster-Accurate Disk Math:** Simulates NTFS/exFAT cluster slack + `$MFT` overhead, warns on FAT32 >4 GiB file limits, and previews **Free Now**, **Disk Needed / Lowest Point**, **Final (Keep)**, and **Final (Peel)** alongside a visual drive impact bar.
- **Safety-First Verification & Rollback:** Runs a full read-only **CRC32 pass** before deleting any part, stages trailing volumes to a secondary drive when needed, and restores moved files automatically via a rollback journal if cancelled or interrupted.
- **Full RAR5 Edge-Case Hardening:** Handles 32K long paths (`FileNameEx`), `-oi` deduplicated references, hardlinks, confined symlinks, large dictionaries (`UCM_LARGEDICT`), read-only attributes, and directory timestamps.

### Built-In Browser & Virtual Archive Folders
- **Instant `Browse PC` Home:** Opens directly into a live PC browser that auto-detects archives across `Downloads\Compressed`, `Downloads`, `Desktop`, and `Documents`, paired with Quick Access pills, live clickable sidebar drives (`C:\`, `D:\`), and a docked **Recent Archives** bar.
- **Single-Pass Multi-Part Folding:** Collapses split sets (`.part1..N.rar`, `.r00`–`.z99`, `.7z.001`, `.z01`) into one clean row with combined size, part count badges, and amber gap alerts when a volume is missing.
- **Explore Archives Like Real Folders:** Double-click any archive (or click **Explore**) to browse inside it with seamless disk-to-archive breadcrumbs (`C: › Temp › Archives › Sample.zip › Assets`), a 4-column **Archive Overview** footer, and selective file/folder extraction.
- **Flat Archive Explorer & Batch Queue:** Switch to a flat searchable file list with extension filtering and CRC32 inspection, or queue multiple archives for sequential unattended extraction.

### Everyday Archive Toolbox
- **Create Archives (`Ctrl+N`):** Drag-and-drop files or folders to pack into `.zip` (built-in engine), `.7z` (LZMA2 + AES-256 + encrypted filenames), `.tar.gz`, or `.tar` with multi-volume splitting (`100m`, `700m`, `2g`, `4g` FAT32) and Explorer folder right-click *Compress with Peel...*.
- **Quick Look & Binary Hex Inspector (`Space`):** Inspect text, code, logs, NFO, JSON, and images directly on disk or *inside* archives without extracting — plus a built-in **4 KiB Hex Inspector** for binary files and a Word Wrap toggle.
- **Single-Pass Checksum Calculator (`Ctrl+H`):** Computes **CRC32, MD5, SHA-1, SHA-256, and SHA-512** simultaneously in one sequential pass, with drag-and-drop re-hashing, inline `Copied ✓` confirmations, and live paste-to-verify (`MATCH` / `MISMATCH`).
- **Encrypted Password Vault:** Stores saved passwords encrypted to your Windows user account via **Windows DPAPI** (`CryptProtectData`) and silently auto-unlocks matching encrypted archives before prompting.
- **Optional File Manager Integration:** Auto-detects [RustyFiles](https://github.com/gelenmedya/rustyfiles) (MIT License) for opening output folders, jumping to recent folders, and `DirectLook` previews, with seamless fallback to Windows Explorer.

### Themes, Typography & Ergonomics
- **8 WCAG 2.1 AA-Verified Live Themes:** Zero-restart switching between **Fluent Dark**, **Fluent Light**, **OLED Pure Black**, **Charcoal Amber**, **Cobalt Ink**, **Deep Tide**, **Catppuccin Mocha**, and **Nord Polar** — with automatic Windows DWM dark/light frames on every window and dialog.
- **Live Accents & Fonts:** 8 accent presets including live **Windows** system accent sync, bundled **Cal Sans Text UI** / **Inter** / **Segoe UI** live font switching, **UI Density**, **Corner Radius**, **Border Contrast**, and **Text Scale** (`90%–120%`).

---

## Supported Formats

| Format | Browse & Extract | Live Peel & Delete | Create Archive | Engine |
| :--- | :---: | :---: | :---: | :--- |
| **RAR / RAR5** (`.rar`, `.part1..N.rar`, `.r00`) | Yes | **Yes** *(per-volume live delete)* | — | Bundled EV-signed `UnRAR64.dll` |
| **ZIP** (`.zip`) | Yes | Post-extract cleanup | **Yes** | Built-in `.NET` native engine |
| **7-Zip** (`.7z`, `.7z.001`) | Yes | Post-extract cleanup | **Yes** *(LZMA2 + AES-256 + split)* | Auto-detected `7z.exe` |
| **TAR / GZ / BZ2 / XZ** | Yes | Post-extract cleanup | **Yes** (`.tar`, `.tar.gz`) | Auto-detected `7z.exe` |
| **ISO / CAB / WIM / Split ZIP** (`.z01`) | Yes | Post-extract cleanup | — | Auto-detected `7z.exe` |

---

## Screenshots

| Browse PC & Multi-Part Folding | Extract & Smart Space Planner |
| :---: | :---: |
| ![Browse PC Home](docs/screenshots/home.png) | ![Extract & Space Planner](docs/screenshots/workspace.png) |

<details>
<summary><strong>More Screenshots — Virtual Archive Folders, Archive Explorer & Dark / Light Themes</strong></summary>

<br />

| Explore Inside Archives Like Folders | Flat Searchable Archive Explorer & CRC32 |
| :---: | :---: |
| ![Explore Inside Archive](docs/screenshots/archive-folder.png) | ![Archive Explorer](docs/screenshots/explorer.png) |

| Themes & Style Studio (Fluent Dark) | Themes & Style Studio (Fluent Light) |
| :---: | :---: |
| ![Themes Studio Dark](docs/screenshots/themes.png) | ![Themes Studio Light](docs/screenshots/themes-light.png) |

</details>

---

## Keyboard Shortcuts & CLI

| Shortcut | Action | Shortcut | Action |
| :--- | :--- | :--- | :--- |
| `Ctrl+O` | Open Archive | `Space` | Quick Look / Binary Hex Inspector |
| `Ctrl+N` | Create Archive | `Enter` | Open Folder / Explore Inside Archive |
| `Ctrl+E` | Start Extraction | `Esc` / `Backspace` | Exit Archive / Go Up One Level |
| `Ctrl+T` | Verify Integrity (CRC32) | `Ctrl+F` or `/` | Focus Filter Box |
| `Ctrl+H` | Checksum Calculator | `Ctrl+L` | Edit Path Bar |
| `Ctrl+J` | Toggle Activity Console | `Alt+←` / `Alt+→` / `F5` | Back / Forward / Refresh |

<details>
<summary><strong>Command-Line Flags (Scripts, Explorer & File-Manager Integration)</strong></summary>

<br />

```powershell
# Open a folder in Browse PC, or load an archive in Extract & Space Planner
Peel.exe "C:\Downloads"
Peel.exe "C:\Downloads\Archive.part1.rar"

# Jump directly to specific workflows
Peel.exe --explore "C:\Downloads\Archive.zip"          # Browse inside archive as a virtual folder
Peel.exe --stream-delete "C:\Downloads\Set.part1.rar"  # Open Space Planner with Peel & Delete armed
Peel.exe --verify "C:\Downloads\Set.part1.rar"         # Verify archive CRC32 integrity
Peel.exe --compress "C:\FolderToPack"                  # Open Create Archive dialog pre-loaded
Peel.exe --themes                                      # Open directly to Themes & Style Studio

# Headless Explorer context menu hooks (zero UI window)
Peel.exe --install-context-menu
Peel.exe --uninstall-context-menu
```

</details>

---

## Building from Source

Requires **.NET 8 SDK** (or newer) on Windows x64:

```powershell
# 1. Run the 18-test automated reliability, safety & WCAG contrast suite
dotnet run --project Tests\Peel.Tests\Peel.Tests.csproj -c Release

# 2. Build slim portable .exe (uses installed .NET 8 Desktop Runtime)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# 3. Build self-contained portable .exe (zero runtime prerequisites)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist-standalone

# 4. Build Windows Setup Installer (requires Inno Setup 6)
iscc installer\Peel.iss
```

### Releases & CI
- **CI (`ci.yml`):** Compiles in Release mode and runs all **18 automated tests** on every push and pull request to `main`.
- **Auto-Release (`release.yml`):** Pushing any version tag (`git tag vX.Y.Z && git push origin vX.Y.Z`) runs the test suite, compiles the Windows Installer plus standalone & slim portable binaries, generates `SHA256SUMS.txt`, extracts release notes from [CHANGELOG.md](CHANGELOG.md), and publishes the GitHub Release.

---

## Contributing

Bug reports, feature ideas, and pull requests are welcome! See **[CONTRIBUTING.md](CONTRIBUTING.md)** for setup instructions, architecture layout, and extraction-safety guidelines.

## License & Third-Party Notices

- **Peel** is licensed under the **GNU General Public License v3.0 (GPLv3)** with an explicit Section 7 linking permission for `UnRAR64.dll` — see [LICENSE](LICENSE).
- Bundles RARLAB's freeware `UnRAR64.dll` (copyright Alexander L. Roshal) — see [Assets/UNRAR_LICENSE.txt](Assets/UNRAR_LICENSE.txt).
- Bundles **Cal Sans Text UI**, **Inter**, and **JetBrains Mono** fonts under the SIL Open Font License 1.1 — see [Assets/Fonts/OFL_LICENSE.txt](Assets/Fonts/OFL_LICENSE.txt).
- Optional companion file-manager handoff for [RustyFiles](https://github.com/gelenmedya/rustyfiles) (MIT License, copyright Özer Güzel).
