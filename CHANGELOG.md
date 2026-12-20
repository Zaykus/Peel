# Changelog

All notable changes to **Peel** are documented in this file.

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
