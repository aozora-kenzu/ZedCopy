<div align="center">

<img src="Assets/icon.png" alt="ZedCopy Portable Logo" width="96" height="96" />

<h1>ZedCopy Portable (v1.0.0)</h1>

<p><strong>Fast, lightweight, portable Windows file copy, safe delete &amp; internet speed test</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; Zero Edge / WebView2 Overhead &middot; Zed.dev One Dark UI</p>

<p>
  <a href="https://github.com/aozora-kenzu/ZedCopy-Portable/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/ZedCopy-Portable?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/ZedCopy-Portable/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/ZedCopy-Portable?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/ZedCopy-Portable?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/ZedCopy-Portable/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/ZedCopy-Portable/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

</div>

---

## Overview

**ZedCopy Portable** is a fast, lightweight, portable Windows utility for high-speed multi-threaded file transfers (`robocopy.exe`), safe recursive file/folder deletion, and native internet speed testing — wrapped in a **Zed.dev One Dark** frameless desktop interface built with **.NET 10** and **Avalonia UI 12 (Zero WebView2)**.

---

## Highlights

- **Zed.dev One Dark Frameless UI (Zero WebView2)**: Native Avalonia UI 12 rendering with custom frameless titlebar, compact tabs (**Copy**, **Delete**, **Speed Test**), icon-only right actions with tooltips, and full window/workspace state persistence (maximizing, size, position, active tab, and drawer state).
- **2-Step Copy Workspace**: Side-by-side **1. Source** and **2. Destination** panes with native Drag & Drop, click-to-browse dialogs, automatic `DIR`/`FILE` detection, quote-tolerant path input, parent-directory resolution on file drop, and one-click swap (`⇄`).
- **Configurable `/MT` Multi-Threading**: Presets (`Off`, `4`, `8`, `16`, `32`, `64`, `128`) plus custom numeric input (`1`–`128`).
- **Windows-Style Conflict Control (`Ask` Default)**: Pre-scans destination for duplicate files (with 2-second FAT/NTFS timestamp tolerance) and opens a side-by-side comparison modal (`Replace All`, `Skip Existing`, `Replace If Newer`, `Smart Sync`) alongside a built-in `?` mode comparison guide.
- **Robocopy Quick Flags & Retry Safety**: Toggle `/Z` (restartable), `/E` (subdirectories including empty), and `/MIR` (mirror), with `/R:2 /W:2` applied automatically so locked files never hang transfers indefinitely.
- **Safe Fast Delete**:
  - Staging queue with `+ all contents` indicators and mandatory confirmation modal before permanent deletion (bypasses Recycle Bin).
  - Clears read-only attributes, blocks drive roots (`C:\`, `D:\`, etc.), and removes symlinks/NTFS directory junctions safely without deleting target folder contents.
- **Native Internet Speed Test (Tab 3)**:
  - Measures **Ping**, chronological **Jitter**, multi-stream **Download (Mbps)**, and multi-stream **Upload (Mbps)** directly against Cloudflare Edge (`speed.cloudflare.com`) using native .NET `HttpClient` — zero WebView2 and no API key required.
  - Displays public IP, ISP/network, location, and edge node (with automatic `/meta` → `/cdn-cgi/trace` → `ipinfo.io` fallbacks), **Quick (~10s)** / **Standard (~18s)** profiles, **Session History**, realtime `Mbps` graphing, and one-click **Copy Result**.
- **Realtime Windows-Style Speed Graph & Ring-Buffer Output Log**: Uses Win32 `GetProcessIoCounters` kernel I/O polling for accurate large-file progress, custom Avalonia `DrawingContext` speed graph (`MB/s`, `items/s`, `Mbps`), and 600-line ring-buffer logging.
- **Windows Explorer Context Menu (`HKCU`) & Mini Modes**: Toggle **Paste here with ZedCopy** (Mini Copy Mode via `CF_HDROP` clipboard) and **Delete with ZedCopy** (Mini Delete Mode) with **no Administrator rights required**.
- **Built-in Tutorial Info & Portable Auto-Updater**: Checks GitHub Releases automatically and supports one-click **Update & Restart** self-replacement.

---

## Portable Setup & Directory Layout

Get the latest portable build from the [GitHub Releases](https://github.com/aozora-kenzu/ZedCopy-Portable/releases/latest) page:

- **Standalone Portable `.exe`**: `ZedCopy.exe` — self-contained single-file executable, no installation and **no WebView2** required.
- **Portable `.zip` Archive**: `ZedCopy-vX.Y.Z-windows-x64-portable.zip` — includes `ZedCopy.exe`, `README.md`, `CHANGELOG.md`, and `LICENSE`.

---

## Build, Test & Publish from Source

### Prerequisites

- Windows 10/11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Quick Build (`build.bat`)

Double-click `build.bat` or run in PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

For compile-only verification:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -BuildOnly
```

Run directly in development:

```powershell
dotnet run -c Release
```

---

## Support & Links

- **Developer:** AKZ Team (`aozora@botsec.dev`)
- **Repository:** `aozora-kenzu/ZedCopy-Portable`
- **Changelog:** [CHANGELOG.md](CHANGELOG.md)

---

## License

This project is licensed under the **MIT License** — see [LICENSE](./LICENSE) for details.
