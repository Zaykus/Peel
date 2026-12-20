# Peel

[![CI Build & Tests](https://github.com/Zaykus/Peel/actions/workflows/ci.yml/badge.svg)](https://github.com/Zaykus/Peel/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/Zaykus/Peel?style=flat&color=ffffff&labelColor=000000)](https://github.com/Zaykus/Peel/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-111111?labelColor=000000)](https://github.com/Zaykus/Peel/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-111111?labelColor=000000)](LICENSE)

**Peel** is an **AMOLED pure-black & crisp-white** Windows archive unpacker designed for extracting massive multi-part archives on tight SSDs — peeling each RAR volume off your drive the moment it finishes reading, with **zero file pre-allocation**, **cluster-accurate space planning**, and **automatic overflow drive staging with rollback protection**.

![Peel Workspace](docs/screenshots/workspace.png)

---

## Download

Grab the latest verified Windows x64 build from **[GitHub Releases](https://github.com/Zaykus/Peel/releases/latest)**:

| Binary | Size | Requirements |
|---|---|---|
| **`Peel-vX.Y.Z-win-x64.exe`** | ~950 KB | Windows 10/11 x64 + [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) |
| **`Peel-vX.Y.Z-win-x64-standalone.exe`** | ~65 MB | **Zero prerequisites** — runs on any Windows 10/11 x64 PC |
| **`SHA256SUMS.txt`** | — | SHA-256 checksums for all release binaries |

Both binaries bundle RARLAB's official EV-signed `UnRAR64.dll` and a built-in `.zip` engine (7-Zip is auto-detected for `.7z`, `.tar`, `.gz`, `.bz2`, `.xz`, `.iso`, `.cab`, `.wim`).

---

## Key Features

### In-Place Multi-Part RAR Stream Extraction & Deletion
- Reads one volume at a time via official `UnRAR64.dll`, closing and immediately deleting each finished volume (`part1.rar` → `part2.rar` → `part3.rar`) to reclaim SSD space live.
- Streams output sequentially via 64-bit Win32 `WriteFile` with **zero file pre-allocation** — even single 180+ GiB `.ucas`/`.pak` files grow incrementally instead of failing up front.
- Full RAR5 support: 32K long paths (`FileNameEx`), `-oi` deduplicated file references, hardlinks, confined symlinks, large dictionaries (`UCM_LARGEDICT`), and bottom-up directory timestamp preservation.

### Cluster-Accurate Smart Space Planner & Overflow Staging
- Simulates real NTFS/exFAT cluster slack + `$MFT` overhead and enforces FAT32 4 GiB limits.
- Visual **Projected Free-Space Timeline** shows peak headroom dips before you click Extract.
- Automatically stages trailing parts (e.g., `part4.rar`) onto a secondary drive when headroom is tight, redirects `UnRAR64.dll` across drives seamlessly, and includes a **staging rollback journal** if cancelled or interrupted.

### Modern AMOLED Workflow & Explorer Integration
- **Live Extraction Mission Control:** 4-stage pipeline stepper, throughput/ETA/space-reclaimed telemetry, live per-volume status cards, **Windows Taskbar progress overlay**, automatic sleep prevention (`SetThreadExecutionState`), post-completion actions (*Open Output Folder* / *Sleep PC*), and persistent **Stop** button.
- **Archive Explorer:** Debounced search, O(1) bulk selection, right-aligned tabular sizes/CRCs, right-click copy, selective extraction, and double-click **Quick Preview**.
- **Batch Queue & Single-Instance IPC:** Multi-selecting `part1..part4` in Explorer merges cleanly into one window via named-pipe IPC; distinct archives auto-queue sequentially.
- **Windows Explorer Right-Click Menu (HKCU, No Admin):** One-click install/remove in *Tools & Settings* with *Open in Peel*, *Smart Extract Here* (prevents desktop folder bombs and double-nesting), *Peel & Delete Parts*, *Verify Integrity*, and *Browse*.

<details>
<summary>More Screenshots (Hero Dropzone & Archive Explorer)</summary>

![Hero Dropzone](docs/screenshots/hero.png)

![Archive Explorer](docs/screenshots/explorer.png)

</details>

---

## Building from Source

Requires **.NET 8 SDK** (or newer) on Windows x64:

```powershell
# Run the 11-test automated reliability & safety suite
dotnet run --project Tests\Peel.Tests\Peel.Tests.csproj -c Release

# Build slim portable .exe (uses installed .NET 8 Desktop Runtime)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# Build fully self-contained .exe (zero runtime prerequisites)
dotnet publish Peel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist-standalone
```

## Releases & CI

- **CI (`ci.yml`):** Automatically compiles and runs all 11 automated tests on every push and pull request to `main`.
- **Auto-Release (`release.yml`):** Pushing any version tag (`git tag v2.0.0 && git push origin v2.0.0`) or triggering the workflow manually runs the full test suite, builds both slim and standalone `.exe` artifacts, generates `SHA256SUMS.txt`, extracts the matching version notes from [CHANGELOG.md](CHANGELOG.md), and publishes the GitHub Release automatically.

## License & Third-Party Notices

- **Peel** is licensed under the [MIT License](LICENSE).
- Bundles RARLAB's freeware `UnRAR64.dll` (copyright Alexander L. Roshal) — see [Assets/UNRAR_LICENSE.txt](Assets/UNRAR_LICENSE.txt).
