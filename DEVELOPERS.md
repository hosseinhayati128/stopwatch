# Developer Guide

This document covers building, developing, and contributing to Stopwatch Overlay.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Windows 10 or 11
- Visual Studio 2022, VS Code, or JetBrains Rider

## Project Structure

```
StopwatchOverlay/
├── App.xaml / App.xaml.cs          # Application entry point and global styles
├── AppBackgroundManager.cs         # Preset/custom tiled backgrounds and safe image import
├── ControllerWindow.xaml / .cs     # Main control panel UI and logic
├── OverlayWindow.xaml / .cs        # Transparent always-on-top overlay
├── TimerSession.cs                 # Independent runtime state for one logical timer
├── TimerSessionManager.cs          # Timer collection and active-timer selection
├── TimerWorkspaceStore.cs          # Versioned, atomic workspace persistence and recovery
├── ProjectTimeStore.cs             # Crash-safe project work-session history and aggregation
├── ProjectDashboardAnalytics.cs    # Tested date bounds, clipping, and heatmap aggregation
├── ProjectDashboardWindow.xaml/.cs # Daily/range analytics plus inline editable records
├── ProjectRecordEditorWindow.xaml/.cs # Local-time manual record editor and validation
├── TimerNameWindow.xaml / .cs      # Select, create, or clear the active timer's project
└── StopwatchOverlay.csproj         # Project configuration
```

## Architecture

| Component | Responsibility |
|---|---|
| **ControllerWindow** | Main control panel — ticks all timer sessions, routes commands to the active timer, manages separate and combined overlay replicas, project-history transitions, global leader hotkey and command mode, settings, and lap views |
| **TimerSession** | Runtime state for one logical timer, including its stopwatch/countdown state, mode, name, lap times, visibility, and custom position |
| **TimerSessionManager** | Owns the ordered timer collection and its single logical active timer; creates, activates, cycles, and closes sessions without WPF dependencies |
| **TimerWorkspaceStore** | Captures and restores the versioned timer workspace and writes crash-safe atomic checkpoints under `%APPDATA%\StopwatchOverlay` |
| **ProjectTimeStore** | Owns named-project work intervals, UTC persistence, crash-safe primary/backup files, startup reconciliation, and date-range aggregation |
| **ProjectDashboardAnalytics** | Time-zone-aware half-open date ranges, interval clipping, live-state calculation, and zero-filled project heatmap aggregation |
| **ProjectDashboardWindow** | Day navigation, all-project/single-project filtering, Day, Last 7 days, Last 30 days, and All time summaries, a 53-week heatmap, charts, daily timelines, and a collapsed inline record editor that delegates mutations back to the controller |
| **ProjectRecordEditorWindow** | Modal local-time form for creating or correcting closed records; validates project names, positive duration, future endpoints, and invalid daylight-saving wall times before returning UTC values |
| **ProjectRecordDeleteWindow** | Themed, owner-bound confirmation that identifies a closed record before permanent deletion |
| **TimerNameWindow** | Compact dialog used before new-timer creation and by Win+F2 → P to select or add a project; edit mode can also clear the active timer's project |
| **OverlayWindow** | Transparent, always-on-top display with outlined text rendering, active-state indication, drag selection, and animated hover controls. Supports click-through mode |
| **App.xaml** | Global WPF styles (ModernButton, StartButton, StopButton) |
| **AppBackgroundManager** | Stable preset catalog, validated managed custom-image imports, tiled theme composition, and floating-clock surface brushes |

### Key Design Decisions

