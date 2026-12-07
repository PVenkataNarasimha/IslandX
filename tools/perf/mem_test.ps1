# Fresh-start memory, then after 3 Settings open/close cycles (installed IslandX).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$aumid = "shell:AppsFolder" + [char]92 + "IslandX_fqzd5k541yzg0!IslandX"
$exe = (Get-Process IslandX -ErrorAction SilentlyContinue).Path
if ($exe) { & $exe --exit; Start-Sleep 3 }
Start-Process $aumid; Start-Sleep 30
$p = Get-Process IslandX
$fresh = "{0:0} MB private, {1} threads" -f ($p.PrivateMemorySize64/1MB), $p.Threads.Count
$root = [System.Windows.Automation.AutomationElement]::RootElement
for ($i = 0; $i -lt 3; $i++) {
  Start-Process $aumid; Start-Sleep 5
  $w = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "IslandX Settings")))
  $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 3 }
Start-Sleep 10; $p.Refresh()
"{0}: fresh {1}; after 3 Settings cycles {2:0} MB private, {3} threads" -f (Get-AppxPackage IslandX).Version, $fresh, ($p.PrivateMemorySize64/1MB), $p.Threads.Count
