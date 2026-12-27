# AutoClicker

**Version:** `1.2.0` (Portable Self-Contained x64)  
**Platform:** Windows 10 / Windows 11 (x64)  
**Status:** Open-source desktop application built with C#, WPF, and .NET 10.

AutoClicker is a Windows desktop automation utility for timed mouse clicking, global hotkeys, reusable click profiles, and macro recording, editing, and playback.

---

## Implemented Features

- **Auto Click:**
  - Start, Stop, Pause, and Resume clicking with live Statistics above Click Settings.
  - Left, Right, and Middle mouse buttons; Single and Double clicks.
  - Configurable click interval, finite click count or infinite mode, current cursor or fixed screen coordinates, on-screen position picker, and invalid-field highlighting with scroll/focus navigation.
- **Compact Floating Overlay & Background Mode (System Tray):**
  - Compact borderless floating Overlay widget (`Ctrl + Alt + O` default) with **Auto Clicker** and **Macro** modes, live active-profile badge, quick macro selector, recording Save/Discard prompt, Always on Top (`Pin`), Mini Mode, Opacity slider (`0.35–1.0`), and remembered screen position with off-screen recovery.
  - System Tray icon with localized English/Vietnamese context menu, MainWindow close-to-hide background operation, and safe orderly `Exit AutoClicker` shutdown.
- **Global Hotkeys:**
  - System-wide Auto Click Start/Stop (`=` by default), Pause/Resume, mandatory Emergency Stop (`F9` by default), Macro Playback Start/Stop (`Ctrl + Alt + P`), Macro Playback Pause/Resume (`Ctrl + Alt + Space`), Macro Recording Start/Stop (`Ctrl + Alt + R`), and Overlay Show/Hide (`Ctrl + Alt + O`).
  - Dynamic shortcut labels/tooltips across buttons, stateful hotkey chord suppression during macro recording, conflict detection, duplicate shortcut rejection, and persistent warning banner with Retry / rebind support if registration fails (for example, Windows error `1409`).
- **Macro Recorder & Player:**
  - Records mouse clicks, optional sampled mouse movement, and optional virtual-key keyboard events (after explicit privacy acknowledgement; records virtual-key codes only, never typed text).
  - Drift-free playback from immutable snapshots with speed control, Once / Repeat / Infinite loop modes, Pause/Resume, and single-action **Next step** stepping whenever playback is paused (including from continuous playback).
  - Dedicated active-recording indicator banner.
- **Macro Timeline Editor & SQLite Library:**
  - Add, edit, duplicate, reorder, and delete timeline actions with full-state Undo/Redo and dirty-state discard protection.
  - SQLite-backed Macro Library with Create, Load, Save, Save As, Rename, Duplicate, Delete, and Search.
  - Validated Macro JSON (`version 1`) Import and Export (imported/loaded macros never auto-run).
- **Profiles & Persistent Settings:**
  - Create, duplicate, rename, delete, set default, and switch Auto Click profiles (storing per-profile click configurations, with sequential collision-safe duplicate naming such as `(Copy)`, `(Copy 2)`, `(Copy 3)`).
  - Application-level preferences (Theme, Language, Overlay settings, and custom Hotkey bindings, with non-disableable Emergency Stop defaulting to `F9`) persist across restarts; **Reset to Defaults** restores these application preferences and default global hotkeys without deleting saved Auto Click profiles, macros, or databases.
- **Localization, Themes & Accessibility:**
  - Consistent semantic design system across all six user-facing pages (`Auto Click`, `Macro Recorder`, `Hotkeys`, `Profiles`, `Settings`, `About`), shared banners, and controls.
  - Runtime switching between **English** and **Vietnamese** (`Strings.resx` / `Strings.vi.resx`) with text-expansion-safe layouts.
  - Runtime switching between **Light** and **Dark** themes, plus automatic **Windows High Contrast** detection and live restoration via `SystemParameters.HighContrast` without restarting.
  - Improved keyboard focus visibility (concentric focus indicators), responsive minimum `860×600` DIP layouts, and native WPF accessibility contracts.

---

## Requirements

