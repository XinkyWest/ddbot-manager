# NavProbe.ps1 -- 独立回归资产：侧栏导航单击切换验证（真实鼠标注入）。
# 复现用户场景"从其他窗口切回后单击 nav"：先把控制台切前台（主窗非前台），
# 再单击目标 nav；用"目标页独有控件 IsWindowVisible"判定切换成功。
# 用法：NavProbe.ps1（需要管理器实例已在运行、教程不在进行中）。
# 判据：单击【主页】→ 主页独有按钮「重启 DDBOT」可见；单击【版本更新】→「检查更新」可见。
# 前置：把本进程 ConsoleWindow 置前，使主窗处于非前台——验证 WM_MOUSEACTIVATE 首击直达修复。
$ErrorActionPreference = 'Continue'
$fail = 0
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class NP
{
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EP cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EP cb, IntPtr l);
    public delegate bool EP(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    public static string Text(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
    public static string Cls(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
    public static IntPtr MainHwnd()
    {
        string want = "DDBOT " + (char)0x7BA1 + (char)0x7406 + (char)0x5668 + " Beta";
        IntPtr f = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (IsWindowVisible(h) && Text(h) == want) { f = h; return false; }
            return true;
        }, IntPtr.Zero);
        return f;
    }
    public static IntPtr FindBtn(IntPtr root, string text)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(root, delegate(IntPtr h, IntPtr l)
        {
            if (!Cls(h).ToUpper().Contains("BUTTON")) return true;
            if (Text(h) == text) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static IntPtr ConsoleHwnd() { return GetConsoleWindow(); }
    public static void RealClick(IntPtr h)
    {
        RECT r; GetWindowRect(h, out r);
        int x = (r.L + r.R) / 2, y = (r.T + r.B) / 2;
        SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
        mouse_event(0x02, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(50);
        mouse_event(0x04, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(300);
    }
    public static bool Fg(IntPtr h) { return SetForegroundWindow(h); }
}
"@
$T_HOME = [string][char]0x4E3B + [string][char]0x9875
$T_NEW  = [string][char]0x7248 + [string][char]0x672C + [string][char]0x66F4 + [string][char]0x65B0
$T_CHK  = [string][char]0x68C0 + [string][char]0x67E5 + [string][char]0x66F4 + [string][char]0x65B0
$T_RDD  = [string][char]0x91CD + [string][char]0x542F + " DDBOT"
$main = [NP]::MainHwnd()
if ($main -eq [IntPtr]::Zero) { Write-Host "FAIL: main window not found"; exit 1 }
Write-Host ("main = " + $main)

function TestNav($title, $marker)
{
    # 复现用户场景：控制台置前 → 主窗非前台 → 单击 nav
    $cw = [NP]::ConsoleHwnd()
    if ($cw -ne [IntPtr]::Zero) { [void][NP]::Fg($cw); Start-Sleep -Milliseconds 400 }
    $btn = [NP]::FindBtn($main, $title)
    if ($btn -eq [IntPtr]::Zero) { Write-Host ("FAIL: nav button not found: " + $title); $script:fail++; return }
    $mk = [NP]::FindBtn($main, $marker)
    if ($mk -eq [IntPtr]::Zero) { Write-Host ("FAIL: marker not found: " + $marker); $script:fail++; return }
    $before = [NP]::IsWindowVisible($mk)
    [NP]::RealClick($btn)
    Start-Sleep -Milliseconds 1200
    $after = [NP]::IsWindowVisible($mk)
    if ($after -and -not $before) { Write-Host ("PASS: single click nav " + $title + " -> switched (" + $marker + " visible)") }
    elseif (-not $before -and -not $after) { Write-Host ("FAIL: single click nav " + $title + " did NOT switch (marker never visible)"); $script:fail++ }
    else { Write-Host ("WARN: nav " + $title + " (marker already visible before click)") }
}
TestNav $T_HOME $T_RDD     # → 主页：重启 DDBOT 变可见
TestNav $T_NEW  $T_CHK     # → 版本更新：检查更新变可见
TestNav $T_HOME $T_RDD     # 再切回主页（两次方向都验）
Write-Host ($(if ($fail -eq 0) { "NAV RESULT: ALL PASS" } else { "NAV RESULT: FAIL x$fail" }))
exit $fail
