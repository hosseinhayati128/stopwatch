$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $gen='drive/generated'
    New-Item -ItemType Directory -Force "$gen/res","$gen/assets" | Out-Null
    if (!(Test-Path "$gen/res/drawable-nodpi/skull.png")) { & ./pack-nika.ps1 "$gen/res" }
    Copy-Item ../StopwatchOverlay.Desktop/Assets/Fonts/Nika/OFL-Inter.txt, ../StopwatchOverlay.Desktop/Assets/Fonts/Nika/OFL-PlayfairDisplay.txt "$gen/assets" -Force
    $manifest=(Get-Content AndroidManifest.xml -Raw).Replace('package="app.stopwatch.pocket"','').Replace('<application ', '<uses-permission android:name="android.permission.INTERNET"/><uses-permission android:name="android.permission.ACCESS_NETWORK_STATE"/><application android:name=".AutoDrive" ').Replace('</application>', '<activity android:name=".DriveActivity" android:exported="false"/></application>')
    [IO.File]::WriteAllText((Join-Path $PWD "$gen/AndroidManifest.xml"),$manifest)
} finally { Pop-Location }
