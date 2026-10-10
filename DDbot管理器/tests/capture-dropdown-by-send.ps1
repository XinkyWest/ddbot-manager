param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [int]$ComboOccurrence = 1,
    [int]$SettleMs = 900,
    [int]$ScrollToTopIndex = -1
)
# Deterministic dropdown capture: locate the Nth ComboBox in the target window,
# ask it to drop down via CB_SHOWDROPDOWN, capture the screen region that the
# (separate) ComboLBox popup covers, then close it again.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DropProbe {
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    public struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr p);
    public static IntPtr MainWindow(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr p) {
            int p2; GetWindowThreadProcessId(h, out p2);
            if (p2 == pid && IsWindowVisible(h)) {
                var sb = new StringBuilder(128); GetClassName(h, sb, 128);
                if (sb.Length > 0 && sb.ToString().IndexOf("WindowsForms", StringComparison.OrdinalIgnoreCase) >= 0 && found == IntPtr.Zero) found = h;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static List<IntPtr> ComboBoxes(IntPtr parent) {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, delegate(IntPtr h, IntPtr p) {
            var sb = new StringBuilder(128); GetClassName(h, sb, 128);
            if (sb.ToString().IndexOf("COMBOBOX", StringComparison.OrdinalIgnoreCase) >= 0 && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
    public static IntPtr Popup(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr p) {
            int p2; GetWindowThreadProcessId(h, out p2);
            if (p2 != pid) return true;
            var sb = new StringBuilder(128); GetClassName(h, sb, 128);
            if (sb.ToString() == "ComboLBox" && IsWindowVisible(h) && found == IntPtr.Zero) found = h;
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static RECT Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r; }
    public static bool ShowDrop(IntPtr combo, bool show) { SendMessage(combo, 0x014F, (IntPtr)(show ? 1 : 0), IntPtr.Zero); return true; }
    public static bool IsDropVisible(IntPtr combo) { return SendMessage(combo, 0x0157, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero; }
    public static bool ScrollTo(IntPtr popup, int index) { SendMessage(popup, 0x0197, (IntPtr)index, IntPtr.Zero); return true; }
    public static int TopIndex(IntPtr popup) { return (int)SendMessage(popup, 0x018E, IntPtr.Zero, IntPtr.Zero); }
    public static int PopupCount(IntPtr popup) { return (int)SendMessage(popup, 0x018B, IntPtr.Zero, IntPtr.Zero); }
}
'@
$main = [DropProbe]::MainWindow($ProcessId)
if ($main -eq [IntPtr]::Zero) { Write-Output 'NO_MAIN_WINDOW'; exit 3 }
$combos = [DropProbe]::ComboBoxes($main)
if ($combos.Count -lt $ComboOccurrence) { Write-Output ("COMBO_COUNT=" + $combos.Count); exit 3 }
$combo = $combos[$ComboOccurrence - 1]
$comboRect = [DropProbe]::Rect($combo)
[void][DropProbe]::ShowDrop($combo, $true)
Start-Sleep -Milliseconds $SettleMs
$popup = [DropProbe]::Popup($ProcessId)
if ($ScrollToTopIndex -ge 0 -and $popup -ne [IntPtr]::Zero) {
    [void][DropProbe]::ScrollTo($popup, $ScrollToTopIndex)
    Start-Sleep -Milliseconds 600
}
$popupCount = if ($popup -eq [IntPtr]::Zero) { $null } else { [DropProbe]::PopupCount($popup) }
$topIndex = if ($popup -eq [IntPtr]::Zero) { $null } else { [DropProbe]::TopIndex($popup) }
$popupRect = if ($popup -eq [IntPtr]::Zero) { $null } else { [DropProbe]::Rect($popup) }
$dropVisible = [DropProbe]::IsDropVisible($combo)
if ($popup -ne [IntPtr]::Zero) {
    $top = [Math]::Min($comboRect.Top, $popupRect.Top)
    $bottom = [Math]::Max($comboRect.Bottom, $popupRect.Bottom)
    $left = [Math]::Min($comboRect.Left, $popupRect.Left)
    $right = [Math]::Max($comboRect.Right, $popupRect.Right)
    $bounds = [System.Drawing.Rectangle]::FromLTRB([Math]::Max(0, $left - 4), [Math]::Max(0, $top - 4), [Math]::Min([System.Windows.Forms.SystemInformation]::VirtualScreen.Width, $right + 4), [Math]::Min([System.Windows.Forms.SystemInformation]::VirtualScreen.Height, $bottom + 4))
} else { $bounds = [System.Drawing.Rectangle]::FromLTRB($comboRect.Left - 4, $comboRect.Top - 4, $comboRect.Right + 4, $comboRect.Bottom + 4) }
$bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$gfx = [System.Drawing.Graphics]::FromImage($bmp)
$gfx.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bmp.Size)
$gfx.Dispose()
$dir = Split-Path -Parent $OutputPath
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
[void][DropProbe]::ShowDrop($combo, $false)
[PSCustomObject]@{
    captureUtc = [DateTime]::UtcNow.ToString('o')
    processId = $ProcessId
    comboIndex = $ComboOccurrence
    comboCount = $combos.Count
    comboRect = @{ x = $comboRect.Left; y = $comboRect.Top; width = $comboRect.Right - $comboRect.Left; height = $comboRect.Bottom - $comboRect.Top }
    dropDownVisible = $dropVisible
    popupRect = if ($null -eq $popupRect) { $null } else { @{ x = $popupRect.Left; y = $popupRect.Top; width = $popupRect.Right - $popupRect.Left; height = $popupRect.Bottom - $popupRect.Top } }
    captureRect = @{ x = $bounds.Left; y = $bounds.Top; width = $bounds.Width; height = $bounds.Height }
    image = $OutputPath
} | ConvertTo-Json -Depth 5
exit 0