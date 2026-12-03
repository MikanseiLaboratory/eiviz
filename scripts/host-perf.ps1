#!/usr/bin/env pwsh
# Samples host CPU and memory while more preview surfaces are attached. The mixer's
# render time is the same binary the WPF host used, so this measures what the host itself
# costs: the UI thread, the compositor and the extra swapchains.
#
#   pwsh -File scripts/host-perf.ps1                        # 2 / 4 / 5 surfaces, 20 s each
#   pwsh -File scripts/host-perf.ps1 -Renderer vulkan
#
# Writes a CSV (default: perf-host.csv next to the working directory) and prints the rows.
param(
    [string]$Exe,
    [string]$Configuration = 'Debug',
    [ValidateSet('auto', 'dx12', 'vulkan')]
    [string]$Renderer = 'auto',
    [string]$Fixture,
    [int]$Seconds = 20,
    [string]$OutputCsv = 'perf-host.csv',
    [string]$DataDir
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

if (-not $Exe) {
    $Exe = Join-Path $repo "hosts\win32\bin\$Configuration\net10.0-windows10.0.26100.0\win-x64\Eiviz.Host.exe"
}
if (-not (Test-Path $Exe)) {
    Write-Error "Host executable not found: $Exe (build first: dotnet build hosts\win32\Eiviz.Host.csproj)"
}
if (-not $Fixture) {
    $Fixture = Join-Path $repo 'hosts\headless\tests\fixtures\bars.eivz'
}
if (-not $DataDir) {
    $DataDir = Join-Path ([System.IO.Path]::GetTempPath()) ("eiviz-perf-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
}
New-Item -ItemType Directory -Force $DataDir | Out-Null
if ($Fixture -and (Test-Path $Fixture)) {
    # The host saves into the session it opened, so use a copy: a smoke/perf run must not
    # rewrite the session fixture that is checked in.
    $fixtureCopy = Join-Path $DataDir 'session.eivz'
    Copy-Item $Fixture $fixtureCopy -Force
    $Fixture = $fixtureCopy
}
@{
    renderer         = $Renderer
    nativeApiEnabled = $false
    language         = 'en'
    theme            = 'dark'
    mediaDirectory   = (Join-Path $DataDir 'media')
} | ConvertTo-Json | Set-Content (Join-Path $DataDir 'prefs.json') -Encoding utf8NoBOM
$env:EIVIZ_DATA_DIR = $DataDir

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Measure-Scenario([System.Diagnostics.Process]$Process, [string]$Name, [int]$Surfaces) {
    $start = Get-Process -Id $Process.Id
    $cpuStart = $start.TotalProcessorTime
    $wall = [System.Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds $Seconds
    $wall.Stop()
    $end = Get-Process -Id $Process.Id
    $cpu = ($end.TotalProcessorTime - $cpuStart).TotalMilliseconds
    $oneCore = [math]::Round($cpu / $wall.Elapsed.TotalMilliseconds * 100, 1)
    $machine = [math]::Round($oneCore / [Environment]::ProcessorCount, 1)
    [pscustomobject]@{
        scenario   = $Name
        surfaces   = $Surfaces
        renderer   = $Renderer
        seconds    = [math]::Round($wall.Elapsed.TotalSeconds, 1)
        cpuOneCore = $oneCore
        cpuMachine = $machine
        workingSetMB = [math]::Round($end.WorkingSet64 / 1MB, 1)
        privateMB    = [math]::Round($end.PrivateMemorySize64 / 1MB, 1)
    }
}

function Invoke-MainControl($Main, [string]$AutomationId, [string]$Name) {
    $element = $null
    if ($AutomationId) {
        $element = $Main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)))
    }
    if (-not $element -and $Name) {
        $element = $Main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)))
    }
    if (-not $element) { return $false }
    try {
        $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    } catch {
        return $false
    }
}

$process = Start-Process -FilePath $Exe -ArgumentList "`"$Fixture`"" -PassThru
$rows = @()
try {
    Start-Sleep -Seconds 10
    if ($process.HasExited) { throw 'host exited during startup' }
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $main = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
    if (-not $main) { throw 'main window not found' }

    $rows += Measure-Scenario $process 'preview+program' 2

    if (Invoke-MainControl $main 'MultiviewButton' $null) {
        Start-Sleep -Seconds 6
        $rows += Measure-Scenario $process 'preview+program+multiview' 3
    }

    if (Invoke-MainControl $main $null 'Open') {
        Start-Sleep -Seconds 8
        $rows += Measure-Scenario $process 'plus switcher (2 more)' 5
    }
} finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
}

$rows | Format-Table -AutoSize | Out-String | Write-Host
$rows | Export-Csv -Path $OutputCsv -NoTypeInformation -Encoding utf8
Write-Host "csv: $OutputCsv"
Remove-Item -Recurse -Force $DataDir -ErrorAction SilentlyContinue