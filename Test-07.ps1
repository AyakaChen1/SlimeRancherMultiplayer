param(
    [ValidateSet('single', 'pair', 'all')]
    [string]$Mode = 'all',
    [string[]]$ProbeArgs = @(),
    [int]$Port = 41070,
    [switch]$Build,
    [string]$GamePath = (Join-Path $PSScriptRoot '..\playtest\game'),
    [string]$OutputPath = (Join-Path $PSScriptRoot 'dist\team07'),
    [string]$ExpectedOriginalSha256 = 'FC1882CA80836391159FC94C6A17F3D78A5B609BED5734313D6A4EE8834198B3',
    [int]$TimeoutSeconds = 115,
    [int]$GuestDelaySeconds = 6,
    [string[]]$RequiredLogPatterns = @()
)

$ErrorActionPreference = 'Stop'

function Get-FileSha256Upper {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

function Expand-ProbeArgs {
    param([string[]]$RawArgs)
    $expanded = New-Object System.Collections.Generic.List[string]
    foreach ($item in $RawArgs) {
        if ([string]::IsNullOrWhiteSpace($item)) { continue }
        foreach ($token in ($item.Trim() -split '\s+')) {
            if (-not [string]::IsNullOrWhiteSpace($token)) {
                $expanded.Add($token)
            }
        }
    }
    return $expanded.ToArray()
}

function Format-ProcessArg {
    param([Parameter(Mandatory = $true)][string]$Value)
    if ($Value -match '[\s"]') {
        return '"' + ($Value -replace '"', '\"') + '"'
    }
    return $Value
}

function Start-IsolatedGame {
    param(
        [Parameter(Mandatory = $true)][string]$ExePath,
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][ValidateSet('host', 'guest')][string]$Role,
        [Parameter(Mandatory = $true)][int]$PairPort,
        [Parameter(Mandatory = $true)][string]$RunDir,
        [string[]]$ExtraProbeArgs = @()
    )

    $profileDir = Join-Path $RunDir "$Label-profile"
    $logFile = Join-Path $RunDir "$Label.log"
    New-Item -ItemType Directory -Path $profileDir -Force | Out-Null

    $absProfile = [System.IO.Path]::GetFullPath($profileDir)
    $absLog = [System.IO.Path]::GetFullPath($logFile)

    $argList = New-Object System.Collections.Generic.List[string]
    $argList.Add('-batchmode')
    $argList.Add('-nographics')
    $argList.Add('-srmp-profile')
    $argList.Add((Format-ProcessArg $absProfile))
    $argList.Add('-srmp-smoke-lobbies')
    $argList.Add('-srmp-smoke-world')
    foreach ($arg in $ExtraProbeArgs) {
        $argList.Add((Format-ProcessArg $arg))
    }
    $argList.Add('-srmp-pair')
    $argList.Add($Role)
    $argList.Add($PairPort.ToString())
    $argList.Add('-logFile')
    $argList.Add((Format-ProcessArg $absLog))

    Write-Host "[$Label] Starting ($Role, port $PairPort): $absLog"
    $proc = Start-Process -FilePath $ExePath -ArgumentList ($argList -join ' ') -WindowStyle Hidden -WorkingDirectory $WorkingDirectory -PassThru
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)

    return [PSCustomObject]@{
        Label      = $Label
        Role       = $Role
        Process    = $proc
        ProfileDir = $absProfile
        LogFile    = $absLog
        Deadline   = $deadline
        TimedOut   = $false
        ExitCode   = $null
    }
}

function Wait-GameGroup {
    param(
        [Parameter(Mandatory = $true)][array]$Entries,
        [Parameter(Mandatory = $true)][System.Collections.Generic.List[object]]$TrackedProcesses
    )

    foreach ($e in $Entries) {
        $TrackedProcesses.Add($e.Process)
    }

    while ($true) {
        $remaining = 0
        $now = Get-Date
        foreach ($e in $Entries) {
            if ($e.Process.HasExited) {
                if ($null -eq $e.ExitCode) {
                    $e.ExitCode = $e.Process.ExitCode
                }
                continue
            }
            if ($now -ge $e.Deadline) {
                Write-Warning "[$($e.Label)] Timed out after ${TimeoutSeconds}s; terminating PID $($e.Process.Id)."
                $e.TimedOut = $true
                try {
                    Stop-Process -Id $e.Process.Id -Force -ErrorAction SilentlyContinue
                    $e.Process.WaitForExit(5000) | Out-Null
                } catch {
                    Write-Warning "[$($e.Label)] Failed to stop PID $($e.Process.Id): $_"
                }
                if ($e.Process.HasExited) {
                    $e.ExitCode = $e.Process.ExitCode
                }
                continue
            }
            $remaining++
        }
        if ($remaining -eq 0) { break }
        Start-Sleep -Milliseconds 500
    }
}

