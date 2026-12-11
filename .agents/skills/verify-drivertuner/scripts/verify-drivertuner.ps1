<#
.SYNOPSIS
    Verification harness for DriverTuner (CLI + elevated WPF UI Automation).
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/verify-drivertuner/scripts/verify-drivertuner.ps1 launch -RunId run1
    powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/verify-drivertuner/scripts/verify-drivertuner.ps1 doctor -RunId run1
    powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/verify-drivertuner/scripts/verify-drivertuner.ps1 cli -RunId run1 -Artifact scan -- scan
    powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/verify-drivertuner/scripts/verify-drivertuner.ps1 cleanup -RunId run1
#>
$ErrorActionPreference = 'Stop'

$Action = ''
$RunId = 'default'
$Artifact = ''
$Name = ''
$ControlType = ''
$Configuration = 'Debug'
$PassThruArgs = New-Object System.Collections.Generic.List[string]

$i = 0
while ($i -lt $args.Count) {
    $tok = [string]$args[$i]
    if ($tok -eq '--') {
        for ($j = $i + 1; $j -lt $args.Count; $j++) {
            $PassThruArgs.Add([string]$args[$j])
        }
        break
    }
    if ([string]::IsNullOrEmpty($Action) -and -not $tok.StartsWith('-')) {
        $Action = $tok
        $i++
        continue
    }
    switch ($tok.ToLowerInvariant()) {
        '-runid'         { $RunId = [string]$args[++$i] }
        '-artifact'      { $Artifact = [string]$args[++$i] }
        '-name'          { $Name = [string]$args[++$i] }
        '-controltype'   { $ControlType = [string]$args[++$i] }
        '-configuration' { $Configuration = [string]$args[++$i] }
        default          { $PassThruArgs.Add($tok) }
    }
    $i++
}

$validActions = @('launch', 'doctor', 'cli', 'ui-launch', 'ui-snapshot', 'ui-click', 'ui-screenshot', 'cleanup')
if ($validActions -notcontains $Action) {
    throw "Unknown or missing action '$Action'. Valid actions: $($validActions -join ', ')"
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$RunRoot = Join-Path $env:TEMP "drivertuner-verify-$RunId"
$ScratchDir = Join-Path $RunRoot 'scratch'
$EvidenceDir = Join-Path $RunRoot 'evidence'
$PidFile = Join-Path $ScratchDir 'ui.pid'
$CliExe = Join-Path $RepoRoot "src\DriverTuner.Cli\bin\$Configuration\net10.0-windows\DriverTuner.Cli.exe"
$AppExe = Join-Path $RepoRoot "src\DriverTuner.App\bin\$Configuration\net10.0-windows\DriverTuner.exe"

function Resolve-DotnetSdk {
    $candidates = @()
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    $localDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (Test-Path $localDotnet) { $candidates += $localDotnet }

    foreach ($exe in ($candidates | Select-Object -Unique)) {
        $sdks = & $exe --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and ($sdks -match '^10\.')) {
            return $exe
        }
    }
    return $null
}

function Test-IsElevated {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Ensure-RunDirs {
    New-Item -ItemType Directory -Path $ScratchDir -Force | Out-Null
    New-Item -ItemType Directory -Path $EvidenceDir -Force | Out-Null
}

function Get-TrackedUiProcess {
    if (-not (Test-Path $PidFile)) { return $null }
    $pidText = (Get-Content $PidFile -Raw).Trim()
    if ($pidText -notmatch '^\d+$') { return $null }
    return Get-Process -Id ([int]$pidText) -ErrorAction SilentlyContinue
}

function Load-UiaAssemblies {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    Add-Type -AssemblyName System.Drawing
}

function Get-TrackedWindowElement {
    Load-UiaAssemblies
    $proc = Get-TrackedUiProcess
    if ($null -eq $proc) {
        throw "No tracked DriverTuner UI process for RunId '$RunId'. Run ui-launch first (from an elevated shell)."
    }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    $win = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $cond)
    if ($null -eq $win) {
        throw "Tracked DriverTuner PID $($proc.Id) has no visible top-level window."
    }
    return $win
}

function Invoke-Launch {
    Ensure-RunDirs
    $dotnet = Resolve-DotnetSdk
    if (-not $dotnet) {
        throw "No .NET 10 SDK found on PATH or at $env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe."
    }

    Write-Host "[launch] Using SDK: $dotnet"
    & $dotnet build (Join-Path $RepoRoot 'DriverTuner.sln') -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }

    if (-not (Test-Path $CliExe)) { throw "CLI binary missing after build: $CliExe" }
    if (-not (Test-Path $AppExe)) { throw "WPF binary missing after build: $AppExe" }

    [PSCustomObject]@{
        RunId       = $RunId
        DotnetSdk   = $dotnet
        CliExe      = $CliExe
        AppExe      = $AppExe
        ScratchDir  = $ScratchDir
        EvidenceDir = $EvidenceDir
        IsElevated  = Test-IsElevated
    } | Format-List
}

