# Changelog

All notable changes to **ZedCopy Portable** are documented in this file.

## [Unreleased]

## [1.0.3] - 2026-12-22

Updater partial download cleanup & strict version tag validation.

### Fixed
- Fixed `UpdaterService.ApplyPortableUpdateAsync` to delete the partial `*.update.tmp.exe` file when the download fails midway.
- Fixed `UpdaterService` version parsing to be strict: tags that are non-numeric or have more than 3 parts (e.g. `vgarbage`, `v1.invalid.0`) now raise an error instead of being read as `0.0.0`/`1.0.0`.

## [1.0.2] - 2026-12-14

ConflictScanner, FastDeleteEngine long-path & updater security hardening.

### Fixed
- Fixed `ConflictScanner` to skip directory symlinks/junctions (`ReparsePoint`), block unsafe source/destination overlaps and self-copies before scanning, and support `CancellationToken`.
- Fixed `FastDeleteEngine` to apply long-path (`\\?\`) normalization recursively inside `ForceRemoveDirAll` so deep directory trees exceeding `MAX_PATH` delete cleanly even from short root paths.
- Fixed `FastDeleteEngine.IsDriveRoot` to block bare drive specifiers (e.g., `C:`, `D:`) before `Path.GetFullPath()` resolves drive-relative paths.
- Fixed `UpdaterService` self-update `.cmd` batch script to set UTF-8 code page (`chcp 65001 >nul`) and write UTF-8 without BOM so non-ASCII executable paths update reliably.
- Fixed redundant `DoneFiles` clamping expression in `RobocopyEngine`.

### Security
- Tightened `UpdaterService.IsTrustedReleaseUrl` by removing the overly broad `*.githubusercontent.com` wildcard in favor of explicit GitHub Releases hosts only.
- Made SHA-256 checksum verification mandatory (fail-closed) in `UpdaterService.ApplyPortableUpdateAsync` when a release checksum asset is missing.

### Tests
- Expanded xUnit suite to 36 passing tests covering `ConflictScanner` overlap & directory junction safety, `FastDeleteEngine` deep long-path deletion (`> 270` chars), and `UpdaterService` strict host allowlisting, mandatory checksum rejection, and UTF-8 batch script generation.

## [1.0.1] - 2026-12-13

Portable data storage, SHA-256 updater, engine hardening & unit tests.

### Added
- Added live **Stop** cancellation support for Fast Delete operations (`FastDeleteEngine` `CancellationToken` + **Stop** button on Delete tab).
- Added xUnit test project (`tests/ZedCopy.Tests`) with `ZedCopy.slnx` solution file covering `FastDeleteEngine`, `RobocopyEngine`, `UpdaterService`, and `PrefsService`.
- Added `scripts/publish.ps1` with **SHA-256** checksum generation (`.exe.sha256` & `.zip.sha256`), `--no-pause` support in `build.bat`, and automated `.github/workflows/ci.yml` + `.github/workflows/release.yml`.
- Added application screenshots (`docs/screenshots/copy.png`, `delete.png`, `speedtest.png`) and embedded them into `README.md`.

### Changed
- Moved preferences and window state persistence from `%LocalAppData%\ZedCopy` to portable `data/prefs.json` beside `ZedCopy.exe` with atomic temp-file writes and cached JSON serializer options.
- Updated `build.ps1` to read `<Version>` dynamically from `ZedCopy.csproj` and publish into `dist/win-x64/`.
- Cached static brushes, pens, gradients, and typeface inside `SpeedChartControl` to eliminate per-frame rendering allocations.
- Improved `SpeedTestEngine` upload accuracy with progressive payload ramp-up (`256 KB` → `4 MB`) and a 0.6s steady-state warm-up window.

### Fixed
- Fixed hardcoded legacy repository URL (`aozora-kenzu/ZedCopy-Portable` → `aozora-kenzu/ZedCopy`) across `UpdaterService`, About modal, and `README.md`.
- Fixed `RobocopyEngine` to block unsafe source/destination overlaps (self-copy & nested subfolder recursion), normalize trailing backslashes, parse UTF-16LE (`/UNICODE`) output with minimal allocations, use strict Robocopy error line regex, await helper tasks before disposal on cancel, and avoid inflating completed counts on fatal exit codes (`>= 8`).
- Fixed `FastDeleteEngine` so a single locked file no longer aborts deletion of the remaining folder contents, added long-path (`\\?\`) support, cleared `Hidden`/`System`/`ReadOnly` attributes, made `IsDriveRoot` fail-closed, separated `SkippedPaths` from `DeletedPaths`, and reported accurate progress on partial/failed runs.
- Fixed `SpeedTestEngine` to enforce 4-second timeouts on metadata fallbacks, tolerate transient single-stream errors, and await worker completion before disposing `HttpClient` on cancel.
- Fixed UI concurrency guards so Copy, Delete, and Speed Test cannot overwrite each other's shared speed chart or log, resolved pending conflict prompts on window close, capped Session History to 50 entries, auto-committed pending input boxes on Start/Apply, and wrapped `async void` event handlers with error handling.
- Fixed `ContextMenuService.GetStatus()` to inspect all registered Paste and Delete registry keys when checking path mismatches.

### Security
- Hardened `UpdaterService` with trusted GitHub Releases host allowlisting, SHA-256 binary integrity verification prior to self-replacement, safe `ProcessStartInfo.ArgumentList` invocation, and temp/script cleanup on failure.

## [1.0.0] - 2026-12-09

Initial .NET 10 + Avalonia UI 12 release with Copy, Fast Delete & Speed Test.

### Added
- Initial release of **ZedCopy Portable** built with **.NET 10** and **Avalonia UI 12** (Zero WebView2).
- **Zed.dev One Dark** frameless UI with native Avalonia 12 `WindowDrawnDecorations` support, compact mode tabs (**Copy**, **Delete**, **Speed Test**), and icon-only titlebar utility buttons with tooltips.
- **Window & Workspace State Persistence**: Automatically saves and restores maximized state, window size/position (with multi-monitor bounds validation), active tab, bottom drawer state, and speed test profile across restarts.
- Full 1:1 feature parity with ZedCopy:
  - 2-step **Copy (Robocopy)** workspace with native Drag & Drop, click-to-browse pickers, `/MT` presets (`Off`, `4`–`128`) + custom input, and `/Z`, `/E`, `/MIR` flags.
  - Windows-style **Conflict Control** (`Ask`, `Replace All`, `Skip Existing`, `Replace If Newer`, `Smart Sync`) with pre-scan comparison modal and `?` comparison guide.
  - Safe **Delete (Fast Remove)** queue with confirmation modal, read-only attribute clearing, and drive-root protection.
  - Custom Avalonia **Speed Graph** (`DrawingContext`) with `GetProcessIoCounters` kernel I/O polling and 600-line ring-buffer **Output Log**.
  - **Windows Explorer Context Menu (`HKCU`)** with **Mini Copy Mode** (`CF_HDROP` clipboard) and **Mini Delete Mode** (no Admin rights required).
  - Built-in **Tutorial Info**, **About**, and **Portable Auto-Updater**.
- **Tab 3 — Native Internet Speed Test**:
  - Measures **Ping**, chronological **Jitter**, multi-stream **Download (Mbps)**, and multi-stream **Upload (Mbps)** against Cloudflare Edge (`speed.cloudflare.com`) with zero WebView2.
  - Displays ISP, Public IP, Location, and Edge Node metadata (with `/meta`, `/cdn-cgi/trace`, and `ipinfo.io` fallbacks), **Quick (~10s)** / **Standard (~18s)** profiles, **Session History**, realtime `Mbps` speed graph, and one-click **Copy Result**.
- Local build scripts (`build.ps1` and `build.bat`) with automatic icon preparation and portable `.zip` packaging.

### Fixed
- Fixed thread-safety race condition in `RobocopyEngine` between the `GetProcessIoCounters` polling timer and the stdout parser when updating in-flight queues and speed samples.
- Fixed multi-source Robocopy exit code aggregation to use bitwise OR (`|=`) matching Robocopy's bitmask specification.
- Fixed chronological Jitter calculation in `SpeedTestEngine` (computed before sorting RTT samples for trimmed-mean Ping) and added early exit when all worker streams finish/fail.
- Fixed clean cancellation of active `robocopy.exe` child processes and speed test tasks when closing the application window.
- Fixed drop-area click handlers so right-clicking inside drop zones no longer triggers file/folder pickers.
- Fixed committing manually typed Source/Destination paths when clicking **Start Robocopy** directly without pressing Enter, and synced summary speed updates to Mini Copy Mode.
- Fixed multi-thread (`/MT`) file and byte progress tracking, `*EXTRA File` exclusion, timestamped `ERROR` log detection, `/R:2 /W:2` retry defaults, symlink/junction-safe Fast Delete (`ReparsePoint`), drive-root conflict scanning, quote-wrapped path inputs, and `%` escaping in the `.cmd` auto-updater script.
- Replaced obsolete Avalonia 12 `TextBox.Watermark` properties with `PlaceholderText`.
