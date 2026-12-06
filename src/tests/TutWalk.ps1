# TutWalk.ps1 -- 常驻回归资产：端到端新手教程实走（真实鼠标注入）：
#   dialogs via BM_CLICK (SendMessage), 检查更新/退出教程 via REAL mouse injection.
# Run1 = auto-start; run2 = manual restart. Verifies click registration, exit button,
# and mask drawing in both runs (dim ratio vs mask-off reference).
# 用法（前置必须做，否则 run1 不自动起教程）：
#   1) 关掉正在运行的管理器实例
#   2) 把 ini 的 Onboarded= 置空（跑完一次后它会被写成 1）
#   3) 启动 exe，然后跑本脚本
#   负对照：教程 N_Check 步骤点「主页」应被拦截（日志出现『主页』不可点击）
$ErrorActionPreference = 'Continue'
Write-Host ("`n===== TUTORIAL WALK v2 START " + (Get-Date -Format 'HH:mm:ss') + " =====")

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class W
{
    public const string T_MAIN = "DDBOT \u7BA1\u7406\u5668 Beta";
    public const string T_DLG  = "\u65B0\u624B\u6559\u7A0B";
    public const string T_YES  = "\u662F";
    public const string T_NO   = "\u5426";
    public const string T_CHK  = "\u68C0\u67E5\u66F4\u65B0";
    public const string T_EXT  = "\u9000\u51FA\u6559\u7A0B";
    public const string T_NEW  = "\u7248\u672C\u66F4\u65B0";
    public const string T_TUT  = "\u65B0\u624B\u6559\u7A0B";   // nav 新手教程 button (same text as dialog title)
    public const string T_HOME = "\u4E3B\u9875";               // nav 主页 (negative control)
    public const string L_NEXT = "\u8FDB\u5165\u4E0B\u4E00\u6B65";
    public const string L_FAIL = "\u9A8C\u8BC1\u672A\u901A\u8FC7";
    public const string L_CHK  = "\u68C0\u67E5\u66F4\u65B0\uFF1A";
    public const string L_EXT  = "\u5DF2\u624B\u52A8\u9000\u51FA\u6559\u7A0B";
    public const string L_BLK  = "\u4E0D\u53EF\u70B9\u51FB";   // 不可点击 (blocked-log marker)

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc cb, IntPtr l);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);

    public static IntPtr FindTop(string title) { return FindWindow(null, title); }
    public static string Text(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
    public static string Cls(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
    static bool IsButton(IntPtr h) { return Cls(h).ToUpper().Contains("BUTTON"); }
    public static IntPtr FindBtn(IntPtr root, string text, bool contains)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(root, delegate(IntPtr h, IntPtr l)
        {
            if (!IsButton(h)) return true;
            string t = Text(h);
            bool hit = contains ? (t.IndexOf(text) >= 0) : (t == text);
            if (hit) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static int BtnCount(IntPtr root)
    {
        int n = 0;
        EnumChildWindows(root, delegate(IntPtr h, IntPtr l) { if (IsButton(h)) n++; return true; }, IntPtr.Zero);
        return n;
    }
    public static int[] Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return new int[] { r.L, r.T, r.R, r.B }; }
    public static void BMClick(IntPtr h) { SendMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); }   // BM_CLICK
    public static void RealClickCtl(IntPtr h)
    {
        int[] r = Rect(h);
        int x = (r[0] + r[2]) / 2, y = (r[1] + r[3]) / 2;
        SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
        mouse_event(0x02, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(60);
        mouse_event(0x04, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(200);
    }
    public static bool Fg(IntPtr h) { return SetForegroundWindow(h); }
    public static IntPtr DlgItem(IntPtr h, int id) { return GetDlgItem(h, id); }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public static IntPtr ConsoleHwnd() { return GetConsoleWindow(); }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    public static IntPtr GetFg() { return GetForegroundWindow(); }
    // 复用已有的 Rect(IntPtr)（int[]），不重复声明 GetWindowRect
    public static List<string> TopsOf(uint pid)
    {
        var L = new List<string>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            int[] r = Rect(h);
            L.Add("top hwnd=" + h + " rect=" + r[0] + "," + r[1] + "," + r[2] + "," + r[3] + " cls=" + Cls(h) + " title=" + Text(h));
            return true;
        }, IntPtr.Zero);
        return L;
    }
    public static IntPtr WFP(int x, int y) { POINT p; p.X = x; p.Y = y; return WindowFromPoint(p); }
    public static int LumAt(int x, int y)
    {
        IntPtr dc = GetDC(IntPtr.Zero); uint v = GetPixel(dc, x, y); ReleaseDC(IntPtr.Zero, dc);
        return (int)(((v & 0xFF) + ((v >> 8) & 0xFF) + ((v >> 16) & 0xFF)) / 3);
    }
}
"@

$beta = Split-Path -Parent $PSScriptRoot
$cands = @((Join-Path $beta 'manager.log'), (Join-Path (Split-Path -Parent $beta) 'manager.log'))
$LOG = ($cands | Where-Object { Test-Path $_ } | Sort-Object { (Get-Item $_).LastWriteTime } -Descending)[0]
Write-Host ("LOG = " + $LOG)
function ReadLog { return [System.IO.File]::ReadAllText($LOG, [System.Text.Encoding]::UTF8) }
function CountLog($needle) { $s = ReadLog; $c = 0; $i = 0; while (($i = $s.IndexOf($needle, $i)) -ge 0) { $c++; $i += $needle.Length }; return $c }
function WaitLogMore($needle, $before, $sec) { $t0 = Get-Date; while (((Get-Date) - $t0).TotalSeconds -lt $sec) { if ((CountLog $needle) -gt $before) { return $true }; Start-Sleep -m 700 }; return $false }
function WaitTop($title, $old, $sec) { $t0 = Get-Date; while (((Get-Date) - $t0).TotalSeconds -lt $sec) { $h = [W]::FindTop($title); if ($h -ne 0 -and $h -ne $old) { return $h }; Start-Sleep -m 300 }; return [IntPtr]::Zero }
function WaitMain { return [W]::FindTop([W]::T_MAIN) }
function WaitBtn($root, $text, $sec) { $t0 = Get-Date; while (((Get-Date) - $t0).TotalSeconds -lt $sec) { $h = [W]::FindBtn($root, $text, $false); if ($h -ne 0) { return $h }; Start-Sleep -m 400 }; return [IntPtr]::Zero }
function SleepS($s) { Start-Sleep -m ([int]($s * 1000)) }

$fail = 0
$main = WaitMain
if ($main -eq 0) { Write-Host "FAIL: main window not found"; exit 1 }
[W]::Fg($main) | Out-Null
SleepS 0.5
$mr = [W]::Rect($main)
$L = $mr[0]; $T = $mr[1]; $R = $mr[2]; $B = $mr[3]
$pts = @()
foreach ($yy in @(85, 110, 140, 260, 360, 450)) { foreach ($xx in @(178, 186, -30, -15)) { $pts += , @(($(if ($xx -lt 0) { $R + $xx } else { $L + $xx })), ($T + $yy)) } }
Write-Host ("main rect = " + $L + "," + $T + "," + $R + "," + $B + "  pts = " + $pts.Count)
function SamplePts { $v = @(); foreach ($p in $pts) { $v += [W]::LumAt($p[0], $p[1]) }; return $v }
function DiagShroud($tag) {
    $proc = Get-Process DDBOTManagerBeta -EA SilentlyContinue | Select-Object -First 1
    if ($proc) { foreach ($s in [W]::TopsOf([uint32]$proc.Id)) { Write-Host ("  [" + $tag + "] " + $s) } }
    $h0 = [W]::WFP($pts[0][0], $pts[0][1])
    $hn = "?"
    try { $c = [System.Windows.Forms.Control]::FromHandle($h0); if ($c -ne $null) { $hn = $c.GetType().Name } } catch { }
    Write-Host ("  [" + $tag + "] WFP@pt0 hwnd=" + $h0 + " ctl=" + $hn)
}
function Median($arr) { $s = @($arr | Sort-Object); $n = $s.Count; if ($n % 2 -eq 1) { return $s[[int](($n - 1) / 2)] } else { return [math]::Round(($s[$n / 2 - 1] + $s[$n / 2]) / 2, 3) } }
function Ratios($a, $b) { $r = @(); for ($i = 0; $i -lt $a.Count; $i++) { $r += [math]::Round($a[$i] / [math]::Max(1, $b[$i]), 3) }; return $r }

# helper: answer the two startup dialogs deterministically (是 -> AskHave -> 否)
function AnswerDialogs {
    $dlg = WaitTop ([W]::T_DLG) 0 15
    if ($dlg -eq 0) { Write-Host "FAIL: maybe-start dialog not found"; return $false }
    $bYes = [W]::FindBtn($dlg, [W]::T_YES, $false)
    if ($bYes -eq 0) { Write-Host "FAIL: 是 button not found (btncount=" + [W]::BtnCount($dlg) + ")"; return $false }
    [W]::BMClick($bYes)
    SleepS 0.8
    $mb = WaitTop ([W]::T_DLG) $dlg 10
    if ($mb -eq 0) { Write-Host "FAIL: AskHave messagebox not found"; return $false }
    $btnNo = [W]::DlgItem($mb, 7)   # IDNO
    if ($btnNo -eq 0) { $btnNo = [W]::FindBtn($mb, [W]::T_NO, $true) }
    if ($btnNo -eq 0) { Write-Host "FAIL: messagebox No button not found"; return $false }
    [W]::BMClick($btnNo)
    Write-Host "dialogs answered: first-timer + no-components"
    return $true
}

# ================= RUN 1 =================
Write-Host "--- RUN 1 (auto-start) ---"
if (-not (AnswerDialogs)) { exit 2 }
$n0 = CountLog ([W]::L_NEXT)
$okN = WaitLogMore ([W]::L_NEXT) $n0 60
if (-not $okN) {
    $f0 = CountLog ([W]::L_FAIL)
    Write-Host ("FAIL: run1 token validation not passed (fail-log delta=" + ((CountLog ([W]::L_FAIL)) - $f0) + ")")
    $fail++
} else { Write-Host "RUN1: token validated -> N_Check" }
SleepS 1.8
$run1 = SamplePts
Write-Host ("RUN1 mask sample = " + ($run1 -join ','))
DiagShroud "run1"

# negative control: click a NON-target control (nav 主页) -- must be BLOCKED (filter)
$cB = CountLog ([W]::L_BLK)
$main = WaitMain
$hb = WaitBtn $main ([W]::T_HOME) 6
if ($hb -ne 0) {
    [W]::RealClickCtl($hb)
    if (WaitLogMore ([W]::L_BLK) $cB 5) { Write-Host "PASS: RUN1 non-target click BLOCKED (filter works)" } else { Write-Host "WARN: no blocked-log for non-target click"; $fail++ }
} else { Write-Host "WARN: nav 主页 not found (skip negative control)" }
SleepS 0.8

$c0 = CountLog ([W]::L_CHK)
$main = WaitMain
$chk = WaitBtn $main ([W]::T_CHK) 8
if ($chk -eq 0) { Write-Host ("FAIL: 检查更新 not found (main btns=" + [W]::BtnCount($main) + ")"); $fail++ }
else {
    Write-Host ("RUN1: 检查更新 rect = " + ([W]::Rect($chk) -join ','))
    [W]::RealClickCtl($chk)
    if (WaitLogMore ([W]::L_CHK) $c0 15) { Write-Host "PASS: RUN1 检查更新 click REGISTERED" } else { Write-Host "FAIL: RUN1 检查更新 click swallowed"; $fail++ }
}
SleepS 2.5

$c1 = CountLog ([W]::L_EXT)
$main = WaitMain
$ext = WaitBtn $main ([W]::T_EXT) 8
if ($ext -eq 0) { Write-Host "FAIL: 退出教程 not found"; $fail++ }
else {
    [W]::RealClickCtl($ext)
    if (WaitLogMore ([W]::L_EXT) $c1 8) { Write-Host "PASS: RUN1 退出教程 click WORKS" } else { Write-Host "FAIL: RUN1 退出教程 click blocked"; $fail++ }
}
SleepS 1.5

$nv = WaitBtn (WaitMain) ([W]::T_NEW) 6
if ($nv -ne 0) { [W]::RealClickCtl($nv); SleepS 1.4; Write-Host "nav -> 版本更新 (reference)" } else { Write-Host "WARN: nav 版本更新 not found" }
$ref = SamplePts
Write-Host ("REF sample (mask off) = " + ($ref -join ','))
$m1 = Median (Ratios $run1 $ref)
Write-Host ("RATIO RUN1 median = " + $m1 + "  (expect ~0.82)")

# ================= RUN 2 =================
Write-Host "--- RUN 2 (manual restart) ---"
Start-Sleep -m 400
$main = WaitMain
[W]::Fg($main) | Out-Null
# 新手教程 button lives on the HOME page (hidden behind config pages) -> go home first
$hb2 = WaitBtn $main ([W]::T_HOME) 6
if ($hb2 -ne 0) { [W]::RealClickCtl($hb2); SleepS 1.3; Write-Host "nav -> 主页" } else { Write-Host "WARN: nav 主页 not found" }
$nt = WaitBtn $main ([W]::T_TUT) 6
if ($nt -eq 0) { Write-Host "FAIL: nav 新手教程 not found"; exit 4 }
[W]::RealClickCtl($nt)
SleepS 1.5
if (-not (AnswerDialogs)) { exit 5 }
$n1 = CountLog ([W]::L_NEXT)
$okN2 = WaitLogMore ([W]::L_NEXT) $n1 60
if (-not $okN2) { Write-Host "FAIL: run2 token validation not passed"; $fail++ } else { Write-Host "RUN2: token validated -> N_Check" }
SleepS 1.8
$run2 = SamplePts
Write-Host ("RUN2 mask sample = " + ($run2 -join ','))
DiagShroud "run2"
$m2 = Median (Ratios $run2 $ref)
Write-Host ("RATIO RUN2 median = " + $m2 + "  (expect ~0.82 = identical to run1)")

$c2 = CountLog ([W]::L_EXT)
$main = WaitMain
$ext2 = WaitBtn $main ([W]::T_EXT) 8
if ($ext2 -eq 0) { Write-Host "FAIL: run2 退出教程 not found"; $fail++ }
else {
    [W]::RealClickCtl($ext2)
    if (WaitLogMore ([W]::L_EXT) $c2 8) { Write-Host "PASS: RUN2 退出教程 click WORKS (never blocked)" } else { Write-Host "FAIL: RUN2 退出教程 click blocked"; $fail++ }
}
SleepS 1.2
$nv2 = WaitBtn (WaitMain) ([W]::T_NEW) 6
if ($nv2 -ne 0) { [W]::RealClickCtl($nv2); SleepS 1.2 }
$mAfter = Median (Ratios (SamplePts) $ref)
Write-Host ("RATIO AFTER-EXIT2 median = " + $mAfter + "  (expect ~1.0 = mask hidden)")

Write-Host ""
$v1 = ($m1 -ge 0.74 -and $m1 -le 0.92)
$v2 = ($m2 -ge 0.74 -and $m2 -le 0.92)
$v3 = ($mAfter -ge 0.94)
if (-not $v1) { $fail++; Write-Host "VERDICT run1 mask drawn: FAIL" } else { Write-Host "VERDICT run1 mask drawn: PASS" }
if (-not $v2) { $fail++; Write-Host "VERDICT run2 mask drawn (identical runs): FAIL" } else { Write-Host "VERDICT run2 mask drawn (identical runs): PASS" }
if (-not $v3) { $fail++; Write-Host "VERDICT mask hidden after exit: FAIL" } else { Write-Host "VERDICT mask hidden after exit: PASS" }

# ================= NAV SINGLE-CLICK SANITY (user: "sidebar needs double click") =================
# 真实鼠标单击一次导航按钮，验证页面确实切换（目标页独有控件 IsWindowVisible）。
Write-Host ""
Write-Host "--- NAV single-click sanity (via NavProbe.ps1, isolated session) ---"
$navR = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "NavProbe.ps1")
$navExit = $LASTEXITCODE
Write-Host $navR
if ($navExit -ne 0) { $fail += $navExit; Write-Host "NAV PROBE FAILED" }

Write-Host ("`n===== TUTORIAL WALK v2 " + $(if ($fail -eq 0) { "ALL PASS" } else { "FAIL x$fail" }) + " " + (Get-Date -Format 'HH:mm:ss') + " =====")
exit $fail
