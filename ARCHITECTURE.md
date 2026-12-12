# AutoClicker Architecture

## Proposed solution

```text
AutoClicker.sln
src/
  AutoClicker.Core/             Domain models, enums, validation rules, service contracts
  AutoClicker.Application/      Use cases, orchestration, DTOs, application services
  AutoClicker.Infrastructure/   Windows APIs, input, hooks, persistence, updates, logging
  AutoClicker.App/              WPF views, view models, navigation, themes, localization, DI composition
tests/
  AutoClicker.Core.Tests/
  AutoClicker.Application.Tests/
  AutoClicker.Infrastructure.Tests/
installer/
docs/
scripts/
```

Dependencies flow inward: App and Infrastructure may depend on Application/Core; Application depends on Core; Core has no platform or UI dependencies. Windows-specific implementations stay behind interfaces so application behavior can be tested without generating real input.

## Main responsibilities and data flow

- **Core:** immutable or validated configuration/action models; automation, macro, hotkey, and statistics contracts; enums and shared result/state types.
- **Application:** use cases for starting/stopping automation, sequence execution, macro record/playback, profile/settings management, import/export, and statistics. Orchestration accepts cancellation tokens and communicates state through observable application-facing contracts.
- **Infrastructure:** `SendInput` adapter, global hotkey host, recording hook lifecycle, centralized storage resolver, atomic/versioned JSON settings, SQLite schema/repositories/migrations, process resource sampling, optional update-check implementation, and logging.
- **App:** WPF MVVM views and view models; DI composition root; navigation; resource-dictionary theme/localization; window/tray lifecycle and exception reporting. Code-behind is limited to WPF/native message plumbing, not business rules.
- **Tests:** unit-test domain and application behavior with fake input, clock/delay, storage, and hotkey interfaces. Windows integration/manual input testing is separate and opt-in.

Automation requests flow from a view model through an application use case to a single execution coordinator. The coordinator owns cancellation and state transitions; infrastructure performs input. A shared safety path cancels active work and releases any inputs tracked as held, including in `finally` and shutdown cleanup.

## Windows input and coordinates

- Keep native `SendInput`, `RegisterHotKey`/`UnregisterHotKey`, and low-level hook code in Infrastructure.
- Keep hook callbacks short; enqueue/normalize events for application processing. Hooks exist only during explicitly started recording and are disposed on every stop/error path.
- Track down/up state so cancellation always releases injected held buttons/keys.
- Choose and document one physical-screen coordinate convention supporting negative multi-monitor coordinates. Establish Per-Monitor DPI awareness before creating WPF windows and verify coordinate conversion manually at multiple DPI settings.
- Global-hotkey registration failures and input failures must produce visible, logged errors; never silently treat them as success.

## Persistence

- A centralized resolver selects either a per-user installed data root or an explicit portable data directory beside the executable. Do not merge or silently fall back between modes; report an inaccessible portable directory.
- Settings and profile JSON carry schema versions, are validated, and are written safely without continuous backup churn.
- SQLite stores macros/actions and statistics. Define foreign keys, useful indexes, transactions for multi-row changes, and explicit schema migrations. Normal startup does not delete user data.
- Macro interchange uses a documented versioned JSON schema, strict validation, supported-action checks, and explicit user confirmation before imported content is played.

## Cross-cutting concerns

- DI composition is in the WPF application startup; core/application interfaces isolate infrastructure and enable testing.
- Logging and application-level exception handling report actionable failures without swallowing them.
- UI strings come from localization resources; theme and language selection persist through settings.
- Update checking has no configured endpoint by default and must show an unavailable state rather than inventing a URL.
- Self-contained `win-x64` publish is configured and inspected in the distribution phase; installer compilation requires Inno Setup.

## Known risks and decisions to validate

1. Only .NET SDK 11.0.100 is installed, although .NET 10 target/runtime packs are present. Verify `net10.0-windows` restore/build before relying on that SDK; SDK 10 installation is not authorized by the initial task.
2. Git is not available in PATH and no repository metadata was found at the workspace root; repository status cannot currently be verified.
3. Inno Setup is not installed. Portable publishing is independent; installer generation remains blocked until tooling is available and authorized.
4. Global hotkeys can conflict with system/app shortcuts, and hook/input access can be constrained by integrity levels or protected desktops. Surface registration/input errors and never attempt to bypass restrictions.
5. High-frequency input timing is subject to Windows scheduling; the UI must communicate practical limits rather than promise real-time precision.
6. Multi-monitor coordinates and DPI-awareness must be tested on a controlled system; automated tests must not click or type into active user applications.

