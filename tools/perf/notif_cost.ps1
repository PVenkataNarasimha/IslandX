# CPU used by IslandX while 5 test notifications slide in and out (small-island animations).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
Start-Process ("shell:AppsFolder" + [char]92 + "IslandX_fqzd5k541yzg0!IslandX"); Start-Sleep 5
$w = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "IslandX Settings")))
function Find($n) { $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $n))) }
$li = Find "Notifications"; while ($li -and $li.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) { $li = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($li) }
$li.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
$send = (Find "Send a test notification").GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState("Minimized"); Start-Sleep 3
$p = Get-Process IslandX; $c0 = $p.TotalProcessorTime.TotalMilliseconds
for ($i = 0; $i -lt 5; $i++) { $send.Invoke(); Start-Sleep 9 }
$p.Refresh(); "{0}: CPU for 5 notifications: {1:0} ms" -f (Get-AppxPackage IslandX).Version, ($p.TotalProcessorTime.TotalMilliseconds - $c0)
