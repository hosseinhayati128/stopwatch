param([string]$Sdk = $env:ANDROID_HOME, [string]$BuildTools = "35.0.0",
    [switch]$ProfileTests, [switch]$Release)
$ErrorActionPreference = 'Stop'
if ($Release) {
    if ($ProfileTests) { throw 'Cannot release a test APK.' }
    if (!$env:POCKET_KEYSTORE -or !$env:POCKET_KEYSTORE_PASSWORD) {
        throw 'Release builds require POCKET_KEYSTORE and POCKET_KEYSTORE_PASSWORD.'
    }
    $key = (Resolve-Path -LiteralPath $env:POCKET_KEYSTORE).Path
    $signing = @('--ks', $key, '--ks-key-alias', 'pocket-release', '--ks-pass', 'env:POCKET_KEYSTORE_PASSWORD')
}
if (!$Sdk) { $Sdk = 'C:\Android\Sdk' }
$tools = Join-Path $Sdk "build-tools\$BuildTools"
$platform = Join-Path $Sdk 'platforms\android-36\android.jar'
function Invoke-BuildTool($exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe failed (exit $LASTEXITCODE)" }
}
Push-Location $PSScriptRoot
try {
    $work = "out\stage-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path "$work\classes" -Force | Out-Null
    Copy-Item res "$work\res" -Recurse
    Copy-Item assets "$work\assets" -Recurse
    Copy-Item ..\StopwatchOverlay.Desktop\Assets\Fonts\Nika\OFL-Inter.txt, ..\StopwatchOverlay.Desktop\Assets\Fonts\Nika\OFL-PlayfairDisplay.txt "$work\assets"
    & .\pack-nika.ps1 "$work\res"
    Invoke-BuildTool "$tools\aapt2.exe" @('compile','--dir',"$work\res",'-o',"$work\res.zip")
    $manifest = if ($ProfileTests) { 'test\AndroidManifest.xml' } else { 'AndroidManifest.xml' }
    Invoke-BuildTool "$tools\aapt2.exe" @('link','-I',$platform,'-A',"$work\assets",'--manifest',$manifest,'--custom-package','app.stopwatch.pocket','--java',$work,'-o',"$work\base.apk","$work\res.zip")
    $sources = (Get-ChildItem src -Filter '*.java').FullName
    if ($ProfileTests) { $sources += 'test\ProfileInstrument.java','drive\java\TelegramApi.java','drive\java\Telegram.java','drive\java\LocalSecret.java','drive\java\HabiticaSync.java','drive\java\HabiticaApi.java','drive\java\Habitica.java','drive\java\SyncQueue.java','drive\java\DriveSync.java' }
    Invoke-BuildTool javac (@('-encoding','UTF-8','--release','8','-classpath',$platform,'-d',"$work\classes","$work\app\stopwatch\pocket\R.java") + $sources)
    Invoke-BuildTool javac @('--release','8','-encoding','UTF-8','-cp',"$work\classes",'-d',$work,'test\TaskTest.java','test\ProfileCheck.java')
    Invoke-BuildTool java @('-ea','-cp',"$work;$work\classes",'app.stopwatch.pocket.TaskTest')
    Invoke-BuildTool java @('-ea','-cp',"$work;$work\classes",'app.stopwatch.pocket.ProfileCheck','local')
    Invoke-BuildTool jar @('cf',"$work\code.jar",'-C',"$work\classes",'.')
    Invoke-BuildTool java @('-Xmx256m','-cp',"$tools\lib\d8.jar",'com.android.tools.r8.D8','--release','--min-api','23','--lib',$platform,'--output',$work,"$work\code.jar")
    Invoke-BuildTool jar @('uf',"$work\base.apk",'-C',$work,'classes.dex')
    Invoke-BuildTool "$tools\zipalign.exe" @('4',"$work\base.apk","$work\aligned.apk")
    if (!$Release) {
        $key = 'pocket-debug.keystore'
        if (!(Test-Path $key)) {
            Invoke-BuildTool keytool @('-genkeypair','-keystore',$key,'-storepass','android','-keypass','android','-alias','androiddebugkey','-keyalg','RSA','-keysize','2048','-validity','10000','-dname','CN=Android Debug')
        }
        $signing = @('--ks', $key, '--ks-pass', 'pass:android')
    }
    $signer = "$tools\lib\apksigner.jar"
    Invoke-BuildTool java (@('-jar',$signer,'sign') + $signing + @('--out',"$work\PocketTasks.apk","$work\aligned.apk"))
    Invoke-BuildTool java @('-jar',$signer,'verify','--verbose',"$work\PocketTasks.apk")
    $output = if ($ProfileTests) { 'out\ProfileChecks.apk' } elseif ($Release) { 'out\PocketTasks-release.apk' } else { 'out\PocketTasks.apk' }
    Copy-Item "$work\PocketTasks.apk" $output -Force
    Get-Item $output | Select-Object FullName,Length
} finally {
    Pop-Location
}
