# AutoClicker Development Plan

Work in the listed order. Keep each phase bounded, build and run the relevant tests before marking it complete, record limitations, and preserve existing user data.

| Phase | Scope | Status |
|---|---|---|
| 0 — Workspace inspection and planning | Inventory workspace/environment; document requirements, architecture, plan, risks, and dependencies. | Complete: workspace is empty; findings are in this document and `REQUIREMENTS.md` / `ARCHITECTURE.md`. |
| 1 — Project foundation | Create solution/projects, .NET 10 WPF, MVVM, DI/logging, window/navigation, theme/localization foundations, exception handling, and runnable tests. First verify build using the available SDK. | Complete: .NET 10 WPF probe, solution restore/build, 8 unit tests, and WPF window launch verified. |
| 2 — Basic auto click engine | Mockable mouse input; start/stop/pause/resume; buttons/types/interval/count/positions/picker and cycle statistics. | Complete: real Win32 SendInput engine, Dashboard UI, 67 automated tests; see "Phase 2 completion". |
| 3 — Advanced automation | Sequences, holds, multiple positions, repetition, countdown, stop conditions, and preview. | Pending |
| 4 — Hotkey system | Global/default/custom hotkeys, conflicts, lifecycle cleanup, and non-disableable emergency-stop path (persistence of the bindings arrives with Phase 7). | Complete |
| 5 — Macro recorder engine | Explicit mouse/keyboard/movement recording, controls, timed playback, pause/resume, loops, speed, stepping, cancellation, and cleanup. | Complete: LL-hook recorder, drift-free player, Macro Recorder page, 263 automated tests; see "Phase 5 completion". |
| 6 — Timeline and storage | Editable timeline and undo/redo; SQLite schema/migrations; macro CRUD and validated versioned import/export. | Complete: Timeline Editor with Undo/Redo, SQLite normalized storage + migrations, Macro Library CRUD/Search/JSON v1 import-export; see "Phase 6 completion". |
| 7 — Settings and profiles | Versioned JSON, profiles, import/export/reset, installed/portable path separation, startup, tray, theme/language persistence. | Pending |
| 8 — Statistics, monitoring, updates | Local statistics, reset, low-overhead process monitoring, endpoint-configurable update checker, notifications, and diagnostics. | Pending |
| 9 — UI/UX and integration | Review all views, accessibility/localization/theme/validation, multi-monitor/DPI and shutdown/cancellation behavior; integration and regression tests. | Pending |
| 10 — Publishing and distribution | Release build, self-contained x64 portable package, Inno Setup installer, install/uninstall/portable checks, release docs. | Pending; Inno Setup not detected in Phase 0. |

## Phase 0 findings

- Workspace inspected: `<repository-root>`; no files or folders were present.
- No existing project or user data was found to preserve.
- Windows 11 Pro x64, build 28000.
- .NET SDK 11.0.100 is installed; .NET 10.0.15 runtimes and reference packs and the WPF template are present. No .NET 10 SDK is installed.
- Git was unavailable on PATH and no `.git` directory was visible; status could not be checked.
- Inno Setup was not detected in the uninstall registry or checked common compiler paths.
- No packages/tools were installed and no source, solution, or executable was generated.

## Dependencies and gates

- Phase 1: use the installed SDK to verify a minimal `net10.0-windows` WPF restore/build. Prefer framework APIs and a small set of stable packages only where required (DI/logging, SQLite provider, and test framework). Resolve version compatibility based on actual restore/build output.
- Automated tests must use simulated/mock input. Never run real automation against unrelated applications.
- Do not install software globally without user permission. If the .NET 10 SDK becomes necessary, ask before installing it.
- Before Phase 10, obtain an authorized Inno Setup compiler or report installer output as blocked; do not claim an installer exists unless the file is verified.

## Phase 0 readiness

The empty workspace was ready for Phase 1. The missing Git executable prevented Git status checks, but no repository metadata or existing files were observed. Installer tooling is a later-phase dependency and did not block the foundation phase.

## Phase 1 completion

