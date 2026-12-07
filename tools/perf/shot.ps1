$src = @'
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class Shot {
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d,int x,int y,int w,int h,IntPtr s,int sx,int sy,int op);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int dx, int dy, int data, IntPtr extra);
  public static void Save(string path, int x, int y, int w, int h) {
    using (var bmp = new Bitmap(w, h)) { using (var g = Graphics.FromImage(bmp)) {
    IntPtr dc = g.GetHdc(); IntPtr sdc = GetDC(IntPtr.Zero);
    BitBlt(dc, 0, 0, w, h, sdc, x, y, 0x40CC0020); ReleaseDC(IntPtr.Zero, sdc); g.ReleaseHdc(dc); }
    bmp.Save(path); }
  }
  public static void Hotkey() { keybd_event(0x11,0,0,IntPtr.Zero); keybd_event(0x12,0,0,IntPtr.Zero); keybd_event(0x49,0,0,IntPtr.Zero);
    keybd_event(0x49,0,2,IntPtr.Zero); keybd_event(0x12,0,2,IntPtr.Zero); keybd_event(0x11,0,2,IntPtr.Zero); }
  public static void Wheel(int d) { mouse_event(0x0800, 0, 0, d, IntPtr.Zero); }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing -ErrorAction Stop
$out = Join-Path $env:TEMP "islandx-shots"; New-Item -ItemType Directory -Force $out | Out-Null
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Invoke-Island([string]$name) {
  $pid2 = (Get-Process IslandX).Id
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid2)
  $wins = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
  foreach ($w in $wins) {
    $nc = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $el = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $nc)
    if ($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true }
  }
  return $false
}
