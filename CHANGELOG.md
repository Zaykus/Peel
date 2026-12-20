# Changelog

All notable changes to **Peel** are documented in this file.

## [v2.5.0] - 2026-12-20

### Highlights
- **Layered Fluent Surface Architecture & Visual Refresh:** Rebuilt Peel's shell around calm, layered Windows 11 Fluent surfaces — uniting the title bar and sidebar into a seamless matte charcoal frame (`#202020`) paired with a softly rounded recessed content sheet (`#191919`), gentle elevated cards (`#262626`), warm amber folder icons, accent-tinted archive icons, and clean borderless file tables with rounded pill row hover/selection indicators.
- **New Default Typography (`Cal Sans Text UI`) & Live Font Switcher:** Bundled open-source **Cal Sans Text UI** (SIL OFL 1.1) across Regular, Medium, SemiBold, and Bold weights as the default UI font, with an instant **Interface Font** switcher (*Cal Sans UI*, *Inter*, *Segoe UI*) in *Themes & Style*.
- **Refreshed 8-Theme Gallery, Full Light-Mode Parity & Live Windows Accent Sync:** Promoted **Fluent Dark** and **Fluent Light** (`#F3F3F3` / `#FFFFFF` / `#005FB8`) alongside **OLED Pure Black**, **Charcoal Amber**, **Cobalt Ink**, **Deep Tide**, **Catppuccin Mocha**, and **Nord Polar**, backed by theme-aware semantic warning/danger/success tokens, automatic DWM dark/light frames on every dialog, and a **Windows** accent mode that updates live when you change your Windows accent color.
- **Power-Tool Upgrades across Every Dialog & Screen:**
  - **Quick Look (`Space`):** Added a built-in **4 KiB Hex Inspector** for binary files, a **Word Wrap** toggle for text/code previews, and inline `Copied ✓` feedback.
  - **Create Archive (`Ctrl+N`) & Checksum Calculator (`Ctrl+H`):** Added drag-and-drop file/folder support directly onto both dialogs, live input size readout + `Clear` + password reveal eye in *Create Archive*, and inline `Copied ✓` confirmation in *Checksum Calculator*.
  - **Navigation, Vault & Batch Queue Polish:** Added `Ctrl+F` filter focus across *Browse PC* and *Archive Explorer*, `Esc` to exit virtual archive folders, multi-volume file/size hover tooltips in *Loaded Archive*, rebalanced *Batch Queue* columns with full-path tooltips and double-click inspection, and inline placeholders + `Enter`-to-save in the DPAPI Password Vault.

### Verification
- Expanded automated reliability suite to **18 tests** (adding a mathematical **WCAG 2.1 AA Contrast Gate** enforcing legibility across all 8 built-in themes and light-mode status colors, plus Quick Look Hex Inspector verification) and visually audited every Dark & Light screen.

## [v2.4.1] - 2026-12-20

### UI & UX Polish
- **WCAG AA Secondary & Muted Text Contrast:** Raised muted, secondary, and placeholder text luminance across all 8 built-in themes (including pure `#000000` AMOLED and *Crisp Daylight* light mode) for comfortable readability on dates, subtitles, and helper descriptions.
- **Legible Conditional *Verify CRC32* Row:** Replaced the dim `45%` opacity state on *Verify CRC32 Before Deleting* with crisp full-contrast text (`82%`), a clear **`PEEL MODE ONLY`** status badge when *Keep* mode is active, and increased vertical breathing room between strategy toggles in *Extract & Plan*.
- **Decluttered Virtual Archive Ribbon:** Streamlined the in-archive Browse PC bar from 5 crowded controls down to **`← Back to Folder`**, **`Extract Here`**, **`More ▾`** (*Peel & Delete Parts*, *Verify Integrity*, *Archive Explorer*, *Add to Batch Queue*, *Checksums*), and **`Extract & Plan`** — eliminating overlap confusion.
- **Non-Truncating Theme Cards + Tooltips:** Tightened all 8 theme descriptions so every card reads cleanly with zero ellipsis truncation, plus added full hover tooltips (`Name (Dark/Light) — Description`).
- **Consistent Naming & Explained Sidebar Badges:** Standardized *Loaded Archive*'s button from *"Inspect Files"* to **`Archive Explorer`**, clarified *"Explore Folders"* vs *"Archive Explorer (Flat List)"* across menus, and added descriptive hover tooltips to the `Browse PC`, `Archive Explorer`, and `Batch Queue` count badges.
- **Contextual Lower Panels for `Browse PC` & Empty Queue:** Eliminated sparse empty lower space by docking a compact **Recent Archives + Keyboard Shortcuts** tray in disk view, a 4-column **Archive Overview** summary bar (*Archive Size*, *Unpacked Size*, *Total Contents*, *Format & Actions*) inside virtual archives, and a helpful empty state in *Batch Queue*.

