$ErrorActionPreference = 'Stop'
$publishScript = Join-Path $PSScriptRoot '../publish.ps1'
$legacyExe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../dist/desktop-windows/StopwatchOverlay.Desktop.exe'))
$fixture = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('Stopwatch-PublisherTests-' + [Guid]::NewGuid().ToString('N')))

function Join-Path {
    param($Path, $ChildPath)
    if ($ChildPath -eq 'Programs\StopwatchOverlay') { return $global:stopwatchPublishTest.InstallDirectory }
    Microsoft.PowerShell.Management\Join-Path $Path $ChildPath
}

function Get-ItemProperty {
    [PSCustomObject]@{ StopwatchOverlay = $global:stopwatchPublishTest.StartupCommand }
}

function Set-ItemProperty {
    param($LiteralPath, $Name, $Value, $Type)
    if ($LiteralPath -ne 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -or $Name -ne 'StopwatchOverlay') {
        throw 'Unexpected startup registry target.'
    }
    $global:stopwatchPublishTest.RegisteredCommand = $Value
    $global:stopwatchPublishTest.StartupCommand = $Value
}

function Get-Process {
    $state = $global:stopwatchPublishTest
    $path = if ($state.Case.PreviousBuild) { $state.InstalledExe } else { $state.LegacyExe }
    $process = [PSCustomObject]@{ Id = 17; ProcessName = 'StopwatchOverlay.Desktop'; Path = $path; HasExited = $false }
    $process | Add-Member -MemberType ScriptMethod -Name CloseMainWindow -Value { return $false }
    $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { return $true }
    $process
}

function Stop-Process { $global:stopwatchPublishTest.Events.Add('close') }

function Get-CimInstance {
    if ($global:stopwatchPublishTest.Case.HostedConflict) { [PSCustomObject]@{ ProcessId = 43 } }
}

function dotnet {
    $state = $global:stopwatchPublishTest
    $state.Events.Add('build')
    $outputDirectory = $args[[Array]::IndexOf($args, '-o') + 1]
    $candidate = Join-Path $outputDirectory 'StopwatchOverlay.Desktop.exe'
    if ('--artifacts-path' -notin $args) { throw 'MSBuild outputs must be staged.' }
    if ($candidate -ne $state.LegacyExe -and $state.Case.ProducesExe) {
        [IO.File]::WriteAllText($candidate, 'candidate build')
    }
    $global:LASTEXITCODE = $state.Case.ExitCode
}

function Start-Process {
    param($FilePath, $WorkingDirectory, $WindowStyle, [switch]$PassThru)
    $state = $global:stopwatchPublishTest
    $state.Events.Add('launch')
    $content = if ($FilePath -eq $state.InstalledExe) { [IO.File]::ReadAllText($FilePath) }
    $process = [PSCustomObject]@{
        Id = 32
        HasExited = $state.Case.FailsLaunch -and $content -eq 'candidate build'
    }
    $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { return $this.HasExited }
    $process | Add-Member -MemberType ScriptMethod -Name WaitForInputIdle -Value { return -not $this.HasExited }
    if ($PassThru) { $process }
}

try {
    $index = 0
    foreach ($testCase in @(
        @{ Name = 'enabled startup follows the installed build'; Enabled = $true; ExitCode = 0; ProducesExe = $true },
        @{ Name = 'disabled startup stays disabled'; Enabled = $false; ExitCode = 0; ProducesExe = $true },
        @{ Name = 'update keeps the installed startup path and backs up the previous build'; Enabled = $true; StartupMatchesInstall = $true; ExitCode = 0; ProducesExe = $true; PreviousBuild = $true },
        @{ Name = 'failed build keeps the old process and install'; Enabled = $true; ExitCode = 1; PreviousBuild = $true },
        @{ Name = 'missing executable keeps the old process and install'; Enabled = $true; ExitCode = 0; PreviousBuild = $true },
        @{ Name = 'hosted instance keeps the old process and install'; Enabled = $true; ExitCode = 0; ProducesExe = $true; PreviousBuild = $true; HostedConflict = $true },
        @{ Name = 'failed launch restores and restarts the old install'; Enabled = $true; ExitCode = 0; ProducesExe = $true; PreviousBuild = $true; FailsLaunch = $true }
    )) {
        $index++
        $caseDirectory = Join-Path $fixture.FullName "case-$index"
        New-Item -ItemType Directory -Path $caseDirectory | Out-Null
        $installedExe = Join-Path $caseDirectory 'StopwatchOverlay.Desktop.exe'
        if ($testCase.PreviousBuild) { [IO.File]::WriteAllText($installedExe, 'previous build') }
        $state = @{
            Case = $testCase
            InstallDirectory = $caseDirectory
            InstalledExe = $installedExe
            LegacyExe = $legacyExe
            StartupCommand = if ($testCase.StartupMatchesInstall) { '"' + $installedExe + '"' }
                elseif ($testCase.Enabled) { '"' + $legacyExe + '"' }
            RegisteredCommand = $null
            Events = [System.Collections.Generic.List[string]]::new()
        }
        $global:stopwatchPublishTest = $state
        $failure = $null
        try { & $publishScript } catch { $failure = $_ }
        $failed = $null -ne $failure

        $buildFailed = $testCase.ExitCode -ne 0 -or -not $testCase.ProducesExe
        if ($failed -ne ($buildFailed -or $testCase.FailsLaunch -or $testCase.HostedConflict)) {
            throw "Unexpected publish result for $($testCase.Name). $($failure.Exception.Message)"
        }
        $expectedEvents = if ($buildFailed -or $testCase.HostedConflict) { 'build' }
            elseif ($testCase.FailsLaunch) { 'build,close,launch,launch' }
            else { 'build,close,launch' }
        if (($state.Events -join ',') -ne $expectedEvents) {
            throw "Incorrect build, stop, and launch order for $($testCase.Name). Got $($state.Events -join ','). $($failure.Exception.Message)"
        }
        $expectedCommand = if ($testCase.Enabled -and -not $testCase.StartupMatchesInstall -and -not $failed) { '"' + $installedExe + '"' }
        if ($state.RegisteredCommand -ne $expectedCommand) { throw "Incorrect startup command: $($testCase.Name)" }
        $expectedBuild = if ($failed) { 'previous build' } else { 'candidate build' }
        if ([IO.File]::ReadAllText($installedExe) -ne $expectedBuild) {
            throw "Incorrect installed build: $($testCase.Name)"
        }
        if ($testCase.PreviousBuild -and -not $failed -and
            [IO.File]::ReadAllText((Join-Path $caseDirectory 'StopwatchOverlay.Desktop.previous')) -ne 'previous build') {
            throw "Incorrect rollback build: $($testCase.Name)"
        }
        Write-Host "PASS $($testCase.Name)"
    }
} finally {
    Remove-Variable -Name stopwatchPublishTest -Scope Global -ErrorAction SilentlyContinue
    $fixturePath = Get-Item -LiteralPath $fixture.FullName
    if ($fixturePath.FullName -eq $fixture.FullName -and
        $fixturePath.Parent.FullName -eq $fixture.Parent.FullName -and
        -not ($fixturePath.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $fixturePath.FullName -Recurse -Force
    }
}
