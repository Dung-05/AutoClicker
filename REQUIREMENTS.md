# AutoClicker Requirements

## Project baseline

- Windows desktop application for Windows 10 and Windows 11, x64.
- C# with .NET 10, WPF, MVVM, and dependency injection.
- Separate presentation, application, domain, and infrastructure responsibilities.
- Use Windows `SendInput` for supported mouse/keyboard actions, `RegisterHotKey` for global shortcuts, and low-level hooks only while the user explicitly records.
- JSON for versioned settings and profiles; SQLite for macros, macro actions, and local usage statistics.
- Self-contained portable and installed distributions; Inno Setup is the intended installer technology.

## Functional scope

1. **Basic automation:** start, stop, pause, resume; left/right/middle single and double clicks; validated interval and finite/infinite cycle count; current-cursor, fixed, and ordered multi-position modes; position picking; click counters.
2. **Advanced automation:** editable action sequences (click, hold, release, move, delay), per-action coordinates/buttons/counts/durations/delays, repeat modes, cancellable start countdown, stop-after limits, and a non-executing sequence preview.
3. **Hotkeys:** global start/stop (`=`) and emergency stop (F12) defaults, custom combinations, conflict reporting, configurable enablement, persistence, and cleanup at shutdown. Emergency stop must remain available.
4. **Macro recording/playback:** explicit recording controls and indicator; mouse, keyboard, and filtered movement capture with timing; playback controls, stepping, loop count, speed, and cancellation; reliably remove hooks and release held inputs.
5. **Timeline and macro storage:** editable/reorderable timeline with add, delete, edit, duplicate, undo, and redo; SQLite save/load/rename/delete/duplicate; validated, versioned JSON import/export; imported macros never play automatically.
6. **User interface:** sidebar pages for Dashboard, Advanced, Macro Recorder, Hotkeys, Profiles, Settings, and About; responsive accessible controls, validation and destructive-operation confirmations; persisted themes and English/Vietnamese localization.
7. **Settings and utilities:** independent profiles; validated settings import/export/reset; installed and portable storage separation; reversible per-user startup; tray controls; update checking only when an official endpoint is configured; locally persisted statistics; low-overhead CPU/RAM display; completion/error notifications.
8. **Distribution and documentation:** self-contained x64 publishing, portable package, Inno Setup installer, and README, changelog, architecture, requirements, and user guide.

## Safety and quality requirements

- Run automation away from the UI thread with cancellation; allow only one automation session at once.
- Emergency stop cancels automation and recording, releases all inputs held by the application, resets state, and notifies the user.
- Always clean up held inputs and native hooks/hotkeys on cancellation, failure, and shutdown.
- Never silently record keyboard input; do not record secure-desktop/sign-in input; warn about sensitive input.
- Do not bypass anti-cheat, security controls, protected desktops, or application restrictions.
- Validate user and imported data; use safe writes, database transactions, and migrations; never delete existing user data on startup.
- Automated tests must use mock/simulated input; real input testing must be an explicitly enabled manual test.
- Do not invent developer/license information or an update endpoint.

## Acceptance

The project is complete only after the functional, safety, persistence, localization, integration, and distribution requirements above have been implemented and tested; Release build, portable output, installer output, and documentation must be verified rather than assumed.

## Phase 0 environment snapshot

Inspected on 2026-12-02:

- Workspace: `<repository-root>`; zero entries at inspection, including hidden entries.
- Existing project files or user data: none found.
- OS: Microsoft Windows 11 Pro, version 10.0.28000, 64-bit x64.
- Installed .NET SDK: 11.0.100 only. .NET 10.0.15 runtime and `Microsoft.NETCore.App.Ref` / `Microsoft.WindowsDesktop.App.Ref` packs are present; the WPF project template is available.
- Git: `git` is not on PATH and common installation paths were absent; no `.git` entry was present. Git status could not be queried.
- Inno Setup: not found in uninstall registry or checked common compiler locations.
- No dependencies were installed and no application code was generated during Phase 0.

The installed SDK differs from the requested .NET 10 SDK. Validate a `net10.0-windows` WPF build with the installed SDK during Phase 1. Do not install system-wide tools without user permission; revisit installer tooling during Phase 10.

## Phase 3 semantics
A pass is one run of the sequence; repeat and Stop After (passes) count passes; Stop After duration counts active running time. Click count is per Click action; double click = 2 full physical clicks. Holds must be released explicitly or by duration, and are always released on stop/error/shutdown. See DEVELOPMENT_PLAN.md.

## Phase 4 hotkey semantics
- Defaults: `=` Start/Stop, F12 Emergency Stop; every other hotkey unassigned. Emergency Stop cannot be cleared or disabled, only reassigned.
- Hotkeys use `RegisterHotKey` on a dedicated thread, with no keyboard hook. Registration failures (already in use, invalid, service unavailable), in-app duplicates and reserved/unsupported combinations are reported with localized messages. Other applications' shortcuts are only detectable through a failed registration.
- `=` starts the Dashboard when nothing runs, otherwise stops the active session (Dashboard or Advanced, including paused or counting down). It never starts a second session or switches modes.
- Pause/Resume uses the engines' own Pause/Resume. Held mouse buttons stay held while paused; they are released by Stop, Emergency Stop and shutdown.
- Emergency Stop cancels both engines, blocks new sessions until cleanup finishes, releases all held mouse buttons (and keyboard keys once keyboard input exists), notifies the user and keeps the application running.

## Phase 5 macro semantics
- A macro is an ordered list of actions with relative timing (`DelayBefore`); supported actions are mouse move/down/up/click, key down/up and delay. Documents are versioned (v1); unknown versions are rejected.
- Recording is explicit (Start), shows a banner, ignores injected input and the application's own windows/hotkeys, stores key codes only, and requires acknowledgement for keyboard recording. Pause stops collecting without creating events.
- Playback speed divides delays and click holds; order and coordinates are unchanged. Pause keeps held inputs held; Stop/Emergency Stop/errors release them. Playback uses the shared session gate (no overlap with Dashboard/Advanced) and is never started automatically.
- `=` stops macro playback and is rejected while recording; Emergency Stop also ends recording and keeps the recorded data.