## [v2.4.0] - 2026-12-20

### Highlights
- **Built-In Auto-Updater & New Version Detector (`Core/UpdateChecker.cs`, `UI/UpdateDialog.xaml`):** Silently checks GitHub Releases on startup (configurable in *Tools & Settings*) without delaying app launch, lighting up a crisp **`Update vX.Y.Z`** pill in the title bar and showing a non-blocking toast when a newer version ships.
- **Smart Install-Mode Matching:** Automatically detects whether you're running the **Windows Setup Installer**, **Portable Standalone**, or **Portable Slim** build and downloads the matching release binary — plus supports silent in-place Setup upgrades and safe PID-synchronized portable self-replacement with automatic relaunch.
- **Cryptographic SHA-256 Verification:** Downloads `SHA256SUMS.txt` from the release and verifies the downloaded binary's SHA-256 hash before executing a single byte (automatically rejecting and deleting tampered or corrupted downloads).
- **Skip Version & Manual Check:** Review release notes inside a dynamic-themed **Software Update** dialog (matches all 8 themes including Crisp Daylight), click *Skip This Version* to silence alerts for a release, or check anytime via `_Tools → Check for Updates...` or *Tools & Settings*.

### Verification
- Expanded automated reliability suite to **17 tests** (adding SemVer comparison, GitHub Releases asset auto-selection across all 3 install modes, and SHA-256 valid + tamper-rejection tests).

## [v2.3.0] - 2026-12-20

### Highlights
- **New Isometric Stacked-Volumes App Icon:** Replaced the placeholder logo with a custom transparent-squircle multi-resolution icon (`16–256 px`) depicting multi-part archive layers peeling away along a cyan-white light seam — crisp on both dark and light taskbars, desktop shortcuts, and the Windows Setup Installer.
- **Live Themes & Style Studio (`Themes & Style` Tab):** Added a dedicated appearance studio with instant zero-restart hot-swapping across **8 curated themes** (*AMOLED Pure Black*, *Midnight Slate*, *Tokyo Night*, *Catppuccin Mocha*, *Nord Polar*, *Dracula Velvet*, *Carbon Amber*, and *Crisp Daylight* light mode with automatic DWM frame syncing).
- **Accent Colors & Ergonomic Style Options:** Choose from **8 Accent Color overrides** (*Default*, *Mono*, *Blue*, *Violet*, *Emerald*, *Amber*, *Rose*, *Cyan*), **UI Density** (*Compact / Comfortable / Spacious*), **Corner Radius** (*Sharp / Rounded / Soft*), **Border Contrast** (*Subtle / Standard / High Contrast*), and **Text Size Scale** (`90%–120%`), all persisted automatically in `settings.json`.
- **Upgraded License to GNU GPLv3 (with Section 7 UnRAR Linking Permission):** Moved Peel from MIT to **GNU General Public License v3.0** for strong copyleft protection, including an explicit FSF-standard Section 7 Additional Permission for bundling RARLAB's freeware `UnRAR64.dll`.

### Verification
- Expanded automated test suite to **16 tests** (adding `ThemeManager` palette/accent verification and Appearance settings JSON round-trip coverage) and visually verified both Dark AMOLED and Crisp Daylight Light Mode rendering.

## [v2.2.0] - 2026-12-20