- Created `AutoClicker.sln` with Core, Application, Infrastructure, and WPF App projects plus three xUnit test projects. Shared target framework is .NET 10; the WPF app explicitly targets `net10.0-windows`.
- Added MVVM base/command and navigation view models; all seven planned pages are navigable and explicitly show which later phase implements their features.
- Added runtime Light/Dark resource dictionaries and English/Vietnamese localization resources with language-change notifications. Theme and language choices are runtime-only; persistence is planned for Phase 7.
- Added Generic Host dependency injection, application/infrastructure registration, debug logging, and application-level dispatcher/domain/task exception reporting.
- Added page-catalog, localization, and infrastructure DI unit tests.
- Verified SDK 11.0.100 can create and build a disposable .NET 10 WPF application using installed 10.0.15 targeting packs; the probe was removed.
- `dotnet restore AutoClicker.sln`: succeeded.
- `dotnet build AutoClicker.sln --configuration Debug --no-restore`: succeeded with 0 warnings and 0 errors. An initial build found a generic type-inference issue and a WPF `Application` namespace collision; both were fixed and the build rerun successfully.
- `dotnet test AutoClicker.sln --configuration Debug --no-build`: succeeded; 8 passed, 0 failed, 0 skipped.
- Launched `src\AutoClicker.App\bin\Debug\net10.0-windows\AutoClicker.App.exe`; the process responded and exposed a main window titled `AutoClicker`, then was closed.
- No .NET SDK, runtime, or other system-wide software was installed or modified.

### Phase 1 UI fix: ComboBox theming

- Root cause: the themed `ComboBox` style only set Background/Foreground/BorderBrush, but the default Aero2 template ignores them and paints with system colors. This gave a white box with white text, and an unthemed popup.
- Fix: new shared `src/AutoClicker.App/Styles/ComboBox.xaml` with full ComboBox, toggle button and ComboBoxItem templates (hover, selected, focus, disabled), using `DynamicResource` only. The popup border uses the same brushes. New centralized brushes in `Themes/Light.xaml` and `Themes/Dark.xaml`. `App.xaml` merges the styles outside `Themes/`, so `ThemeService` never removes them. The selection presenter binds `ContentTemplateSelector` so `DisplayMemberPath` still works.
- Verified by automated UI Automation and screenshots: Theme and Language popups are readable in Light and Dark, and repeated runtime switching works. Build: 0 warnings, 0 errors. Tests: 8 passed.

Phase 1 is complete. Known limitations remain: Git is unavailable, Inno Setup is not installed, and theme/language selections are not persisted until Phase 7.

## Phase 2 completion

**Architecture**
- `Core/Automation`: `ClickSettings` (button, single/double, interval, finite/infinite count, current-cursor or fixed position), `ClickSettingsParser` (validates UI text into settings plus localizable error/warning codes), enums for button/click type/position mode/`AutomationState` (Idle, Waiting, Running, Paused, Stopped, Completed, Error), `ClickStatistics`.
- `Application/Automation`: abstractions `IMouseInput`, `IScreenInfo`, `IAutomationClock`, `IPositionPicker`, `IAutoClickEngine`, and `AutoClickEngine`. The engine runs on a background task with drift-free deadline scheduling, pause-aware waits (pausing shifts the deadline), and a state lock so no click can begin after `Pause`/`Stop` returns. The held button is tracked and always released in `finally`, so no button is left pressed. Failures set state `Error` plus `LastError`; the session task never faults. A double click is two complete down/up cycles and counts as one configured cycle.
- `Infrastructure/Windows`: `Win32MouseInput` (real `SendInput`, absolute virtual-desktop moves aimed at the pixel centre), `Win32ScreenInfo`, and `SystemAutomationClock` (stopwatch plus short spin tail, best-effort 1 ms timer resolution).
- `App`: `DashboardViewModel` (singleton, so a running session and settings survive navigation), `DashboardView` (Start/Pause/Resume/Stop, button, click type, h/m/s/ms interval, count or repeat-until-stopped, position mode, fixed X/Y, follow-cursor, live cursor preview, validation messages, statistics), `PositionPickerWindow` + `ScreenPositionPicker` (full virtual-screen overlay; click picks, Esc/right-click/focus loss cancels), `Styles/Controls.xaml` (themed TextBox/Button/CheckBox via `DynamicResource` only), and a PerMonitorV2 `app.manifest` so coordinates are physical pixels.
- All new text is in `Strings.resx` and `Strings.vi.resx` (a test checks both define the same keys). `Light.xaml`, `Dark.xaml`, `ComboBox.xaml` and `App.xaml` were not modified.
- `SelectableOptionViewModel.ToString()` now returns its display name so screen readers announce option text.

