# Read-only: reports the native taskbar state, PCustom guards and processes. Changes nothing.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PCustomTaskbarStatus
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] public static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);

    public static string Dock()
    {
        IntPtr h = FindWindow(null, "PCustom Dock");
        if (h == IntPtr.Zero) return "dock=none";
        RECT r;
        GetWindowRect(h, out r);
        return "dock=0x" + h.ToString("X") + " visible=" + IsWindowVisible(h) + " rect=" + r.Left + "," + r.Top + "-" + r.Right + "," + r.Bottom;
    }

    public static IntPtr ExplorerTray()
    {
        uint shellPid;
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return IntPtr.Zero;
        GetWindowThreadProcessId(shell, out shellPid);
        IntPtr h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == shellPid) return h;
        }
        return IntPtr.Zero;
    }

    public static string Report()
    {
        IntPtr tray = ExplorerTray();
        if (tray == IntPtr.Zero) return "explorerTray=none";
        APPBARDATA abd = new APPBARDATA();
        abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        abd.hWnd = tray;
        uint state = (uint)SHAppBarMessage(4, ref abd);
        int trays = 0;
        IntPtr h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero) trays++;
        return "explorerTray=0x" + tray.ToString("X") + " visible=" + IsWindowVisible(tray) + " abmState=" + state + " shellTrayWndCount=" + trays;
    }
}
'@
Write-Host ([PCustomTaskbarStatus]::Report())
Write-Host ([PCustomTaskbarStatus]::Dock())
$guards = @(Join-Path $env:LOCALAPPDATA 'PCustom\taskbar-guard.json')
$guards += Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\taskbar-guard.json' }
foreach ($g in $guards) { if (Test-Path $g) { Write-Host "guard: $g -> $(Get-Content $g -Raw)" } }
if (-not ($guards | Where-Object { Test-Path $_ })) { Write-Host 'guard: none' }
$procs = Get-CimInstance Win32_Process -Filter "Name = 'PCustom.App.exe'" -ErrorAction SilentlyContinue
if ($procs) { $procs | ForEach-Object { Write-Host "process: pid=$($_.ProcessId) args=$($_.CommandLine)" } } else { Write-Host 'process: none' }
