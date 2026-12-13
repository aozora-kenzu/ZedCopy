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
