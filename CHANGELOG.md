# Changelog

All notable changes to **ZedCopy Portable** are documented in this file.

## [1.0.0] - 2026-12-09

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
