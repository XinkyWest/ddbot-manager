param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [int]$ComboOccurrence = 1,
    [int]$SettleMs = 1200
)
# Reads the ComboBox's own metrics (item count, per-item height, dropdown state)
# and the real ComboLBox popup rectangle, so a short popup can be attributed to
# the control rather than guessed from a screenshot.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class ComboProbe {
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
    public static void SetDrop(IntPtr combo, bool show) { SendMessage(combo, 0x014F, (IntPtr)(show ? 1 : 0), IntPtr.Zero); }
    public static bool DropVisible(IntPtr combo) { return SendMessage(combo, 0x0157, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero; }
    public static int Count(IntPtr combo) { return (int)SendMessage(combo, 0x0146, IntPtr.Zero, IntPtr.Zero); }
    public static int ItemHeight(IntPtr combo, int index) { return (int)SendMessage(combo, 0x0150, (IntPtr)index, IntPtr.Zero); }
    public static int VisibleItems(IntPtr popup) { return (int)SendMessage(popup, 0x02B1, IntPtr.Zero, IntPtr.Zero); } // LB_GETTOPINDEX
    public static int TopIndex(IntPtr popup) { return (int)SendMessage(popup, 0x018E, IntPtr.Zero, IntPtr.Zero); }
}
'@
$main = [ComboProbe]::MainWindow($ProcessId)
if ($main -eq [IntPtr]::Zero) { Write-Output 'NO_MAIN_WINDOW'; exit 3 }
$combos = [ComboProbe]::ComboBoxes($main)
if ($combos.Count -lt $ComboOccurrence) { Write-Output ("COMBO_COUNT=" + $combos.Count); exit 3 }
$combo = $combos[$ComboOccurrence - 1]
$count = [ComboProbe]::Count($combo)
$heights = @()
for ($i = 0; $i -lt [Math]::Min($count, 40); $i++) { $heights += [ComboProbe]::ItemHeight($combo, $i) }
[void][ComboProbe]::SetDrop($combo, $false)
Start-Sleep -Milliseconds 400
[void][ComboProbe]::SetDrop($combo, $true)
Start-Sleep -Milliseconds $SettleMs
$popup = [ComboProbe]::Popup($ProcessId)
$popupRect = if ($popup -eq [IntPtr]::Zero) { $null } else { [ComboProbe]::Rect($popup) }
$comboRect = [ComboProbe]::Rect($combo)
$result = [PSCustomObject]@{
    captureUtc = [DateTime]::UtcNow.ToString('o')
    processId = $ProcessId
    comboIndex = $ComboOccurrence
    itemCount = $count
    itemHeights = $heights
    contentHeightSum = ($heights | Measure-Object -Sum).Sum
    dropDownVisible = [ComboProbe]::DropVisible($combo)
    comboRect = @{ x = $comboRect.Left; y = $comboRect.Top; width = $comboRect.Right - $comboRect.Left; height = $comboRect.Bottom - $comboRect.Top }
    popupRect = if ($null -eq $popupRect) { $null } else { @{ x = $popupRect.Left; y = $popupRect.Top; width = $popupRect.Right - $popupRect.Left; height = $popupRect.Bottom - $popupRect.Top } }
    popupTopIndex = if ($popup -eq [IntPtr]::Zero) { $null } else { [ComboProbe]::TopIndex($popup) }
    workingSetMB = [Math]::Round((Get-Process -Id $ProcessId).WorkingSet64 / 1MB, 1)
    scope = 'control metrics read via window messages; heights are what WinForms reports for each item'
}
[void][ComboProbe]::SetDrop($combo, $false)
$result | ConvertTo-Json -Depth 6
exit 0