### Highlights
- **Explore Archives Like Folders (Double-Click + Row Dropdown):** Double-clicking any archive (or clicking **Explore**) now opens directly *inside* the archive as a virtual folder inside **Browse PC**, complete with seamless disk-to-archive breadcrumbs (`C: › Downloads › Archive.rar › Subfolder`), synthesized folder sizes/counts, a contextual Archive Action Ribbon (*Extract & Plan*, *Smart Extract Here*, *Peel & Delete*, *Verify*, *Exit Archive*), and selective folder/file extraction.
- **Organized Row Action Dropdown (`[Explore | ▾]`):** Every archive row in **Browse PC** now includes a compact split dropdown menu with *Explore Inside Archive*, *Extract & Space Planner*, *Smart Extract Here*, *Peel & Delete Parts*, *Verify Integrity*, *Add to Batch Queue*, *Compute Checksums*, and *Show in RustyFiles / Explorer*.
- **Create Archive Tool (`Ctrl+N`):** Pack files and folders into `.zip` (built-in engine, zero dependencies), `.7z` (LZMA2 + AES-256 + encrypted filenames), `.tar.gz`, or `.tar` with compression levels, multi-volume splitting (`100m`, `700m`, `2g`, `4g` FAT32-safe), optional password encryption, and *Compress with Peel...* Explorer folder integration.
- **Built-In Quick Look Preview (`Space`):** Press `Space` on any file on disk or *inside* an archive to instantly inspect text/code/NFO/logs/JSON/XML (`JetBrains Mono`) and images (PNG/JPG/BMP/GIF/WEBP) inside an AMOLED previewer — with optional handoff to RustyFiles' `DirectLook`.
- **Single-Pass Checksum Calculator (`Ctrl+H`):** Computes **CRC32, MD5, SHA-1, SHA-256, and SHA-512** simultaneously in one sequential disk pass, with 1-click copy and an instant **Compare Expected Hash** verifier (`MATCH` / `MISMATCH`).
- **Windows DPAPI Encrypted Password Vault:** Securely saves frequently used archive passwords encrypted to your Windows user account (`CryptProtectData`), with silent auto-unlock before prompting and a vault manager in *Tools & Settings*.
- **Companion RustyFiles Integration (MIT Open Source):** Auto-detects [RustyFiles](https://github.com/gelenmedya/rustyfiles) (MIT License) when installed, offering a configurable Preferred File Manager (*Auto / RustyFiles / Windows Explorer*), a quick **RustyFiles ▾** dropdown pill in **Browse PC** to open the current folder or jump to recent RustyFiles folders, and `DirectLook` preview handoff.

### Verification
- Expanded the automated reliability suite to **15 tests** (adding virtual archive folder browsing & subtree selection, single-pass multi-hash verification, DPAPI vault encryption-at-rest check, and native ZIP + encrypted split 7z archive creation).

## [v2.1.0] - 2026-12-20

### Highlights
- **Windows Setup Installer (`Peel-Setup-v2.1.0-win-x64.exe`):** Full Inno Setup installer bundling the self-contained zero-prerequisite executable with Start Menu & optional Desktop shortcuts, per-user default install (zero UAC friction, optional All-Users install), automatic Windows Explorer right-click menu setup (`--install-context-menu`), and clean removal on uninstall (`--uninstall-context-menu`).
- **Built-In Explorer Home & Quick Pick (`Browse PC`):** Peel now opens directly into a live PC file browser instead of an empty dropzone — auto-detecting archives across `Downloads\Compressed`, `Downloads`, `Desktop`, and `Documents`, with 1-click Quick Access pills, clickable sidebar drives (`C:\`, `D:\`), clickable breadcrumbs (`Ctrl+L` editable path bar), inline filtering (`/`), and an `Archives only` toggle.
- **Single-Pass Multi-Part Volume Folding:** Multi-volume sets (`.part1..N.rar`, `.r00`–`.z99`, `.7z.001`, `.z01`) fold into a single clean row showing combined size, part count badge, amber missing-part gap warnings, 1-click **Open**, and checkbox multi-select straight into **Batch Queue**.
- **Bundled Static Typography (`Inter` + `JetBrains Mono`):** Eliminated Windows 10 legacy `Segoe UI`/`Consolas` fallback by embedding static TTF weights with explicit `PeelWindowStyle` (`TextFormattingMode="Display"` for UI, `"Ideal"` for large titles, tabular numerals on all KPIs).

### UI & UX Polish
- **Fixed Two Silent WPF Styling Bugs:** Applied `PeelWindowStyle` explicitly to `MainWindow`, `ConfirmDialog`, and `PasswordDialog` (fixing font inheritance) and removed a global `TextBlock` foreground override so unselected nav items and ghost buttons display proper visual hierarchy.
- **Workspace & Space Planner Refinements:** Unified *Loaded Archive* metrics into a single hairline-divided strip, aligned all 4 strategy toggles cleanly down the right column, visually dimmed *Verify CRC32 Before Deleting* when Keep mode is active, matched left/right Bento card heights with bottom-pinned CTAs, replaced identical multi-bar charts on single-volume/tiny-delta archives with a clean **Drive Impact** bar, and switched top-right KPI to **Disk Needed** when space is ample.
- **Archive Explorer & Chrome Polish:** Merged the filter toolbar directly into the `DataGrid` card (eliminating double borders), added a master Select-All header checkbox, styled paths in two-tone `folder\` + **filename**, right-aligned `SIZE`/`PACKED` column headers, narrowed sidebar to `228px` with compact `XX.X GiB free` clickable drive cards, slimmed the bottom dock to `36px`, hid the `Output` button until the folder exists, rebound Activity Console toggle to `Ctrl+J` (freeing `Ctrl+L` for the path bar), and added direct folder CLI/drag-drop support (`Peel.exe "D:\Downloads"`).
- **Problem-First Documentation:** Rewrote `README.md` to lead directly with low-space multi-part extraction instead of UI theme colors.

### Verification
- Expanded the automated reliability suite to **12 tests** (adding `LocalFileBrowser` single-pass volume folding, gap detection, `archivesOnly` filtering, and breadcrumb coverage).

## [v2.0.0] - 2026-12-20

### Highlights
- **In-Place Multi-Part RAR Stream Extraction & Deletion:** Unpacks massive multi-volume RAR5 archives sequentially via RARLAB's official `UnRAR64.dll` + 64-bit Win32 `WriteFile` with **zero file pre-allocation**, immediately deleting each finished volume once unlocked to reclaim SSD space live.
- **Cluster-Accurate Smart Space Planner & Auto Overflow Staging:** Simulates real NTFS/exFAT cluster slack + `$MFT` overhead, enforces FAT32 4 GiB limits, plots a visual **Projected Free-Space Timeline**, and automatically stages trailing parts onto a secondary drive (with a rollback journal if interrupted).
- **Pure AMOLED Black & Crisp White Desktop UI:** Custom borderless `WindowChrome` title bar, DWM rounded corners, structured top menus (`File`, `Archive`, `Tools`, `View`), left sidebar navigation rail, Lucide-style vector icons, modern pill toggle switches, native AMOLED dialogs & toast notifications (zero Win32 white `MessageBox` popups).

### Engine & Reliability
- **Staging Rollback Journal:** Automatically deletes partial copies and restores moved volumes to their original folder if staging or extraction fails/cancels before deletion starts (or writes `_Peel_recovery.json`).
- **Pre-Extraction Read-Only CRC32 Verification:** Verifies every file across all volumes before deleting any part, and feeds exact measured per-volume expansion sizes back into the Space Planner. Automatically skipped in Keep mode for 2× faster normal extraction.
- **RAR5 Full Spec Hardening:** 32K `FileNameEx` long-path support, RAR5 `-oi` deduplicated file references / hardlinks / confined symlinks, `UCM_LARGEDICT` RAM-aware handler, unknown-size sentinel, directory timestamp restoration, `ReadOnly` attribute clearing, and NTFS delete-pending cluster wait.
- **Multi-Volume Discovery & Security Guards:** Supports `.part1..N.rar`, legacy `.rar` + `.r00`–`.z99` (>101 parts), `.7z.001`, `.zip` + `.z01`, and raw `.001`/`.0001` splits; detects missing part gaps before deletion; blocks path traversal, NTFS Alternate Data Streams (`:`), and sanitizes Win32 reserved device names (`CON`, `NUL`, etc.).
- **Built-In Native `.zip` Fallback & Safe 7-Zip Wrapper:** Single `.zip` archives work out of the box via .NET `System.IO.Compression` even without 7-Zip; `7z.exe` runs inside a Win32 Job Object (`KILL_ON_JOB_CLOSE`), closes stdin to prevent hangs, double-buffers overflow copies (`2 × 8 MiB`), and maps encrypted-header password errors cleanly.
- **OS & Multi-Instance Safeguards:** Prevents Windows sleep mid-extraction (`SetThreadExecutionState`), extracts embedded `UnRAR64.dll` to a race-free content-addressed path (`%LOCALAPPDATA%\Peel\bin\<sha256-12>\`), and uses single-instance named-pipe IPC so multi-selecting parts in Explorer merges into one window.

### UI, Workflow & Shell Integration
- **Live Extraction Mission Control:** 4-step pipeline stepper (`Verify` → `Stage` → `Peel & Extract` → `Complete`), throughput/ETA/space-reclaimed KPIs, live per-volume status cards, **Windows Taskbar progress overlay**, post-completion actions (*Open Output Folder* / *Sleep PC*), persistent footer **Stop** button, and an **Extraction Complete** summary card.
- **Archive Explorer Upgrades:** Debounced search filter, O(1) bulk selection, right-aligned tabular monospace sizes & CRCs, right-click row menu (*Quick Preview*, *Copy Path*, *Copy CRC32*), and double-click **Quick Preview**.
- **Batch Queue & Persistence:** Drag-and-drop multi-archive queue with auto-grouping of sibling parts, password-skip resilience, persistent JSON settings (window geometry, output root, conflict mode, 7-Zip path), and **Recent Archives**.
- **Windows Explorer Right-Click Menu (HKCU, No Admin):** One-click install/remove in *Tools & Settings* with *Open in Peel*, *Smart Extract Here* (prevents folder bombs and double-nesting), *Peel & Delete Parts* (excluded from `.iso`), *Verify Integrity*, and *Browse Archive Files*.

### Verification
- Verified with an **11-test automated reliability & safety suite** covering path/ADS security, multi-volume `.s00`/gap discovery, ReadOnly RAR peeling, corrupt-CRC abort-before-delete, built-in ZIP fallback, encrypted `.7z` wrong/right password, cluster-aware + FAT32 SpacePlanner, staging rollback, settings persistence, single-instance IPC, batch queue resilience, and Explorer context menu registration.
