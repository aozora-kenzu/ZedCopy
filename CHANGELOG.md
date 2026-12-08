# Changelog

All notable changes to **ZedCopy Portable** are documented in this file.

## [1.0.0] - 2026-12-09

### Added
- Initial release of **ZedCopy Portable** built with **.NET 10** and **Avalonia UI 12** (Zero WebView2).
- **Zed.dev One Dark** frameless UI with native Avalonia 12 `WindowDrawnDecorations` support.
- Full 1:1 feature parity with ZedCopy:
  - 2-step **Copy (Robocopy)** workspace with native Drag & Drop, click-to-browse pickers, `/MT` presets (`Off`, `4`–`128`) + custom input, and `/Z`, `/E`, `/MIR` flags.
  - Windows-style **Conflict Control** (`Ask`, `Replace All`, `Skip Existing`, `Replace If Newer`, `Smart Sync`) with pre-scan comparison modal and `?` comparison guide.
  - Safe **Delete (Fast Remove)** queue with confirmation modal, read-only attribute clearing, and drive-root protection.
  - Custom Avalonia **Speed Graph** (`DrawingContext`) with `GetProcessIoCounters` kernel I/O polling and 600-line ring-buffer **Output Log**.
  - **Windows Explorer Context Menu (`HKCU`)** with **Mini Copy Mode** (`CF_HDROP` clipboard) and **Mini Delete Mode** (no Admin rights required).
  - Built-in **Tutorial Info**, **About**, and **Portable Auto-Updater**.
- Automated GitHub Actions CI (`ci.yml`) and Release (`release.yml`) workflows with `CHANGELOG.md` extraction.

### Fixed
- Fixed multi-thread (`/MT`) file and byte progress tracking so file counts update live during transfers and `*EXTRA File` entries no longer inflate copied counts.
- Fixed multi-source Robocopy exit code handling to preserve the worst exit code instead of overwriting with the last source.
- Fixed Robocopy `ERROR` log line detection on timestamped output lines.
- Added `/R:2 /W:2` retry defaults to prevent indefinite hangs on locked files.
- Fixed Fast Delete to detect symlinks/NTFS directory junctions (`ReparsePoint`) and remove only the link without recursing into target contents.
- Fixed drive-root conflict scanning (`D:\`), quote-wrapped path inputs (`"C:\..."`), `Already in sync` speed spikes, and `%` escaping in the `.cmd` auto-updater script.