function Analyze-GameLog {
    param([Parameter(Mandatory = $true)]$Entry)

    $exists = Test-Path -LiteralPath $Entry.LogFile -PathType Leaf
    $passFound = $false
    $failCount = 0
    $nullRefCount = 0
    $missingMethodCount = 0
    $exceptionCount = 0
    $steamInitIgnored = 0
    $sampleIssues = New-Object System.Collections.Generic.List[string]

    if ($exists) {
        $lines = Get-Content -LiteralPath $Entry.LogFile -Encoding UTF8 -ErrorAction SilentlyContinue
        foreach ($line in $lines) {
            if ($line -match 'SRMP SMOKE\]? PASS') {
                $passFound = $true
            }
            $isExpectedSteamInit = ($line -match 'SteamAPI_Init failed')
            if ($isExpectedSteamInit) {
                if ($line -match 'Exception|FAIL') { $steamInitIgnored++ }
                continue
            }
            $matched = $false
            if ($line -match '\bFAIL\b') {
                $failCount++
                $matched = $true
            }
            if ($line -match 'NullReferenceException') {
                $nullRefCount++
                $matched = $true
            }
            if ($line -match 'MissingMethodException') {
                $missingMethodCount++
                $matched = $true
            }
            if ($line -match 'Exception') {
                $exceptionCount++
                $matched = $true
            }
            if ($matched -and $sampleIssues.Count -lt 10) {
                $sampleIssues.Add($line.Trim())
            }
        }
    }

    $missingPatterns = New-Object System.Collections.Generic.List[string]
    if ($exists -and $RequiredLogPatterns.Count -gt 0 -and ($Entry.Role -eq 'host' -or $Mode -eq 'single')) {
        $fullText = $lines -join "`n"
        foreach ($pat in $RequiredLogPatterns) {
            if ([string]::IsNullOrWhiteSpace($pat)) { continue }
            if ($fullText -notmatch [regex]::Escape($pat)) {
                $missingPatterns.Add($pat)
            }
        }
    }

    $ok = $exists -and (-not $Entry.TimedOut) -and $passFound -and
          ($failCount -eq 0) -and ($nullRefCount -eq 0) -and
          ($missingMethodCount -eq 0) -and ($exceptionCount -eq 0) -and
          ($missingPatterns.Count -eq 0)

    return [PSCustomObject]@{
        Label              = $Entry.Label
        LogFile            = $Entry.LogFile
        LogExists          = $exists
        TimedOut           = $Entry.TimedOut
        ExitCode           = $Entry.ExitCode
        SmokePass          = $passFound
        FailCount          = $failCount
        NullRefCount       = $nullRefCount
        MissingMethodCount = $missingMethodCount
        ExceptionCount     = $exceptionCount
        SteamInitIgnored   = $steamInitIgnored
        MissingPatterns    = $missingPatterns.ToArray()
        SampleIssues       = $sampleIssues.ToArray()
        Passed             = $ok
    }
}

$expectedHash = $ExpectedOriginalSha256.ToUpperInvariant()
$game = (Resolve-Path -LiteralPath $GamePath).Path
$gameExe = Join-Path $game 'SlimeRancher.exe'
$targetDll = Join-Path $game 'SRML\Mods\SlimeRancherMultiplayer\SlimeRancherMultiplayer.dll'
$team07Dll = Join-Path $OutputPath 'SlimeRancherMultiplayer\SlimeRancherMultiplayer.dll'
$buildScript = Join-Path $PSScriptRoot 'Build.ps1'

if (-not (Test-Path -LiteralPath $gameExe -PathType Leaf)) {
    throw "Game executable not found: $gameExe"
}
if (-not (Test-Path -LiteralPath $targetDll -PathType Leaf)) {
    throw "Original mod DLL not found: $targetDll"
}

$currentHash = Get-FileSha256Upper -Path $targetDll
if ($currentHash -ne $expectedHash) {
    throw "Refusing to run: original DLL SHA256 mismatch!`n  Expected: $expectedHash`n  Actual:   $currentHash`n  Path:     $targetDll"
}
Write-Host "Original DLL SHA256 verified: $currentHash"

