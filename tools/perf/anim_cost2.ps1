# CPU used by IslandX for 6 dashboard open/close cycles by hotkey, Settings closed, mouse away.
. (Join-Path $PSScriptRoot "shot.ps1")
Add-Type -AssemblyName System.Windows.Forms, UIAutomationClient, UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$w = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "IslandX Settings")))
if ($w) { $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
[System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(400, 700); Start-Sleep 3
$p = Get-Process IslandX; $c0 = $p.TotalProcessorTime.TotalMilliseconds
for ($i = 0; $i -lt 6; $i++) { [Shot]::Hotkey(); Start-Sleep -Milliseconds 1200; [Shot]::Hotkey(); Start-Sleep -Milliseconds 1200 }
$p.Refresh(); "{0:0}" -f ($p.TotalProcessorTime.TotalMilliseconds - $c0)
