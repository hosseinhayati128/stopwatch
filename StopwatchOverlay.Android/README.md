# Pocket Tasks

This standalone Android companion uses framework views and app-private preferences.
No network access, third-party runtime, desktop sync, boot receiver, or periodic polling.
The Android service runs only while the floating bubble or panel is open.
Tasks stay on this device. Uninstalling or clearing storage removes them.

In the floating list, tap a clipped task or subtask to expand the text
inside its row. Scroll the list to read it, tap again to collapse, or
long-press to edit. Short titles open the editor directly. In the main app,
clipped titles open a scrollable reader with Edit and Close controls.

## Resize the floating list

Drag the bottom-right corner of Add todo to change width and height.
Tap anywhere on the button to add a task. Press and hold the corner, then
release to restore the Compact or standard preset. If the list is at
the edge, drag its title away from the edge first to make room. The size
is shared across profiles and saved locally when the drag ends.

## Local profiles in 0.6

Open **Profile** on the main screen. Existing tasks belong to **Personal**.
Choose **New** for a separate list or **Rename** to keep the current ID and
change its label. Each list has independent tasks, manual order, sorting and
completed visibility. Tap the floating profile name to switch lists.
Drag the header to move the window and tap the logo or minimize button to fold it. Themes,
size and transparency are shared. Finish edits before changing profiles.
Only empty, non-original local profiles can be removed.

These are separate lists on the same device, not separate security identities.
Google Drive sign-in and live transfer are not active in the standard APK.

## Drive profile preview

The standard APK built by `build.ps1` remains offline. The optional preview
uses Google Play services only for account authorization. It requests
`drive.appdata`. Confirm the first sync on each device to enable automatic updates.

1. In Windows Settings → Obsidian / Markdown, sign in with Google. Choose
   **Create on Drive** for each new list. The Windows OAuth client file belongs
   in `%LOCALAPPDATA%\PocketTasks\OAuth\windows.json`, outside the repository.
   Use **Load profiles** to reconnect and **Disconnect** to forget local access.
2. In the preview, choose the local Android profile first, then tap **Drive**,
   choose the same Google account, select the corresponding Drive profile and
   tap **Preview**. On Windows use **Preview sync**. Check the task and removal
   counts before choosing **Sync now**. If you paired with a manual-only Android
   build, sync once more to register the account and file for silent updates.
   A linked folder or local list stays bound to its account and profile ID.
3. To build on Windows with JDK 17, Android SDK 36 and Gradle 8.14.3, run
   `./prepare-drive.ps1` from this directory, then
   `gradle -p drive assembleRelease`. Sign the optimized unsigned APK in
   `drive/build/outputs/apk/release` with the registered certificate for that
   installation. The preview adds Internet access.

Edits trigger a sync after two quiet seconds. Each running device also checks
Drive every five minutes by default. In Windows Settings → Obsidian / Markdown
or Android ⚙ → Auto-sync, choose 30 seconds, 1, 5 or 15 minutes, or Off.
Off leaves manual sync available. Android checks the active list while the
main screen or floating bubble is open. It adds no always-running service.
If Google requires consent again, open Drive to reconnect. Offline edits
stay local and retry on the next check.

Each profile uses one private appDataFolder file. Its name is the label.
Private appProperties contain kind=pocket-profile-v1 and profileId (UUID).
The first merge keeps tasks with distinct IDs, including identical titles.
Later merges compare each record with the last shared snapshot. Conflicting
edits stop the sync. Make both versions match and retry. A stale Drive version
requires a fresh preview. Windows keeps a local backup before importing edits.
Only task bodies, completion, priorities, subtasks, Today flags and sorting
travel to Drive. Desktop-only inline notes and due dates stay on Windows.


## Priorities, sorting and subtasks in 0.5

- Tap a number to choose priority 1 (highest) through 10. Existing tasks start
  at 3. Completed tasks stay below open tasks in both modes.
- **Sort** opens Priority, Manual and Show completed. The choice is shared by
  the app, the overlay and both tabs. Switching modes retains your manual order.
- Tap the triangle at the right of a task to expand it. In Manual, the arrows
  swap it with a visible neighbour in the same completion group. Moving in Today
  preserves hidden tasks' positions.
- Choose **+ Subtask** to add a step. Check it independently or tap its text
  to edit or delete it. The parent shows a completed count and stays open until
  you check it yourself. Deleting a parent deletes its steps after confirmation.