if ($Build) {
    Write-Host "Building team07 test DLL..."
    & $buildScript -PairTest -GamePath $game -OutputPath $OutputPath
    if ($LASTEXITCODE -ne 0) {
        throw "Build.ps1 failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath $team07Dll -PathType Leaf)) {
    throw "team07 DLL not found: $team07Dll (run with -Build to compile it)."
}

$team07Hash = Get-FileSha256Upper -Path $team07Dll
Write-Host "Using team07 DLL ($team07Hash): $team07Dll"

$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$runRoot = Join-Path (Split-Path -Parent $game) "v07-$timestamp"
New-Item -ItemType Directory -Path $runRoot -Force | Out-Null

$backupDir = [System.IO.Path]::GetTempPath()
$backupDll = Join-Path $backupDir "srmp-orig-$timestamp.dll.bak"
$extraArgs = Expand-ProbeArgs -RawArgs $ProbeArgs

$allEntries = New-Object System.Collections.Generic.List[object]
$trackedProcesses = New-Object System.Collections.Generic.List[object]
$dllReplaced = $false
$restoreOk = $false

try {
    Copy-Item -LiteralPath $targetDll -Destination $backupDll -Force
    $backupHash = Get-FileSha256Upper -Path $backupDll
    if ($backupHash -ne $expectedHash) {
        throw "Backup DLL SHA256 mismatch: $backupHash"
    }
    Write-Host "Backed up original DLL to: $backupDll"

    Copy-Item -LiteralPath $team07Dll -Destination $targetDll -Force
    $dllReplaced = $true
    Write-Host "Replaced game DLL with team07 DLL."

    if ($Mode -eq 'single' -or $Mode -eq 'all') {
        $singleDir = Join-Path $runRoot 'single'
        New-Item -ItemType Directory -Path $singleDir -Force | Out-Null
        $singleHost = Start-IsolatedGame -ExePath $gameExe -WorkingDirectory $game -Label 'single-host' -Role 'host' -PairPort $Port -RunDir $singleDir -ExtraProbeArgs $extraArgs
        $trackedProcesses.Add($singleHost.Process)
        $allEntries.Add($singleHost)
        Wait-GameGroup -Entries @($singleHost) -TrackedProcesses $trackedProcesses
    }

    if ($Mode -eq 'pair' -or $Mode -eq 'all') {
        $pairDir = Join-Path $runRoot 'pair'
        New-Item -ItemType Directory -Path $pairDir -Force | Out-Null
        $pairPort = if ($Mode -eq 'all') { $Port + 1 } else { $Port }
        $pairHost = Start-IsolatedGame -ExePath $gameExe -WorkingDirectory $game -Label 'pair-host' -Role 'host' -PairPort $pairPort -RunDir $pairDir -ExtraProbeArgs $extraArgs
        $trackedProcesses.Add($pairHost.Process)
        Start-Sleep -Seconds $GuestDelaySeconds
        $pairGuest = Start-IsolatedGame -ExePath $gameExe -WorkingDirectory $game -Label 'pair-guest' -Role 'guest' -PairPort $pairPort -RunDir $pairDir -ExtraProbeArgs $extraArgs
        $allEntries.Add($pairHost)
        $allEntries.Add($pairGuest)
        Wait-GameGroup -Entries @($pairHost, $pairGuest) -TrackedProcesses $trackedProcesses
    }
}
finally {
    foreach ($proc in $trackedProcesses) {
        try {
            if ($null -ne $proc -and -not $proc.HasExited) {
                Write-Warning "Cleaning up lingering process PID $($proc.Id)."
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                $proc.WaitForExit(5000) | Out-Null
            }
        } catch {
            Write-Warning "Cleanup failed for PID: $_"
        }
    }

    if ($dllReplaced -or (Test-Path -LiteralPath $backupDll -PathType Leaf)) {
        if (Test-Path -LiteralPath $backupDll -PathType Leaf) {
            Copy-Item -LiteralPath $backupDll -Destination $targetDll -Force
        }
        $restoredHash = Get-FileSha256Upper -Path $targetDll
        if ($restoredHash -ne $expectedHash) {
            Write-Error "CRITICAL: Restored DLL SHA256 mismatch!`n  Expected: $expectedHash`n  Actual:   $restoredHash`n  Backup kept at: $backupDll"
            throw "CRITICAL: Failed to restore original DLL to expected SHA256."
        }
        $restoreOk = $true
        Write-Host "Restored original DLL and verified SHA256: $restoredHash"
        if (Test-Path -LiteralPath $backupDll -PathType Leaf) {
            Remove-Item -LiteralPath $backupDll -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host ""
Write-Host "=== Test-07 Log Summary ($runRoot) ==="
$allPassed = $restoreOk -and ($allEntries.Count -gt 0)
foreach ($entry in $allEntries) {
    $res = Analyze-GameLog -Entry $entry
    $status = if ($res.Passed) { 'PASS' } else { 'FAIL' }
    Write-Host ("[{0}] {1} | exit={2} timeout={3} smokePass={4} | FAIL={5} NullRef={6} MissingMethod={7} Exception={8} (ignored SteamAPI_Init={9})" -f `
        $status, $res.Label, $res.ExitCode, $res.TimedOut, $res.SmokePass, `
        $res.FailCount, $res.NullRefCount, $res.MissingMethodCount, $res.ExceptionCount, $res.SteamInitIgnored)
    Write-Host "       log: $($res.LogFile)"
    if ($res.MissingPatterns.Count -gt 0) {
        Write-Host "       missing required patterns: $($res.MissingPatterns -join '; ')"
    }
    foreach ($sample in $res.SampleIssues) {
        Write-Host "       issue: $sample"
    }
    if (-not $res.Passed) {
        $allPassed = $false
    }
}

if ($allPassed) {
    Write-Host "OVERALL: PASS"
    exit 0
}
Write-Host "OVERALL: FAIL"
exit 1\n