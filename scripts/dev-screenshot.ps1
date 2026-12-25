param([string]$Out = (Join-Path $env:TEMP 'quick-awake-window.png'))
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Runtime.InteropServices;
public static class QuickAwakeShot2 {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  public static IntPtr FindForm(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid) { var c = new StringBuilder(128); GetClassName(h, c, 128); if (c.ToString().Contains("WindowsForms") && c.ToString().Contains("Window.8")) { found = h; return false; } }
      return true;
    }, IntPtr.Zero);
    return found;
  }
  public static string Capture(uint pid, string path) {
    SetProcessDpiAwarenessContext(new IntPtr(-4));
    IntPtr h = FindForm(pid); if (h == IntPtr.Zero) return "no window";
    if (!IsWindowVisible(h)) { PostMessage(h, 0x0312, (IntPtr)1, IntPtr.Zero); System.Threading.Thread.Sleep(600); }
    RECT r; if (!GetWindowRect(h, out r)) return "no rect";
    int w = r.R - r.L, hh = r.B - r.T; if (w <= 0 || hh <= 0) return "bad rect";
    using (var bmp = new Bitmap(w, hh)) using (var g = Graphics.FromImage(bmp)) {
      IntPtr dc = g.GetHdc(); bool ok = PrintWindow(h, dc, 2); g.ReleaseHdc(dc);
      bmp.Save(path, ImageFormat.Png);
      return "visible=" + IsWindowVisible(h) + " ok=" + ok + " size=" + w + "x" + hh + " path=" + path;
    }
  }
}
'@
$hp = (Get-Process -Name QuickAwakeHelper -ErrorAction SilentlyContinue | Select-Object -First 1).Id
[QuickAwakeShot2]::Capture([uint32]$hp, $Out)
