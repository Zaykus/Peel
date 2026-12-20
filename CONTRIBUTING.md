# Contributing to Peel

Thank you for your interest in contributing to **Peel**! Whether you're reporting a bug, suggesting a feature, improving themes, or submitting a pull request, your help is welcome.

---

## Development Setup

### Prerequisites
- **Windows 10 or Windows 11 (x64)**
- **[.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)** (or newer)
- **Git 2.42+** (this repository uses Git's SHA-256 object format)
- *(Optional)* **[7-Zip](https://www.7-zip.org/)** for testing `.7z` / `.tar` / encrypted-header flows
- *(Optional)* **[Inno Setup 6](https://jrsoftware.org/isinfo.php)** for compiling `installer/Peel.iss`

### Clone, Build & Test

```powershell
git clone https://github.com/Zaykus/Peel.git
cd Peel

# Build Release
dotnet build Peel.csproj -c Release

# Run the full 17-test automated reliability & safety suite
dotnet run --project Tests\Peel.Tests\Peel.Tests.csproj -c Release
```

> The test suite automatically caches RARLAB's public `unrardll-730.exe` test fixture into `%TEMP%\Peel_TestFixtures\`.

---

## Project Layout

```text
Peel/
├── Core/                  # Pure extraction, planning & utility engines (no XAML)
│   ├── UnrarNative.cs     # P/Invoke bindings & embedded EV-signed UnRAR64.dll loader
│   ├── RarStreamExtractor.cs  # Sequential zero-preallocation extraction + live volume deletion
│   ├── SevenZipEngine.cs  # Job-object-guarded 7z wrapper + native .NET .zip engine
│   ├── ArchiveCreator.cs  # .zip / .7z / .tar / .tar.gz creation & volume splitting
│   ├── SpacePlanner.cs    # Cluster-aware headroom simulator & overflow staging planner
│   ├── LocalFileBrowser.cs# Single-pass O(N) volume folding & virtual archive folders
│   ├── ThemeManager.cs    # Live DynamicResource theme, accent & ergonomics engine
│   ├── UpdateChecker.cs   # GitHub Releases SemVer detector + SHA-256 verifier
│   ├── HashCalculator.cs  # Single-pass CRC32 / MD5 / SHA-1 / SHA-256 / SHA-512
│   └── PasswordStore.cs   # Windows DPAPI encrypted local password vault
├── UI/                    # WPF Windows, AMOLED dialogs & DynamicResource theme styles
├── Tests/Peel.Tests/      # Automated reliability, safety & regression test suite
├── installer/Peel.iss     # Inno Setup 6 Windows Installer script
└── .github/workflows/     # CI (ci.yml) and automated tag releases (release.yml)
```

---

## Engineering & Safety Standards

Because Peel handles destructive low-space volume deletion on user drives, **data safety comes first**:

1. **Never delete archive parts without verification:** Preserve pre-extraction CRC32 verification and sequence-gap refusal when `DeletePartsWhileExtracting` is enabled.
2. **Preserve security guards:** Keep Zip-Slip path traversal checks, NTFS Alternate Data Stream (`:`) rejection, Win32 reserved device name sanitization, and SHA-256 update verification intact.
3. **Keep the UI responsive:** Run all disk I/O, hashing, folder scanning, and archive inspection asynchronously off the WPF UI thread with `CancellationToken` support.
4. **Use DynamicResource tokens for UI:** Avoid hardcoded hex colors in XAML so all 8 built-in themes (including *Crisp Daylight* light mode) remain legible.
5. **Zero warnings & passing tests:** Ensure `dotnet build Peel.csproj -c Release` succeeds with `0 Warning(s)` and all tests in `Tests/Peel.Tests` pass. Add a test case for any new core behavior or bug fix.

---

## Submitting a Pull Request

1. Fork the repository and create a descriptive branch (`feat/my-feature` or `fix/issue-summary`).
2. Keep commits focused and clear.
3. Run the full test suite (`dotnet run --project Tests\Peel.Tests\Peel.Tests.csproj -c Release`) and verify UI changes visually in both **AMOLED Pure Black** and **Crisp Daylight** themes.
4. Open a Pull Request describing what changed, why, and how you tested it (include screenshots for UI changes).

---

## Reporting Bugs & Requesting Features

- **Bugs:** Please include your Peel version, Windows version, archive format (`.rar`, `.part1.rar`, `.7z.001`, `.zip`, etc.), Activity Console log lines (`Ctrl+J`), and steps to reproduce.
- **Security Issues:** For vulnerabilities (e.g., path traversal, updater integrity, or unsafe deletion), please open a private security advisory via GitHub's **Security** tab instead of a public issue.

---

## Licensing

By contributing to Peel, you agree that your contributions will be licensed under the **GNU General Public License v3.0 (GPLv3)** with the Section 7 Additional Permission described in [LICENSE](LICENSE).