- **OS:** Windows 10 or Windows 11 (64-bit / x64).
- **End-User Distribution:** Portable Self-Contained x64 ZIP (`AutoClicker-1.2.0-win-x64.zip`) for Windows 10/11 x64 — no separate .NET Desktop Runtime installation required.
- **Development Build:** .NET 10 targeting packs / .NET SDK (`net10.0-windows` verified with .NET SDK `11.0.100`).

---

## Installation & Usage

### Portable Self-Contained x64 (Windows 10/11 x64)

1. Obtain `AutoClicker-1.2.0-win-x64.zip` and verify its SHA-256 checksum against the accompanying `.sha256` file.
2. Extract the archive to a local folder (includes `AutoClicker.App.exe`, `portable.flag`, `README.md`, `LICENSE`, `CHANGELOG.md`, and `THIRD_PARTY_NOTICES.md`).
3. Run `AutoClicker.App.exe` (no installer required; the portable package has passed documented functional verification on Windows x64, though the binary is unsigned and may trigger Windows SmartScreen warnings).

### Run from Source (Development)

```powershell
dotnet build AutoClicker.sln --configuration Release
dotnet run --project src/AutoClicker.App/AutoClicker.App.csproj --configuration Release
```

---

## Data Storage

AutoClicker stores your Macro Library in SQLite (`autoclicker.db`), application preferences in `settings.json`, and automation profiles under `profiles\`:

- **Installed / Standard Mode (default):**  
  `%LocalAppData%\AutoClicker\` (`autoclicker.db`, `settings.json`, and `profiles\`)
- **Portable Mode:**  
  Place an empty `portable.flag` or `AutoClicker.portable` file next to `AutoClicker.App.exe`. AutoClicker will then store all data under `.\data\` relative to the executable directory (`data\autoclicker.db`, `data\settings.json`, and `data\profiles\`) without silent fallback.
- **Upgrades & Data Preservation:**  
  When updating a portable folder, preserve your existing `portable.flag` and `data\` directory (`data\autoclicker.db`, `data\settings.json`, and `data\profiles\`) so existing macros, settings, and profiles are not lost.

---

## Known Limitations

- **Windows UIPI (Elevation):** Running as a standard user (`asInvoker`) prevents synthetic input injection into elevated (Administrator) windows due to Windows User Interface Privilege Isolation (UIPI).
- **Global Hotkey Conflicts (`F9` / custom bindings):** Windows or another running application may reserve a global shortcut (registration error `1409`). AutoClicker displays a warning banner with Retry and lets you choose a different shortcut.
- **No Built-In Updater / Installer:** Installer packaging and update checking are deferred from the initial 1.0.0 portable release.

---

## Development

### Solution Structure

- `src/AutoClicker.Core` — Domain models, validation, Macro JSON v1 serializer, enums, and navigation catalog (`net10.0`).
- `src/AutoClicker.Application` — Automation engines, Macro Recorder/Player, Timeline Editor, Hotkey Manager, and localization resources (`net10.0`).
- `src/AutoClicker.Infrastructure` — Win32 `SendInput`, low-level hooks, global hotkeys, DPI/screen info, and SQLite persistence (`net10.0`).
- `src/AutoClicker.App` — WPF views, MVVM ViewModels, themes, DI composition root (`net10.0-windows`).
- `tests/*` — xUnit test projects for Core, Application, Infrastructure, and App.

### Build & Test Commands

```powershell
dotnet build AutoClicker.sln --configuration Debug
dotnet build AutoClicker.sln --configuration Release
dotnet test AutoClicker.sln --configuration Debug --no-build
dotnet test AutoClicker.sln --configuration Release --no-build
```

*(One real-cursor test in `AutoClicker.Infrastructure.Tests` is skipped by default unless explicitly enabled on a DPI-aware desktop host.)*

---

## Contributing

Contributions, bug reports, and pull requests are welcome. Please:
1. Keep changes focused and preserve existing unit tests.
2. Never send real mouse/keyboard input in automated tests.
3. Run `dotnet build` and `dotnet test` across the solution before submitting changes.

---

## License

AutoClicker is licensed under the **MIT License** — Copyright (c) 2026 Cao Thanh Dũng. See [LICENSE](LICENSE) for the full license text.

Third-party dependencies retain their own respective licenses and copyrights; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