Plain tasks keep the 0.4 format. Priorities and subtasks are stored with their
parent on demand. Older apps cannot read these extended records correctly.
Only the expanded group contributes child rows to the recycled list.

## Themes

Open **Theme** in the main app for Nika Classic, Nika Pixel Voyage or the
original Pocket Dark. Classic is the default. The selection applies to the app,
floating panel and bubble. An active editor keeps its appearance until closed.
The gear still controls compact size and transparency independently.

The Windows build uses pack-nika.ps1 to prepare small Android resources from
the sibling StopwatchOverlay.Desktop/Assets directory. Keep both project
directories together when building. The Nika themes share the desktop skull,
header chart and Navigator Parchment. Both have underlined All and Today tabs.
Hiding completed items does not delete them.

The bundled fonts are renamed subsets of the desktop Playfair Display ExtraBold
(heading and Add todo), Inter Regular and Inter ExtraBold (basic Latin).
Other glyphs use Android font fallback. The build includes the original OFL
notices in the APK. No Python installation is needed for routine builds.
To regenerate these font assets after a desktop font change, run
`python subset-fonts.py` with fonttools 4.69.1 installed.

## Build a test APK on Windows

From this directory, run the following in PowerShell with a JDK 17 on PATH,
Android platform 36, and SDK Build Tools 35.0.0.

~~~powershell
.\build.ps1 -Sdk C:\Android\Sdk
~~~

The script runs the Java task tests with assertions enabled and signs and verifies
out\PocketTasks.apk. Keep the generated local pocket-debug.keystore to update
the same installation. This is a debug key for local testing only.

For signed releases see [Independent releases](../DEVELOPERS.md#independent-releases).
Android rejects updates signed with a different key. Save your tasks before
switching from a test installation to a release APK. Uninstalling erases the lists.

## Test on a tablet

1. Transfer out\PocketTasks.apk by USB and open it on the tablet, or use the ADB
   commands below with one authorized device. If Android asks for permission to
   install from the file manager, turn that permission back off after installation.
2. Open Pocket Tasks. Add one task under All and one under Today. Tap a title to
   edit it or change Today. Check a task to complete it. Reopen the app and check
   that both tasks persisted. Today uses the device's local calendar date.
3. Choose compact size or 85% opacity under the gear. Tap **Float over other apps**.
   Select Pocket Tasks in Android settings, allow display over other apps, then go
   back. Notifications provide a shortcut to stop floating.
4. Drag the checkmark over another app. Tap to open, drag the heading to move,
   and tap the profile name to switch lists or minus to minimize. Test typing, cancel, save, rotation,
   and switching apps. Verify taps outside the panel reach the other app.
5. Tap a title and choose Delete, then Confirm. Tap × to stop floating.
   Check the foreground service has stopped. Repeat on Android 6 for legacy windows.

## Device measurements

~~~powershell
$adb = 'C:\Android\Sdk\platform-tools\adb.exe'
& $adb devices -l
& $adb install -r .\out\PocketTasks.apk
& $adb shell am start -W -n app.stopwatch.pocket/.MainActivity
& $adb shell dumpsys meminfo app.stopwatch.pocket
& $adb shell dumpsys activity services app.stopwatch.pocket
~~~

Record cold launch TotalTime after installation. Compare total PSS after 30 seconds
in each state (main list, bubble, expanded, closed) with the same tasks. A cached
process may remain after the service closes. Check installed size under Android's
app storage settings. APK bytes alone don't measure installed size or RAM.

### Galaxy Tab S6 Lite (SM-P615), Android 13

Median TOTAL PSS in MiB from three samples per state, roughly two seconds apart.
Cold start, float over Home, expand compact list, open Add task, verify keyboard,
cancel, minimize, then sample again after settling. Both versions used 85% opacity.

| State | 0.1 | 0.2 after upgrade | 0.2 fresh process |
|---|---:|---:|---:|
| Initial bubble | 47.3 | 21.7 | 22.8 |
| Expanded | 48.9 | 23.1 | 23.8 |
| Minimized after editor | 49.8 | 23.7 | 24.2 |
| Settled bubble | 49.2 | 21.6 | 24.0 |

Version 0.2 disables hardware acceleration. Retest memory and scrolling with
large lists before changing the rendering mode. These are short device runs.