function Invoke-Doctor {
    $dotnet = Resolve-DotnetSdk
    $isAdmin = Test-IsElevated
    $cliExists = Test-Path $CliExe
    $appExists = Test-Path $AppExe
    $oemAmd = Test-Path (Join-Path $RepoRoot 'OEM\AMD')
    $oemNv = Test-Path (Join-Path $RepoRoot 'OEM\NVDIA')
    $retailFiles = @(Get-ChildItem (Join-Path $RepoRoot 'Retail') -Filter '*.exe' -ErrorAction SilentlyContinue)
    $trackedProc = Get-TrackedUiProcess

    $scanOk = $false
    $gpuCount = 0
    if ($cliExists) {
        $scanOut = & $CliExe scan 2>&1
        if ($LASTEXITCODE -eq 0) {
            $scanOk = $true
            $gpuCount = @($scanOut | Where-Object { $_ -match '^\[0\d{3}\]' }).Count
        }
    }

    $report = [ordered]@{
        RunId            = $RunId
        ReadyForCli      = ($cliExists -and $scanOk)
        ReadyForWpfUia   = ($appExists -and $isAdmin)
        IsElevated       = $isAdmin
        Dotnet10Sdk      = if ($dotnet) { $dotnet } else { 'MISSING' }
        CliBinary        = if ($cliExists) { $CliExe } else { 'MISSING (run launch)' }
        AppBinary        = if ($appExists) { $AppExe } else { 'MISSING (run launch)' }
        LiveScanOk       = $scanOk
        DetectedGpuCount = $gpuCount
        FixturesOemAmd   = $oemAmd
        FixturesOemNv    = $oemNv
        FixturesRetail   = $retailFiles.Count
        TrackedUiPid     = if ($trackedProc) { $trackedProc.Id } else { 'none' }
        ScratchDir       = $ScratchDir
        EvidenceDir      = $EvidenceDir
    }
    $report | Format-Table -AutoSize

    if (-not $report.ReadyForCli) {
        Write-Error "Doctor failed: CLI binary is missing or live hardware scan failed."
        exit 1
    }
    if (-not $isAdmin) {
        Write-Host "[doctor] Note: shell is not elevated. CLI verification is ready; WPF UIA driving requires an elevated Administrator shell (app.manifest sets requireAdministrator)."
    }
}

function Invoke-CliDrive {
    Ensure-RunDirs
    if (-not (Test-Path $CliExe)) {
        throw "CLI binary not found at $CliExe. Run 'launch' first."
    }

    $cliArgs = @()
    if ($PassThruArgs) {
        $cliArgs = @($PassThruArgs | Where-Object { $_ -ne '--' })
    }
    if ($cliArgs.Count -eq 0) {
        throw "Provide CLI arguments after '--', e.g.: cli -RunId $RunId -Artifact scan -- scan"
    }

    $artifactName = if ([string]::IsNullOrWhiteSpace($Artifact)) { $cliArgs[0] } else { $Artifact }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $CliExe
    $psi.WorkingDirectory = $RepoRoot
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $quotedArgs = $cliArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }
    $psi.Arguments = ($quotedArgs -join ' ')

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()
    $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()
    $stdout = $stdoutTask.GetAwaiter().GetResult()
    $stderr = $stderrTask.GetAwaiter().GetResult()
    $exitCode = $proc.ExitCode
    $proc.Dispose()

    $transcriptPath = Join-Path $EvidenceDir "$artifactName.txt"
    $metaPath = Join-Path $EvidenceDir "$artifactName.meta.json"

    $transcript = @(
        "=== COMMAND ==="
        "$CliExe $($psi.Arguments)"
        "=== EXIT CODE ==="
        "$exitCode"
        "=== STDOUT ==="
        $stdout.TrimEnd()
        "=== STDERR ==="
        $stderr.TrimEnd()
    ) -join [Environment]::NewLine

    Set-Content -Path $transcriptPath -Value $transcript -Encoding UTF8
    [ordered]@{
        runId          = $RunId
        artifact       = $artifactName
        timestampUtc   = (Get-Date).ToUniversalTime().ToString('o')
        command        = "$CliExe $($psi.Arguments)"
        exitCode       = $exitCode
        transcriptPath = $transcriptPath
    } | ConvertTo-Json | Set-Content -Path $metaPath -Encoding UTF8

    if (-not [string]::IsNullOrEmpty($stdout)) { Write-Output $stdout }
    if (-not [string]::IsNullOrEmpty($stderr)) { [Console]::Error.WriteLine($stderr.TrimEnd()) }
    Write-Host "[evidence] Saved CLI proof to $transcriptPath (exit=$exitCode)"
    exit $exitCode
}

