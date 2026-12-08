# ZedCopy Portable

A fast, lightweight, portable Windows utility for high-speed multi-threaded file transfers (`robocopy.exe`), safe recursive file/folder deletion, and native internet speed testing — wrapped in a **Zed.dev One Dark** frameless desktop interface built with **.NET 10** and **Avalonia UI 12 (Zero WebView2)**.

[![Release](https://img.shields.io/github/v/release/aozora-kenzu/ZedCopy-Portable?style=flat-square&color=98C379&label=Release)](https://github.com/aozora-kenzu/ZedCopy-Portable/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/aozora-kenzu/ZedCopy-Portable/total?style=flat-square&color=61AFEF&logo=github&label=Downloads)](https://github.com/aozora-kenzu/ZedCopy-Portable/releases)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat-square&logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Avalonia](https://img.shields.io/badge/Avalonia%20UI-12-8B44AC?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-61AFEF?style=flat-square)

---

## Download

Get the latest portable build from the [GitHub Releases](https://github.com/aozora-kenzu/ZedCopy-Portable/releases/latest) page:

- **Standalone Portable `.exe`**: `ZedCopy.exe` — self-contained single-file executable, no installation and **no WebView2** required.
- **Portable `.zip` Archive**: `ZedCopy-vX.Y.Z-windows-x64-portable.zip` — includes `ZedCopy.exe`, `README.md`, `CHANGELOG.md`, and `LICENSE`.

---

## Features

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

## Building from Source

### Prerequisites
- Windows 10/11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### One-Click Build & Portable Package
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

## License

This project is licensed under the **MIT License** — see [LICENSE](./LICENSE) for details.