**Behaviour notes**
- Interval limits: 1 ms to 24 h; below 20 ms a best-effort warning is shown. Count 1 to 1,000,000,000. Settings are locked while a session is active.
- Current-cursor mode with "click wherever the cursor is" (default) never moves the cursor; without it the position captured at Start is used each cycle. Fixed mode moves to X/Y each cycle.

**Verification**
- `dotnet restore` / `dotnet build AutoClicker.sln -c Debug`: 0 warnings, 0 errors.
- Tests (Debug): Core 24, Application 29, Infrastructure 8 (+1 manual real-input test skipped), App 6 — 67 passed, 0 failed. Engine tests use a recording mock mouse and a virtual clock (buttons, double click, exact finite count, interval timing, fixed/follow/captured positions, infinite stop with no held buttons, pause/resume, stop while paused, concurrent start rejected, restart resets statistics, state events, injected input failure, dispose, invalid settings). The Application suite was run repeatedly with no flakiness.
- Real input (throwaway probe window, since deleted): left x10, right x5, middle x5 and double-click x3 produced exactly the expected down/up/click/double-click events; the cursor landed on the exact target pixel; pause held the count steady, resume continued, stop ended with equal downs and ups. This found and fixed two real bugs the mocks could not: the `timeBeginPeriod` P/Invoke entry-point name, and a 1 px absolute-move offset. The timer-resolution request is now best-effort.
- Launched the real app and drove it with UI Automation and screenshots: Light and Dark dashboards, a 5-click fixed-position run ending Completed with 5 cycles/5 clicks, validation error and short-interval warning, infinite run with pause/resume/stop (counts stable while paused and after stop), Vietnamese text, repeated Light/Dark switching, and the picker overlay (pick returned the exact pixel; Esc cancelled). The Theme and Language ComboBoxes still render and work in both themes.

**Limitations**
- No global hotkey or emergency stop yet (Phase 4); the only stop is the Stop button. Default follow-cursor mode makes clicking over Stop act as a natural stop.
- `SendInput` cannot target windows of elevated processes unless AutoClicker is also elevated (UIPI).
- Intervals under ~20 ms are best-effort; achieved rate depends on the OS and target application.
- Start delay, stop conditions, multiple positions and sequences are Phase 3. Statistics are per session and not persisted (Phase 8). Theme/language and click settings are not persisted until Phase 7.
- The real-input cursor test is manual only (`AUTOCLICKER_ENABLE_REAL_INPUT_TESTS=1`) and requires a DPI-aware host, which the test runner is not.
- Git and Inno Setup remain unavailable. Phase 3 has not been started.

## Phase 3 completion

**Implemented**: Click Sequence editor (Click, Hold, Release, Move, Delay; add/edit/delete/duplicate/move up/down/clear), hold/release for left/right/middle, click duration (ms or s), multiple ordered positions (add/edit/delete/reorder, pick, preview), repeat (once / N times / infinite), start delay (h/m/s) with visible cancellable countdown, Stop After (elapsed time and/or completed passes), per-action delay, and a read-only sequence preview. All on the Advanced page, themed and localized (English/Vietnamese).

**Architecture**
- `Core/Automation`: `ClickSequence`, step models and `SequenceRunSettings` with validation (coordinates, durations, hold/release pairing, repeat/stop conflicts, minimum pass time).
- `Application/Automation`: `SequenceEngine` (`ISequenceEngine`) reuses `IMouseInput` and `IAutomationClock`; it runs on a background task using an immutable snapshot taken at Start. `AutomationSessionGate` is shared with `AutoClickEngine` so Dashboard and Advanced sessions cannot overlap. Held buttons are released in `finally` on completion, stop, error and Dispose.
- `App`: `AdvancedViewModel`, `StepEditorViewModel`, `StepRowViewModel`, `DurationInputViewModel`, `AdvancedView`, `PositionMarkerWindow`/`ScreenPositionPreview` (click-through marker; never moves or clicks the cursor). The editor is locked while a session runs. `DashboardViewModel` disables Start while another session is active.