## Advanced automation (Phase 3)
SequenceEngine executes an immutable snapshot of a validated ClickSequence through IMouseInput/IAutomationClock. AutomationSessionGate is shared with AutoClickEngine to forbid concurrent sessions. The Advanced page edits a working copy that is locked during execution.

## Hotkey system (Phase 4)
- **Core (`Hotkeys`):** `HotkeyBinding`, `HotkeyModifiers`, `HotkeyAction`, `HotkeyDefaults`, `HotkeyKeys` (names, formatting, validation) and `HotkeyCapture` (UI-free capture logic).
- **Application:** `IHotkeyRegistrar` (mockable Win32 abstraction), `HotkeyManager` (state, validation, duplicates, rollback, capture suspension, dispatch), `AutomationController` (Start/Stop, Pause/Resume, Emergency Stop), `IHeldInputReleaser`, and `IAutomationSessionGate.BlockNewSessions()` used to freeze new sessions during an emergency stop.
- **Infrastructure:** `Win32HotkeyRegistrar` (dedicated message-loop thread, `RegisterHotKey`/`UnregisterHotKey`, `WM_HOTKEY`, error mapping 1409/87) and `Win32MouseInput.ReleaseAll`.
- **App:** `HotkeysViewModel`/`HotkeyRowViewModel`, `HotkeyCaptureBox`, `HotkeysView`, and `NotificationCenterViewModel` (notice banner plus persistent Emergency Stop warning).
- **Threading:** Emergency Stop runs on the hotkey thread (independent of the UI thread); Start/Stop and Pause/Resume are posted to the UI context. Hotkey press handling reads an atomic armed-array, never the manager lock, so reconfiguration cannot deadlock a press.

## Macro recorder (Phase 5)
- **Core (`Macros`):** `MacroDocument`, `MacroAction`, `MacroActionType`, `MacroSerializer` (versioned JSON). No UI/Windows dependencies.
- **Application:** `IInputHook`/`RawInputEvent`/`IRecordingFilter` (mockable hook boundary), `MacroRecorder` (hook callback -> channel -> consumer task -> actions), `MacroPlayer` (drift-free scheduler, pause/step/loops/speed, held-input tracking, shared `IAutomationSessionGate`), `IKeyboardInput`, `IMacroStore`/`InMemoryMacroStore`, `HotkeyRecordingFilter`. `AutomationController` takes the optional player/recorder so hotkeys and Emergency Stop cover macros.
- **Infrastructure:** `Win32InputHook` (`WH_MOUSE_LL`/`WH_KEYBOARD_LL` on a dedicated message-loop thread; installed only between Install and Uninstall; callbacks only raise an event), `Win32KeyboardInput` (`SendInput` by virtual key, `IHeldInputReleaser`), `OwnWindowRecordingFilter`.
- **App:** `MacroRecorderViewModel`, `MacroRecorderView`, and a global recording banner row in `MainWindow`.
- **Deadlock rule:** hooks are removed/installed outside the recorder lock because the hook thread's callback takes that lock.

## Timeline and SQLite storage (Phase 6)
- **Core (`Macros`):** `StoredMacro` (stable `Guid` identity + `UpdatedUtc` + `MacroDocument`), `MacroSummary` (lightweight library listing), `MacroTiming` (relative `DelayBefore` cumulative offset/timestamp computation and single-action validation). `MacroSerializer` remains compatible with JSON v1.
- **Application:** `MacroTimelineEditor` (add/edit/delete/duplicate/move actions with full-state Undo/Redo history and immutable `ToDocument()` snapshots), `MacroTransferService` (`IMacroTransferService`, validated JSON v1 import/export, never auto-plays or overwrites), `IMacroStore` (CRUD + Search + Rename + Duplicate + SaveAs with stable `Guid` IDs), and `IStoragePathProvider`.
- **Infrastructure (`Storage`):** `StoragePathResolver` (detects `portable.flag` / `AutoClicker.portable` vs `%LocalApplicationData%\AutoClicker` without silent fallback) and `SqliteMacroStore` (`Microsoft.Data.Sqlite`, `PRAGMA foreign_keys = ON` per connection, `SchemaMigrations` table, normalized `Macros` and `MacroActions` tables with `ON DELETE CASCADE`, transactional multi-table writes).
- **App:** `MacroTimelineViewModel` (timeline rows, Action Properties form, Undo/Redo, `IPositionPicker` integration, playback locking), `IMacroDialogService`/`MacroDialogService` (file dialogs + destructive-action confirmations), and Macro Library + Timeline Editor cards in `MacroRecorderView`.