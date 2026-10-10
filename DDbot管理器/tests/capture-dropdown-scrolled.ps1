param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [int]$ComboOccurrence = 2,
    [int]$SettleMs = 1200
)
# Open a dropdown, jump to the LAST item, and capture the popup: this proves the
# bottom entries are reachable and not clipped (the failure mode behind bug72/76).
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class LastItemProbe {
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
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
                if (sb.ToString().IndexOf("WindowsForms", StringComparison.OrdinalIgnoreCase) >= 0 && found == IntPtr.Zero) found = h;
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
    public static void SetDrop(IntPtr c, bool s) { SendMessage(c, 0x014F, (IntPtr)(s ? 1 : 0), IntPtr.Zero); }
    public static void Focus(IntPtr c) { SendMessage(c, 0x000B /* WM_SETFOCUS */, IntPtr.Zero, IntPtr.Zero); }
    public static int Count(IntPtr c) { return (int)SendMessage(c, 0x0146, IntPtr.Zero, IntPtr.Zero); }
    public static void SendKey(IntPtr c, int vk) { SendMessage(c, 0x0100 /* WM_KEYDOWN */, (IntPtr)vk, IntPtr.Zero); SendMessage(c, 0x0101 /* WM_KEYUP */, (IntPtr)vk, IntPtr.Zero); }
    public static int TopIndex(IntPtr list) { return (int)SendMessage(list, 0x018E, IntPtr.Zero, IntPtr.Zero); }
    public static int Caret(IntPtr list) { return (int)SendMessage(list, 0x00B0 /* LB_GETCURSEL */, IntPtr.Zero, IntPtr.Zero); }
}
'@
$VK_END = 0x23
$main = [LastItemProbe]::MainWindow($ProcessId)
if ($main -eq [IntPtr]::Zero) { Write-Output 'NO_MAIN_WINDOW'; exit 3 }
$combos = [LastItemProbe]::ComboBoxes($main)
if ($combos.Count -lt $ComboOccurrence) { Write-Output ("COMBO_COUNT=" + $combos.Count); exit 3 }
$combo = $combos[$ComboOccurrence - 1]
$count = [LastItemProbe]::Count($combo)
[void][LastItemProbe]::SetDrop($combo, $false)
Start-Sleep -Milliseconds 300
[void][LastItemProbe]::SetDrop($combo, $true)
Start-Sleep -Milliseconds $SettleMs
[void][LastItemProbe]::SendKey($combo, $VK_END)
Start-Sleep -Milliseconds $SettleMs
$popup = [LastItemProbe]::Popup($ProcessId)
$popupRect = if ($popup -eq [IntPtr]::Zero) { $null } else { [LastItemProbe]::Rect($popup) }
$comboRect = [LastItemProbe]::Rect($combo)
if ($popup -ne [IntPtr]::Zero) {
    $top = [Math]::Min($comboRect.Top, $popupRect.Top); $bottom = [Math]::Max($comboRect.Bottom, $popupRect.Bottom)
    $left = [Math]::Min($comboRect.Left, $popupRect.Left); $right = [Math]::Max($comboRect.Right, $popupRect.Right)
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
$result = [PSCustomObject]@{
    captureUtc = [DateTime]::UtcNow.ToString('o')
    comboIndex = $ComboOccurrence
    itemCount = $count
    topIndexAfterEnd = if ($popup -eq [IntPtr]::Zero) { $null } else { [LastItemProbe]::TopIndex($popup) }
    caretAfterEnd = if ($popup -eq [IntPtr]::Zero) { $null } else { [LastItemProbe]::Caret($popup) }
    popupRect = if ($null -eq $popupRect) { $null } else { @{ x = $popupRect.Left; y = $popupRect.Top; width = $popupRect.Right - $popupRect.Left; height = $popupRect.Bottom - $popupRect.Top } }
    image = $OutputPath
    scope = 'End key on a real popup; image must be looked at to confirm the last row is fully drawn'
}
[void][LastItemProbe]::SetDrop($combo, $false)
$result | ConvertTo-Json -Depth 5
exit 0