- **WPF + WinForms hybrid**: WPF for UI rendering, `System.Windows.Forms.Screen` for reliable multi-monitor enumeration.
- **Logical timers vs. windows**: A `TimerSession` is one independent timer. Separate `OverlayWindow` instances are screen-specific views of a session, while combined mode uses one shared logical view (replicated per selected screen) that dynamically displays the active session.
- **Chooser-first timer creation**: Every user-created timer opens the project chooser before `TimerSessionManager.Create()`. The neutral placeholder creates an unnamed timer, the adjacent `+` action adds a project, and Cancel consumes no timer number or state. Restored timers are never reprompted.
- **Project-switch boundary**: Win+F2 → P uses one UTC transition instant. A non-zero timer closes the old project record, resets elapsed/lap/countdown session state, and starts the new project while preserving running/paused state. A zero timer only changes assignment; same canonical project selections never reset or split history.
- **Single active command target**: Several sessions may run simultaneously, but `TimerSessionManager.Active` is the only session affected by timer action commands (Start/Stop, Reset, Lap, Mode, Project). Win+F2 → T cycles sessions in creation order in both separate and combined views. Clicking a separate overlay activates its owning session; the shared overlay already represents the active session.
- **Presentation-only combining**: Win+F12 changes only how timers are displayed. It never changes their running state or project intervals. Individual overlay visibility and positions remain intact so separating restores the prior layout; the shared overlay has independent visibility and per-screen coordinates.
- **Persistent workspace state**: All sessions are checkpointed, including running/paused state, elapsed or remaining time, names, laps, modes, overlay visibility and positions, session order, active selection, and combined-overlay presentation. Global appearance and shortcut preferences continue to use `AppSettings`.
- **Independent theme and background**: Theme tokens and the optional tiled image are persisted separately. Theme resources are applied first; `AppBackgroundManager` then composites the chosen preset or managed custom image over the clean theme background and applies the same pattern to floating-clock chrome.
- **Managed custom backgrounds**: Imported JPG, JPEG, PNG, and BMP files are validated and copied atomically into `%LOCALAPPDATA%\StopwatchOverlay\Backgrounds`. Settings store only a generated ID, display name, and safe leaf filename, so the original image can be moved or deleted without breaking the app.
- **Recovery semantics**: Running timers account for UTC time elapsed while the process or PC was off; paused timers restore their exact saved value. State-changing actions are checkpointed immediately, while pending text, slider, and checkbox edits are flushed atomically by a one-second save timer. No idle writes occur when state is unchanged. Checkpoints live under `%APPDATA%\StopwatchOverlay`; a hard crash can lose at most roughly one second of the latest UI edits while retaining the previous valid checkpoint.
- **Project intervals**: A named running timer owns one open UTC work interval. Pause, stop, close, or clearing its name closes that interval. Renaming a running timer to another project closes the old interval and opens the new interval at the same instant. Each timer is independent, so intervals may overlap.
- **One records surface**: Exact records are embedded in the dashboard and follow its project/date filters. The list is collapsed by default, while Add record stays visible; active records remain read-only and completed records delegate edit/delete mutations to the controller.
- **Project-history recovery**: Project history is stored in `%APPDATA%\StopwatchOverlay\project-history.json` with a crash-recovery backup. Workspace and history writes share one timestamp; a partial failure retries the exact same logical snapshot instead of moving a project boundary forward. If an older workspace backup and newer history are recovered together, a persisted guard prevents backward reconciliation until explicit timer actions make their open states agree. Startup reconciliation otherwise preserves valid open intervals for restored named/running timers, closes stale intervals, and creates missing ones. Dashboard calendar grouping is shown in local time.
- **Win32 interop & command mode**: `RegisterHotKey` for the global leader hotkey (default Win+F2), dedicated open controller hotkey (default Win+Shift+F2), and dedicated show active overlay hotkey (default Win+Shift+F7). Low-level keyboard hook (`WH_KEYBOARD_LL`) active during the 2-second initial command window and subsequent continuation window (default 0.5s, configurable from 0.2s to 2.0s via `CommandChainingTimeoutSeconds` in settings and shortcut dialogs) to intercept, execute, and chain command keys; `SetWindowLong` for click-through, no-activate, and tool-window styles.
- **Text outline rendering**: Four offset `TextBlock` layers beneath the main text create a border/outline effect that stays readable on any background.
- **Non-resizing hover toolbar**: Overlay actions live in a WPF `Popup`, allowing close, pause/resume, and reset controls to animate below the timer without changing its measured size or anchored position. Click-through closes and disables this mouse UI.
- **Framework-dependent deployment**: The standard published binary relies on an installed .NET 10 Desktop Runtime, keeping the download much smaller than the optional self-contained build.

## Building

```bash
# Restore dependencies and build (Debug)
dotnet build

# Build in Release mode
dotnet build -c Release

# Run the application
dotnet run --project StopwatchOverlay
```

## Publishing

The project is configured for framework-dependent single-file publishing:

```bash
# Publish a small single-file executable
dotnet publish StopwatchOverlay/StopwatchOverlay.csproj -c Release

# Output location:
# StopwatchOverlay/bin/Release/net10.0-windows/win-x64/publish/StopwatchOverlay.exe
```

The resulting executable requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0/runtime) to be installed. Publish with `--self-contained true` when a larger portable build is preferred.

