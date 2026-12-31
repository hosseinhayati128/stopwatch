# Pocket Tasks Drive checks

For account setup, first pairing and automatic updates see the
[Android and Windows sync instructions](../StopwatchOverlay.Android/README.md#drive-profile-preview).
The checker below uses the production task encoder without connecting to Drive.

## Local checks

With .NET 10, JDK 17 and the Android tools in the Android README, run from
the repository root in PowerShell. Substitute the exact task file to check.

~~~powershell
.\StopwatchOverlay.Android\build.ps1
$stage = (Get-ChildItem StopwatchOverlay.Android\out -Directory -Filter 'stage-*' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
dotnet run --project tools/PocketSyncChecks -- 'C:\path\to\Notes\Todos.md' "$stage;$stage\classes"
~~~

The checker reads only the selected tasks and sibling organization metadata.
It sends encoded task values over a local process pipe to a Java test and
prints counts. The path must point to a file, not its parent. In desktop
settings the vault path is the parent of the configured Notes subfolder.
Selecting the Notes folder directly also works.

For an isolated Android storage check, build with `-ProfileTests` and install
`out/ProfileChecks.apk` on a test device. Run
`adb shell am instrument -w app.stopwatch.pocket.checks/app.stopwatch.pocket.ProfileInstrument`.
The package uses synthetic data and a separate application ID. Uninstall just
`app.stopwatch.pocket.checks` after the test.
