# Captures the dock without sending any input. Tries the screen (bottom 160 px of the primary monitor,
# shows the real acrylic); if the screen cannot be read (displays asleep, session disconnected), renders
# the dock window itself with PrintWindow (content only: DWM blur is not part of that image).
# -Class/-Title pick another window for the PrintWindow path (e.g. -Class Shell_TrayWnd).
param([Parameter(Mandatory)][string]$Out, [string]$Title = 'PCustom Dock', [string]$Class = $null)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PCustomShot
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
}
'@
try {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $h = 160
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Bottom - $h, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "saved $Out (screen)"
    return
} catch {
    Write-Host "screen capture failed ($($_.Exception.InnerException.Message)); using PrintWindow"
}
$hwnd = [PCustomShot]::FindWindow($Class, $(if ($Class) { $null } else { $Title }))
if ($hwnd -eq [IntPtr]::Zero) { throw "window not found (class='$Class' title='$Title')" }
$r = New-Object PCustomShot+RECT
[void][PCustomShot]::GetWindowRect($hwnd, [ref]$r)
$w = [Math]::Max(1, $r.Right - $r.Left); $hh = [Math]::Max(1, $r.Bottom - $r.Top)
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [PCustomShot]::PrintWindow($hwnd, $hdc, 2) # PW_RENDERFULLCONTENT
$g.ReleaseHdc($hdc); $g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Write-Host "saved $Out (PrintWindow ok=$ok visible=$([PCustomShot]::IsWindowVisible($hwnd)) rect=$($r.Left),$($r.Top)-$($r.Right),$($r.Bottom))"