**Semantics**
- A pass is one run through all actions; repeat count counts passes; Stop After sequences counts completed passes.
- Stop After duration is active running time (excludes countdown and paused time); whichever condition is reached first wins. A pass limit above a finite repeat count produces a warning.
- Click count = clicks per Click action; a double click is 2 physical clicks (10 ms gap), each with a full down/up cycle; hold duration is the down time of each physical click.
- Hold with duration 0 is held until a Release action. Unreleased Hold, Release without Hold, duplicate Hold and Click on a held button are validation errors.
- Click/Hold without a position uses the current cursor without moving it. A repeating sequence must take at least 1 ms per pass.
- Pause takes effect before the next action and does not release held buttons.

**Verification**
- `dotnet restore`, `dotnet build AutoClicker.sln -c Debug`: 0 warnings, 0 errors. `dotnet test`: Core 46, Application 58, Infrastructure 8 (+1 manual skipped), App 19; 0 failed.
- Real app driven via UI Automation: start-delay countdown and cancel, sequence run, stop-after-passes, infinite-repeat validation, editor lock, pause/resume/stop, positions mode, preview marker, Light/Dark, Vietnamese, minimum window size, Dashboard regression (Start/Stop, count, interval) and Theme/Language ComboBox popups.

**Limitations / manual verification**
- (Resolved in Phase 4: global hotkeys and Emergency Stop.) UIPI blocks elevated targets; sub-20 ms timing is best effort; no persistence until Phase 7.
- Real hold/release into third-party apps, multi-monitor/DPI marker placement and the Hold UI path were verified by unit tests only and need manual checks.
- Macro Recorder and Timeline Editor are not part of this phase. Phase 4 has not been started.

## Phase 4 completion
Implemented the global hotkey system and a centralized emergency stop.

- **Defaults:** `=` (VK_OEM_PLUS) Start/Stop and F12 Emergency Stop; Pause/Resume is unassigned. All three can be reassigned; Start/Stop and Pause/Resume can be cleared/disabled, Emergency Stop cannot.
- **Registration design:** `Win32HotkeyRegistrar` owns one background thread with its own message queue and registers every hotkey with `RegisterHotKey(NULL, id, mods | MOD_NOREPEAT, vk)`, so hotkeys work while the window is minimized or unfocused and do not depend on the UI thread. Register/Unregister are marshalled to that thread; everything is unregistered on dispose. No low-level keyboard hook is used. `HotkeyManager` (Application) holds all state under one lock, validates (`HotkeyKeys.Validate`), detects in-app duplicates before touching Windows, restores the previous binding when a new registration fails, and reports per-entry status (Registered / Failed / Disabled / Unassigned / Suspended).
- **Capture:** `HotkeyCaptureBox` reports keys to `HotkeyCapture.Process` (pure logic). While recording, configurable hotkeys are suspended so keys reach the box; Emergency Stop stays active unless it is the one edited. Esc alone cancels. Leaving the page cancels recording.
- **Control logic:** `AutomationController` is the single entry point for Start/Stop, Pause/Resume and Emergency Stop.
  - `=` idle: starts the Dashboard with its current settings (invalid settings, a busy gate or an emergency stop reject it with a notice). `=` while Dashboard or Advanced is Waiting/Running/Paused: stops that session. It never starts a second session or switches sessions.
  - Pause hotkey toggles Pause/Resume of the active engine using the engine's own logic. It is unavailable during the Advanced start countdown. Pause does **not** release held mouse buttons in an Advanced sequence (unchanged); Stop, Emergency Stop and shutdown do.
  - Emergency Stop: blocks new sessions via `IAutomationSessionGate.BlockNewSessions()`, stops both engines, waits (3 s max) until they and the gate are idle, then runs every `IHeldInputReleaser` (mouse backstop `Win32MouseInput.ReleaseAll`), publishes a notice (banner + system sound) and unblocks. Repeated presses share one operation. The application is never terminated. On exit the app runs the same operation before disposing hotkeys.