function Invoke-UiLaunch {
    Ensure-RunDirs
    if (-not (Test-IsElevated)) {
        throw "Refusing to launch DriverTuner.exe from a non-elevated shell: app.manifest requires requireAdministrator (UAC + UIPI block unattended UI automation). Re-run from an elevated Administrator PowerShell."
    }
    if (-not (Test-Path $AppExe)) {
        throw "WPF binary not found at $AppExe. Run 'launch' first."
    }
    $existing = Get-Process -Name 'DriverTuner' -ErrorAction SilentlyContinue
    if ($existing) {
        throw "Refusing to double-drive: DriverTuner.exe is already running (PID(s): $(($existing.Id) -join ', ')). Close the user session first."
    }

    $proc = Start-Process -FilePath $AppExe -WorkingDirectory $RepoRoot -PassThru
    Set-Content -Path $PidFile -Value $proc.Id -Encoding ASCII

    Load-UiaAssemblies
    $deadline = (Get-Date).AddSeconds(15)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        $cond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
        $win = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $cond)
        if ($null -ne $win) {
            $homeCond = New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'Home')
            if ($null -ne $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $homeCond)) {
                $ready = $true
                break
            }
        }
    }

    if (-not $ready) {
        throw "DriverTuner UI (PID $($proc.Id)) did not expose its 'Home' ready state within 15s."
    }
    Write-Host "[ui-launch] DriverTuner ready (PID $($proc.Id)), tracked in $PidFile"
}

function Invoke-UiSnapshot {
    Ensure-RunDirs
    $win = Get-TrackedWindowElement
    $artifactName = if ([string]::IsNullOrWhiteSpace($Artifact)) { 'ui-tree' } else { $Artifact }
    $outPath = Join-Path $EvidenceDir "$artifactName.uia.txt"

    $lines = New-Object System.Collections.Generic.List[string]
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($el in $all) {
        $n = $el.Current.Name
        if ([string]::IsNullOrWhiteSpace($n)) { continue }
        $ct = $el.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
        $aid = $el.Current.AutomationId
        $help = $el.Current.HelpText
        $en = $el.Current.IsEnabled
        $lines.Add("[$ct] Name=`"$n`" Id=`"$aid`" Enabled=$en Help=`"$help`"")
    }
    Set-Content -Path $outPath -Value $lines -Encoding UTF8
    Write-Host "[evidence] Saved UIA snapshot ($($lines.Count) named elements) to $outPath"
}

function Invoke-UiClick {
    if ([string]::IsNullOrWhiteSpace($Name)) {
        throw "Specify -Name '<AutomationProperties.Name>' to click."
    }
    $win = Get-TrackedWindowElement
    $nameCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $cond = $nameCond
    if (-not [string]::IsNullOrWhiteSpace($ControlType)) {
        $ctField = [System.Windows.Automation.ControlType]::$ControlType
        $ctCond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ctField)
        $cond = New-Object System.Windows.Automation.AndCondition($nameCond, $ctCond)
    }

    $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($null -eq $el) {
        throw "Could not find UIA element Name='$Name' ControlType='$ControlType' in DriverTuner."
    }

    $pat = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
        $pat.Invoke()
    } elseif ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) {
        $pat.Select()
    } elseif ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
        $pat.Toggle()
    } else {
        throw "Element '$Name' does not support Invoke, SelectionItem, or Toggle pattern."
    }
    Write-Host "[ui-click] Activated '$Name'"
}

function Invoke-UiScreenshot {
    Ensure-RunDirs
    $win = Get-TrackedWindowElement
    $artifactName = if ([string]::IsNullOrWhiteSpace($Artifact)) { 'ui-screen' } else { $Artifact }
    $outPath = Join-Path $EvidenceDir "$artifactName.png"

    $rect = $win.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap([int]$rect.Width, [int]$rect.Height)
    $gfx = [System.Drawing.Graphics]::FromImage($bmp)
    $gfx.CopyFromScreen([int]$rect.Left, [int]$rect.Top, 0, 0, $bmp.Size)
    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $gfx.Dispose()
    $bmp.Dispose()
    Write-Host "[evidence] Saved WPF screenshot to $outPath"
}

function Invoke-Cleanup {
    $proc = Get-TrackedUiProcess
    if ($null -ne $proc) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        Write-Host "[cleanup] Stopped tracked DriverTuner PID $($proc.Id)"
    }
    if (Test-Path $ScratchDir) {
        Remove-Item -Path $ScratchDir -Recurse -Force
        Write-Host "[cleanup] Removed scratch directory $ScratchDir"
    }
    if (Test-Path $EvidenceDir) {
        $count = @(Get-ChildItem -Path $EvidenceDir -File -ErrorAction SilentlyContinue).Count
        Write-Host "[cleanup] Preserved evidence directory $EvidenceDir ($count file(s))"
    }
}

switch ($Action) {
    'launch'        { Invoke-Launch }
    'doctor'        { Invoke-Doctor }
    'cli'           { Invoke-CliDrive }
    'ui-launch'     { Invoke-UiLaunch }
    'ui-snapshot'   { Invoke-UiSnapshot }
    'ui-click'      { Invoke-UiClick }
    'ui-screenshot' { Invoke-UiScreenshot }
    'cleanup'       { Invoke-Cleanup }
}