## Modes

The application supports four display modes:

1. **Stopwatch** — Elapsed time counter with start/stop/reset
2. **Clock** — Real-time clock display with optional colon blink
3. **Countdown** — Countdown timer (continues into negative). A Duration / Until-clock-time toggle (`_useClockTarget`) switches between a fixed duration and counting down to a wall-clock target time (HH:MM:SS); the until-time variant resolves an absolute target on start (rolling to tomorrow if already past) and recomputes the remaining time from `DateTime.Now` each tick
4. **Timecode** — Frame-accurate timecode display (HH:MM:SS:FF)

## Hotkeys and Command Mode

The application registers a single global leader hotkey (default: **Win+F2**). Pressing the leader enters command mode (2-second initial window). Executing a command keeps command mode active and resets the window to 0.5 seconds, allowing you to chain subsequent commands (e.g. `Win+F2` → `R` → `T` → `Space`). When no command is pressed within 0.5 seconds, or when `Escape` or an unassigned key is pressed, command mode exits and normal input resumes:

| Key Sequence | Action |
|---|---|
| Win+F2 → Space | Start / stop the active timer |
| Win+F2 → R | Reset the active timer |
| Win+F2 → O | Show / hide the active timer's overlay |
| Win+F2 → L | Record a lap for the active timer |
| Win+F2 → C | Toggle the active timer between its current mode and Clock |
| Win+F2 → N | Create a new timer and make it active |
| Win+F2 → T | Cycle to the next active timer |
| Win+F2 → X | Close the active timer |
| Win+F2 → P | Select, create, change, or clear the active timer's project |
| Win+F2 → D | Open the project time dashboard |
| Win+F2 → W | Open / restore and focus the stopwatch controller |
| Escape | Cancel command mode without action |

Command mode commands affect only the active timer and never broadcast to every running timer. Win+F2 → T selects the active timer in either view. An overlay click changes the logical active timer in separate view; click-through mode intentionally disables overlay mouse selection, dragging, and hover actions, while command mode remains available. In addition to command mode, dedicated direct global hotkeys are registered: **Win+Shift+F2** to open or restore and focus the stopwatch controller, and **Win+Shift+F7** to show the active overlay without toggling it off. The leader shortcut, open controller shortcut, and show overlay shortcut can all be configured or unbound in the shortcut editor.

## Independent releases

Push one tag at a time from the reviewed commit on `main`. A regular push
doesn't publish a release. The versions can advance independently.

| Tag pattern | Published files | Workflow |
|---|---|---|
| `android-vX.Y.Z` | Signed Pocket Tasks APK and SHA-256 checksum | [Android](.github/workflows/release-android.yml) |
| `windows-vX.Y.Z` | Standard and portable Windows x64 ZIPs and checksums | [Windows](.github/workflows/release.yml) |
| `vX.Y.Z` (legacy) | Both Windows ZIPs plus the Linux x64 archive and checksums | [Desktop](.github/workflows/release.yml) |

For example, to publish Android 0.6.0 after testing that version, run
`git tag android-v0.6.0` and `git push origin android-v0.6.0`.
For Windows 1.6.3, use `git tag windows-v1.6.3` and
`git push origin windows-v1.6.3`. These are examples. Check existing tags
before choosing a version. Android leaves the desktop `releases/latest`
download link unchanged.

### Android signing

Before each Android release, increment `android:versionCode` and set
`android:versionName` in [the manifest](StopwatchOverlay.Android/AndroidManifest.xml)
to the three-part version in the tag. A manual run on the main branch
builds and tests with a temporary debug key.

The release job needs two GitHub Actions secrets. `POCKET_KEYSTORE_BASE64`
contains the Base64-encoded PKCS#12 keystore with alias `pocket-release`.
`POCKET_KEYSTORE_PASSWORD` unlocks the keystore and key. Keep an encrypted
backup outside Git. Existing installations require the same signing key
for updates. Never commit a keystore or put a password in a workflow.

For local release builds set `POCKET_KEYSTORE` to the keystore path and
provide `POCKET_KEYSTORE_PASSWORD` via the process environment. Run
`./StopwatchOverlay.Android/build.ps1 -Release`. The output is
`StopwatchOverlay.Android/out/PocketTasks-release.apk`.

## Contributing

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/my-feature`)
3. Commit your changes
4. Push to your branch and open a Pull Request

## License

[MIT](LICENSE)
