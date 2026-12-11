# Measures IslandX's start time, memory, idle CPU and size, and fails when one is over its budget
# (budget.json). CI runs it on every pull request, so a change that makes IslandX slower or heavier
# is caught before it's merged. Run it locally too:
#
#   dotnet build IslandX.sln -c Release
#   powershell -ExecutionPolicy Bypass -File tools\perf\perf-check.ps1
#
# IslandX runs from a fresh, empty data folder (ISLANDX_DATA_DIR), so your own settings, notes and
# history are never read or changed. Only one IslandX can run at a time: if one is running, the
# script closes it first and starts it again at the end.
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\..\IslandX.App\bin\Release\net10.0-windows10.0.22621.0\IslandX.exe'),
    [string]$Budget = (Join-Path $PSScriptRoot 'budget.json'),
    [int]$SettleSeconds = 10,
    [int]$IdleSeconds = 30
)
$ErrorActionPreference = 'Stop'

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PerfWin {
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    /// <summary>Whether the process shows a visible top-level window (the island).</summary>
    public static bool HasVisibleWindow(int processId) {
        bool found = false;
        EnumWindows((h, _) => {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid == processId && IsWindowVisible(h)) { found = true; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@

$Exe = (Resolve-Path $Exe).Path
$limits = Get-Content $Budget -Raw | ConvertFrom-Json
$dataDir = Join-Path ([IO.Path]::GetTempPath()) "islandx-perf-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $dataDir | Out-Null

# Only one IslandX runs at a time: close a running one, and start it again at the end.
$installed = Get-Process IslandX -ErrorAction SilentlyContinue | Select-Object -First 1
$restart = $null
if ($installed) {
    # The installed app starts through Windows (with its package identity), a folder copy by its path.
    $package = Get-AppxPackage IslandX -ErrorAction SilentlyContinue | Where-Object { $installed.Path -like "$($_.InstallLocation)\*" }
    $restart = if ($package) { "shell:AppsFolder\$($package.PackageFamilyName)!IslandX" } else { $installed.Path }
    Write-Host "Closing the running IslandX; it starts again at the end."
    & $installed.Path --exit
    if (-not $installed.WaitForExit(15000)) { throw 'The running IslandX did not close.' }
}

$cursor = New-Object PerfWin+POINT
[void][PerfWin]::GetCursorPos([ref]$cursor)
$proc = $null
$results = [ordered]@{}
try {
    # Away from the top edge, so hovering doesn't open the island while it's measured.
    [void][PerfWin]::SetCursorPos(200, 600)
    $env:ISLANDX_DATA_DIR = $dataDir

    # Launches IslandX and waits for the island's window; returns the process and the time it took.
    function Start-Island {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $started = Start-Process $Exe -PassThru
        while (-not [PerfWin]::HasVisibleWindow($started.Id)) {
            if ($started.HasExited) { throw "IslandX exited during start (code $($started.ExitCode))." }
            if ($clock.Elapsed.TotalSeconds -gt 60) { throw 'IslandX showed no window within 60 seconds.' }
            Start-Sleep -Milliseconds 10
        }
        $started, [int]$clock.Elapsed.TotalMilliseconds
    }

    # A first run creates the settings files and warms the disk cache; the next one is what users get each day.
    $proc, $null = Start-Island
    Start-Sleep 3
    & $Exe --exit
    if (-not $proc.WaitForExit(15000)) { throw 'IslandX did not exit within 15 seconds of --exit.' }

    # 1. Start: from launch until the island's window is on screen.
    $proc, $results.StartMs = Start-Island

    # 2. Idle CPU: after start-up work settles, nothing should run until something happens.
    Start-Sleep $SettleSeconds
    $proc.Refresh()
    $cpuBefore = $proc.TotalProcessorTime.TotalMilliseconds
    Start-Sleep $IdleSeconds
    $proc.Refresh()
    $results.IdleCpuMsPerMinute = [int](($proc.TotalProcessorTime.TotalMilliseconds - $cpuBefore) * 60 / $IdleSeconds)

    # 3. Memory, after idling.
    $results.PrivateMB = [int]($proc.PrivateMemorySize64 / 1MB)
    $results.WorkingSetMB = [int]($proc.WorkingSet64 / 1MB)
    $results.Threads = $proc.Threads.Count

    # 4. Exit: --exit must close it promptly.
    $clock = [Diagnostics.Stopwatch]::StartNew()
    & $Exe --exit
    if (-not $proc.WaitForExit(15000)) { throw 'IslandX did not exit within 15 seconds of --exit.' }
    $results.ExitMs = [int]$clock.Elapsed.TotalMilliseconds

    # 5. Size of the build output's files (the .NET runtime isn't in them): catches a heavy new dependency.
    $results.AppFilesMB = [Math]::Round((Get-ChildItem (Split-Path $Exe) -File | Measure-Object Length -Sum).Sum / 1MB, 1)
}
finally {
    Remove-Item Env:ISLANDX_DATA_DIR -ErrorAction SilentlyContinue
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
    [void][PerfWin]::SetCursorPos($cursor.X, $cursor.Y)
    $log = Join-Path $dataDir 'islandx-app.log'
    $logLines = if (Test-Path $log) { @(Get-Content $log) } else { @() }
    Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
    if ($restart) { Start-Process $restart }
}

# Compare with the budget and report.
$names = @{
    StartMs = 'Start (launch to island on screen)'; IdleCpuMsPerMinute = 'CPU while idle, per minute'
    PrivateMB = 'Memory (private)'; WorkingSetMB = 'Memory (working set)'; Threads = 'Threads'
    ExitMs = 'Exit after --exit'; AppFilesMB = 'App files (without .NET)'
}
$units = @{ StartMs = 'ms'; IdleCpuMsPerMinute = 'ms'; PrivateMB = 'MB'; WorkingSetMB = 'MB'; Threads = ''; ExitMs = 'ms'; AppFilesMB = 'MB' }
$over = @()
$rows = foreach ($key in $results.Keys) {
    $limit = $limits.$key
    $ok = $null -eq $limit -or $results[$key] -le $limit
    if (-not $ok) { $over += $names[$key] }
    "| $($names[$key]) | $($results[$key]) $($units[$key]) | $(if ($null -ne $limit) { "$limit $($units[$key])" } else { '-' }) | $(if ($ok) { 'OK' } else { '**Over**' }) |"
}
$table = @('| Measure | Result | Budget | |', '|---|---|---|---|') + $rows
$table | Write-Host
if ($logLines.Count -gt 0) { Write-Host "IslandX log:"; $logLines | ForEach-Object { Write-Host "  $_" } }
if ($env:GITHUB_STEP_SUMMARY) {
    @('## IslandX performance', '') + $table | Add-Content $env:GITHUB_STEP_SUMMARY
}
if ($over.Count -gt 0) {
    Write-Host "Over budget: $($over -join ', '). Find what made it slower or heavier, or raise the budget in tools/perf/budget.json if the cost is worth it (say why in the pull request)."
    exit 1
}
