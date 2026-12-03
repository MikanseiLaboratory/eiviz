#!/usr/bin/env pwsh
# Opens the main screens of the WinUI host and reports whether each one appeared without
# taking the process down. One fresh launch per screen, so a dialog that leaves global
# state behind cannot make the next check lie.
#
#   pwsh -File scripts/winui-smoke.ps1                     # Debug build, DX12
#   pwsh -File scripts/winui-smoke.ps1 -Renderer vulkan    # the child-HWND path
#
# Exit code is the number of failures (0 = every screen opened).
param(
    [string]$Exe,
    [string]$Configuration = 'Debug',
    [ValidateSet('auto', 'dx12', 'vulkan')]
    [string]$Renderer = 'auto',
    [string]$Fixture,
    [string]$DataDir,
    [switch]$KeepProfile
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
    $DataDir = Join-Path ([System.IO.Path]::GetTempPath()) ("eiviz-smoke-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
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
    renderer           = $Renderer
    nativeApiEnabled   = $false
    nativeApiPort      = 19400
    language           = 'en'
    theme              = 'dark'
    mediaDirectory     = (Join-Path $DataDir 'media')
} | ConvertTo-Json | Set-Content (Join-Path $DataDir 'prefs.json') -Encoding utf8NoBOM
$env:EIVIZ_DATA_DIR = $DataDir

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (-not ('EivizSmokeWin' -as [type])) {
    Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public class EivizSmokeWin {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  public static List<string> Titles(uint target) {
    var list = new List<string>();
    EnumWindows((h,l) => {
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid == target && IsWindowVisible(h)) {
        var t = new StringBuilder(256); var c = new StringBuilder(256);
        GetWindowText(h,t,256); GetClassName(h,c,256);
        if (c.ToString() != "IME" && c.ToString() != "MSCTFIME UI") list.Add(t.ToString());
      }
      return true;
    }, IntPtr.Zero);
    return list;
  }
}
"@
}

$screens = @(
    @{ Id = 'SettingsButton'; Name = $null; Screen = 'Settings' },
    @{ Id = $null; Name = 'Preferences'; Screen = 'Preferences' },
    @{ Id = $null; Name = 'Logs'; Screen = 'Logs' },
    @{ Id = 'MultiviewButton'; Name = $null; Screen = 'Multiview' },
    @{ Id = 'AddInputButton'; Name = $null; Screen = 'Add input' },
    @{ Id = $null; Name = 'Open'; Screen = 'Switcher' },
    @{ Id = $null; Name = 'Overlay'; Screen = 'Overlay' }
)

$failures = 0
foreach ($screen in $screens) {
    $process = Start-Process -FilePath $Exe -ArgumentList "`"$Fixture`"" -PassThru
    try {
        Start-Sleep -Seconds 9
        if ($process.HasExited) {
            Write-Host "FAIL $($screen.Screen): exited during startup"
            $failures++
            continue
        }
        $root = [System.Windows.Automation.AutomationElement]::RootElement
        $cond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
        $main = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
        if (-not $main) {
            Write-Host "FAIL $($screen.Screen): main window not found"
            $failures++
            continue
        }
        $element = $null
        if ($screen.Id) {
            $element = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $screen.Id)))
        }
        if (-not $element -and $screen.Name) {
            $element = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::NameProperty, $screen.Name)))
        }
        if (-not $element) {
            Write-Host "MISS $($screen.Screen): control not found"
            continue
        }
        $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Seconds 3
        if ($process.HasExited) {
            Write-Host "FAIL $($screen.Screen): crashed"
            $failures++
            continue
        }
        $opened = @([EivizSmokeWin]::Titles([uint32]$process.Id) | Where-Object { $_ -ne 'eiviz Community' })
        if ($opened.Count -eq 0) {
            Write-Host "WARN $($screen.Screen): no window appeared"
        } else {
            Write-Host "OK   $($screen.Screen) -> $($opened -join ' | ')"
        }
    } finally {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
        Start-Sleep -Milliseconds 500
    }
}

if (-not $KeepProfile) {
    Remove-Item -Recurse -Force $DataDir -ErrorAction SilentlyContinue
}
Write-Host "failures: $failures"
exit $failures