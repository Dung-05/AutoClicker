# Changelog

All notable changes to **AutoClicker** will be documented in this file.

## [1.2.0] - 2026-12-28

Major UI/UX redesign release establishing a cohesive semantic design system, Windows High Contrast support, improved keyboard accessibility, and polished native WPF layouts across all six shipped pages while preserving existing automation, hotkey, profile, macro, and settings compatibility.

### Added
- **Semantic Design System Foundation:** Standardized 28 semantic brush tokens across `Light.xaml`, `Dark.xaml`, and `HighContrast.xaml`, including dedicated recording tokens (`Brush.Recording`, `Brush.RecordingForeground`, `Brush.Banner.RecordingBg`) semantically separated from error states, plus shared `ThemedSliderStyle`, `ThemedProgressBarStyle`, `ThemedListBoxStyle`, `InsetPanelStyle`, and semantic inline callout styles.
- **Windows High Contrast Support:** Added `Themes/HighContrast.xaml` mapped to `SystemColors` resources and live `SystemParameters.HighContrast` / `StaticPropertyChanged` detection in `ThemeService`, automatically switching into High Contrast and restoring the user's previous Light/Dark theme without restarting.
- **Regression Test Coverage:** Added `DesignSystemFoundationTests` (28-token parity across Light, Dark, and High Contrast) and `MainShellRedesignTests` (concentric navigation focus-ring structure and primary-button nested `TextBlock` WCAG contrast verification).

### Changed
- **Main Shell & Navigation Redesign:** Polished `MainWindow.xaml` with a vector brand mark, clean sidebar spacing, single outer `ScrollViewer` (removing nested root `ScrollViewer`s from `ProfilesView`, `SettingsView`, and `AboutView`), consistent `MaxWidth="840"` page framing, and semantic Emergency, Recording, and Notice banners.
- **Auto Click Page (`DashboardView`):** Added reactive live status pill, clearer control grouping, tabular KPI readouts (`Typography.NumeralAlignment="Tabular"`), and semantic inline validation/warning callouts.
- **Macro Recorder Page (`MacroRecorderView`):** Organized Recording, Playback, Live Telemetry KPIs, Macro Library, and Timeline Editor with `ThemedProgressBarStyle`, `ThemedListBoxStyle`, reactive Recording/Playback status indicators, and an inset Action Properties well.
- **Hotkeys Page (`HotkeysView`):** Added monospace shortcut keycap pills, semantic Active/Failed/Disabled status indicators, highlighted inline capture panels, and semantic conflict/warning callouts while keeping all default shortcuts and Emergency Stop protection unchanged.
- **Profiles Page (`ProfilesView`):** Improved Active/Default summary bar, semantic status/validation callouts, compensated active-card borders, and inset inline rename / error-styled inline delete confirmation panels.
- **Settings Page (`SettingsView`):** Consolidated Appearance and Language into a single card, subordinated `Start Overlay hidden` under `Enable floating Overlay`, upgraded the opacity slider to `ThemedSliderStyle`, and styled Reset confirmation with semantic warning callouts.
- **About Page (`AboutView`):** Unified all three peer cards onto `CardStyle` (`Brush.Surface`), standardized headings to `SectionTitleStyle`, and added a vector brand identity header with version pill sourced directly from assembly metadata.
- **Version Synchronization:** Synchronized centralized version metadata in `Directory.Build.props` to `1.2.0` / `1.2.0.0`.

### Improved
- **Keyboard Focus & Accessibility:** Added concentric 2-DIP focus rings with surface separation on selected sidebar navigation items (`NavButtonStyle`), restored WCAG 2.1 AA contrast (`>= 4.5:1`) on primary buttons containing nested `TextBlock`s and on the Dark-mode Active profile badge, and tightened `Brush.InputBorder` and `Brush.Warning` contrast ratios.
- **Responsive Layout Resilience:** Verified English and Vietnamese layouts at both `1120×920` and minimum `860×600` DIP window bounds with zero clipping.

