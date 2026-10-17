param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [int]$AbovePixels = 56,
    [int]$Burst = 1,
    [int]$IntervalMs = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class WinEnum {
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    public struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr p);
    public static List<object[]> FindComboLists(int targetPid) {
        var found = new List<object[]>();
        EnumWindows(delegate(IntPtr h, IntPtr p) {
            int pid; GetWindowThreadProcessId(h, out pid);
            if (pid != targetPid) return true;
            var sb = new StringBuilder(128); GetClassName(h, sb, 128);
            if (sb.ToString() != "ComboLBox" || !IsWindowVisible(h)) return true;
            RECT r; GetWindowRect(h, out r);
            found.Add(new object[] { h, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top });
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@ -ReferencedAssemblies System.Drawing
function Get-VisibleList {
    $found = [WinEnum]::FindComboLists($ProcessId)
    if ($found.Count -eq 0) { return $null }
    $best = $null
    foreach ($l in $found) { if ($null -eq $best -or ([int]$l[3] * [int]$l[4]) -gt ([int]$best[3] * [int]$best[4])) { $best = $l } }
    return [PSCustomObject]@{ left = [int]$best[1]; top = [int]$best[2]; width = [int]$best[3]; height = [int]$best[4] }
}
function Save-Shot([string]$path) {
    $rect = Get-VisibleList
    if ($null -eq $rect) { return $null }
    $bounds = [System.Drawing.Rectangle]::FromLTRB($rect.left, [Math]::Max(0, $rect.top - $AbovePixels), $rect.left + $rect.width, $rect.top + $rect.height)
    $bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $gfx = [System.Drawing.Graphics]::FromImage($bmp)
    $gfx.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bmp.Size)
    $gfx.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return [PSCustomObject]@{ path = $path; rect = $rect; captureRect = "$($bounds.Left),$($bounds.Top),$($bounds.Width),$($bounds.Height)" }
}
$shots = @()
for ($i = 1; $i -le $Burst; $i++) {
    if ($i -gt 1 -and $IntervalMs -gt 0) { Start-Sleep -Milliseconds $IntervalMs }
    $path = if ($Burst -eq 1) { $OutputPath } else { [IO.Path]::Combine([IO.Path]::GetDirectoryName($OutputPath), [IO.Path]::GetFileNameWithoutExtension($OutputPath) + "-$i.png") }
    $shot = Save-Shot $path
    if ($null -ne $shot) { $shots += $shot }
}
if ($shots.Count -eq 0) { Write-Output 'NO_VISIBLE_COMBO_LIST'; exit 3 }
[PSCustomObject]@{
    captureUtc = [DateTime]::UtcNow.ToString('o')
    processId = $ProcessId
    shots = $shots
    scope = 'native pixels of the real expanded ComboLBox; judgement still requires looking at the images'
} | ConvertTo-Json -Depth 5
exit 0