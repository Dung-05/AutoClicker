# Changelog

All notable changes to **AutoClicker** will be documented in this file.

## [1.0.0] — Initial Public Release

Initial open-source Portable Self-Contained x64 release built from completed Phases 1–3 on .NET 10 / WPF (`net10.0-windows`) for Windows 10/11 x64.

### Added
- **Basic Auto Click Engine:** Start/Stop, Pause/Resume, Left/Right/Middle buttons, Single/Double click, interval, finite/infinite count, current cursor or fixed coordinates, and on-screen position picker.
- **Advanced Automation:** Multi-step Click Sequence builder (Click, Hold, Release, Move, Delay), multiple positions, repeat count, start delay, stop-after conditions, and position preview marker.
- **Global Hotkey System:** System-wide Start/Stop (`=`) and Emergency Stop (`F12`), conflict/duplicate detection, registration failure banner with Retry/rebind, and safe held-input release on stop or exit.
- **Macro Recorder & Player:** Low-level hook recording (mouse clicks, optional sampled movement, optional virtual-key keyboard events with privacy acknowledgement), drift-free snapshot playback, speed control, loop modes, and step mode.
- **Macro Timeline Editor & SQLite Library:** Add, edit, duplicate, reorder, and delete actions with full-state Undo/Redo, dirty-state protection, summary-only library list loading, normalized SQLite storage (`Macros` + `MacroActions`, foreign keys, migrations, `Pooling=false`), portable mode (`portable.flag`), and validated Macro JSON (`version 1`) import/export.
- **UI, Themes & Localization:** Light/Dark runtime theme switching and English/Vietnamese runtime localization (including singular/plural action counts in Macro Library).

### Changed
- Extracted `MacroLibraryViewModel` and `MacroActionFormatter` from `MacroRecorderViewModel` while retaining `MacroRecorderViewModel` as the Recording/Playback orchestrator.
- Optimized Macro Library loading to use `ListSummaries()` and load full macro documents on demand by stable macro ID (`ResolveDocumentToPlay`).
- Hardened timer polling and `SynchronizationContext` callback disposal safety in `MacroRecorderViewModel`.
- Centralized version metadata (`1.0.0`) in `Directory.Build.props`.

### Fixed
- Fixed playback regression where switching back to an earlier macro could execute a previously imported macro instead of the selected macro.
- Fixed English singular/plural action unit display (`1 action` vs `2 actions`) and runtime EN/VI updates in the Macro Library list.

### Known Limitations
- Windows UIPI blocks input injection into elevated applications when running as a standard user.
- `F12` global hotkey registration may fail (error `1409`) if reserved by Windows or a debugger; users can rebind it in Hotkeys.
- Theme, language, click settings, and custom hotkey bindings are session-only (in-memory).
- Binary is unsigned (no Authenticode signature); Windows SmartScreen warnings may appear on downloaded copies, and an installer is deferred to a later release.