### Fixed
- **Dashboard Elapsed-Time KPI Clipping (`QA-001`):** Replaced the equal-width 4-column `UniformGrid` in `DashboardView` Statistics with a weighted `Grid` (`1.45*`, `MinWidth="156"` on Elapsed Time) so `00:00:00.000` remains fully visible at `860×600` DIP.
- **Sidebar Vertical Overflow (`QA-002`):** Optimized sidebar vertical spacing in `MainWindow.xaml` so all six navigation items and all three utility selectors (`Active Profile`, `Appearance`, `Language`) remain visible at `600` DIP window height without triggering a sidebar scrollbar.
- **Runtime EN → VI CheckBox Label Clipping:** Fixed `SettingsView` overlay checkboxes so longer Vietnamese labels re-measure cleanly without clipping during runtime language switching.
- **High Contrast Hover Legibility:** Mapped `Brush.ItemHover` in `HighContrast.xaml` to `SystemColors.ControlColorKey` to preserve text contrast on hovered controls.

## [1.1.12] — UI Polish, Theme-Aware ToolTips & Default Settings

UI polish release addressing Dark Mode readability, global ToolTip theming and wrapping, Auto Click defaults, and Settings clarity.

### Changed
- **Default `Repeat until stopped` Enabled:** Fresh and newly created default Auto Click configurations now enable `Repeat until stopped` (`IsInfinite = true`) by default while preserving existing saved user preferences (including profiles saved with `isInfinite: false`).
- **Auto Click Subtitle Typography:** Standardized the Auto Click page subtitle using shared `PageSubtitleStyle` (`FontSize="15"`) to match Settings, Profiles, Hotkeys, Macro Recorder, and About.
- **Mini Mode Clarification:** Added localized English and Vietnamese explanatory hint text and tooltip (`Settings.Overlay.MiniModeHint`) beneath `Use compact Mini Mode` describing how Mini Mode collapses the floating Overlay into a compact control strip.
- **Settings Subtitle Correction:** Updated `Settings.Page.Subtitle` in English and Vietnamese to describe appearance, language, and Floating Overlay preferences without referencing removed global hotkey settings.

### Fixed
- **Dark Mode Notification Banner Contrast:** Styled all notification banner action buttons (`EmergencyRetryButton`, `EmergencyChooseKeyButton`, `IndicatorStopButton`, `NoticeDismissButton`) with the shared theme-aware `SecondaryButtonStyle` and bound `NoticeText` to `Brush.AccentForeground` for clear contrast in Light and Dark themes.
- **Global Theme-Aware ToolTips & Wrapping:** Added an application-wide implicit `ToolTip` style (`Styles/ToolTip.xaml`) using `DynamicResource` theme brushes (`Brush.PopupBackground`, `Brush.TextPrimary`, `Brush.Border`), `Padding="10,6"`, `MaxWidth="340"`, and text wrapping so tooltips remain readable in Dark Mode and wrap cleanly without horizontal overflow.
- **Regression Coverage:** Added `UiPolishRegressionTests` and updated default-profile tests covering theme contrast, ToolTip wrapping and runtime theme switching, default `Repeat until stopped` persistence, typography, and EN/VI localization parity.

## [1.1.1] — Profile UX, Localization & Duplicate Naming Improvements

Maintenance release focused on Profile UX clarity, localization accuracy, and collision-safe profile duplication.

### Changed
- **Profile UX & Localization Clarity:** Clarified the Profiles page subtitle (`Profiles.Page.Subtitle`) in English and Vietnamese (using consistent Vietnamese *"hồ sơ"* terminology) to explain that Profiles manage reusable Auto Click configurations.
- **Profile Validation Wording:** Updated `Profiles.Error.InvalidInput` in English and Vietnamese to refer to current Auto Click settings instead of obsolete Dashboard/Advanced labels.
- **Settings Reset Wording:** Clarified `Settings.Reset.Description` and `Settings.Reset.ConfirmPrompt` in English and Vietnamese to explicitly state that Reset to Defaults restores Light theme, English language, default Overlay settings, and default global hotkeys while leaving saved Auto Click profiles, macros, and databases unaffected.

