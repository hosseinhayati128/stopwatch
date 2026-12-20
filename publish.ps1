$ErrorActionPreference = 'Stop'

$projectFile = Join-Path $PSScriptRoot 'StopwatchOverlay.Desktop/StopwatchOverlay.Desktop.csproj'
$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
$installDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\StopwatchOverlay'
$installExe = Join-Path $installDir 'StopwatchOverlay.Desktop.exe'
$nextExe = Join-Path $installDir 'StopwatchOverlay.Desktop.next'
$previousExe = Join-Path $installDir 'StopwatchOverlay.Desktop.previous'
$startupKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Get-StopwatchStartupCommand {
    try {
        (Get-ItemProperty -LiteralPath $startupKey -ErrorAction Stop).StopwatchOverlay
    } catch [System.Management.Automation.ItemNotFoundException] {
        return $null
    }
}

Get-Command dotnet -ErrorAction Stop | Out-Null
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
$publishLock = [IO.File]::Open((Join-Path $installDir '.publish.lock'), 'OpenOrCreate', 'Write', 'None')
$stage = $null

try {
    $tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
    $stage = New-Item -ItemType Directory -Path (Join-Path $tempRoot ('StopwatchOverlay-publish-' + [Guid]::NewGuid().ToString('N')))
    $candidate = Join-Path $stage.FullName 'StopwatchOverlay.Desktop.exe'
    Write-Host 'Publishing Stopwatch Overlay Desktop (win-x64)...' -ForegroundColor Cyan
    dotnet publish $projectFile -c Release -r win-x64 --self-contained false -m:1 `
        --artifacts-path (Join-Path $stage.FullName 'build') `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $stage.FullName
    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw "Publish did not produce $candidate."
    }
    Copy-Item -LiteralPath $candidate -Destination $nextExe -Force

    $hadInstallation = Test-Path -LiteralPath $installExe -PathType Leaf
    $lastRunningExe = $null
    $newProcess = $null
    $installedCandidate = $false
    try {
        $running = @(Get-Process -Name StopwatchOverlay, StopwatchOverlay.Desktop -ErrorAction SilentlyContinue)
        $externalInstance = $running | Where-Object {
            -not $_.Path -or ($_.Path -ne $installExe -and
                -not $_.Path.StartsWith($projectRoot, [StringComparison]::OrdinalIgnoreCase))
        } | Select-Object -First 1
        $hostedInstance = Get-CimInstance -ClassName Win32_Process `
            -Filter "Name = 'dotnet.exe' AND (CommandLine LIKE '%StopwatchOverlay.Desktop.dll%' OR CommandLine LIKE '%StopwatchOverlay.dll%')" |
            Select-Object -First 1
        if ($externalInstance -or $hostedInstance) {
            throw 'A Stopwatch process outside the managed installation or checkout is running.'
        }

        foreach ($appProcess in $running) {
            $processPath = $appProcess.Path
            Write-Host "Closing $($appProcess.ProcessName) (PID $($appProcess.Id))..." -ForegroundColor Yellow
            if (-not ($appProcess.CloseMainWindow() -and $appProcess.WaitForExit(3000)) -and -not $appProcess.HasExited) {
                Stop-Process -InputObject $appProcess -Force -ErrorAction Stop
                if (-not $appProcess.WaitForExit(5000)) {
                    throw "Stopwatch process $($appProcess.Id) did not exit."
                }
            }
            $lastRunningExe = $processPath
        }

        if ($hadInstallation) {
            [IO.File]::Replace($nextExe, $installExe, $previousExe)
        } else {
            Move-Item -LiteralPath $nextExe -Destination $installExe
        }
        $installedCandidate = $true
        $newProcess = Start-Process -FilePath $installExe -WorkingDirectory $installDir -WindowStyle Normal -PassThru
        if (-not $newProcess.WaitForInputIdle(30000) -or $newProcess.HasExited) {
            throw 'The installed app did not finish starting.'
        }
    } catch {
        if ($newProcess -and -not $newProcess.HasExited) {
            Stop-Process -InputObject $newProcess -Force -ErrorAction Stop
            if (-not $newProcess.WaitForExit(5000)) { throw 'The replacement did not exit for rollback.' }
        }
        if ($installedCandidate) {
            if ($hadInstallation) {
                [IO.File]::Replace($previousExe, $installExe, $nextExe)
            } else {
                Remove-Item -LiteralPath $installExe
            }
        } elseif ($hadInstallation -and -not (Test-Path -LiteralPath $installExe -PathType Leaf) -and
            (Test-Path -LiteralPath $previousExe -PathType Leaf)) {
            Move-Item -LiteralPath $previousExe -Destination $installExe
        }
        if ($lastRunningExe -and (Test-Path -LiteralPath $lastRunningExe -PathType Leaf)) {
            Start-Process -FilePath $lastRunningExe -WorkingDirectory (Split-Path -Parent $lastRunningExe) -WindowStyle Normal
        }
        throw
    }

    # Preserve the current startup choice and migrate an enabled entry.
    $startupCommand = Get-StopwatchStartupCommand
    $installedCommand = '"' + $installExe + '"'
    if ($null -ne $startupCommand -and $startupCommand -ne $installedCommand) {
        Set-ItemProperty -LiteralPath $startupKey -Name 'StopwatchOverlay' -Value $installedCommand -Type String
        if ((Get-StopwatchStartupCommand) -ne $installedCommand) {
            throw 'Windows startup did not retain the installed executable path.'
        }
    }

    Write-Host "Installed and started $installExe (PID $($newProcess.Id))." -ForegroundColor Green
} finally {
    try {
        if (Test-Path -LiteralPath $nextExe -PathType Leaf) { Remove-Item -LiteralPath $nextExe }
        if ($stage) {
            $stagePath = Get-Item -LiteralPath $stage.FullName -ErrorAction SilentlyContinue
            if ($stagePath -and $stagePath.FullName -eq $stage.FullName -and $stagePath.Parent.FullName -eq $tempRoot -and
                -not ($stagePath.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                Remove-Item -LiteralPath $stagePath.FullName -Recurse -Force
            }
        }
    } finally {
        $publishLock.Dispose()
    }
}
