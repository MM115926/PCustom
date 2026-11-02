# Brings back the native Windows taskbar if PCustom left it hidden.
# Usage (Win+R):  powershell -ExecutionPolicy Bypass -File C:\Users\mlara\Music\PCustom\scripts\restore-taskbar.ps1
# -RestartExplorer also restarts explorer.exe (use if the taskbar is still missing afterwards).
param([switch]$RestartExplorer)
$ErrorActionPreference = 'Continue'

# 1. Stop PCustom: a running dock would hide the taskbar again; a hung one blocks AppBar messages.
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# 2. Original auto-hide state from the guard(s), if any (0 = always shown).
$guards = @(Join-Path $env:LOCALAPPDATA 'PCustom\taskbar-guard.json')
$guards += Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\taskbar-guard.json' }
$state = 0
$hasGuard = $false
foreach ($g in $guards) {
    if (Test-Path $g) {
        $hasGuard = $true
        try { $s = (Get-Content $g -Raw | ConvertFrom-Json).OriginalState; if ($s -ge 0) { $state = [int]$s } } catch { }
    }
}

# 3. Restore through the AppBar API: state back, window shown, tray icons re-registered.
$restored = $false
try {
    Add-Type -ErrorAction Stop -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PCustomTaskbarRescue
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] public static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    // Without a guard, a visible taskbar means there is nothing to restore (keeps the user's own state).
    public static bool Restore(int state, bool hasGuard)
    {
        uint shellPid;
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return false;
        GetWindowThreadProcessId(shell, out shellPid);
        IntPtr tray = IntPtr.Zero, h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == shellPid) { tray = h; break; }
        }
        if (tray == IntPtr.Zero) return false;
        if (!hasGuard && IsWindowVisible(tray)) return true;
        APPBARDATA abd = new APPBARDATA();
        abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        abd.hWnd = tray;
        abd.lParam = (IntPtr)state;
        SHAppBarMessage(10, ref abd); // ABM_SETSTATE
        ShowWindowAsync(tray, 8);     // SW_SHOWNA
        h = IntPtr.Zero;               // secondary taskbars on the other monitors
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == shellPid) ShowWindowAsync(h, 8);
        }
        SendNotifyMessage((IntPtr)0xFFFF, RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        return true;
    }
}
'@
    $restored = [PCustomTaskbarRescue]::Restore($state, $hasGuard)
} catch {
    Write-Host "AppBar restore unavailable: $($_.Exception.Message)"
}

# 4. Fallback / on request: write the auto-hide byte and restart explorer (it re-reads it on start).
if (-not $restored -or $RestartExplorer) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3'
    try {
        $bytes = (Get-ItemProperty $key -ErrorAction Stop).Settings
        $bytes[8] = if (($state -band 1) -eq 1) { 3 } else { 2 }
        Set-ItemProperty $key -Name Settings -Value $bytes
    } catch { Write-Host "StuckRects3 not updated: $($_.Exception.Message)" }
    # Killed (not closed) so explorer does not write its in-memory auto-hide state back on exit.
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 3
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
    $restored = $true
}

if ($restored) { foreach ($g in $guards) { Remove-Item $g -Force -ErrorAction SilentlyContinue } }
Write-Host "restored=$restored state=$state"