### Fixed
- **Sequential Collision-Safe Duplicate Profile Naming:** Improved `ProfileCoordinator.BuildCopyName` (Option A) so duplicating a profile generates sequential, case-insensitively unique names (`Default (Copy)`, `Default (Copy 2)`, `Default (Copy 3)`, ...) while preserving existing profile IDs/settings and respecting the 80-character maximum name length (including multi-digit suffixes).
- **Duplicate Naming Test Coverage:** Added focused unit tests in `ProfileCoordinatorTests` covering sequential numbering, case-insensitive collisions, Option A copy-suffix sources, manual copy names, 80-character multi-digit truncation (`(Copy 10)` -> `(Copy 11)`), and on-disk persistence verification.

## [1.1.0] — Overlay, Background Tray Mode, Extended Hotkeys & UX Improvements

Portable Self-Contained x64 release on .NET 10 / WPF (`net10.0-windows`) for Windows 10/11 x64.

### Added
- **Compact Floating Overlay Widget:** Borderless theme-aware floating control panel supporting both **Auto Clicker** and **Macro** (Playback, Quick Macro Selector via `ListSummaries()`, and Recording with explicit Save/Discard completion flow), Always on Top (`Pin`), compact **Mini Mode**, live **Opacity** control (`0.35–1.0`), `StartHidden` / `Enabled` startup preferences, and remembered screen coordinates with multi-monitor / off-screen position recovery.
- **System Tray & Background Mode:** Single notification-area icon with localized English/Vietnamese context menu (`Show Main Window`, `Show/Hide Overlay`, `Start / Resume`, `Pause`, `Stop Automation`, `Start Recording`, `Settings`, `Exit AutoClicker`), `MainWindow` close-to-hide behavior, background global hotkey execution, and idempotent shutdown with held-input release backstop.
- **Extended Global Hotkeys & Chord Suppression:** Added configurable global shortcuts for Macro Playback Start/Stop (`Ctrl + Alt + P`), Macro Playback Pause/Resume (`Ctrl + Alt + Space`), Macro Recording Toggle (`Ctrl + Alt + R`), and Overlay Show/Hide (`Ctrl + Alt + O`), conflict-safe legacy `settings.json` migration, dynamic shortcut badges/tooltips on action controls, and stateful `HotkeyRecordingFilter` suppression so active hotkey chords (including modifiers) do not leak into recorded macros.
- **On-Demand Macro `Next step` Stepping:** Enabled single-action stepping (`Next step`) whenever macro playback is paused—including sessions started in continuous playback—with Resume back to continuous playback.
- **Persistent Profiles & Application Settings:** Atomic JSON persistence for `settings.json` and per-profile configurations under `profiles\`, with bounded transient I/O retry and UI-thread-safe ViewModel hydration.

### Changed
- Renamed the primary user-facing `Dashboard` / `Tổng quan` navigation page to **Auto Click**, moved live **Statistics** above Click Settings, added invalid-field border highlighting with automatic scroll/focus/selection, and clarified English/Vietnamese control descriptions.
- Removed the duplicated Global Hotkeys editor from `Settings` (retaining the dedicated `Hotkeys` page) and hid `Advanced` from user-facing sidebar navigation while preserving profile JSON backward compatibility.
- Improved Dark and Light theme contrast with semantic `Brush.AccentForeground`, `Brush.Error`, `Brush.Warning`, shared button styles on `About` and `OverlayWindow`, and distinct pressed states.
- Updated centralized version metadata to `1.1.0` in `Directory.Build.props`.

### Fixed
- Fixed `AutomationSessionGate` mutual exclusion so macro recording and automation/playback sessions cannot overlap concurrently.
- Fixed shutdown timeout edge case by adding a deterministic `IHeldInputReleaser.ReleaseAll()` backstop if `EmergencyStopAsync()` times out during application exit.
- Fixed `ProfileCoordinator` background-thread ViewModel hydration crash, stale flush-error state, and error-status mapping during profile switches.
- Fixed startup Dependency Injection cycle between `DashboardViewModel` and `IHotkeyManager`, removed a duplicate `Floating Overlay` section in `SettingsView`, and fixed `Effective interval: —` em-dash encoding when interval input is invalid.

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
