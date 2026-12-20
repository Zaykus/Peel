# Peel

[![CI Build & Tests](https://github.com/Zaykus/Peel/actions/workflows/ci.yml/badge.svg)](https://github.com/Zaykus/Peel/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/Zaykus/Peel?style=flat&color=ffffff&labelColor=000000)](https://github.com/Zaykus/Peel/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-111111?labelColor=000000)](https://github.com/Zaykus/Peel/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-111111?labelColor=000000)](LICENSE)

**Peel** is a Windows archive unpacker built for extracting huge multi-part archives (100–250+ GB games, repacks, and datasets) when your SSD doesn't have 2× free space.

Standard extractors keep locks across every part until extraction finishes — forcing you to hold both the `.rar` volumes *and* the full unpacked output on disk simultaneously. **Peel** reads one volume at a time through RARLAB's official `UnRAR64.dll`, streams files sequentially with **zero file pre-allocation**, and deletes each finished volume (`part1.rar` → `part2.rar` → …) the instant it closes. When a single drive is still too tight, Peel simulates exact disk headroom up front and automatically stages trailing volumes onto a secondary drive with rollback protection.

![Peel Browse PC Home](docs/screenshots/home.png)

---

## Download

Grab the latest verified Windows x64 build from **[GitHub Releases](https://github.com/Zaykus/Peel/releases/latest)**:

| Binary | Size | Requirements |
|---|---|---|
| **`Peel-Setup-vX.Y.Z-win-x64.exe`** | ~65 MB | **Windows Installer (Recommended)** — zero prerequisites, Start Menu/Desktop shortcuts, optional Explorer right-click menu & clean uninstaller |
| **`Peel-vX.Y.Z-win-x64.exe`** | ~2.5 MB | Portable Slim — Windows 10/11 x64 + [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) |
| **`Peel-vX.Y.Z-win-x64-standalone.exe`** | ~67 MB | Portable Standalone — **zero prerequisites** (runs on any Windows 10/11 x64 PC) |
| **`SHA256SUMS.txt`** | — | SHA-256 checksums for all release binaries |

All builds bundle RARLAB's EV-signed `UnRAR64.dll` and a native `.zip` engine (7-Zip is auto-detected for `.7z`, `.tar`, `.gz`, `.bz2`, `.xz`, `.iso`, `.cab`, `.wim`).

---

## What Peel Solves

### 1. In-Place Multi-Part RAR Extraction & Live Part Deletion
- Unpacks multi-volume RAR5 sets sequentially and deletes each volume the moment it finishes reading — reclaiming tens of gigabytes mid-extraction.
- Writes via 64-bit Win32 `WriteFile` with **zero file pre-allocation**, so single 180+ GiB `.ucas`/`.pak` files grow incrementally instead of failing on disk check.
- Pre-verifies full archive CRC32 integrity (read-only) before deleting a single part — aborting cleanly if any volume is corrupt.
- Full RAR5 spec support: 32K long paths (`FileNameEx`), `-oi` deduplicated references, hardlinks, confined symlinks, large dictionaries (`UCM_LARGEDICT`), `ReadOnly` clearing, and directory timestamp preservation.

### 2. Cluster-Accurate Space Planner & Auto Overflow Staging
- Calculates real NTFS/exFAT cluster slack + `$MFT` overhead and blocks FAT32 >4 GiB writes before starting.
- Shows live headroom projections (free now, disk needed / lowest point during peel, final free space in Keep vs. Peel mode) before you click **Start**.
- Automatically moves trailing volumes (e.g., `part4.rar`) to a secondary drive when needed, redirects `UnRAR64.dll` across drives seamlessly, and restores staged files automatically via a rollback journal if cancelled or interrupted.

![Peel Space Planner Workspace](docs/screenshots/workspace.png)

### 3. Ready-to-Pick Built-In File Browser (Zero Dialog Friction)
- Launches directly into **Browse PC** with archives auto-detected across `Downloads\Compressed`, `Downloads`, `Desktop`, and `Documents`, plus 1-click Quick Access pills and clickable sidebar drives (`C:\`, `D:\`).
- Folds multi-part sets (`.part1..N.rar`, `.r00`–`.z99`, `.7z.001`, `.z01`) into a single row with combined size, part count, and missing-part gap warnings.
- Clickable breadcrumbs (`Ctrl+L` editable path bar), instant folder filter (`/`), `Archives only` toggle, 1-click **Open**, and checkbox multi-select directly into **Batch Queue**.

### 4. Built for Everyday Unpacking
- **Archive Explorer:** Two-tone folder/filename paths, debounced search, master select-all, tabular right-aligned sizes & CRCs, selective extraction, and double-click **Quick Preview**.
- **Live Mission Control:** 4-stage pipeline stepper, throughput/ETA/space-reclaimed readouts, per-volume live cards, Windows Taskbar progress overlay, sleep prevention, post-completion actions (*Open Output Folder* / *Sleep PC*), and persistent **Stop**.
- **Windows Explorer Right-Click Menu (HKCU, No Admin):** One-click install/remove in *Tools & Settings* with *Open in Peel*, *Smart Extract Here*, *Peel & Delete Parts*, *Verify Integrity*, and *Browse*. Single-instance IPC merges Explorer multi-select into one window.
- **Crisp Dark Interface:** High-contrast pure-black UI with bundled static **Inter** + **JetBrains Mono** fonts for sharp rendering on Windows 10 and Windows 11.

<details>
<summary>Archive Explorer Screenshot</summary>

![Archive Explorer](docs/screenshots/explorer.png)

</details>

---

## Building from Source

Requires **.NET 8 SDK** (or newer) on Windows x64:

```powershell
# Run the 12-test automated reliability & safety suite
dotnet run --project Tests\Peel.Tests\Peel.Tests.csproj -c Release

# Build slim portable .exe (uses installed .NET 8 Desktop Runtime)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# Build fully self-contained .exe (zero runtime prerequisites)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist-standalone

# Build Windows Installer (requires Inno Setup 6)
iscc installer\Peel.iss
```

## Releases & CI

- **CI (`ci.yml`):** Automatically compiles and runs all 12 automated tests on every push and pull request to `main`.
- **Auto-Release (`release.yml`):** Pushing any version tag (`git tag v2.1.0 && git push origin v2.1.0`) or triggering manually runs the full test suite, builds the **Inno Setup Windows Installer** plus slim & standalone portable `.exe` binaries, generates `SHA256SUMS.txt`, extracts the matching section from [CHANGELOG.md](CHANGELOG.md), and publishes the GitHub Release.

## License & Third-Party Notices

- **Peel** is licensed under the [MIT License](LICENSE).
- Bundles RARLAB's freeware `UnRAR64.dll` (copyright Alexander L. Roshal) — see [Assets/UNRAR_LICENSE.txt](Assets/UNRAR_LICENSE.txt).
- Bundles **Inter** and **JetBrains Mono** fonts under the SIL Open Font License 1.1 — see [Assets/Fonts/OFL_LICENSE.txt](Assets/Fonts/OFL_LICENSE.txt).