- **F12 failure handling:** if Emergency Stop cannot be registered, a persistent red banner explains why and offers Retry and "Choose another key"; the Stop buttons remain.
- **UI:** new Hotkeys page (action, hint, shortcut, status, Change/Clear/Retry, Enabled, Reset Defaults, errors/warnings), notification banner, English/Vietnamese strings, themed with existing resources.
- **Tests:** Core 67, Application 101 (hotkey manager with a mock registrar, controller with real engines and mock input), App 27. No test registers a real hotkey or sends real input.

### Phase 4 manual verification (real Windows hotkeys)
Automated (UI Automation + synthetic key presses) on this machine: `=` started the Dashboard while the window was minimized; `=` stopped it; Emergency Stop reassigned through the real capture box (Ctrl+F11) fired while minimized. **F12 could not be registered here: `RegisterHotKey` returns error 1409 for F12 even in an unrelated process (Windows reserves F12 for debuggers)**; the warning banner, Retry and reassignment path were verified instead.

Manual procedure (use a safe spot such as the app's own sidebar title for the cursor):
1. Start the app; open Hotkeys; confirm statuses (`=` Active; F12 Active or a visible failure with banner).
2. Dashboard: set Infinite, press `=` from another application: clicks start; press `=` again: they stop.
3. Start again, minimize AutoClicker, press the Emergency Stop key: clicking stops, notice appears when restored.
4. Advanced: add Hold (timed, long), start, press the Emergency Stop key; confirm the mouse button is released (no stuck drag).
5. Advanced with Start Delay: press the Emergency Stop key during the countdown: no input is sent.
6. Assign Pause/Resume, press it while running: pauses; again: resumes.
7. Try assigning a duplicate, Alt+F4, Space alone, a combination owned by another program: each shows a clear error and keeps the previous value.
8. Close the app, relaunch: no stale registration (all hotkeys register again).

### Phase 4 limitations
- No keyboard input exists yet, so the keyboard-release hook (`IHeldInputReleaser`) currently only has the mouse implementation.
- Windows cannot report which program owns a taken shortcut; only "already registered" is detectable. The shell intercepts several Win-key combinations. `=` depends on the keyboard layout (VK_OEM_PLUS). Elevated windows are not a problem for receiving hotkeys but UIPI can block clicking into them.
- Hotkey bindings are in-memory only until Phase 7.

## Phase 5 completion
**Implemented**
- Core: `MacroDocument` (version 1, name, created time, ordered `MacroAction`s), `MacroAction` (type, relative `DelayBefore`, position, button, virtual key + extended flag, modifiers, click `Duration`), `MacroDocument.Validate()` and `MacroSerializer` (versioned JSON, `MacroFormatException`). No WPF references; ready for Phase 6 timeline editing/SQLite.
- Recording: `IInputHook` (mockable) -> `MacroRecorder`. Hook callbacks only filter and write to an unbounded channel; a consumer task builds actions (movement sampling by interval + minimum distance, down+up -> click with hold time, key auto-repeat de-duplicated, modifiers derived from held keys, synthetic release for anything still held at Stop). Pause uninstalls the hook, Resume reinstalls it and subtracts paused time; no synthetic events are created. Injected events (including our own playback), the app's own windows and the app's own hotkeys are never recorded.
- Playback: `MacroPlayer` on the shared session gate. Each action is scheduled at `iteration start + cumulative scaled offset`, so there is no accumulated drift; Pause freezes the schedule and Resume continues from the remaining time. Modes: once, N times, infinite; speed 0.1–10; step-by-step. Cancellation is checked between actions, inside waits and between iterations. Input errors end the run in the Error state.
- Safety: held mouse buttons/keys are tracked per player, duplicate presses and unheld releases are ignored, and everything held is released on completion, stop, error and cancellation. `AutomationController`: `=` stops macro playback, is rejected while recording; Pause/Resume controls the macro; Emergency Stop stops playback, ends recording (keeping the data) and then force-releases mouse and keyboard through `IHeldInputReleaser`.
- UI: Macro Recorder page (recording, playback, information cards), keyboard warning + acknowledgement, global red recording banner with its own Stop button, English/Vietnamese strings, themed controls.
- Storage preparation: in-memory `IMacroStore`; the serializer is the only persistence boundary (SQLite arrives in Phase 6). Saved or recorded macros never run unless the user presses Play.

**Timing and speed semantics**
- Speed divides every `DelayBefore` and every click hold time (2.0 = twice as fast). Mouse moves are instantaneous jumps to the recorded coordinates, so speed affects only the time between them. Order and coordinates never change.
- Pause keeps held buttons/keys held (so a drag can be resumed); Stop, Emergency Stop, errors and shutdown release them.

**Privacy**
- Recording starts only after a click on Start; a banner shows while recording or paused; keyboard recording needs an explicit acknowledgement of the warning; only virtual-key codes are stored (never text), only in memory; nothing is transmitted.
- Honest limits: low-level hooks cannot see the secure desktop (UAC, sign-in), and Windows gives no reliable way to detect password fields in normal windows, so keyboard recording is opt-in with a warning rather than "safe".

**Tests (263 passing + 1 skipped manual; 60 new)**: Core model/serializer, recorder + privacy, player + controller/emergency stop, Macro view model, and a real hook install/uninstall check. All use mock hooks/inputs and never touch the real desktop (the single hook test has no subscriber).

### Phase 5 manual verification (real Windows recording/playback)
1. Open Macro Recorder, leave everything default, press Start recording: the red banner appears; move the mouse, click in Notepad; press Stop. Action count > 0.
2. Select the recording, Play once: the cursor replays the path and clicks. Try speed 2 and Repeat 3.
3. Enable Record keyboard: Start stays disabled until the acknowledgement is ticked. Type a few letters in Notepad, Stop, Play: the same keys are typed.
4. During playback press `=` (stops) and re-run, then press the Emergency Stop key (or the Stop button if F12 is unavailable): playback ends, nothing stays pressed.
5. Press the pause hotkey during playback: playback halts, resumes from where it paused.
6. Start recording and press Emergency Stop: the recording ends and the data is kept.
7. While recording, try to start Dashboard auto-click: it is refused.
Note: synthetic input (SendInput, scripts) is flagged "injected" and deliberately not recorded, so recording can only be verified with a physical mouse/keyboard.

### Phase 5 limitations
- Macros live in memory only until Phase 6 (SQLite, timeline editor).
- UIPI: input cannot be recorded from or played into elevated windows unless AutoClicker is also elevated.
- Applications may ignore virtual-key based keyboard injection (games, some remote tools).
- Movement is replayed as discrete jumps at the sampled rate, not interpolated.
- Because the F12 limitation from Phase 4 can leave Emergency Stop unregistered, the recording banner Stop button and the Stop buttons remain the recovery path.

## Phase 6 completion
**Implemented**
- **Core (`Macros`):** `StoredMacro`, `MacroSummary`, and `MacroTiming` (relative `DelayBefore` offset calculation and action validation). JSON v1 schema in `MacroSerializer` is preserved.
- **Application:** `MacroTimelineEditor` (add, edit, delete, duplicate, reorder, full-state Undo/Redo clearing redo on new edits, immutable `ToDocument()` snapshot), `MacroTransferService` (validated JSON v1 import/export), expanded `IMacroStore` (stable `Guid` identity on Save/Rename, new `Guid` on Create/SaveAs/Duplicate, Search, Delete), and `IStoragePathProvider`.
- **Infrastructure (`Storage`):** `StoragePathResolver` (portable vs per-user installed directory without silent fallback) and `SqliteMacroStore` (`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3` 2.1.14, `PRAGMA foreign_keys = ON`, `SchemaMigrations` table, normalized `Macros` + `MacroActions` tables with `ON DELETE CASCADE`, transactional multi-table writes).
- **App:** `MacroTimelineViewModel`, `IMacroDialogService`/`MacroDialogService`, Macro Library & Timeline Editor + Action Properties UI in `MacroRecorderView`, English/Vietnamese strings, and playback locking (`IsLocked` during recording/playback).

**Safety & Semantics**
- Reordering/editing actions preserves relative `DelayBefore` values without negative timestamps or unintended duration shifts.
- Import and Load never auto-play macros and never overwrite existing macros on name/ID collision.
- Destructive operations (Delete, discarding unsaved changes) require explicit user confirmation.
- Failed SQLite migrations or mid-transaction write failures roll back without deleting or corrupting existing data.

**Limitations**
- Settings/profiles/theme/language/hotkey persistence remains in Phase 7.
- Manual UI verification of the Macro Library, Timeline Editor, and file dialogs in the running WPF window should be performed on Windows desktop.