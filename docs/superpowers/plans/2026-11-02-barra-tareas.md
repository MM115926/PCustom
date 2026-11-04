# PCustom Own Taskbar ("Dock", Phase 2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A PCustom dock that replaces the native Windows 11 taskbar on the primary monitor: hidden until the cursor rests on the bottom edge, slides up as a rounded dark-acrylic bar with Start, pinned + running apps, tray (with overflow) and clock, and always gives the native taskbar back (exit, crash, kill, hang, explorer restart, sign-out).

**Architecture:** Pure logic (geometry, grouping, click decisions, pin seeding, guard file, tray promotion, coexistence, fullscreen rule) lives in `PCustom.Core` with xUnit tests. `PCustom.App` hosts ManagedShell (window list + our own tray window), hides explorer's primary taskbar through the AppBar API behind a guard file, runs a watchdog copy of itself, and shows `DockWindow`. The dock is OFF by default; the settings toggle starts/stops it live.

**Tech Stack:** .NET 9, WPF, C# 13, `net9.0-windows10.0.19041.0`, xUnit, **ManagedShell 0.0.374** (NuGet, Apache-2.0), PowerShell 5.1 scripts with `Add-Type`.

**Spec:** `docs/superpowers/specs/2026-11-02-barra-tareas-design.md`

**Facts verified on this machine / in source (2026-11-02):**
- ManagedShell 0.0.374 = commit `855222035e927910ca53fd3215caef056337a048`; libs `net48`, `net6.0-windows7.0`, `net10.0-windows7.0`; this project resolves `lib/net6.0-windows7.0`. Dependencies `System.Data.OleDb 8.0.1`, `System.ServiceProcess.ServiceController 8.0.1`. No `WinRT.Runtime` dependency. It references `System.Windows.Forms` (in the WindowsDesktop shared framework) — do **not** add `UseWindowsForms`.
- `TasksService.Windows` is `internal` (compile error); use `Tasks.GroupedWindows`.
- `ABM_GETSTATE` returns **0** for the visible default taskbar here (not 2). Restore fallback = 0.
- Explorer's primary taskbar must be found by owner: `Shell_TrayWnd` whose pid == `GetShellWindow()`'s pid (ManagedShell creates a second `Shell_TrayWnd` in our process).
- Primary monitor `\\.\DISPLAY5` 0,0 1920x1080, work area bottom 1048; nothing below it.
- Screen capture fails while the user is away (`Controlador no válido`); `PrintWindow(hwnd, hdc, 2)` works. `Add-Type` works (Norton did not block it).
- Packaged app files are redirected to `%LocalAppData%\Packages\PCustom_vv8hhyfc46ywj\LocalCache\Local\PCustom\` (settings.json, logs\, and from now on debug\ and taskbar-guard.json). Running `artifacts\pkg\PCustom.App.exe` directly has no package identity and uses `%LocalAppData%\PCustom\`.
- The full code of this plan was compiled against `HEAD 6325beb` (move mode merged) in a scratch copy: `dotnet build` 0 warnings/0 errors, `dotnet test` 443 passed, 0 failed.

**Rules for the executing agent (non-negotiable):**
- **Never move the cursor or synthesize input** (`SetCursorPos`, `SendInput`, `mouse_event`, UI automation clicks). Use the flag files, logs, `taskbar-status.ps1` and `dock-shot.ps1`.
- **Never log titles** (window, tray tooltip, notification): class names, exe file names, counts, handles only.
- Do not hide the native taskbar before Task 17. If at any point the taskbar is missing and you cannot explain why, run `powershell -ExecutionPolicy Bypass -File scripts\restore-taskbar.ps1` and stop.
- Phase-1 files keep changing on this branch. Where a step edits an existing file, apply the *described change* to the current file; the snippets show the intent with surrounding anchor lines. If an anchor no longer exists, find the equivalent spot; do not revert other agents' work.

**Log:** `Get-Content (Get-ChildItem "$env:LOCALAPPDATA\Packages\PCustom_*\LocalCache\Local\PCustom\logs\pcustom-*.log" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName -Tail 30`

---

## File Structure

```
scripts/
  taskbar-status.ps1     NEW read-only probe: explorer tray visible/abmState, Shell_TrayWnd count, dock rect, guards, processes
  dock-debug.ps1         NEW create/remove debug flag files (both redirected and unpackaged dirs)
  dock-shot.ps1          NEW capture bottom of primary (screen) or the dock window (PrintWindow)
  dock-enable.ps1        NEW set Dock.Enabled in settings.json while PCustom is stopped
  restore-taskbar.ps1    NEW rescue: stop PCustom, restore AppBar state + show + TaskbarCreated; -RestartExplorer
  dev-register.ps1       MODIFIED: runs restore-taskbar.ps1 after killing PCustom
src/PCustom.Core/
  Shell/FullscreenPolicy.cs   MODIFIED: ForegroundInfo.IsMaximized/HasCaption; such windows never fullscreen by bounds
  Shell/DockCoexistence.cs    NEW widget edge while the dock owns the primary bottom
  Settings/DockSettings.cs    NEW Enabled (default false), Pins; PinKind, PinnedApp
  Settings/AppSettings.cs     MODIFIED: Dock property
  Settings/SettingsStore.cs   MODIFIED: "Dock": null repaired to defaults
  Dock/DockGeometry.cs        NEW placement for a reveal fraction, reveal zone, over-dock test
  Dock/TaskbarGrouping.cs     NEW WindowInfo, PinKey, TaskbarItem, Build
  Dock/TaskbarClick.cs        NEW launch / activate / minimize / cycle decision
  Dock/PinSeed.cs             NEW order Windows pins from the Taskband blob
  Dock/TaskbarGuard.cs        NEW guard record + file I/O + candidate paths
  Dock/TrayPromotion.cs       NEW NotifyIconSettings paths -> promoted set
  Dock/DockText.cs            NEW clock text
src/PCustom.App/
  PCustom.App.csproj          MODIFIED: ManagedShell 0.0.374
  Interop/TaskbarNative.cs    NEW AppBar/window P/Invoke (kept out of Native.cs)
  Shell/ForegroundReader.cs   NEW foreground read (moved from EdgeWindow) + primary monitor + Describe
  Shell/EdgeWindow.xaml.cs    MODIFIED: ForegroundReader, effective Edge, SettingsChanged event
  Settings/SettingsView.xaml(.cs) MODIFIED: "Barra de tareas propia" toggle
  Diagnostics/DebugFlags.cs   NEW flag files
  Dock/ShellSpike.cs          TEMPORARY (Task 2, deleted in Task 14)
  Dock/TaskbarRecovery.cs     NEW find tray, get/set state, EmergencyShow, RestoreFromGuards, RunRescue
  Dock/Watchdog.cs            NEW --watchdog process
  Dock/TaskbarHider.cs        NEW guard-first hide + 200 ms re-hide
  Dock/ShellServices.cs       NEW ManagedShell owner, tray promotion, Error-only log bridge
  Dock/PinCatalog.cs          NEW seed, icons, names, launch
  Dock/DockItem.cs            NEW bindable task item
  Dock/DockWindow.xaml(.cs)   NEW the dock
  Dock/DockHost.cs            NEW start/stop orchestration
  App.xaml                    MODIFIED: dock styles
  App.xaml.cs                 MODIFIED: helper modes, crash handlers, startup restore, dock wiring
tests/PCustom.Tests/
  FullscreenPolicyMaximizedTests.cs, DockSettingsTests.cs, DockTextTests.cs (+DockCoexistenceTests),
  TaskbarGuardTests.cs, DockGeometryTests.cs, TaskbarGroupingTests.cs, TaskbarClickTests.cs,
  PinSeedTests.cs, TrayPromotionTests.cs   NEW
```

---

### Task 1: Verification scripts (read-only probes and flag helper)

These come first so every later task can be verified without touching the cursor. None of them changes the taskbar.

**Files:**
- Create: `scripts/taskbar-status.ps1`, `scripts/dock-debug.ps1`, `scripts/dock-shot.ps1`, `scripts/dock-enable.ps1`

- [ ] **Step 1: Create `scripts/taskbar-status.ps1`**

```powershell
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
```

- [ ] **Step 2: Create `scripts/dock-debug.ps1`**

```powershell
# Drives the dock without touching the cursor: creates (or removes) a flag file the app polls.
#   dock-dryrun   persistent: hide nothing, log what would be hidden (read when the dock starts)
#   dock-show     one-shot: hold the dock revealed       dock-hide   one-shot: release it
#   dock-overflow one-shot: toggle the tray overflow row dock-start  one-shot: open Start
#   dock-dump     one-shot: log items and tray counts (no titles)
param([Parameter(Mandatory)][string]$Flag, [switch]$Remove)
$ErrorActionPreference = 'Stop'
$dirs = @(Join-Path $env:LOCALAPPDATA 'PCustom\debug')
$dirs += Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\debug' }
foreach ($d in $dirs) {
    $f = Join-Path $d $Flag
    if ($Remove) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
    else { New-Item -ItemType Directory -Force $d | Out-Null; Set-Content -Path $f -Value '' }
}
Write-Host "$(if ($Remove) { 'removed' } else { 'set' }) $Flag in $($dirs.Count) location(s)"
```

- [ ] **Step 3: Create `scripts/dock-shot.ps1`**

```powershell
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
```

- [ ] **Step 4: Create `scripts/dock-enable.ps1`**

```powershell
# Turns the dock on (or off with -Off) in PCustom's settings file while PCustom is NOT running,
# for verification runs without clicking the settings toggle. PCustom reads it at its next start.
param([switch]$Off)
$ErrorActionPreference = 'Stop'
if (Get-Process PCustom.App -ErrorAction SilentlyContinue) { throw 'Stop PCustom first (it would overwrite the file).' }
$files = @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\settings.json' })
$files += Join-Path $env:LOCALAPPDATA 'PCustom\settings.json'
foreach ($f in $files | Where-Object { Test-Path $_ }) {
    $j = Get-Content $f -Raw | ConvertFrom-Json
    $pins = if ($j.PSObject.Properties['Dock'] -and $j.Dock) { $j.Dock.Pins } else { $null }
    $j | Add-Member -Force -NotePropertyName Dock -NotePropertyValue ([pscustomobject]@{ Enabled = -not $Off; Pins = $pins })
    $j | ConvertTo-Json -Depth 10 | Set-Content $f -Encoding utf8
    Write-Host "$f -> Dock.Enabled=$(-not $Off)"
}
```

- [ ] **Step 5: Run the status probe**

Run: `powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1`
Expected (handle and pid vary):
```
explorerTray=0x101A4 visible=True abmState=0 shellTrayWndCount=1
dock=none
guard: none
process: pid=16216 args="C:\Users\mlara\Music\PCustom\artifacts\pkg\PCustom.App.exe"
```
If `visible=False` or `abmState` is not 0 **before any dock code exists**, record the values in the task report: the user's own configuration differs and the restore fallback must use the observed state.

- [ ] **Step 6: Check the capture script on the native taskbar**

Run: `powershell -ExecutionPolicy Bypass -File scripts\dock-shot.ps1 -Out "$env:TEMP\tb.png" -Class Shell_TrayWnd`
Expected: `saved ...tb.png (screen)` or, while the user is away, `screen capture failed (...); using PrintWindow` followed by `saved ... (PrintWindow ok=True ...)`. Open the PNG with the Read tool to confirm it is not empty.

- [ ] **Step 7: Commit**

```bash
git add scripts/taskbar-status.ps1 scripts/dock-debug.ps1 scripts/dock-shot.ps1 scripts/dock-enable.ps1
git commit -m "chore(scripts): read-only taskbar probe, dock debug flags, capture and enable helpers

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: ManagedShell package + spike (no hiding)

De-risks the library on net9 inside the packaged app: list windows and tray icons into the log, then dispose. The native taskbar is never touched. Side effect to expect: for the 5 seconds the spike runs, apps register tray icons with our tray window (`shellTrayWndCount=2`); dispose broadcasts `TaskbarCreated` so they re-register with explorer.

**Files:**
- Modify: `src/PCustom.App/PCustom.App.csproj`
- Create: `src/PCustom.App/Diagnostics/DebugFlags.cs`, `src/PCustom.App/Dock/ShellSpike.cs`
- Modify: `src/PCustom.App/App.xaml.cs`

- [ ] **Step 1: Add the package reference**

In `src/PCustom.App/PCustom.App.csproj`, after the `ProjectReference` item group, add:
```xml
  <ItemGroup>
    <PackageReference Include="ManagedShell" Version="0.0.374" />
  </ItemGroup>
```

- [ ] **Step 2: Create `src/PCustom.App/Diagnostics/DebugFlags.cs`**

```csharp
using System.IO;

namespace PCustom.App.Diagnostics;

/// <summary>
/// File flags in %LocalAppData%\PCustom\debug (MSIX-redirected for the packaged app; see
/// scripts/dock-debug.ps1). They let an agent drive the dock without moving the user's cursor.
/// </summary>
internal static class DebugFlags
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "debug");

    /// <summary>A persistent flag: true while the file exists.</summary>
    public static bool IsSet(string name)
    {
        try
        {
            return File.Exists(Path.Combine(Dir, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A one-shot flag: true once, and the file is deleted.</summary>
    public static bool Consume(string name)
    {
        try
        {
            var path = Path.Combine(Dir, name);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
```

- [ ] **Step 3: Create `src/PCustom.App/Dock/ShellSpike.cs`**

```csharp
using System.IO;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using PCustom.App.Diagnostics;

namespace PCustom.App.Dock;

/// <summary>
/// Temporary probe (deleted in Task 14): proves ManagedShell lists windows and tray icons inside
/// PCustom without touching the native taskbar. Runs once when the "dock-spike" flag exists.
/// </summary>
internal static class ShellSpike
{
    public static void RunIfRequested()
    {
        if (!DebugFlags.Consume("dock-spike")) return;
        Log.Info("spike: starting ManagedShell");
        EnvironmentHelper.IsAppRunningAsShell = false;
        ShellLogger.Severity = LogSeverity.Error;
        var config = ShellManager.DefaultShellConfig;
        config.AutoStartTasksService = false;
        config.AutoStartTrayService = false;
        var manager = new ShellManager(config);
        manager.Tasks.Initialize(true);
        manager.NotificationArea.Initialize();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // Executable names only: window and tray titles can carry message contents.
            var windows = manager.Tasks.GroupedWindows.Cast<ApplicationWindow>().ToList();
            var exes = windows.Select(w => Path.GetFileName(w.WinFileName ?? "?"))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            Log.Info($"spike: windows={windows.Count} withAumid={windows.Count(w => !string.IsNullOrEmpty(w.AppUserModelID))} " +
                $"exes={string.Join(",", exes)}");
            Log.Info($"spike: tray={manager.NotificationArea.TrayIcons.Count} " +
                $"pinned={manager.NotificationArea.PinnedIcons.Cast<object>().Count()} failed={manager.NotificationArea.IsFailed}");
            manager.Dispose();
            Log.Info("spike: disposed");
        };
        timer.Start();
    }
}
```

- [ ] **Step 4: Call the spike from `App.OnStartup`**

In `src/PCustom.App/App.xaml.cs` add `using PCustom.App.Dock;` after `using PCustom.App.Diagnostics;`, and right after the line
```csharp
        _ = StartupRegistration.ApplyAsync(settings.LaunchAtStartup);
```
add
```csharp
        ShellSpike.RunIfRequested();
```

- [ ] **Step 5: Build**

Run: `dotnet build PCustom.sln --nologo`
Expected: `Compilación correcta.` with `0 Errores`. (A restore downloads ManagedShell and its two dependencies.)

- [ ] **Step 6: Run the spike in the packaged app**

```powershell
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-spike
powershell -ExecutionPolicy Bypass -File scripts\dev-register.ps1 -Launch
Start-Sleep -Seconds 3; powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
Start-Sleep -Seconds 8; powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: first probe `shellTrayWndCount=2 ... visible=True`; second probe `shellTrayWndCount=1 ... visible=True abmState=0`. Then read the log (command in the header). Expected lines:
```
INFO spike: starting ManagedShell
INFO spike: windows=<N> withAumid=<M> exes=<comma-separated exe names>
INFO spike: tray=<T> pinned=<P> failed=False
INFO spike: disposed
```
`N` must be > 0 when the user has windows open, `T` > 0 (the user has OneDrive, wallpaper and others in the tray). **If the app crashed, `failed=True`, or a line is missing: stop and report the exact log/exception; the rest of the plan depends on ManagedShell working on net9.**

- [ ] **Step 7: Commit**

```bash
git add src/PCustom.App/PCustom.App.csproj src/PCustom.App/Diagnostics/DebugFlags.cs src/PCustom.App/Dock/ShellSpike.cs src/PCustom.App/App.xaml.cs
git commit -m "feat(dock): add ManagedShell and a one-shot spike that logs windows and tray icons

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 3: Fullscreen policy ignores maximized/captioned windows; shared ForegroundReader

Once the native taskbar auto-hides, a maximized window covers the whole monitor; the bounds rule would hide the widget and the dock. Maximized or captioned windows must never count as fullscreen by bounds.

**Files:**
- Modify: `src/PCustom.Core/Shell/FullscreenPolicy.cs`
- Test: `tests/PCustom.Tests/FullscreenPolicyMaximizedTests.cs`
- Create: `src/PCustom.App/Interop/TaskbarNative.cs`, `src/PCustom.App/Shell/ForegroundReader.cs`
- Modify: `src/PCustom.App/Shell/EdgeWindow.xaml.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using PCustom.Core.Shell;

namespace PCustom.Tests;

/// <summary>With the native taskbar auto-hidden, ordinary maximized windows cover the whole monitor.</summary>
public class FullscreenPolicyMaximizedTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect MaximizedFrame = new(0, 0, 1920, 1080);
    private const int AcceptsNotifications = 5, D3D = 3;

    [Fact]
    public void Maximized_window_covering_the_monitor_does_not_hide()
    {
        var fg = new ForegroundInfo("Chrome_WidgetWin_1", false, true, false, MaximizedFrame)
        {
            IsMaximized = true,
            HasCaption = true,
        };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Maximized_window_without_caption_does_not_hide()
    {
        var fg = new ForegroundInfo("Frameless", false, true, false, MaximizedFrame) { IsMaximized = true };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Captioned_window_sized_to_the_monitor_does_not_hide()
    {
        var fg = new ForegroundInfo("Notepad", false, true, false, MaximizedFrame) { HasCaption = true };
        Assert.False(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Borderless_fullscreen_window_still_hides()
    {
        var fg = new ForegroundInfo("Chrome_WidgetWin_1", false, true, false, MaximizedFrame);
        Assert.True(FullscreenPolicy.ShouldHide(fg, Monitor, AcceptsNotifications));
    }

    [Fact]
    public void Exclusive_fullscreen_hides_even_when_reported_maximized()
    {
        var fg = new ForegroundInfo("Game", false, true, false, MaximizedFrame) { IsMaximized = true, HasCaption = true };
        Assert.True(FullscreenPolicy.ShouldHide(fg, Monitor, D3D));
    }
}
```

- [ ] **Step 2: Run them to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~FullscreenPolicyMaximizedTests"`
Expected: build error `CS0117`/`CS1061` (`ForegroundInfo` has no `IsMaximized`/`HasCaption`).

- [ ] **Step 3: Update `src/PCustom.Core/Shell/FullscreenPolicy.cs`** (full file)

```csharp
namespace PCustom.Core.Shell;

/// <summary>The foreground window as seen when deciding whether to hide for a fullscreen app.</summary>
public readonly record struct ForegroundInfo(
    string ClassName, bool IsOwnWindow, bool IsVisible, bool IsMinimized, PixelRect Bounds)
{
    /// <summary>The window is maximized (IsZoomed / WS_MAXIMIZE).</summary>
    public bool IsMaximized { get; init; }

    /// <summary>The window style includes a full caption (WS_CAPTION = WS_BORDER | WS_DLGFRAME).</summary>
    public bool HasCaption { get; init; }
}

public static class FullscreenPolicy
{
    // Desktop and taskbar windows. After minimizing the last window the desktop becomes the
    // foreground and covers the monitor, and the shell's notification state can read "busy".
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    /// <summary>
    /// True when the widget should hide: the foreground window is an ordinary, visible, non-minimized
    /// window covering the whole monitor the widget is on, or the shell reports an exclusive D3D
    /// fullscreen app or presentation mode. The desktop or taskbar in the foreground never hides it.
    /// QUNS_BUSY is ignored: it is reported with only the desktop in the foreground.
    /// A maximized or captioned window never counts as fullscreen by its bounds: once the native
    /// taskbar auto-hides, an ordinary maximized window covers the whole monitor too.
    /// </summary>
    public static bool ShouldHide(ForegroundInfo? foreground, PixelRect monitor, int shellState)
    {
        if (foreground is not { } fg) return shellState is QunsRunningD3DFullScreen or QunsPresentationMode;
        if (fg.IsOwnWindow || ShellClasses.Contains(fg.ClassName)) return false;
        if (shellState is QunsRunningD3DFullScreen or QunsPresentationMode) return true;
        if (!fg.IsVisible || fg.IsMinimized || fg.IsMaximized || fg.HasCaption) return false;
        return fg.Bounds.Left <= monitor.Left && fg.Bounds.Top <= monitor.Top
            && fg.Bounds.Right >= monitor.Right && fg.Bounds.Bottom >= monitor.Bottom;
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~FullscreenPolicy"`
Expected: `Correctas! - Con error: 0` (the existing `FullscreenPolicyTests` plus 5 new).

- [ ] **Step 5: Create `src/PCustom.App/Interop/TaskbarNative.cs`** (used from here on by every App task)

```csharp
using System.Runtime.InteropServices;

namespace PCustom.App.Interop;

/// <summary>P/Invoke for the dock and the native-taskbar guard. Kept apart from <see cref="Native"/>.</summary>
internal static class TaskbarNative
{
    public const int SW_HIDE = 0;
    public const int SW_SHOWNA = 8;
    public const uint ABM_GETSTATE = 4;
    public const uint ABM_SETSTATE = 10;
    public const int ABS_AUTOHIDE = 1;
    public const int GWL_STYLE = -16;
    public const long WS_CAPTION = 0x00C00000L;
    public const uint WM_NULL = 0x0000;
    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public const uint MONITOR_DEFAULTTOPRIMARY = 1;
    public static readonly IntPtr HWND_BROADCAST = (IntPtr)0xFFFF;

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public Native.RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    public static extern UIntPtr SHAppBarMessage(uint message, ref APPBARDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll")]
    public static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int command);

    // Posts the request: never blocks on a hung or dying target thread.
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindowAsync(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SendNotifyMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeoutMs, out IntPtr result);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern void SwitchToThisWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool altTab);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(Native.POINT point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetDoubleClickTime();
}
```

- [ ] **Step 6: Create `src/PCustom.App/Shell/ForegroundReader.cs`**

```csharp
using System.Runtime.InteropServices;
using System.Text;
using PCustom.App.Interop;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

/// <summary>Reads the foreground window for <see cref="FullscreenPolicy"/>; shared by the edge widget and the dock.</summary>
internal static class ForegroundReader
{
    public static ForegroundInfo? Read()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        var cls = new StringBuilder(256);
        Native.GetClassName(fg, cls, cls.Capacity);
        Native.GetWindowThreadProcessId(fg, out var pid);
        // Extended frame bounds exclude the invisible resize borders that GetWindowRect includes.
        if (Native.DwmGetWindowAttribute(fg, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r,
                Marshal.SizeOf<Native.RECT>()) != 0)
        {
            Native.GetWindowRect(fg, out r);
        }
        var style = (long)Native.GetWindowLongPtr(fg, TaskbarNative.GWL_STYLE);
        return new ForegroundInfo(cls.ToString(), pid == Environment.ProcessId, Native.IsWindowVisible(fg),
            Native.IsIconic(fg), new PixelRect(r.Left, r.Top, r.Right, r.Bottom))
        {
            IsMaximized = TaskbarNative.IsZoomed(fg),
            HasCaption = (style & TaskbarNative.WS_CAPTION) == TaskbarNative.WS_CAPTION,
        };
    }

    /// <summary>Monitor rectangle and work area (physical pixels) of the primary monitor.</summary>
    public static (PixelRect Monitor, PixelRect WorkArea) Primary()
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(TaskbarNative.MonitorFromPoint(default, TaskbarNative.MONITOR_DEFAULTTOPRIMARY), ref info);
        var m = info.rcMonitor;
        var w = info.rcWork;
        return (new PixelRect(m.Left, m.Top, m.Right, m.Bottom), new PixelRect(w.Left, w.Top, w.Right, w.Bottom));
    }

    public static string Describe(ForegroundInfo? foreground) =>
        // Class names only, never titles: titles can carry message or document contents.
        foreground is { } f
            ? $"fg class={f.ClassName} own={f.IsOwnWindow} visible={f.IsVisible} minimized={f.IsMinimized} " +
              $"maximized={f.IsMaximized} caption={f.HasCaption} bounds={f.Bounds.Left},{f.Bounds.Top}-{f.Bounds.Right},{f.Bounds.Bottom}"
            : "fg none";
}
```

- [ ] **Step 7: Use it in `EdgeWindow`**

In `src/PCustom.App/Shell/EdgeWindow.xaml.cs`:
1. Delete the whole `private static ForegroundInfo? ReadForeground()` method.
2. In `UpdateFullscreen`, replace `var foreground = ReadForeground();` with `var foreground = ForegroundReader.Read();`.
3. Replace the log statement and its comment
```csharp
        // Class names only, never titles: titles can carry message or document contents.
        Log.Info($"fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} monitor={Fmt(monitor)} " +
            (foreground is { } f
                ? $"fg class={f.ClassName} own={f.IsOwnWindow} visible={f.IsVisible} minimized={f.IsMinimized} bounds={Fmt(f.Bounds)}"
                : "fg none"));
```
with
```csharp
        Log.Info($"fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} monitor={Fmt(monitor)} " +
            ForegroundReader.Describe(foreground));
```
Keep `using System.Text;`/`using System.Runtime.InteropServices;` only if the compiler still needs them (`MonitorBounds` uses `Marshal`).

- [ ] **Step 8: Build and run all tests**

Run: `dotnet build PCustom.sln --nologo` then `dotnet test tests/PCustom.Tests --nologo`
Expected: `0 Errores`; `Correctas! - Con error: 0`.

- [ ] **Step 9: Verify in the running app**

Run `powershell -ExecutionPolicy Bypass -File scripts\dev-register.ps1 -Launch`, wait 5 s, read the log. Expected: `startup`, no `ERROR`. If a fullscreen line appears it now contains `maximized=... caption=...`.

- [ ] **Step 10: Commit**

```bash
git add src/PCustom.Core/Shell/FullscreenPolicy.cs tests/PCustom.Tests/FullscreenPolicyMaximizedTests.cs src/PCustom.App/Interop/TaskbarNative.cs src/PCustom.App/Shell/ForegroundReader.cs src/PCustom.App/Shell/EdgeWindow.xaml.cs
git commit -m "fix(shell): maximized or captioned windows never count as fullscreen

With the native taskbar on auto-hide a maximized window covers the whole
monitor. ForegroundInfo now carries IsMaximized and HasCaption, and the
foreground read moves to a ForegroundReader shared with the dock.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Dock settings (off by default)

**Files:**
- Create: `src/PCustom.Core/Settings/DockSettings.cs`
- Modify: `src/PCustom.Core/Settings/AppSettings.cs`, `src/PCustom.Core/Settings/SettingsStore.cs`
- Test: `tests/PCustom.Tests/DockSettingsTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class DockSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-dock-" + Guid.NewGuid());
    private string PathJson => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Dock_is_off_and_unseeded_by_default()
    {
        var s = new SettingsStore(PathJson).Load();
        Assert.False(s.Dock.Enabled);
        Assert.Null(s.Dock.Pins);
    }

    [Fact]
    public void Phase_one_file_without_dock_section_loads_with_dock_off()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, """{ "Edge": "Left", "LaunchAtStartup": true, "Modules": { "whatsapp": true } }""");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, s.Edge);
        Assert.False(s.Dock.Enabled);
    }

    [Fact]
    public void Explicit_null_dock_section_becomes_defaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, """{ "Edge": "Right", "Modules": {}, "Dock": null }""");
        Assert.False(new SettingsStore(PathJson).Load().Dock.Enabled);
    }

    [Fact]
    public void Dock_settings_round_trip_with_readable_kinds()
    {
        var store = new SettingsStore(PathJson);
        var s = store.Load();
        s.Dock.Enabled = true;
        s.Dock.Pins = new List<PinnedApp>
        {
            new(PinKind.AppId, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
            new(PinKind.Shortcut, @"C:\pins\Brave.lnk"),
        };
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.True(loaded.Dock.Enabled);
        Assert.Equal(s.Dock.Pins, loaded.Dock.Pins);
        Assert.Contains("\"AppId\"", File.ReadAllText(PathJson));
    }
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~DockSettingsTests"`
Expected: build error `CS1061` (`AppSettings` has no `Dock`).

- [ ] **Step 3: Create `src/PCustom.Core/Settings/DockSettings.cs`**

```csharp
namespace PCustom.Core.Settings;

public enum PinKind { Shortcut, AppId }

/// <summary>
/// One pinned app. <see cref="Target"/> is a .lnk path for <see cref="PinKind.Shortcut"/> and an
/// AppUserModelID (e.g. <c>Microsoft.WindowsTerminal_8wekyb3d8bbwe!App</c>) for <see cref="PinKind.AppId"/>.
/// </summary>
public sealed record PinnedApp(PinKind Kind, string Target);

public sealed class DockSettings
{
    /// <summary>
    /// Off by default so that missing, corrupt or reset settings always leave the native taskbar
    /// visible; the user turns it on in settings.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>Pinned apps in display order; null until seeded from the Windows taskbar pins.</summary>
    public List<PinnedApp>? Pins { get; set; }
}
```

- [ ] **Step 4: Add the property to `AppSettings`**

In `src/PCustom.Core/Settings/AppSettings.cs`, after `public bool LaunchAtStartup { get; set; } = true;` add:
```csharp

    public DockSettings Dock { get; set; } = new();
```

- [ ] **Step 5: Repair an explicit null in `SettingsStore.Load`**

In `src/PCustom.Core/Settings/SettingsStore.cs`, after the line that clamps `s.Offset` (inside the successful-deserialize branch, before `return s;`) add:
```csharp
                // An explicit null (hand-edited file) means "no dock settings": defaults, dock off.
                s.Dock ??= new DockSettings();
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~DockSettingsTests"`
Expected: `Correctas! - Con error: 0, Superado: 4`. Then the full suite: `dotnet test tests/PCustom.Tests --nologo` → `Con error: 0`.

- [ ] **Step 7: Commit**

```bash
git add src/PCustom.Core/Settings/DockSettings.cs src/PCustom.Core/Settings/AppSettings.cs src/PCustom.Core/Settings/SettingsStore.cs tests/PCustom.Tests/DockSettingsTests.cs
git commit -m "feat(core): dock settings, off by default, with pinned apps

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Widget/dock coexistence on the primary bottom edge + clock text

While the dock is enabled it owns the primary monitor's bottom edge. A widget the user placed there is shown on the Right edge of the same monitor instead; the saved setting is untouched.

**Files:**
- Create: `src/PCustom.Core/Shell/DockCoexistence.cs`, `src/PCustom.Core/Dock/DockText.cs`
- Test: `tests/PCustom.Tests/DockTextTests.cs` (contains `DockTextTests` and `DockCoexistenceTests`)
- Modify: `src/PCustom.App/Shell/EdgeWindow.xaml.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using System.Globalization;
using PCustom.Core.Dock;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class DockTextTests
{
    [Fact]
    public void Formats_do_not_depend_on_the_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var t = new DateTime(2026, 11, 2, 7, 5, 9);
            Assert.Equal("07:05", DockText.Time(t));
            Assert.Equal("02/11/2026", DockText.Date(t));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Next_minute_delay()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), DockText.UntilNextMinute(new DateTime(2026, 1, 1, 10, 0, 59, 500)));
        Assert.Equal(TimeSpan.FromSeconds(60), DockText.UntilNextMinute(new DateTime(2026, 1, 1, 10, 0, 0)));
    }
}

public class DockCoexistenceTests
{
    [Fact]
    public void Bottom_of_the_primary_goes_right_while_the_dock_is_on()
    {
        Assert.Equal(EdgeSide.Right, DockCoexistence.WidgetEdge(EdgeSide.Bottom, onPrimary: true, dockEnabled: true));
    }

    [Theory]
    [InlineData(EdgeSide.Bottom, false, true)]
    [InlineData(EdgeSide.Bottom, true, false)]
    [InlineData(EdgeSide.Top, true, true)]
    [InlineData(EdgeSide.Left, true, true)]
    [InlineData(EdgeSide.Right, true, true)]
    public void Everything_else_is_kept(EdgeSide edge, bool onPrimary, bool dockEnabled) =>
        Assert.Equal(edge, DockCoexistence.WidgetEdge(edge, onPrimary, dockEnabled));
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~DockTextTests|FullyQualifiedName~DockCoexistenceTests"`
Expected: build error `CS0103`/`CS0234` (missing `DockText`, `DockCoexistence`).

- [ ] **Step 3: Create `src/PCustom.Core/Shell/DockCoexistence.cs`**

```csharp
using PCustom.Core.Settings;

namespace PCustom.Core.Shell;

public static class DockCoexistence
{
    /// <summary>
    /// The dock owns the bottom edge of the primary monitor (its reveal zone and its surface). While
    /// it is enabled, an edge widget asked to sit there goes to the right edge instead; every other
    /// placement is kept.
    /// </summary>
    public static EdgeSide WidgetEdge(EdgeSide requested, bool onPrimary, bool dockEnabled) =>
        dockEnabled && onPrimary && requested == EdgeSide.Bottom ? EdgeSide.Right : requested;
}
```

- [ ] **Step 4: Create `src/PCustom.Core/Dock/DockText.cs`**

```csharp
using System.Globalization;

namespace PCustom.Core.Dock;

/// <summary>Clock texts, fixed formats independent of the current culture.</summary>
public static class DockText
{
    public static string Time(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Date(DateTime t) => t.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Delay until the next minute boundary, so the clock flips on time.</summary>
    public static TimeSpan UntilNextMinute(DateTime now) =>
        TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond);
}
```

- [ ] **Step 5: Run the tests**

Run: same filter as Step 2. Expected: `Correctas! - Con error: 0, Superado: 8`.

- [ ] **Step 6: Make `EdgeWindow` use the effective edge**

In `src/PCustom.App/Shell/EdgeWindow.xaml.cs`:
1. Add, just above `private bool AlongVertical =>`:
```csharp
    // The dock owns the primary monitor's bottom edge while it is enabled; the saved edge is kept.
    private EdgeSide Edge => DockCoexistence.WidgetEdge(_settings.Edge, _monitor is { IsPrimary: true }, _settings.Dock.Enabled);
```
2. Replace **every read** of `_settings.Edge` in the file with `Edge` (at `HEAD 6325beb` there are 8: the `EdgeHitTest.IsHovering` call, `AlongVertical`, `ClosedOffset`, the two `switch`es on the edge, the `VerticalAlignment` line, `EdgePlacement.PanelRect(...)`, `EdgePlacement.StripRect(...)`). **Do not** change the assignment `_settings.Edge = edge;` in `SnapTo`.

Check: `grep -n "_settings.Edge" src/PCustom.App/Shell/EdgeWindow.xaml.cs` must print only the assignment line(s) and the line defining `Edge`.

- [ ] **Step 7: Build, test, commit**

Run: `dotnet build PCustom.sln --nologo` (`0 Errores`) and `dotnet test tests/PCustom.Tests --nologo` (`Con error: 0`).
```bash
git add src/PCustom.Core/Shell/DockCoexistence.cs src/PCustom.Core/Dock/DockText.cs tests/PCustom.Tests/DockTextTests.cs src/PCustom.App/Shell/EdgeWindow.xaml.cs
git commit -m "feat(shell): widget yields the primary bottom edge to the dock; dock clock text

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 6: Taskbar guard file

**Files:**
- Create: `src/PCustom.Core/Dock/TaskbarGuard.cs`
- Test: `tests/PCustom.Tests/TaskbarGuardTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TaskbarGuardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-guard-" + Guid.NewGuid());
    private string GuardPath => Path.Combine(_dir, "PCustom", TaskbarGuardFile.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Missing_guard_reads_as_null_and_restores_the_fallback()
    {
        Assert.Null(TaskbarGuardFile.Read(GuardPath));
        Assert.Equal(0, TaskbarGuardFile.StateToRestore(null));
    }

    [Fact]
    public void Round_trip_keeps_the_original_state()
    {
        var at = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        TaskbarGuardFile.Write(GuardPath, new TaskbarGuard(3, 1234, at));
        var g = TaskbarGuardFile.Read(GuardPath);
        Assert.Equal(new TaskbarGuard(3, 1234, at), g);
        Assert.Equal(3, TaskbarGuardFile.StateToRestore(g));
        Assert.False(File.Exists(GuardPath + ".tmp"));
    }

    [Fact]
    public void Corrupt_guard_still_counts_and_restores_the_fallback()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(GuardPath)!);
        File.WriteAllText(GuardPath, "{ torn");
        var g = TaskbarGuardFile.Read(GuardPath);
        Assert.NotNull(g);
        Assert.Equal(TaskbarGuardFile.UnknownState, g!.OriginalState);
        Assert.Equal(TaskbarGuardFile.FallbackState, TaskbarGuardFile.StateToRestore(g));
    }

    [Fact]
    public void Delete_removes_it_and_tolerates_a_missing_file()
    {
        TaskbarGuardFile.Write(GuardPath, new TaskbarGuard(2, 1, DateTime.UtcNow));
        TaskbarGuardFile.Delete(GuardPath);
        Assert.False(File.Exists(GuardPath));
        TaskbarGuardFile.Delete(GuardPath);
    }

    [Fact]
    public void Candidate_paths_include_the_msix_redirected_copies()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Packages", "PCustom_vv8hhyfc46ywj"));
        Directory.CreateDirectory(Path.Combine(_dir, "Packages", "Other_123"));
        var paths = TaskbarGuardFile.CandidatePaths(_dir);
        Assert.Equal(new[]
        {
            Path.Combine(_dir, "PCustom", TaskbarGuardFile.FileName),
            Path.Combine(_dir, "Packages", "PCustom_vv8hhyfc46ywj", "LocalCache", "Local", "PCustom", TaskbarGuardFile.FileName),
        }, paths);
    }
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~TaskbarGuardTests"`
Expected: build error (`TaskbarGuard` not found).

- [ ] **Step 3: Create `src/PCustom.Core/Dock/TaskbarGuard.cs`**

```csharp
using System.Text.Json;

namespace PCustom.Core.Dock;

/// <summary>
/// Written before the native taskbar is hidden and deleted after it is restored. Its presence on
/// disk means "the native taskbar may be hidden by PCustom": whoever finds it (normal exit, the
/// watchdog, the next start, the rescue command) restores <see cref="OriginalState"/>.
/// </summary>
/// <param name="OriginalState">ABM_GETSTATE value before hiding (ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2).</param>
public sealed record TaskbarGuard(int OriginalState, int Pid, DateTime HiddenAtUtc);

public static class TaskbarGuardFile
{
    public const string FileName = "taskbar-guard.json";
    public const int UnknownState = -1;

    /// <summary>
    /// No ABS_AUTOHIDE: taskbar always shown. Windows 11 reports 0 for its default taskbar (ABM_GETSTATE
    /// measured on the target machine, 2026-11-02), so 0 is also the value to set back.
    /// </summary>
    public const int FallbackState = 0;

    /// <summary>Atomic write (temp file + move), so a crash mid-write never leaves a torn guard.</summary>
    public static void Write(string path, TaskbarGuard guard)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(guard));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Null when there is no guard. A guard that exists but cannot be read or parsed still counts:
    /// it comes back with <see cref="UnknownState"/>, so the taskbar is restored to the fallback.
    /// </summary>
    public static TaskbarGuard? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<TaskbarGuard>(File.ReadAllText(path))
                ?? new TaskbarGuard(UnknownState, 0, DateTime.MinValue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new TaskbarGuard(UnknownState, 0, DateTime.MinValue);
        }
    }

    public static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind, it only causes one redundant restore at the next start.
        }
    }

    /// <summary>The state to restore: the recorded one, or the fallback when it is unknown.</summary>
    public static int StateToRestore(TaskbarGuard? guard) =>
        guard is { OriginalState: >= 0 } g ? g.OriginalState : FallbackState;

    /// <summary>
    /// Every place a guard can be: the unpackaged path, and the MSIX-redirected copy under each
    /// <c>Packages\PCustom_*</c> folder (a packaged process writing to %LocalAppData% lands there,
    /// an unpackaged rescue process does not).
    /// </summary>
    public static IReadOnlyList<string> CandidatePaths(string localAppData)
    {
        var paths = new List<string> { Path.Combine(localAppData, "PCustom", FileName) };
        var packages = Path.Combine(localAppData, "Packages");
        try
        {
            if (Directory.Exists(packages))
            {
                foreach (var dir in Directory.GetDirectories(packages, "PCustom_*"))
                    paths.Add(Path.Combine(dir, "LocalCache", "Local", "PCustom", FileName));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The unpackaged path is still checked.
        }
        return paths;
    }
}
```

- [ ] **Step 4: Run the tests**

Expected: `Correctas! - Con error: 0, Superado: 5`.

- [ ] **Step 5: Commit**

```bash
git add src/PCustom.Core/Dock/TaskbarGuard.cs tests/PCustom.Tests/TaskbarGuardTests.cs
git commit -m "feat(core): taskbar guard file with corrupt-tolerant read and MSIX candidate paths

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 7: Recovery primitives, `--restore-taskbar`, rescue script, startup restore

Everything that brings the taskbar back exists and is verified **before** anything can hide it.

**Files:**
- Create: `src/PCustom.App/Dock/TaskbarRecovery.cs`, `scripts/restore-taskbar.ps1`
- Modify: `src/PCustom.App/App.xaml.cs`, `scripts/dev-register.ps1`

- [ ] **Step 1: Create `src/PCustom.App/Dock/TaskbarRecovery.cs`**

```csharp
using System.IO;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Thread-agnostic native-taskbar primitives and the guard-driven restore used by every safety
/// path: normal exit, the next start, the watchdog and the <c>--restore-taskbar</c> rescue.
/// </summary>
internal static class TaskbarRecovery
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Where this process writes its guard (MSIX redirects it when packaged).</summary>
    public static string OwnGuardPath => TaskbarGuardFile.CandidatePaths(LocalAppData)[0];

    /// <summary>
    /// Explorer's primary taskbar. ManagedShell's tray service registers its own Shell_TrayWnd in
    /// our process, so the match is by owner: the process that owns the shell (desktop) window.
    /// </summary>
    public static IntPtr FindExplorerTray()
    {
        var shell = TaskbarNative.GetShellWindow();
        if (shell == IntPtr.Zero) return IntPtr.Zero;
        Native.GetWindowThreadProcessId(shell, out var shellPid);
        var h = IntPtr.Zero;
        while ((h = TaskbarNative.FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == shellPid) return h;
        }
        return IntPtr.Zero;
    }

    public static int GetState(IntPtr tray)
    {
        var abd = new TaskbarNative.APPBARDATA { cbSize = Marshal.SizeOf<TaskbarNative.APPBARDATA>(), hWnd = tray };
        return (int)TaskbarNative.SHAppBarMessage(TaskbarNative.ABM_GETSTATE, ref abd);
    }

    public static void SetState(IntPtr tray, int state)
    {
        var abd = new TaskbarNative.APPBARDATA
        {
            cbSize = Marshal.SizeOf<TaskbarNative.APPBARDATA>(),
            hWnd = tray,
            lParam = (IntPtr)state,
        };
        TaskbarNative.SHAppBarMessage(TaskbarNative.ABM_SETSTATE, ref abd);
    }

    /// <summary>
    /// Shows explorer's taskbar without blocking (posted, not sent). Safe from any thread, including
    /// an unhandled-exception handler. Leaves the auto-hide state and the guard for a full restore.
    /// </summary>
    public static void EmergencyShow()
    {
        try
        {
            var tray = FindExplorerTray();
            if (tray != IntPtr.Zero) TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_SHOWNA);
        }
        catch (Exception)
        {
            // Last-chance path while the process is dying: nothing left to report to.
        }
    }

    /// <summary>
    /// Restores the native taskbar if any guard is on disk (or always, with
    /// <paramref name="force"/>): auto-hide state back to the recorded value, window shown,
    /// guards deleted. <paramref name="broadcastTaskbarCreated"/> makes apps re-add their tray icons
    /// to explorer after our tray service died without handing them back. Guards are kept when
    /// explorer's taskbar does not exist yet, so a later attempt still restores.
    /// Must not run while this process's own tray service is alive (ABM messages would go to it).
    /// </summary>
    public static bool RestoreFromGuards(bool broadcastTaskbarCreated, bool force)
    {
        var found = new List<(string Path, TaskbarGuard Guard)>();
        foreach (var path in TaskbarGuardFile.CandidatePaths(LocalAppData))
        {
            if (TaskbarGuardFile.Read(path) is { } g) found.Add((path, g));
        }
        if (found.Count == 0 && !force) return false;

        var newest = found.OrderByDescending(f => f.Guard.HiddenAtUtc).Select(f => f.Guard).FirstOrDefault();
        var state = TaskbarGuardFile.StateToRestore(newest);
        var tray = FindExplorerTray();
        if (tray == IntPtr.Zero)
        {
            Log.Info($"taskbar restore: explorer taskbar not found, {found.Count} guard(s) kept");
            return found.Count > 0;
        }

        SetState(tray, state);
        TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_SHOWNA);
        if (broadcastTaskbarCreated)
        {
            TaskbarNative.SendNotifyMessage(TaskbarNative.HWND_BROADCAST,
                TaskbarNative.RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        }
        foreach (var (path, _) in found) TaskbarGuardFile.Delete(path);
        Log.Info($"taskbar restore: state={state} guards={found.Count} force={force} broadcast={broadcastTaskbarCreated}");
        return true;
    }

    /// <summary>
    /// <c>PCustom.App.exe --restore-taskbar</c>: stops every other PCustom process (a running dock
    /// would hide the taskbar again; a hung one would block the AppBar messages), then restores.
    /// </summary>
    public static void RunRescue()
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("PCustom.App"))
        {
            using (p)
            {
                if (p.Id == Environment.ProcessId) continue;
                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Log.Error("rescue: kill", ex);
                }
            }
        }
        RestoreFromGuards(broadcastTaskbarCreated: true, force: true);
    }

    /// <summary>True when any guard is on disk, i.e. PCustom may be hiding the taskbar.</summary>
    public static bool AnyGuard() =>
        TaskbarGuardFile.CandidatePaths(LocalAppData).Any(File.Exists);
}
```

- [ ] **Step 2: Wire the rescue mode, the crash handler and the startup restore in `App.OnStartup`**

In `src/PCustom.App/App.xaml.cs`:
1. As the **first statements** of `OnStartup` (before the `Mutex`):
```csharp
        // Helper modes run before the single-instance check: they must work while PCustom runs.
        if (e.Args.Length > 0 && e.Args[0] == "--restore-taskbar")
        {
            Log.Info("rescue: --restore-taskbar");
            TaskbarRecovery.RunRescue();
            Shutdown();
            return;
        }
```
2. Right after the existing `DispatcherUnhandledException += ...;` block:
```csharp
        // The process is going down: show the native taskbar now without blocking; the watchdog or
        // the next start completes the restore from the guard file.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("fatal", args.ExceptionObject as Exception ?? new InvalidOperationException("non-exception throw"));
            TaskbarRecovery.EmergencyShow();
        };

        // A previous run that died with the native taskbar hidden left a guard behind.
        if (TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false))
            Log.Info("startup: restored the native taskbar left hidden by a previous run");
```

- [ ] **Step 3: Create `scripts/restore-taskbar.ps1`**

```powershell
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
```

- [ ] **Step 4: Make `dev-register.ps1` restore after killing PCustom**

Killing the main process and the watchdog together skips every in-process restore. In `scripts/dev-register.ps1`, right after
```powershell
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
```
add
```powershell
# Killing PCustom (dock + watchdog) skips its own restore; bring the native taskbar back if it was hidden.
& (Join-Path $PSScriptRoot 'restore-taskbar.ps1')
```
(`restore-taskbar.ps1` is a no-op when there is no guard and the taskbar is visible; it prints `restored=True state=0`.)

- [ ] **Step 5: Build**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`.

- [ ] **Step 6: Verify the startup restore with a fabricated guard (taskbar stays visible throughout)**

```powershell
$d = (Get-ChildItem "$env:LOCALAPPDATA\Packages\PCustom_*\LocalCache\Local\PCustom" -Directory | Select-Object -First 1).FullName
Set-Content "$d\taskbar-guard.json" '{"OriginalState":0,"Pid":1,"HiddenAtUtc":"2026-11-02T00:00:00Z"}'
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `guard: ...taskbar-guard.json -> {...}`. Then
```powershell
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process "shell:AppsFolder\PCustom_vv8hhyfc46ywj!App"; Start-Sleep -Seconds 5
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
(Not `dev-register.ps1` here: it would run the rescue script and delete the guard first.) Expected: `guard: none`, `visible=True abmState=0`, and in the log `taskbar restore: state=0 guards=1 force=False broadcast=True` and `startup: restored the native taskbar left hidden by a previous run`.

- [ ] **Step 7: Verify `--restore-taskbar` and the script (no-op path)**

```powershell
& "$PWD\artifacts\pkg\PCustom.App.exe" --restore-taskbar; Start-Sleep -Seconds 3
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `process: none` (the rescue stopped the running PCustom), `visible=True abmState=0`, `guard: none`. The unpackaged log `%LocalAppData%\PCustom\logs\pcustom-*.log` contains `rescue: --restore-taskbar` and `taskbar restore: state=0 guards=0 force=True broadcast=True`.
Then `powershell -ExecutionPolicy Bypass -File scripts\restore-taskbar.ps1` → `restored=True state=0`, taskbar still visible, explorer **not** restarted (its pid unchanged: compare `(Get-Process explorer).Id` before/after).
Relaunch: `powershell -ExecutionPolicy Bypass -File scripts\dev-register.ps1 -Launch`.

- [ ] **Step 8: Commit**

```bash
git add src/PCustom.App/Dock/TaskbarRecovery.cs src/PCustom.App/App.xaml.cs scripts/restore-taskbar.ps1 scripts/dev-register.ps1
git commit -m "feat(dock): taskbar recovery: startup restore from guards, --restore-taskbar, rescue script

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 8: Watchdog process

**Files:**
- Create: `src/PCustom.App/Dock/Watchdog.cs`
- Modify: `src/PCustom.App/App.xaml.cs`

- [ ] **Step 1: Create `src/PCustom.App/Dock/Watchdog.cs`**

```csharp
using System.ComponentModel;
using System.Diagnostics;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Dock;

/// <summary>
/// A second PCustom.App process (<c>--watchdog &lt;pid&gt; &lt;hwnd&gt;</c>) that restores the native taskbar
/// when the main process dies in a way no in-process handler sees (kill, FailFast, stack overflow)
/// or when its UI thread hangs while the taskbar is hidden.
/// </summary>
internal static class Watchdog
{
    public const string Arg = "--watchdog";
    private const int PollMs = 2000;
    private const uint PingTimeoutMs = 2000;
    private const int HungPingsBeforeKill = 5;

    /// <summary>Starts the watchdog for this process; <paramref name="uiWindow"/> is pinged for hangs.</summary>
    public static void Start(IntPtr uiWindow)
    {
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
            using var p = Process.Start(new ProcessStartInfo(exe,
                $"{Arg} {Environment.ProcessId} {uiWindow.ToInt64()}") { UseShellExecute = false });
            Log.Info($"watchdog started pid={p?.Id}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // The in-process handlers and the next start still restore; the dock keeps working.
            Log.Error("watchdog start", ex);
        }
    }

    public static void Run(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], out var pid) || !long.TryParse(args[2], out var hwndValue))
        {
            Log.Info("watchdog: bad arguments");
            return;
        }
        var hwnd = (IntPtr)hwndValue;
        Process parent;
        try
        {
            parent = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false);
            return;
        }

        Log.Info($"watchdog: watching pid={pid}");
        using (parent)
        {
            var hung = 0;
            while (!parent.WaitForExit(PollMs))
            {
                hung = Responds(hwnd) ? 0 : hung + 1;
                if (hung < HungPingsBeforeKill) continue;
                hung = 0;
                // A hang only becomes an emergency while the native taskbar is hidden.
                if (!TaskbarRecovery.AnyGuard()) continue;
                Log.Info("watchdog: UI thread hung with the taskbar hidden; terminating PCustom");
                try
                {
                    parent.Kill();
                    parent.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    Log.Error("watchdog: kill", ex);
                }
                break;
            }
        }

        // Normal exit already deleted the guard, so this is a no-op then.
        TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false);
        Log.Info("watchdog: done");
    }

    private static bool Responds(IntPtr hwnd)
    {
        // A destroyed window during shutdown is not a hang.
        if (!TaskbarNative.IsWindow(hwnd)) return true;
        return TaskbarNative.SendMessageTimeout(hwnd, TaskbarNative.WM_NULL, IntPtr.Zero, IntPtr.Zero,
            TaskbarNative.SMTO_ABORTIFHUNG, PingTimeoutMs, out _) != IntPtr.Zero;
    }
}
```

- [ ] **Step 2: Add the watchdog mode to `App.OnStartup`**

Right after the `--restore-taskbar` block (still before the `Mutex`):
```csharp
        if (e.Args.Length > 0 && e.Args[0] == Watchdog.Arg)
        {
            Watchdog.Run(e.Args);
            Shutdown();
            return;
        }
```
`Watchdog.Start` is called by `DockHost` (Task 16) only when the dock starts.

- [ ] **Step 3: Build**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`.

- [ ] **Step 4: Verify the watchdog against a throwaway process (taskbar untouched)**

```powershell
$n = Start-Process notepad -PassThru; Start-Sleep -Seconds 1
$w = Start-Process "$PWD\artifacts\pkg\PCustom.App.exe" -ArgumentList "--watchdog $($n.Id) 0" -PassThru
Start-Sleep -Seconds 5; Get-Process -Id $w.Id -ErrorAction SilentlyContinue | Select-Object Id
Stop-Process -Id $n.Id; Start-Sleep -Seconds 4; Get-Process -Id $w.Id -ErrorAction SilentlyContinue
```
(Run `dotnet publish` first via `scripts\dev-register.ps1` so `artifacts\pkg` has this build.) Expected: the watchdog is alive while notepad runs (first `Get-Process` prints its Id), and gone ≤ 4 s after notepad exits (second prints nothing). Unpackaged log: `watchdog: watching pid=<notepad pid>` then `watchdog: done`; no `taskbar restore` line (no guard).

- [ ] **Step 5: Commit**

```bash
git add src/PCustom.App/Dock/Watchdog.cs src/PCustom.App/App.xaml.cs
git commit -m "feat(dock): watchdog process restores the taskbar when PCustom dies or hangs

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 9: TaskbarHider (guard first, dry-run capable)

Not wired yet; exercised in Task 16 (dry-run) and Task 17 (real).

**Files:**
- Create: `src/PCustom.App/Dock/TaskbarHider.cs`

- [ ] **Step 1: Create `src/PCustom.App/Dock/TaskbarHider.cs`**

```csharp
using System.IO;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Hides explorer's primary taskbar and keeps it hidden: sets the shell-wide auto-hide state (so the
/// work area spans the whole monitor and maximized windows use the full height) and hides the
/// primary Shell_TrayWnd. Secondary taskbars are left alone; they follow the shared auto-hide state.
/// Invariant: the taskbar is never hidden unless a guard file is on disk first.
/// </summary>
internal sealed class TaskbarHider
{
    private readonly bool _dryRun;
    private readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _wantHidden;
    private IntPtr _tray;
    private int _originalState = TaskbarGuardFile.UnknownState;

    public TaskbarHider(bool dryRun)
    {
        _dryRun = dryRun;
        _monitor.Tick += (_, _) => Enforce();
    }

    public bool IsHiding => _wantHidden;

    public void Hide()
    {
        if (_wantHidden) return;
        _wantHidden = true;
        _tray = IntPtr.Zero;
        Enforce();
        if (_wantHidden) _monitor.Start();
    }

    /// <summary>
    /// Idempotent: (re)applies auto-hide when explorer's taskbar window is new (first run, or explorer
    /// restarted) and hides the window whenever explorer shows it again. Runs every 200 ms and on
    /// TaskbarCreated.
    /// </summary>
    public void Enforce()
    {
        if (!_wantHidden) return;
        var tray = TaskbarRecovery.FindExplorerTray();
        if (tray == IntPtr.Zero) return; // explorer not up yet (sign-in) or restarting

        if (tray != _tray)
        {
            if (_originalState == TaskbarGuardFile.UnknownState)
            {
                var state = TaskbarRecovery.GetState(tray);
                if (!_dryRun && !TryWriteGuard(state)) return;
                _originalState = state;
            }
            _tray = tray;
            if (_dryRun)
            {
                Log.Info($"taskbar dry-run: would hide tray 0x{tray.ToInt64():X} (state {_originalState})");
                return;
            }
            TaskbarRecovery.SetState(tray, _originalState | TaskbarNative.ABS_AUTOHIDE);
            Log.Info($"taskbar hidden: tray 0x{tray.ToInt64():X} original state {_originalState}");
        }

        if (_dryRun) return;
        if (Native.IsWindowVisible(tray)) TaskbarNative.ShowWindowAsync(tray, TaskbarNative.SW_HIDE);
    }

    private bool TryWriteGuard(int state)
    {
        try
        {
            TaskbarGuardFile.Write(TaskbarRecovery.OwnGuardPath,
                new TaskbarGuard(state, Environment.ProcessId, DateTime.UtcNow));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No guard, no hiding: a crash would leave nothing to restore from.
            Log.Error("taskbar guard write; staying visible", ex);
            _wantHidden = false;
            _monitor.Stop();
            return false;
        }
    }

    /// <summary>
    /// Shows the native taskbar again with its original state and deletes the guard. Call only after
    /// ManagedShell is disposed, so the AppBar message reaches explorer directly.
    /// </summary>
    public void Restore()
    {
        _monitor.Stop();
        if (!_wantHidden) return;
        _wantHidden = false;
        _tray = IntPtr.Zero;
        if (_dryRun)
        {
            Log.Info("taskbar dry-run: would restore");
            return;
        }
        TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: false, force: true);
        _originalState = TaskbarGuardFile.UnknownState;
    }
}
```

- [ ] **Step 2: Build and commit**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`.
```bash
git add src/PCustom.App/Dock/TaskbarHider.cs
git commit -m "feat(dock): guard-first taskbar hider with 200 ms re-hide and dry-run mode

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 10: Dock geometry

**Files:**
- Create: `src/PCustom.Core/Dock/DockGeometry.cs`
- Test: `tests/PCustom.Tests/DockGeometryTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using PCustom.Core.Dock;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class DockGeometryTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect AutoHideWorkArea = new(0, 0, 1920, 1080);
    private static readonly PixelRect TaskbarWorkArea = new(0, 0, 1920, 1032);

    [Fact]
    public void Shown_dock_is_centered_above_the_bottom_with_margin()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 1);
        Assert.Equal(new PixelRect(660, 1016, 1260, 1072), r);
    }

    [Fact]
    public void Hidden_dock_starts_at_the_monitor_bottom()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 0);
        Assert.Equal(1080, r.Top);
        Assert.Equal(1136, r.Bottom);
    }

    [Fact]
    public void Half_reveal_interpolates_the_top()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 0.5);
        Assert.Equal(1048, r.Top);
    }

    [Fact]
    public void Scales_sizes_and_follows_the_work_area_when_the_native_taskbar_is_shown()
    {
        var r = DockGeometry.Place(TaskbarWorkArea, Monitor.Bottom, 600, 56, 8, 1.5, 1);
        Assert.Equal(900, r.Right - r.Left);
        Assert.Equal(84, r.Bottom - r.Top);
        Assert.Equal(1032 - 12, r.Bottom);
    }

    [Fact]
    public void Width_is_capped_to_keep_the_side_margins()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 5000, 56, 8, 1.0, 1);
        Assert.Equal(8, r.Left);
        Assert.Equal(1912, r.Right);
    }

    [Fact]
    public void Reveal_is_clamped()
    {
        Assert.Equal(1016, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, 3).Top);
        Assert.Equal(1080, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, -1).Top);
        Assert.Equal(1080, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, double.NaN).Top);
    }

    [Theory]
    [InlineData(500, 1079, true)]
    [InlineData(500, 1078, true)]
    [InlineData(500, 1077, false)]
    [InlineData(0, 1079, true)]
    [InlineData(1919, 1079, true)]
    [InlineData(1920, 1079, false)] // right-hand monitor
    [InlineData(-1, 1079, false)]   // left-hand monitor
    public void Reveal_zone_is_the_bottom_rows_of_the_monitor(int x, int y, bool expected) =>
        Assert.Equal(expected, DockGeometry.IsInRevealZone(x, y, Monitor, 2));

    [Theory]
    [InlineData(700, 1020, true)]
    [InlineData(700, 1075, true)]  // gap below the dock
    [InlineData(700, 1010, false)] // above
    [InlineData(650, 1040, false)] // left of it
    public void Shown_dock_hover_includes_the_gap_below(int x, int y, bool expected)
    {
        var dock = new PixelRect(660, 1016, 1260, 1072);
        Assert.Equal(expected, DockGeometry.IsOverShownDock(x, y, dock, Monitor));
    }
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~DockGeometryTests"` → build error (`DockGeometry` not found).

- [ ] **Step 3: Create `src/PCustom.Core/Dock/DockGeometry.cs`**

```csharp
using PCustom.Core.Shell;

namespace PCustom.Core.Dock;

/// <summary>
/// Where the dock sits on the primary monitor. Sizes come in DIPs and are scaled to physical pixels;
/// rectangles are physical pixels, right/bottom exclusive.
/// </summary>
public static class DockGeometry
{
    /// <summary>
    /// The dock rectangle, centered horizontally in <paramref name="workArea"/>.
    /// <paramref name="reveal"/> 1 puts it <paramref name="marginDip"/> above the work-area bottom;
    /// 0 puts its top at <paramref name="monitorBottom"/>, entirely below the visible screen.
    /// Values in between interpolate linearly (the caller applies easing).
    /// The width is capped so the dock keeps the margin on both sides.
    /// </summary>
    public static PixelRect Place(PixelRect workArea, int monitorBottom, double widthDip, double heightDip,
        double marginDip, double scale, double reveal)
    {
        var margin = Px(marginDip, scale);
        var maxWidth = Math.Max(0, workArea.Right - workArea.Left - 2 * margin);
        var width = Math.Min(Px(widthDip, scale), maxWidth);
        var height = Px(heightDip, scale);
        var left = workArea.Left + (workArea.Right - workArea.Left - width) / 2;
        var shownTop = workArea.Bottom - margin - height;
        var t = double.IsNaN(reveal) ? 0 : Math.Clamp(reveal, 0, 1);
        var top = (int)Math.Round(monitorBottom + (shownTop - monitorBottom) * t, MidpointRounding.AwayFromZero);
        return new PixelRect(left, top, left + width, top + height);
    }

    /// <summary>
    /// True when the cursor is in the bottom <paramref name="depthPx"/> rows of the monitor. The
    /// primary's bottom edge has no monitor below it, so a cursor pushed down stops there.
    /// </summary>
    public static bool IsInRevealZone(int x, int y, PixelRect monitor, int depthPx) =>
        x >= monitor.Left && x < monitor.Right && y >= monitor.Bottom - depthPx && y < monitor.Bottom;

    /// <summary>
    /// True when the cursor counts as hovering the shown dock: inside it, or in the gap between it
    /// and the bottom of the monitor (crossing that gap must not start the hide grace).
    /// </summary>
    public static bool IsOverShownDock(int x, int y, PixelRect dock, PixelRect monitor) =>
        x >= dock.Left && x < dock.Right && y >= dock.Top && y < monitor.Bottom;

    private static int Px(double dip, double scale) =>
        Math.Max(0, (int)Math.Round(dip * scale, MidpointRounding.AwayFromZero));
}
```

- [ ] **Step 4: Run the tests** → `Correctas! - Con error: 0, Superado: 17`.

- [ ] **Step 5: Commit**

```bash
git add src/PCustom.Core/Dock/DockGeometry.cs tests/PCustom.Tests/DockGeometryTests.cs
git commit -m "feat(core): dock geometry, reveal zone and over-dock hit test

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 11: Task grouping and click decisions

**Files:**
- Create: `src/PCustom.Core/Dock/TaskbarGrouping.cs`, `src/PCustom.Core/Dock/TaskbarClick.cs`
- Test: `tests/PCustom.Tests/TaskbarGroupingTests.cs`, `tests/PCustom.Tests/TaskbarClickTests.cs`

- [ ] **Step 1: Write the failing tests**

`tests/PCustom.Tests/TaskbarGroupingTests.cs`:
```csharp
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class TaskbarGroupingTests
{
    private const string ChromeExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string TerminalId = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
    private const string NotepadExe = @"C:\Windows\notepad.exe";
    private const string FrameHost = @"C:\Windows\System32\ApplicationFrameHost.exe";
    private static readonly PinnedApp Chrome = new(PinKind.Shortcut, @"C:\pins\Google Chrome.lnk");
    private static readonly PinnedApp Terminal = new(PinKind.AppId, TerminalId);
    private static readonly PinKey ChromePin = new(Chrome, null, ChromeExe);
    private static readonly PinKey TerminalPin = new(Terminal, TerminalId, null);

    private static WindowInfo W(nint h, string? appId, string? exe, bool minimized = false) => new(h, appId, exe, minimized);

    [Fact]
    public void Key_prefers_app_id_and_ignores_case()
    {
        Assert.Equal("aumid:" + TerminalId.ToLowerInvariant(), TaskbarGrouping.KeyFor(TerminalId, @"C:\x.exe"));
        Assert.Equal(@"path:c:\windows\notepad.exe", TaskbarGrouping.KeyFor("  ", NotepadExe));
        Assert.Equal("", TaskbarGrouping.KeyFor(null, null));
    }

    [Fact]
    public void Shortcut_pin_matches_windows_by_exe_even_when_they_carry_an_app_id()
    {
        // Chrome windows set their own AppUserModelID; the pinned .lnk only resolves to chrome.exe.
        Assert.True(TaskbarGrouping.Matches(ChromePin, W(1, "Chrome", ChromeExe.ToUpperInvariant())));
        Assert.True(TaskbarGrouping.Matches(TerminalPin, W(2, TerminalId.ToLowerInvariant(), @"C:\wt\WindowsTerminal.exe")));
        Assert.False(TaskbarGrouping.Matches(TerminalPin, W(3, null, NotepadExe)));
        Assert.False(TaskbarGrouping.Matches(new PinKey(Chrome, null, null), W(4, null, null)));
    }

    [Fact]
    public void Pins_come_first_with_their_windows_then_unpinned_apps_in_window_order()
    {
        var items = TaskbarGrouping.Build(
            new[] { ChromePin, TerminalPin },
            new[] { W(1, null, NotepadExe), W(2, "Chrome", ChromeExe), W(3, null, NotepadExe), W(4, "Chrome", ChromeExe) });

        Assert.Equal(3, items.Count);
        Assert.Equal(Chrome, items[0].Pin);
        Assert.Equal("pin:" + Chrome.Target, items[0].Key);
        Assert.Equal(new nint[] { 2, 4 }, items[0].Windows.Select(w => w.Handle));
        Assert.Equal(Terminal, items[1].Pin);
        Assert.False(items[1].IsRunning);
        Assert.Null(items[2].Pin);
        Assert.Equal(new nint[] { 1, 3 }, items[2].Windows.Select(w => w.Handle));
    }

    [Fact]
    public void Unpinned_packaged_apps_sharing_a_host_exe_stay_separate()
    {
        var items = TaskbarGrouping.Build(Array.Empty<PinKey>(),
            new[] { W(1, "App.A_1234567890abc!App", FrameHost), W(2, "App.B_1234567890abc!App", FrameHost) });
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public void Windows_without_any_key_are_separate_items()
    {
        var items = TaskbarGrouping.Build(Array.Empty<PinKey>(), new[] { W(7, null, null), W(8, "", " ") });
        Assert.Equal(new[] { "hwnd:7", "hwnd:8" }, items.Select(i => i.Key));
    }

    [Fact]
    public void A_window_goes_to_the_first_matching_pin_only()
    {
        var second = new PinKey(new PinnedApp(PinKind.Shortcut, @"C:\pins\Chrome profile 2.lnk"), null, ChromeExe);
        var items = TaskbarGrouping.Build(new[] { ChromePin, second }, new[] { W(2, null, ChromeExe) });
        Assert.Single(items[0].Windows);
        Assert.Empty(items[1].Windows);
        Assert.Equal(2, items.Count);
    }
}
```

`tests/PCustom.Tests/TaskbarClickTests.cs`:
```csharp
using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TaskbarClickTests
{
    private static WindowInfo W(nint h, bool minimized = false) => new(h, null, @"C:\app.exe", minimized);

    [Fact]
    public void No_windows_launches() =>
        Assert.Equal(ClickActionKind.Launch, TaskbarClick.Decide(Array.Empty<WindowInfo>(), 5).Kind);

    [Fact]
    public void Single_background_window_is_activated() =>
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(new[] { W(1) }, 99));

    [Fact]
    public void Single_foreground_window_is_minimized() =>
        Assert.Equal(new ClickAction(ClickActionKind.Minimize, 1), TaskbarClick.Decide(new[] { W(1) }, 1));

    [Fact]
    public void Minimized_window_is_activated_even_if_reported_foreground() =>
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1),
            TaskbarClick.Decide(new[] { W(1, minimized: true) }, 1));

    [Fact]
    public void Several_windows_cycle_from_the_foreground_one()
    {
        var ws = new[] { W(1), W(2), W(3) };
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 3), TaskbarClick.Decide(ws, 2));
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(ws, 3));
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(ws, 42));
    }
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~TaskbarGroupingTests|FullyQualifiedName~TaskbarClickTests"` → build error.

- [ ] **Step 3: Create `src/PCustom.Core/Dock/TaskbarGrouping.cs`**

```csharp
using PCustom.Core.Settings;

namespace PCustom.Core.Dock;

/// <summary>
/// A top-level window as the dock sees it: its AppUserModelID (window property, else the process's
/// package app id) and its executable path, either possibly unknown.
/// </summary>
public readonly record struct WindowInfo(nint Handle, string? AppId, string? ExePath, bool IsMinimized);

/// <summary>
/// A pin with what its windows will carry: the AppUserModelID (AppId pins, or a shortcut's
/// System.AppUserModel.ID) and/or the shortcut's target executable.
/// </summary>
public readonly record struct PinKey(PinnedApp Pin, string? AppId, string? ExePath);

/// <summary>One dock button: a pinned app, a running app, or both.</summary>
public sealed record TaskbarItem(string Key, PinnedApp? Pin, IReadOnlyList<WindowInfo> Windows)
{
    public bool IsRunning => Windows.Count > 0;
}

public static class TaskbarGrouping
{
    /// <summary>
    /// Group key for windows that no pin claims: the AppUserModelID when known (packaged apps share
    /// one host executable, so the path would merge unrelated apps), else the executable path,
    /// case-insensitively; empty when neither is known.
    /// </summary>
    public static string KeyFor(string? appId, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(appId)) return "aumid:" + appId.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(exePath)) return "path:" + exePath.Trim().ToLowerInvariant();
        return "";
    }

    /// <summary>A window belongs to a pin when their AppUserModelIDs or their executable paths match.</summary>
    public static bool Matches(PinKey pin, WindowInfo window) =>
        SameNonEmpty(pin.AppId, window.AppId) || SameNonEmpty(pin.ExePath, window.ExePath);

    /// <summary>
    /// Pins first, in their order, each with the windows that match it (a window goes to the first
    /// matching pin); then one item per remaining app in order of its first window. Windows keep
    /// their input order inside an item. A window with no key at all is its own item.
    /// </summary>
    public static IReadOnlyList<TaskbarItem> Build(IReadOnlyList<PinKey> pins, IReadOnlyList<WindowInfo> windows)
    {
        var claimed = new HashSet<nint>();
        var items = new List<TaskbarItem>();
        foreach (var p in pins)
        {
            var mine = new List<WindowInfo>();
            foreach (var w in windows)
            {
                if (!claimed.Contains(w.Handle) && Matches(p, w))
                {
                    mine.Add(w);
                    claimed.Add(w.Handle);
                }
            }
            items.Add(new TaskbarItem("pin:" + p.Pin.Target, p.Pin, mine));
        }

        var byKey = new Dictionary<string, List<WindowInfo>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var w in windows)
        {
            if (claimed.Contains(w.Handle)) continue;
            var key = KeyFor(w.AppId, w.ExePath);
            if (key.Length == 0) key = "hwnd:" + w.Handle;
            if (!byKey.TryGetValue(key, out var list))
            {
                byKey[key] = list = new List<WindowInfo>();
                order.Add(key);
            }
            list.Add(w);
        }
        foreach (var key in order) items.Add(new TaskbarItem(key, null, byKey[key]));
        return items;
    }

    private static bool SameNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b)
        && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
```

- [ ] **Step 4: Create `src/PCustom.Core/Dock/TaskbarClick.cs`**

```csharp
namespace PCustom.Core.Dock;

public enum ClickActionKind { Launch, Activate, Minimize }

public readonly record struct ClickAction(ClickActionKind Kind, nint Window);

public static class TaskbarClick
{
    /// <summary>
    /// What a left click on a dock button does. No windows: launch. One window that is in the
    /// foreground: minimize it. Several windows with one of them in the foreground: activate the next
    /// one (wrapping). Otherwise activate the first window (activation restores a minimized window).
    /// </summary>
    public static ClickAction Decide(IReadOnlyList<WindowInfo> windows, nint foreground)
    {
        if (windows.Count == 0) return new ClickAction(ClickActionKind.Launch, 0);
        var index = -1;
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].Handle == foreground && !windows[i].IsMinimized)
            {
                index = i;
                break;
            }
        }
        if (index < 0) return new ClickAction(ClickActionKind.Activate, windows[0].Handle);
        if (windows.Count == 1) return new ClickAction(ClickActionKind.Minimize, windows[0].Handle);
        return new ClickAction(ClickActionKind.Activate, windows[(index + 1) % windows.Count].Handle);
    }
}
```

- [ ] **Step 5: Run the tests** → `Correctas! - Con error: 0, Superado: 11`.

- [ ] **Step 6: Commit**

```bash
git add src/PCustom.Core/Dock/TaskbarGrouping.cs src/PCustom.Core/Dock/TaskbarClick.cs tests/PCustom.Tests/TaskbarGroupingTests.cs tests/PCustom.Tests/TaskbarClickTests.cs
git commit -m "feat(core): group windows under pins by AUMID or exe path; click decisions

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 12: Pin seeding and tray promotion (Core)

**Files:**
- Create: `src/PCustom.Core/Dock/PinSeed.cs`, `src/PCustom.Core/Dock/TrayPromotion.cs`
- Test: `tests/PCustom.Tests/PinSeedTests.cs`, `tests/PCustom.Tests/TrayPromotionTests.cs`

- [ ] **Step 1: Write the failing tests**

`tests/PCustom.Tests/PinSeedTests.cs`:
```csharp
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class PinSeedTests
{
    private const string Folder = @"C:\Users\u\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar";

    [Fact]
    public void Orders_shortcuts_and_app_ids_by_position_in_the_taskband_text()
    {
        // Shape of the decoded Favorites blob: binary noise around names and AUMIDs.
        var text = "\u0001\u0002Brave.lnk\u0000junk\u0003Microsoft.WindowsTerminal_8wekyb3d8bbwe!App\u0000" +
                   "File Explorer.lnk\u0004Claude_pzs8sxrjxfjjc!Claude\u0000";
        var pins = PinSeed.Order(text, new[] { $@"{Folder}\File Explorer.lnk", $@"{Folder}\Brave.lnk" });

        Assert.Equal(new[]
        {
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\Brave.lnk"),
            new PinnedApp(PinKind.AppId, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\File Explorer.lnk"),
            new PinnedApp(PinKind.AppId, "Claude_pzs8sxrjxfjjc!Claude"),
        }, pins);
    }

    [Fact]
    public void Shortcuts_missing_from_the_text_go_last_by_name()
    {
        var pins = PinSeed.Order("Microsoft.WindowsStore_8wekyb3d8bbwe!App",
            new[] { $@"{Folder}\Zed.lnk", $@"{Folder}\Alpha.lnk" });
        Assert.Equal(new[] { PinKind.AppId, PinKind.Shortcut, PinKind.Shortcut }, pins.Select(p => p.Kind));
        Assert.EndsWith("Alpha.lnk", pins[1].Target);
        Assert.EndsWith("Zed.lnk", pins[2].Target);
    }

    [Fact]
    public void Missing_text_still_gives_the_shortcuts_and_duplicate_ids_are_dropped()
    {
        Assert.Single(PinSeed.Order(null, new[] { $@"{Folder}\A.lnk" }));
        var twice = "Microsoft.WindowsStore_8wekyb3d8bbwe!App..Microsoft.WindowsStore_8wekyb3d8bbwe!App";
        Assert.Single(PinSeed.Order(twice, Array.Empty<string>()));
    }

    [Fact]
    public void Text_without_a_publisher_hash_is_not_an_app_id() =>
        Assert.Empty(PinSeed.Order("not_an!id and Chrome.exe!x", Array.Empty<string>()));
}
```

`tests/PCustom.Tests/TrayPromotionTests.cs`:
```csharp
using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TrayPromotionTests
{
    private static readonly Dictionary<Guid, string> Folders = new()
    {
        [new Guid("6D809377-6AF0-444B-8957-A3773F02200E")] = @"C:\Program Files",
        [new Guid("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")] = @"C:\Program Files (x86)",
    };

    [Fact]
    public void Resolves_known_folder_prefixes_and_keeps_plain_paths()
    {
        Assert.Equal(@"C:\Program Files\Microsoft OneDrive\OneDrive.exe",
            TrayPromotion.ResolvePath(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft OneDrive\OneDrive.exe", Folders));
        Assert.Equal(@"C:\Users\u\AnyDesk.exe", TrayPromotion.ResolvePath(@"C:\Users\u\AnyDesk.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\Narrator.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath(@"{bad}\x.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath("", Folders));
    }

    [Fact]
    public void Only_promoted_entries_are_returned_case_insensitively()
    {
        var set = TrayPromotion.PromotedPaths(new (string?, int?)[]
        {
            (@"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft OneDrive\OneDrive.exe", 1),
            (@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Steam\steam.exe", null),
            (@"C:\Tools\x.exe", 0),
        }, Folders);
        Assert.Single(set);
        Assert.Contains(@"c:\program files\microsoft onedrive\onedrive.exe", set);
    }
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test tests/PCustom.Tests --nologo --filter "FullyQualifiedName~PinSeedTests|FullyQualifiedName~TrayPromotionTests"` → build error.

- [ ] **Step 3: Create `src/PCustom.Core/Dock/PinSeed.cs`**

```csharp
using System.Text.RegularExpressions;
using PCustom.Core.Settings;

namespace PCustom.Core.Dock;

public static partial class PinSeed
{
    // PackageFamilyName (name + "_" + 13-char publisher hash) + "!" + application id.
    [GeneratedRegex(@"[A-Za-z0-9][A-Za-z0-9.\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\-_]*")]
    private static partial Regex AppIdPattern();

    /// <summary>
    /// Seeds the dock pins from the Windows taskbar. <paramref name="taskbandText"/> is the
    /// <c>HKCU\...\Explorer\Taskband\Favorites</c> value decoded as UTF-16; it names Store/packaged
    /// pins by AppUserModelID and desktop pins by .lnk file name, in taskbar order.
    /// <paramref name="shortcutPaths"/> are the .lnk files in the "User Pinned\TaskBar" folder.
    /// Items are ordered by first position in the text; shortcuts not found there go last, by name.
    /// Duplicate AppUserModelIDs are kept once.
    /// </summary>
    public static IReadOnlyList<PinnedApp> Order(string? taskbandText, IReadOnlyList<string> shortcutPaths)
    {
        var text = taskbandText ?? "";
        var found = new List<(int Position, string Name, PinnedApp Pin)>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AppIdPattern().Matches(text))
        {
            if (seenIds.Add(m.Value)) found.Add((m.Index, m.Value, new PinnedApp(PinKind.AppId, m.Value)));
        }
        foreach (var path in shortcutPaths)
        {
            var name = Path.GetFileName(path);
            var at = name.Length == 0 ? -1 : text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            found.Add((at < 0 ? int.MaxValue : at, name, new PinnedApp(PinKind.Shortcut, path)));
        }
        return found
            .OrderBy(f => f.Position)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Pin)
            .ToList();
    }
}
```

- [ ] **Step 4: Create `src/PCustom.Core/Dock/TrayPromotion.cs`**

```csharp
namespace PCustom.Core.Dock;

/// <summary>
/// Which tray icons the user chose to show on the Windows 11 taskbar ("Other system tray icons"
/// switches), read from <c>HKCU\Control Panel\NotifyIconSettings\*</c>: each entry has an
/// ExecutablePath (often prefixed by a known-folder GUID) and IsPromoted = 1 when shown.
/// </summary>
public static class TrayPromotion
{
    /// <summary>
    /// Expands a leading <c>{GUID}</c> known-folder prefix. Returns null for an unknown GUID or an
    /// empty path; plain paths come back unchanged.
    /// </summary>
    public static string? ResolvePath(string? raw, IReadOnlyDictionary<Guid, string> knownFolders)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!raw.StartsWith('{')) return raw;
        var close = raw.IndexOf('}');
        if (close < 0 || !Guid.TryParse(raw.AsSpan(0, close + 1), out var id)) return null;
        if (!knownFolders.TryGetValue(id, out var folder)) return null;
        var rest = raw[(close + 1)..].TrimStart('\\');
        return Path.Combine(folder, rest);
    }

    /// <summary>Executable paths (case-insensitive) of all promoted entries that resolve.</summary>
    public static HashSet<string> PromotedPaths(
        IEnumerable<(string? ExecutablePath, int? IsPromoted)> entries, IReadOnlyDictionary<Guid, string> knownFolders)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, promoted) in entries)
        {
            if (promoted != 1) continue;
            var resolved = ResolvePath(path, knownFolders);
            if (resolved is not null) set.Add(resolved);
        }
        return set;
    }
}
```

- [ ] **Step 5: Run the tests** → `Correctas! - Con error: 0, Superado: 6`.

- [ ] **Step 6: Commit**

```bash
git add src/PCustom.Core/Dock/PinSeed.cs src/PCustom.Core/Dock/TrayPromotion.cs tests/PCustom.Tests/PinSeedTests.cs tests/PCustom.Tests/TrayPromotionTests.cs
git commit -m "feat(core): seed pins from the Windows taskbar order; promoted tray paths

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 13: Pin catalog (App)

**Files:**
- Create: `src/PCustom.App/Dock/PinCatalog.cs`

- [ ] **Step 1: Create `src/PCustom.App/Dock/PinCatalog.cs`**

```csharp
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using ManagedShell.Common.Helpers;
using ManagedShell.ShellFolders;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>Pins: seeding from the Windows taskbar, match keys, icons, names and launching.</summary>
internal sealed class PinCatalog : IDisposable
{
    private readonly Dictionary<string, ShellItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PinKey> _keys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Windows 11 taskbar pins: .lnk files plus packaged-app ids from the Taskband blob.</summary>
    public static List<PinnedApp> SeedFromWindows()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var shortcuts = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk") : Array.Empty<string>();
        string? text = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
            if (key?.GetValue("Favorites") is byte[] blob) text = Encoding.Unicode.GetString(blob);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Error("dock: taskband read", ex);
        }
        var pins = PinSeed.Order(text, shortcuts).ToList();
        Log.Info($"dock: seeded {pins.Count} pins ({shortcuts.Length} shortcuts, taskband={(text is null ? "none" : "read")})");
        return pins;
    }

    /// <summary>Drops shortcut pins whose .lnk no longer exists (unpinned or uninstalled meanwhile).</summary>
    public static List<PinnedApp> WithoutMissing(IEnumerable<PinnedApp> pins) =>
        pins.Where(p => p.Kind == PinKind.AppId || File.Exists(p.Target)).ToList();

    public PinKey KeyFor(PinnedApp pin)
    {
        if (_keys.TryGetValue(pin.Target, out var cached)) return cached;
        // Shortcut pins hold a .lnk path, or an .exe path when pinned from a running window.
        var key = pin.Kind == PinKind.AppId
            ? new PinKey(pin, pin.Target, null)
            : new PinKey(pin, null, pin.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? pin.Target
                : ResolveShortcutTarget(pin.Target));
        _keys[pin.Target] = key;
        return key;
    }

    /// <summary>Icon (loaded asynchronously by ManagedShell; bind to <see cref="ShellItem.LargeIcon"/>).</summary>
    public ShellItem ItemFor(PinnedApp pin)
    {
        if (_items.TryGetValue(pin.Target, out var item)) return item;
        item = new ShellItem(pin.Kind == PinKind.AppId ? @"shell:AppsFolder\" + pin.Target : pin.Target);
        _items[pin.Target] = item;
        return item;
    }

    public string NameFor(PinnedApp pin)
    {
        var name = ItemFor(pin).DisplayName;
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(pin.Target) : name;
    }

    public ImageSource? IconFor(PinnedApp pin) => ItemFor(pin).LargeIcon;

    public static void Launch(PinnedApp pin)
    {
        try
        {
            if (pin.Kind == PinKind.AppId)
            {
                if (!ShellHelper.ActivateApplication(pin.Target))
                    Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + pin.Target) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(pin.Target) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Error("dock: launch", ex);
        }
    }

    /// <summary>Starts a new instance of an unpinned running app from its executable.</summary>
    public static void LaunchExe(string exePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("dock: launch exe", ex);
        }
    }

    private static string? ResolveShortcutTarget(string lnk)
    {
        try
        {
            var target = ShellLinkHelper.GetLinkTarget(IntPtr.Zero, lnk);
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            Log.Error("dock: resolve shortcut", ex);
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var item in _items.Values) item.Dispose();
        _items.Clear();
    }
}
```

- [ ] **Step 2: Build and commit**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`.
```bash
git add src/PCustom.App/Dock/PinCatalog.cs
git commit -m "feat(dock): pin catalog: seed, icons, names and launch

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 14: Shell services (replaces the spike)

**Files:**
- Create: `src/PCustom.App/Dock/ShellServices.cs`
- Delete: `src/PCustom.App/Dock/ShellSpike.cs`
- Modify: `src/PCustom.App/App.xaml.cs`

- [ ] **Step 1: Create `src/PCustom.App/Dock/ShellServices.cs`**

```csharp
using System.Collections.Specialized;
using ManagedShell;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.Core.Dock;

namespace PCustom.App.Dock;

/// <summary>
/// Owns the ManagedShell instance: the window list (TasksService) and the tray (our own
/// Shell_TrayWnd that apps register their notify icons with). Not started unless the dock is on.
/// </summary>
internal sealed class ShellServices : IDisposable
{
    private readonly HashSet<string> _promotedTrayPaths;

    public ShellServices()
    {
        // Explorer stays the shell; ManagedShell must not take the "running as shell" code paths.
        EnvironmentHelper.IsAppRunningAsShell = false;
        ShellLogger.Severity = LogSeverity.Error;
        ShellLogger.Log += OnShellLog;

        var config = ShellManager.DefaultShellConfig;
        config.AutoStartTasksService = false;
        config.AutoStartTrayService = false;
        config.TaskIconSize = IconSize.Large;
        Manager = new ShellManager(config);

        _promotedTrayPaths = ReadPromotedTrayPaths();
        Manager.Tasks.Initialize(true);
        ((INotifyCollectionChanged)Manager.NotificationArea.TrayIcons).CollectionChanged += OnTrayIconsChanged;
        Manager.NotificationArea.Initialize();
        if (Manager.NotificationArea.IsFailed) Log.Info("dock: tray service failed to start");
        Log.Info($"dock: shell services started, promoted tray paths={_promotedTrayPaths.Count}");
    }

    public ShellManager Manager { get; }

    public NotificationArea Tray => Manager.NotificationArea;

    /// <summary>The live, taskbar-eligible windows (ManagedShell's filtered view).</summary>
    public IEnumerable<ApplicationWindow> Windows => Manager.Tasks.GroupedWindows.Cast<ApplicationWindow>();

    public INotifyCollectionChanged WindowsChanged => (INotifyCollectionChanged)Manager.Tasks.GroupedWindows;

    /// <summary>Explorer restarted: drop and re-enumerate windows (stale File Explorer windows otherwise linger).</summary>
    public void ReloadTasks()
    {
        Manager.Tasks.Dispose();
        Manager.Tasks.Initialize(true);
    }

    public void Dispose()
    {
        ((INotifyCollectionChanged)Manager.NotificationArea.TrayIcons).CollectionChanged -= OnTrayIconsChanged;
        // Destroys our tray window and broadcasts TaskbarCreated, so apps re-add icons to explorer.
        Manager.Dispose();
        ShellLogger.Log -= OnShellLog;
        Log.Info("dock: shell services stopped");
    }

    // Mirrors the user's Windows 11 choice of which tray icons show on the taskbar.
    private void OnTrayIconsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null) return;
        foreach (NotifyIcon icon in e.NewItems)
        {
            if (!icon.IsPinned && !string.IsNullOrEmpty(icon.Path) && _promotedTrayPaths.Contains(icon.Path)) icon.Pin();
        }
    }

    private static HashSet<string> ReadPromotedTrayPaths()
    {
        var entries = new List<(string?, int?)>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root is not null)
            {
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    entries.Add((k?.GetValue("ExecutablePath") as string, k?.GetValue("IsPromoted") as int?));
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Error("dock: tray promotion read", ex);
        }
        var folders = new Dictionary<Guid, string>
        {
            [new Guid("6D809377-6AF0-444B-8957-A3773F02200E")] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            [new Guid("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            [new Guid("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7")] = Environment.GetFolderPath(Environment.SpecialFolder.System),
            [new Guid("F38BF404-1D43-42F2-9305-67DE0B28FC23")] = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        return TrayPromotion.PromotedPaths(entries, folders);
    }

    // Errors only: ManagedShell's debug/info lines include window and tray titles, which can carry
    // message contents and must not reach the log.
    private static void OnShellLog(object sender, LogEventArgs e)
    {
        if (e.Severity < LogSeverity.Error) return;
        Log.Info($"managedshell {e.Severity}: {e.Message}" + (e.Exception is { } ex ? $" ({ex.GetType().Name}: {ex.Message})" : ""));
    }
}
```

- [ ] **Step 2: Remove the spike**

Delete `src/PCustom.App/Dock/ShellSpike.cs` and the line `ShellSpike.RunIfRequested();` in `App.xaml.cs` (keep `using PCustom.App.Dock;`).

- [ ] **Step 3: Build and commit**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`.
```bash
git add -A src/PCustom.App/Dock/ShellServices.cs src/PCustom.App/Dock/ShellSpike.cs src/PCustom.App/App.xaml.cs
git commit -m "feat(dock): ManagedShell owner with tray promotion and an error-only log bridge

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 15: Dock window, item model and styles

**Files:**
- Create: `src/PCustom.App/Dock/DockItem.cs`, `src/PCustom.App/Dock/DockWindow.xaml`, `src/PCustom.App/Dock/DockWindow.xaml.cs`
- Modify: `src/PCustom.App/App.xaml`

- [ ] **Step 1: Add the dock styles to `App.xaml`**

Append inside `<Application.Resources>` (after the last existing `Style`, before `</Application.Resources>`):

```xml
        <Style x:Key="DockButton" TargetType="Button">
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="Width" Value="44"/>
            <Setter Property="Height" Value="44"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="6" Margin="2">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{StaticResource HoverFill}"/>
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="#0FFFFFFF"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="TrayButton" TargetType="Button">
            <Setter Property="Foreground" Value="#C8FFFFFF"/>
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="FontFamily" Value="Segoe Fluent Icons, Segoe MDL2 Assets"/>
            <Setter Property="FontSize" Value="11"/>
            <Setter Property="MinWidth" Value="28"/>
            <Setter Property="Height" Value="40"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="6"
                                Padding="{TemplateBinding Padding}">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{StaticResource HoverFill}"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="TrayIconCell" TargetType="Border">
            <Setter Property="Width" Value="28"/>
            <Setter Property="Height" Value="40"/>
            <Setter Property="CornerRadius" Value="6"/>
            <Setter Property="Background" Value="Transparent"/>
            <Style.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                    <Setter Property="Background" Value="{StaticResource HoverFill}"/>
                </Trigger>
            </Style.Triggers>
        </Style>

        <Style x:Key="DockMenu" TargetType="ContextMenu">
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
            <Setter Property="FontFamily" Value="Segoe UI Variable Text, Segoe UI"/>
            <Setter Property="FontSize" Value="12"/>
            <Setter Property="HasDropShadow" Value="True"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ContextMenu">
                        <Border Background="#F2202024" BorderBrush="{StaticResource Divider}" BorderThickness="1"
                                CornerRadius="8" Padding="4">
                            <StackPanel IsItemsHost="True"/>
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="DockMenuItem" TargetType="MenuItem">
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="MenuItem">
                        <Border x:Name="Bd" Background="Transparent" CornerRadius="4" Padding="10,6">
                            <ContentPresenter ContentSource="Header"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsHighlighted" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{StaticResource HoverFill}"/>
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Foreground" Value="{StaticResource TextSubtle}"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
```

- [ ] **Step 2: Create `src/PCustom.App/Dock/DockItem.cs`**

```csharp
using System.ComponentModel;
using System.Windows.Media;
using ManagedShell.WindowsTasks;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>One dock button, bound by DockWindow.xaml. Updated in place so buttons do not flicker.</summary>
internal sealed class DockItem : INotifyPropertyChanged
{
    public DockItem(string key) => Key = key;

    public string Key { get; }
    public PinnedApp? Pin { get; private set; }
    public IReadOnlyList<WindowInfo> Windows { get; private set; } = Array.Empty<WindowInfo>();
    public IReadOnlyList<ApplicationWindow> AppWindows { get; private set; } = Array.Empty<ApplicationWindow>();
    public ImageSource? Icon { get; private set; }
    public string Title { get; private set; } = "";
    public bool IsPinned => Pin is not null;
    public bool IsRunning => Windows.Count > 0;
    public bool IsActive { get; private set; }
    public bool IsFlashing { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(TaskbarItem item, IReadOnlyList<ApplicationWindow> appWindows, ImageSource? icon, string title)
    {
        Pin = item.Pin;
        Windows = item.Windows;
        AppWindows = appWindows;
        Icon = icon;
        Title = title;
        IsActive = appWindows.Any(w => w.State == ApplicationWindow.WindowState.Active);
        IsFlashing = !IsActive && appWindows.Any(w => w.State == ApplicationWindow.WindowState.Flashing);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
```

- [ ] **Step 3: Create `src/PCustom.App/Dock/DockWindow.xaml`**

```xml
<Window x:Class="PCustom.App.Dock.DockWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="PCustom Dock"
        WindowStyle="None" ResizeMode="NoResize" ShowInTaskbar="False"
        Topmost="True" ShowActivated="False"
        Background="Transparent"
        SizeToContent="WidthAndHeight"
        FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="12"
        Foreground="{StaticResource TextPrimary}">
    <Border x:Name="DockRoot" Background="#66202024" BorderBrush="{StaticResource Divider}" BorderThickness="1"
            CornerRadius="8" Padding="6,4">
        <StackPanel>
            <!-- Tray overflow: a second row above the tray, inside the same acrylic surface. -->
            <Border x:Name="OverflowRow" Visibility="Collapsed" HorizontalAlignment="Right" Margin="0,2,0,4"
                    Padding="2" CornerRadius="6" Background="#14FFFFFF">
                <ItemsControl x:Name="OverflowIcons" MaxWidth="196">
                    <ItemsControl.ItemsPanel>
                        <ItemsPanelTemplate>
                            <WrapPanel/>
                        </ItemsPanelTemplate>
                    </ItemsControl.ItemsPanel>
                    <ItemsControl.ItemTemplate>
                        <DataTemplate>
                            <Border Style="{StaticResource TrayIconCell}" ToolTip="{Binding Title}"
                                    MouseEnter="OnTrayMouseEnter" MouseLeave="OnTrayMouseLeave"
                                    MouseMove="OnTrayMouseMove" MouseDown="OnTrayMouseDown" MouseUp="OnTrayMouseUp">
                                <Image Source="{Binding Icon}" Width="16" Height="16"/>
                            </Border>
                        </DataTemplate>
                    </ItemsControl.ItemTemplate>
                </ItemsControl>
            </Border>

            <DockPanel Height="44" LastChildFill="True">
                <Button x:Name="StartButton" DockPanel.Dock="Left" Style="{StaticResource DockButton}"
                        ToolTip="Inicio" Click="OnStartClick">
                    <Grid Width="18" Height="18">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition/>
                            <ColumnDefinition Width="2"/>
                            <ColumnDefinition/>
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition/>
                            <RowDefinition Height="2"/>
                            <RowDefinition/>
                        </Grid.RowDefinitions>
                        <Rectangle Grid.Row="0" Grid.Column="0" Fill="#FF4CC2FF" RadiusX="1" RadiusY="1"/>
                        <Rectangle Grid.Row="0" Grid.Column="2" Fill="#FF4CC2FF" RadiusX="1" RadiusY="1"/>
                        <Rectangle Grid.Row="2" Grid.Column="0" Fill="#FF4CC2FF" RadiusX="1" RadiusY="1"/>
                        <Rectangle Grid.Row="2" Grid.Column="2" Fill="#FF4CC2FF" RadiusX="1" RadiusY="1"/>
                    </Grid>
                </Button>

                <StackPanel DockPanel.Dock="Right" Orientation="Horizontal">
                    <Border Width="1" Height="24" Margin="6,0" Background="{StaticResource Divider}"/>
                    <Button x:Name="OverflowButton" Style="{StaticResource TrayButton}" Content="&#xE70E;"
                            ToolTip="Mostrar iconos ocultos" Click="OnOverflowClick"/>
                    <ItemsControl x:Name="TrayIcons" VerticalAlignment="Center">
                        <ItemsControl.ItemsPanel>
                            <ItemsPanelTemplate>
                                <StackPanel Orientation="Horizontal"/>
                            </ItemsPanelTemplate>
                        </ItemsControl.ItemsPanel>
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Border Style="{StaticResource TrayIconCell}" ToolTip="{Binding Title}"
                                        MouseEnter="OnTrayMouseEnter" MouseLeave="OnTrayMouseLeave"
                                        MouseMove="OnTrayMouseMove" MouseDown="OnTrayMouseDown" MouseUp="OnTrayMouseUp">
                                    <Image Source="{Binding Icon}" Width="16" Height="16"/>
                                </Border>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                    <Button x:Name="ClockButton" Style="{StaticResource TrayButton}" Padding="8,0"
                            ToolTip="Notificaciones" Click="OnClockClick">
                        <StackPanel VerticalAlignment="Center">
                            <TextBlock x:Name="TimeText" HorizontalAlignment="Right" FontSize="12"
                                       Foreground="{StaticResource TextPrimary}"/>
                            <TextBlock x:Name="DateText" HorizontalAlignment="Right" FontSize="11"
                                       Foreground="{StaticResource TextSubtle}"/>
                        </StackPanel>
                    </Button>
                </StackPanel>

                <Border DockPanel.Dock="Left" Width="1" Height="24" Margin="6,0" Background="{StaticResource Divider}"/>

                <ScrollViewer x:Name="TaskScroller" HorizontalScrollBarVisibility="Hidden"
                              VerticalScrollBarVisibility="Disabled" Focusable="False"
                              PreviewMouseWheel="OnTaskWheel">
                    <ItemsControl x:Name="TaskItems">
                        <ItemsControl.ItemsPanel>
                            <ItemsPanelTemplate>
                                <StackPanel Orientation="Horizontal"/>
                            </ItemsPanelTemplate>
                        </ItemsControl.ItemsPanel>
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Button Style="{StaticResource DockButton}" ToolTip="{Binding Title}"
                                        PreviewMouseUp="OnItemMouseUp">
                                    <Grid Width="40" Height="40">
                                        <Image Source="{Binding Icon}" Width="24" Height="24"
                                               RenderOptions.BitmapScalingMode="HighQuality"/>
                                        <Border x:Name="Pill" Height="3" Width="6" CornerRadius="1.5"
                                                VerticalAlignment="Bottom" Margin="0,0,0,2"
                                                Background="#99FFFFFF" Visibility="Collapsed"/>
                                    </Grid>
                                </Button>
                                <DataTemplate.Triggers>
                                    <DataTrigger Binding="{Binding IsRunning}" Value="True">
                                        <Setter TargetName="Pill" Property="Visibility" Value="Visible"/>
                                    </DataTrigger>
                                    <DataTrigger Binding="{Binding IsActive}" Value="True">
                                        <Setter TargetName="Pill" Property="Width" Value="16"/>
                                        <Setter TargetName="Pill" Property="Background" Value="{StaticResource Accent}"/>
                                    </DataTrigger>
                                    <DataTrigger Binding="{Binding IsFlashing}" Value="True">
                                        <Setter TargetName="Pill" Property="Width" Value="16"/>
                                        <Setter TargetName="Pill" Property="Background" Value="#FFFFB900"/>
                                    </DataTrigger>
                                </DataTemplate.Triggers>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                </ScrollViewer>
            </DockPanel>
        </StackPanel>
    </Border>
</Window>
```

- [ ] **Step 4: Create `src/PCustom.App/Dock/DockWindow.xaml.cs`**

```csharp
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Dock;
using PCustom.Core.Settings;
using PCustom.Core.Shell;
using MsNotifyIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace PCustom.App.Dock;

/// <summary>
/// The floating dock at the bottom of the primary monitor. Hidden below the screen until the cursor
/// rests on the bottom edge; slides up and fades in, and slides back down after a grace period.
/// Never activated (WS_EX_NOACTIVATE): clicks act without taking focus from the user's window.
/// </summary>
public partial class DockWindow : Window
{
    private const double MarginDip = 8;
    private const int RevealDepthPx = 2;
    private const double RestThresholdDip = 12;
    private const int FullscreenCheckEveryTicks = 25;
    private const int DebugCheckEveryTicks = 30;
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(140);
    private static readonly uint TaskbarCreatedMessage = TaskbarNative.RegisterWindowMessage("TaskbarCreated");

    private readonly ShellServices _services;
    private readonly PinCatalog _catalog;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly HoverController _hover = new(TimeSpan.Zero, Grace);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _clockTimer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ObservableCollection<DockItem> _items = new();
    private readonly Dictionary<nint, string?> _appIds = new();
    private IntPtr _hwnd;
    private int _ticks;
    private Native.POINT? _lastCursor;
    private bool _fullscreenHidden;
    private bool _menuOpen;
    private bool _debugHold;
    private bool _refreshQueued;
    private PixelRect _trayHost;

    // Reveal animation: 0 = parked below the screen (window hidden), 1 = shown.
    private double _reveal;
    private double _revealFrom;
    private double _revealTo;
    private TimeSpan _revealStart;
    private TimeSpan _revealDuration;
    private IEasingFunction _revealEase = new CubicEase();
    private bool _animating;

    internal DockWindow(ShellServices services, PinCatalog catalog, AppSettings settings, SettingsStore store)
    {
        InitializeComponent();
        _services = services;
        _catalog = catalog;
        _settings = settings;
        _store = store;

        TaskItems.ItemsSource = _items;
        TrayIcons.ItemsSource = services.Tray.PinnedIcons;
        OverflowIcons.ItemsSource = services.Tray.UnpinnedIcons;
        services.WindowsChanged.CollectionChanged += (_, _) => QueueRefresh();
        _timer.Tick += OnTick;
        _clockTimer.Tick += (_, _) => UpdateClock();
        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Reposition();
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.WorkArea)) Reposition();
        };
        DockRoot.Opacity = 0;
        UpdateClock();
        Refresh();
    }

    /// <summary>Raised when explorer (re)creates its taskbar, or a tray service broadcasts it.</summary>
    public event Action? TaskbarCreated;

    /// <summary>Creates the window handle without showing it; the dock first appears on hover.</summary>
    public void Initialize()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _timer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        var source = HwndSource.FromHwnd(_hwnd)!;
        source.CompositionTarget!.BackgroundColor = Colors.Transparent;
        source.AddHook(WndProc);
        Backdrop.Apply(_hwnd, BackdropKind.AccentAcrylic);
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE;
        }
        if ((uint)msg == TaskbarCreatedMessage)
        {
            Log.Info("dock: TaskbarCreated");
            Dispatcher.InvokeAsync(() => TaskbarCreated?.Invoke());
        }
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _clockTimer.Stop();
        StopAnimation();
        base.OnClosed(e);
    }

    // ---- hover / reveal -------------------------------------------------------------------------

    private void OnTick(object? sender, EventArgs e)
    {
        _ticks++;
        if (_ticks % DebugCheckEveryTicks == 0) CheckDebugFlags();
        if (_ticks % FullscreenCheckEveryTicks == 0) UpdateFullscreen();
        if (_fullscreenHidden) return;

        Native.GetCursorPos(out var p);
        var (monitor, _) = ForegroundReader.Primary();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var moved = _lastCursor is { } last ? Math.Sqrt(Square(p.X - last.X) + Square(p.Y - last.Y)) : 0;
        _lastCursor = p;

        var shown = _hover.State == HoverState.Expanded;
        var inside = DockGeometry.IsInRevealZone(p.X, p.Y, monitor, RevealDepthPx)
            || (shown && DockGeometry.IsOverShownDock(p.X, p.Y, CurrentRect(1), monitor));
        var hold = _debugHold || (shown && (_menuOpen || OverflowRow.Visibility == Visibility.Visible || PopupMenuVisible()));
        if (!_hover.Update(inside || hold, moved, RestThresholdDip * scale, _clock.Elapsed)) return;
        if (_hover.State == HoverState.Expanded) Reveal();
        else Conceal();
    }

    private static double Square(double v) => v * v;

    // Another app's context menu (e.g. a tray icon's) is open: keep the dock up under it.
    private static bool PopupMenuVisible()
    {
        var menu = TaskbarNative.FindWindow("#32768", null);
        return menu != IntPtr.Zero && Native.IsWindowVisible(menu);
    }

    private void Reveal()
    {
        if (!IsVisible)
        {
            _reveal = 0;
            Reposition();
            Show();
        }
        Animate(1, ShowDuration, EasingMode.EaseOut);
    }

    private void Conceal() => Animate(0, HideDuration, EasingMode.EaseIn);

    private void Animate(double to, TimeSpan duration, EasingMode mode)
    {
        _revealFrom = _reveal;
        _revealTo = to;
        _revealStart = _clock.Elapsed;
        _revealDuration = duration;
        _revealEase = new CubicEase { EasingMode = mode };
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = Math.Clamp((_clock.Elapsed - _revealStart) / _revealDuration, 0, 1);
        _reveal = _revealFrom + (_revealTo - _revealFrom) * _revealEase.Ease(t);
        Reposition();
        if (t < 1) return;
        StopAnimation();
        if (_revealTo == 0) FinishConceal();
    }

    private void FinishConceal()
    {
        _reveal = 0;
        OverflowRow.Visibility = Visibility.Collapsed;
        Hide();
    }

    private void ForceConceal()
    {
        _hover.ForceCollapse();
        StopAnimation();
        FinishConceal();
    }

    private PixelRect CurrentRect(double reveal)
    {
        var (monitor, workArea) = ForegroundReader.Primary();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, reveal);
    }

    // One SetWindowPos per frame moving the window only; WPF keeps sizing it to its content.
    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var (monitor, workArea) = ForegroundReader.Primary();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        DockRoot.MaxWidth = Math.Max(200, (workArea.Right - workArea.Left) / scale - 2 * MarginDip);
        var r = DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, _reveal);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
        DockRoot.Opacity = _reveal;
        var shown = DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, 1);
        if (shown != _trayHost)
        {
            _trayHost = shown;
            UpdateTrayHost(shown);
        }
    }

    private const uint SwpNoSize = 0x0001;

    // Apps ask the tray where the taskbar is (ABM_GETTASKBARPOS) to place their popups.
    private void UpdateTrayHost(PixelRect shown)
    {
        _services.Tray.SetTrayHostSizeData(new TrayHostSizeData
        {
            edge = NativeMethods.ABEdge.ABE_BOTTOM,
            rc = new NativeMethods.Rect(shown.Left, shown.Top, shown.Right, shown.Bottom),
        });
    }

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        var (monitor, _) = ForegroundReader.Primary();
        var foreground = ForegroundReader.Read();
        var fullscreen = FullscreenPolicy.ShouldHide(foreground, monitor, state);
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        Log.Info($"dock fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} {ForegroundReader.Describe(foreground)}");
        if (fullscreen) ForceConceal();
    }

    // ---- debug flags (agent verification without moving the cursor) -----------------------------

    private void CheckDebugFlags()
    {
        if (DebugFlags.Consume("dock-show"))
        {
            _debugHold = true;
            Log.Info("dock debug: show");
        }
        if (DebugFlags.Consume("dock-hide"))
        {
            _debugHold = false;
            Log.Info("dock debug: hide");
        }
        if (DebugFlags.Consume("dock-start"))
        {
            Log.Info("dock debug: start menu");
            ShellHelper.ShowStartMenu();
        }
        if (DebugFlags.Consume("dock-overflow"))
        {
            OverflowRow.Visibility = OverflowRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }
        if (DebugFlags.Consume("dock-dump")) Dump();
    }

    // Counts, app ids and executable names only: never window or tray titles.
    private void Dump()
    {
        Log.Info($"dock dump: items={_items.Count} tray pinned={_services.Tray.PinnedIcons.Cast<object>().Count()} " +
            $"unpinned={_services.Tray.UnpinnedIcons.Cast<object>().Count()} visible={IsVisible} reveal={_reveal:0.00} " +
            $"hover={_hover.State} fullscreenHidden={_fullscreenHidden}");
        foreach (var item in _items)
        {
            var exe = item.Windows.Count > 0 ? System.IO.Path.GetFileName(item.Windows[0].ExePath ?? "") : "";
            Log.Info($"dock dump: item pinned={item.IsPinned} windows={item.Windows.Count} active={item.IsActive} " +
                $"appId={item.Windows.FirstOrDefault().AppId ?? item.Pin?.Target} exe={exe}");
        }
    }

    // ---- items -----------------------------------------------------------------------------------

    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _refreshQueued = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        var appWindows = _services.Windows.ToList();
        var byHandle = new Dictionary<nint, ApplicationWindow>();
        var infos = new List<WindowInfo>();
        foreach (var w in appWindows)
        {
            if (!byHandle.TryAdd(w.Handle, w)) continue;
            infos.Add(new WindowInfo(w.Handle, AppIdOf(w), w.WinFileName, w.IsMinimized));
            w.PropertyChanged -= OnWindowPropertyChanged;
            w.PropertyChanged += OnWindowPropertyChanged;
        }
        foreach (var gone in _appIds.Keys.Where(h => !byHandle.ContainsKey(h)).ToList()) _appIds.Remove(gone);

        var pins = (_settings.Dock.Pins ?? new List<PinnedApp>()).Select(_catalog.KeyFor).ToList();
        var built = TaskbarGrouping.Build(pins, infos);

        for (var i = 0; i < built.Count; i++)
        {
            var b = built[i];
            var existing = _items.FirstOrDefault(x => x.Key == b.Key);
            var item = existing ?? new DockItem(b.Key);
            var windows = b.Windows.Select(w => byHandle[w.Handle]).ToList();
            var icon = b.Pin is { } pin ? _catalog.IconFor(pin) : windows.FirstOrDefault()?.Icon;
            icon ??= windows.FirstOrDefault()?.Icon;
            var title = windows.Count == 1 ? windows[0].Title : b.Pin is { } p ? _catalog.NameFor(p) : windows.FirstOrDefault()?.Title ?? "";
            item.Update(b, windows, icon, title ?? "");
            var at = _items.IndexOf(item);
            if (at < 0) _items.Insert(i, item);
            else if (at != i) _items.Move(at, i);
        }
        while (_items.Count > built.Count) _items.RemoveAt(_items.Count - 1);

        foreach (var pin in _settings.Dock.Pins ?? new List<PinnedApp>())
        {
            var shellItem = _catalog.ItemFor(pin);
            shellItem.PropertyChanged -= OnPinIconChanged;
            shellItem.PropertyChanged += OnPinIconChanged;
        }
    }

    private void OnWindowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ApplicationWindow.State) or nameof(ApplicationWindow.Icon)
            or nameof(ApplicationWindow.Title) or nameof(ApplicationWindow.ShowInTaskbar))
        {
            QueueRefresh();
        }
    }

    private void OnPinIconChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "LargeIcon" or "DisplayName") QueueRefresh();
    }

    private string? AppIdOf(ApplicationWindow w)
    {
        if (_appIds.TryGetValue(w.Handle, out var cached)) return cached;
        var id = w.AppUserModelID;
        if (string.IsNullOrWhiteSpace(id)) id = ShellHelper.GetAppUserModelIdForHandle(w.Handle);
        id = string.IsNullOrWhiteSpace(id) ? null : id;
        _appIds[w.Handle] = id;
        return id;
    }

    private void OnItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DockItem item) return;
        e.Handled = true;
        switch (e.ChangedButton)
        {
            case MouseButton.Left:
                Click(item);
                break;
            case MouseButton.Middle:
                LaunchNew(item);
                break;
            case MouseButton.Right:
                ShowItemMenu((FrameworkElement)sender, item);
                break;
        }
    }

    private void Click(DockItem item)
    {
        var action = TaskbarClick.Decide(item.Windows, Native.GetForegroundWindow());
        var window = item.AppWindows.FirstOrDefault(w => w.Handle == action.Window);
        switch (action.Kind)
        {
            case ClickActionKind.Launch:
                LaunchNew(item);
                break;
            case ClickActionKind.Minimize:
                window?.Minimize();
                break;
            case ClickActionKind.Activate when window is not null:
                Activate(window);
                break;
        }
    }

    // The click is user input delivered to this process, which allows SetForegroundWindow; if the
    // foreground lock still refuses, SwitchToThisWindow is the fallback.
    private void Activate(ApplicationWindow window)
    {
        window.BringToFront();
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        check.Tick += (_, _) =>
        {
            check.Stop();
            if (Native.GetForegroundWindow() == window.Handle || Native.IsIconic(window.Handle)) return;
            Log.Info("dock: activation refused, using SwitchToThisWindow");
            TaskbarNative.SwitchToThisWindow(window.Handle, true);
        };
        check.Start();
    }

    private static void LaunchNew(DockItem item)
    {
        if (item.Pin is { } pin)
        {
            PinCatalog.Launch(pin);
            return;
        }
        var first = item.Windows.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first.AppId) && first.AppId.Contains('!'))
            PinCatalog.Launch(new PinnedApp(PinKind.AppId, first.AppId));
        else if (!string.IsNullOrWhiteSpace(first.ExePath))
            PinCatalog.LaunchExe(first.ExePath);
    }

    private void ShowItemMenu(FrameworkElement target, DockItem item)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("DockMenu"), PlacementTarget = target, Placement = PlacementMode.Top };
        var pinItem = new MenuItem { Header = item.IsPinned ? "Desanclar" : "Anclar", Style = (Style)FindResource("DockMenuItem") };
        pinItem.Click += (_, _) => TogglePin(item);
        pinItem.IsEnabled = item.IsPinned || PinFor(item) is not null;
        menu.Items.Add(pinItem);
        if (item.IsRunning)
        {
            var close = new MenuItem
            {
                Header = item.Windows.Count == 1 ? "Cerrar ventana" : "Cerrar todas las ventanas",
                Style = (Style)FindResource("DockMenuItem"),
            };
            close.Click += (_, _) =>
            {
                foreach (var w in item.AppWindows) w.Close();
            };
            menu.Items.Add(close);
        }
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        menu.IsOpen = true;
    }

    // What pinning a running, unpinned app stores: its package app id, else its executable.
    private static PinnedApp? PinFor(DockItem item)
    {
        var first = item.Windows.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first.AppId) && first.AppId.Contains('!')) return new PinnedApp(PinKind.AppId, first.AppId);
        if (!string.IsNullOrWhiteSpace(first.ExePath)) return new PinnedApp(PinKind.Shortcut, first.ExePath);
        return null;
    }

    private void TogglePin(DockItem item)
    {
        var pins = _settings.Dock.Pins ??= new List<PinnedApp>();
        if (item.Pin is { } pin) pins.Remove(pin);
        else if (PinFor(item) is { } add && !pins.Contains(add)) pins.Add(add);
        _store.Save(_settings);
        Refresh();
    }

    private void OnTaskWheel(object sender, MouseWheelEventArgs e)
    {
        TaskScroller.ScrollToHorizontalOffset(TaskScroller.HorizontalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    // ---- start, clock, tray ----------------------------------------------------------------------

    private void OnStartClick(object sender, RoutedEventArgs e) => ShellHelper.ShowStartMenu();

    private void OnClockClick(object sender, RoutedEventArgs e) => ShellHelper.ShowNotificationCenter();

    private void OnOverflowClick(object sender, RoutedEventArgs e) =>
        OverflowRow.Visibility = OverflowRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void UpdateClock()
    {
        var now = DateTime.Now;
        TimeText.Text = DockText.Time(now);
        DateText.Text = DockText.Date(now);
        _clockTimer.Interval = DockText.UntilNextMinute(now) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private static MsNotifyIcon? TrayIconOf(object sender) => (sender as FrameworkElement)?.DataContext as MsNotifyIcon;

    // Forwarding follows RetroBar's NotifyIcon control (Controls/NotifyIcon.xaml.cs).
    private void OnTrayMouseEnter(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        if (TrayIconOf(sender) is not { } icon || sender is not FrameworkElement cell) return;
        var location = cell.PointToScreen(new Point(0, 0));
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // RetroBar passes width/height in Right/Bottom (Shell_NotifyIconGetRect consumes it that way).
        icon.Placement = new NativeMethods.Rect((int)location.X, (int)location.Y,
            (int)(cell.ActualWidth * scale), (int)(cell.ActualHeight * scale));
        icon.IconMouseEnter(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseLeave(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        TrayIconOf(sender)?.IconMouseLeave(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseMove(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        TrayIconOf(sender)?.IconMouseMove(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ChangedButton != MouseButton.Left)
            TrayIconOf(sender)?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
    }

    private void OnTrayMouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (TrayIconOf(sender) is not { } icon) return;
        if (e.ChangedButton == MouseButton.Left)
            icon.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
        icon.IconMouseUp(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
    }

    private static int DoubleClickTime => (int)TaskbarNative.GetDoubleClickTime();
}
```

- [ ] **Step 5: Build and commit**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`, `0 Advertencia(s)`.
```bash
git add src/PCustom.App/App.xaml src/PCustom.App/Dock/DockItem.cs src/PCustom.App/Dock/DockWindow.xaml src/PCustom.App/Dock/DockWindow.xaml.cs
git commit -m "feat(dock): dock window with tasks, tray, overflow, clock and reveal animation

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 16: DockHost, App wiring, settings toggle — verified in dry-run

**Files:**
- Create: `src/PCustom.App/Dock/DockHost.cs`
- Modify: `src/PCustom.App/App.xaml.cs`, `src/PCustom.App/Shell/EdgeWindow.xaml.cs`, `src/PCustom.App/Settings/SettingsView.xaml`, `src/PCustom.App/Settings/SettingsView.xaml.cs`

- [ ] **Step 1: Create `src/PCustom.App/Dock/DockHost.cs`**

```csharp
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>
/// Starts and stops the dock to match <see cref="DockSettings.Enabled"/>. Start hides the native
/// taskbar before ManagedShell creates its own tray window (so the AppBar messages reach explorer
/// directly); Stop disposes ManagedShell first and only then restores the native taskbar.
/// Any failure while starting stops everything again, which restores the native taskbar.
/// </summary>
internal sealed class DockHost : IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly Func<IntPtr> _watchdogWindow;
    private TaskbarHider? _hider;
    private ShellServices? _services;
    private PinCatalog? _catalog;
    private DockWindow? _window;
    private IntPtr _explorerTray;
    private bool _watchdogStarted;
    private bool _stopping;

    public DockHost(AppSettings settings, SettingsStore store, Func<IntPtr> watchdogWindow)
    {
        _settings = settings;
        _store = store;
        _watchdogWindow = watchdogWindow;
    }

    public bool IsRunning => _window is not null;

    public void Apply()
    {
        if (_settings.Dock.Enabled) Start();
        else Stop();
    }

    private void Start()
    {
        if (_window is not null) return;
        try
        {
            var dryRun = DebugFlags.IsSet("dock-dryrun");
            if (_settings.Dock.Pins is null)
            {
                _settings.Dock.Pins = PinCatalog.SeedFromWindows();
                _store.Save(_settings);
            }
            else
            {
                _settings.Dock.Pins = PinCatalog.WithoutMissing(_settings.Dock.Pins);
            }

            if (!_watchdogStarted)
            {
                Watchdog.Start(_watchdogWindow());
                _watchdogStarted = true;
            }
            _hider = new TaskbarHider(dryRun);
            _hider.Hide();
            _services = new ShellServices();
            _catalog = new PinCatalog();
            _window = new DockWindow(_services, _catalog, _settings, _store);
            _window.TaskbarCreated += OnTaskbarCreated;
            _window.Closed += OnWindowClosed;
            _window.Initialize();
            _explorerTray = TaskbarRecovery.FindExplorerTray();
            Log.Info($"dock: started dryRun={dryRun} pins={_settings.Dock.Pins.Count}");
        }
        catch (Exception ex)
        {
            Log.Error("dock: start failed, restoring the native taskbar", ex);
            Stop();
        }
    }

    public void Stop()
    {
        if (_stopping || (_window is null && _services is null && _hider is null)) return;
        _stopping = true;
        try
        {
            try
            {
                _window?.Close();
            }
            catch (Exception ex)
            {
                Log.Error("dock: close window", ex);
            }
            _window = null;
            try
            {
                _services?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("dock: dispose shell services", ex);
            }
            _services = null;
            _catalog?.Dispose();
            _catalog = null;
            _hider?.Restore();
            _hider = null;
            Log.Info("dock: stopped");
        }
        finally
        {
            _stopping = false;
        }
    }

    // Closed from outside (WM_CLOSE from taskkill or another tool): without the dock window the
    // user would have no taskbar at all, so stop and give the native one back.
    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_stopping) return;
        Log.Info("dock: window closed externally, restoring the native taskbar");
        Stop();
    }

    private void OnTaskbarCreated()
    {
        _hider?.Enforce();
        var tray = TaskbarRecovery.FindExplorerTray();
        if (tray == IntPtr.Zero || tray == _explorerTray) return;
        _explorerTray = tray;
        Log.Info("dock: explorer restarted, reloading windows");
        _services?.ReloadTasks();
    }

    public void Dispose() => Stop();
}
```

- [ ] **Step 2: `EdgeWindow` raises `SettingsChanged`**

In `src/PCustom.App/Shell/EdgeWindow.xaml.cs`, replace `OnSettingsChanged` with (keep whatever else phase-1 added to its body; only the event and its invocation at the end are new):
```csharp
    /// <summary>Raised after any settings change was saved (the dock toggle lives in this view).</summary>
    public event Action? SettingsChanged;

    private void OnSettingsChanged()
    {
        _store.Save(_settings);
        RebuildModules();
        _ = StartupRegistration.ApplyAsync(_settings.LaunchAtStartup);
        Relayout();
        SettingsChanged?.Invoke();
    }
```
`Relayout()` also re-applies the effective edge, so toggling the dock moves a primary-Bottom widget to Right and back immediately.

- [ ] **Step 3: Settings toggle**

In `src/PCustom.App/Settings/SettingsView.xaml`, after the `Startup` check box and its divider (`<Border Height="1" ... Margin="0,10"/>`), before the "Cerrar PCustom" button, add:
```xml
        <TextBlock Text="Barra de tareas" Style="{StaticResource ModuleHeader}" Margin="0,0,0,4"/>
        <CheckBox x:Name="DockToggle" Style="{StaticResource Switch}" Content="Barra de tareas propia"
                  Click="OnChanged"/>
        <TextBlock Style="{StaticResource SubtleText}" TextWrapping="Wrap" Margin="0,2,0,0"
                   Text="Oculta la barra de Windows en el monitor principal. Al desactivarla o cerrar PCustom vuelve a aparecer."/>
        <Border Height="1" Background="{StaticResource Divider}" Margin="0,10"/>
```
In `SettingsView.xaml.cs`: in the constructor after `Startup.IsChecked = settings.LaunchAtStartup;` add `DockToggle.IsChecked = settings.Dock.Enabled;`; in `OnChanged` after `_settings.LaunchAtStartup = Startup.IsChecked == true;` add `_settings.Dock.Enabled = DockToggle.IsChecked == true;`.

- [ ] **Step 4: Final `App.xaml.cs`**

The file after this task (adapt if phase-1 changed other parts of it; the dock-related lines are the `_dock` field, `ProcessExit`, `SessionEnding`, the three lines after `StartupRegistration`, and `_dock?.Stop()` in `OnExit` **before** `_host?.StopAll()`):

```csharp
using System.Windows;
using System.Windows.Interop;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Modules;
using PCustom.App.Modules.WhatsApp;
using PCustom.App.Shell;
using PCustom.Core.Settings;

namespace PCustom.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private ModuleHost? _host;
    private DockHost? _dock;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Helper modes run before the single-instance check: they must work while PCustom runs.
        if (e.Args.Length > 0 && e.Args[0] == "--restore-taskbar")
        {
            Log.Info("rescue: --restore-taskbar");
            TaskbarRecovery.RunRescue();
            Shutdown();
            return;
        }
        if (e.Args.Length > 0 && e.Args[0] == Watchdog.Arg)
        {
            Watchdog.Run(e.Args);
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(true, "PCustom.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Info("startup");
        // An always-on widget must survive a bad frame in one module; the error is logged, not hidden.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("unhandled", args.Exception);
            args.Handled = true;
        };
        // The process is going down: show the native taskbar now without blocking; the watchdog or
        // the next start completes the restore from the guard file.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("fatal", args.ExceptionObject as Exception ?? new InvalidOperationException("non-exception throw"));
            TaskbarRecovery.EmergencyShow();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            if (_dock?.IsRunning == true) TaskbarRecovery.EmergencyShow();
        };
        SessionEnding += (_, _) =>
        {
            Log.Info("session ending");
            _dock?.Stop();
        };

        // A previous run that died with the native taskbar hidden left a guard behind.
        if (TaskbarRecovery.RestoreFromGuards(broadcastTaskbarCreated: true, force: false))
            Log.Info("startup: restored the native taskbar left hidden by a previous run");

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        _host = new ModuleHost(CreateModules());
        var window = new EdgeWindow(_host, store, settings);
        MainWindow = window;
        window.Show();
        _ = StartupRegistration.ApplyAsync(settings.LaunchAtStartup);

        _dock = new DockHost(settings, store, () => new WindowInteropHelper(window).Handle);
        window.SettingsChanged += _dock.Apply;
        _dock.Apply();
    }

    private static IWidgetModule[] CreateModules() => new IWidgetModule[]
    {
        new WhatsAppModule(new WindowsNotificationSource()),
    };

    protected override void OnExit(ExitEventArgs e)
    {
        _dock?.Stop();
        _host?.StopAll();
        Log.Info("exit");
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
```

- [ ] **Step 5: Build and test**

Run: `dotnet build PCustom.sln --nologo` → `0 Errores`; `dotnet test tests/PCustom.Tests --nologo` → `Con error: 0`.

- [ ] **Step 6: Dry-run: dock up, native taskbar untouched**

```powershell
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-dryrun
powershell -ExecutionPolicy Bypass -File scripts\dev-register.ps1        # publish + register, no launch
powershell -ExecutionPolicy Bypass -File scripts\dock-enable.ps1
Start-Process "shell:AppsFolder\PCustom_vv8hhyfc46ywj!App"; Start-Sleep -Seconds 6
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `explorerTray=... visible=True abmState=0 shellTrayWndCount=2`, `dock=0x... visible=False`, `guard: none`, two `process:` lines (main and `--watchdog <pid> <hwnd>`). Log: `watchdog started pid=...`, `taskbar dry-run: would hide tray 0x... (state 0)`, `dock: shell services started, promoted tray paths=<n>`, `dock: started dryRun=True pins=<n>` (first run also `dock: seeded <n> pins (...)`), no `ERROR`.

- [ ] **Step 7: Dry-run: reveal, dump, overflow, hide — without the cursor**

```powershell
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-show; Start-Sleep -Seconds 2
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-dump; Start-Sleep -Seconds 2
powershell -ExecutionPolicy Bypass -File scripts\dock-shot.ps1 -Out "$env:TEMP\dock-shown.png"
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-overflow; Start-Sleep -Seconds 1
powershell -ExecutionPolicy Bypass -File scripts\dock-shot.ps1 -Out "$env:TEMP\dock-overflow.png"
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-hide; Start-Sleep -Seconds 2
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: after `dock-show`, `dock=... visible=True rect=L,T-R,B` with `B` = 1048 − 8 = **1040** (work area still 1048 because nothing is hidden in dry-run), centered (`L + R ≈ 1920`). The dump lines list items (`pinned`/`running` counts, exe names or AUMIDs, no titles) and tray counts. Look at both PNGs with the Read tool: rounded dark bar, Start squares, icons, clock; the second shows the overflow row above the main row. After `dock-hide`, `visible=False`.

- [ ] **Step 8: Dry-run: the watchdog path after a kill**

The settings toggle needs a click; the stop paths are exercised from outside instead.
```powershell
$main = Get-CimInstance Win32_Process -Filter "Name='PCustom.App.exe'" | Where-Object { $_.CommandLine -notmatch '--watchdog' }
Stop-Process -Id $main.ProcessId -Force; Start-Sleep -Seconds 5
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `process: none` (the watchdog exits after its parent), `shellTrayWndCount=1`, `visible=True`, `guard: none`; log `watchdog: done`. Apps re-add their tray icons to explorer (broadcast); check with `scripts\dock-shot.ps1 -Out "$env:TEMP	b.png" -Class Shell_TrayWnd`.

- [ ] **Step 9: Commit**

```bash
git add src/PCustom.App/Dock/DockHost.cs src/PCustom.App/App.xaml.cs src/PCustom.App/Shell/EdgeWindow.xaml.cs src/PCustom.App/Settings/SettingsView.xaml src/PCustom.App/Settings/SettingsView.xaml.cs
git commit -m "feat(dock): start and stop the dock from settings, off by default

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 17: Real hide + crash drills

The first task that hides the native taskbar. Every drill ends with the taskbar visible; check it after each one.

- [ ] **Step 1: Leave dry-run and start for real**

The dock is off by default (Task 15), so turn it on first, with PCustom stopped:

```powershell
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
powershell -ExecutionPolicy Bypass -File scripts\dock-debug.ps1 -Flag dock-dryrun -Remove
powershell -ExecutionPolicy Bypass -File scripts\dock-enable.ps1
Start-Process "shell:AppsFolder\PCustom_vv8hhyfc46ywj!App"; Start-Sleep -Seconds 6
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `visible=False abmState=1 shellTrayWndCount=2`, `guard: ...taskbar-guard.json -> {"OriginalState":0,...}`, log `taskbar hidden: tray 0x... original state 0`. Work area is now the full monitor: `dock-show` → rect bottom **1072** (1080 − 8).

- [ ] **Step 2: Watchdog restores after the main process is killed**

```powershell
$main = Get-CimInstance Win32_Process -Filter "Name='PCustom.App.exe'" | Where-Object { $_.CommandLine -notmatch '--watchdog' }
Stop-Process -Id $main.ProcessId -Force; Start-Sleep -Seconds 5
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `visible=True abmState=0 shellTrayWndCount=1 guard: none process: none`; log `taskbar restore: state=0 guards=2 force=False broadcast=True` then `watchdog: done` (inside the package the plain `%LOCALAPPDATA%\PCustom` candidate is redirected to the same LocalCache file, so one guard counts twice).

- [ ] **Step 2b: Window closed from outside restores (the in-process Stop path)**

Start PCustom again (Step 1 command). Then send WM_CLOSE (no `/F`) to its windows: `taskkill /PID <main pid>`; wait 3 s; status. `taskkill` closes only some of the process's top-level windows (observed: ManagedShell's own `Shell_TrayWnd` alone with the dock on; the widget's hidden owner window with the dock off), so each of them must lead to the same orderly exit. Expected: `visible=True abmState=0 shellTrayWndCount=1 guard: none process: none`; log `dock: tray window lost 0x... (hiding=True), restoring the native taskbar` (or `dock: window closed externally ...` / `exit requested: widget window closed externally`, depending on which window received WM_CLOSE), `dock: shell services stopped`, `taskbar restore: state=0 guards=... force=True broadcast=False`, `dock: stopped`, `exit requested: ...`, `exit`, then the watchdog's `watchdog: done`.

- [ ] **Step 3: Kill both processes → next start restores**

Start again (Step 1), then `Get-Process PCustom.App | Stop-Process -Force`; check status → `visible=False`, guard present (this is the expected broken state). Start again **without** the rescue script: `Start-Process "shell:AppsFolder\PCustom_vv8hhyfc46ywj!App"`; within 6 s the log shows `startup: restored the native taskbar left hidden by a previous run` and then `taskbar hidden` again (dock enabled). Stop via the rescue: `powershell -ExecutionPolicy Bypass -File scripts\restore-taskbar.ps1` → `restored=True state=0`, status `visible=True abmState=0 guard: none process: none`.

- [ ] **Step 4: Explorer restart while the dock runs**

Start PCustom; then `Stop-Process -Name explorer -Force; Start-Sleep 3; Start-Process explorer.exe`. Windows does **not** restart explorer by itself after a forced kill on this machine (checked with PCustom stopped: no explorer after 15 s), so start it explicitly. Expected within 10 s: `visible=False abmState=1` with a **new** `explorerTray` handle, log `dock: TaskbarCreated`, `taskbar hidden: tray 0x<new>`, `dock: explorer restarted, reloading windows`. Then `scripts\restore-taskbar.ps1` and check `visible=True`.

- [ ] **Step 5: Fullscreen vs maximized**

With PCustom running: `Start-Process notepad -WindowStyle Maximized`; wait 2 s; `dock-debug -Flag dock-show`; status → `dock ... visible=True` (a maximized window must not hide the dock). Close notepad. Log has no `dock fullscreen hide` line for that window.

- [ ] **Step 6: Leave the machine as you found it**

`powershell -ExecutionPolicy Bypass -File scripts\restore-taskbar.ps1`, then `powershell -ExecutionPolicy Bypass -File scripts\dock-enable.ps1 -Off`, then `scripts\dev-register.ps1 -Launch`. Status: `visible=True abmState=0 guard: none`, one `process:` line (no watchdog: dock off).

- [ ] **Step 7: Record results**

No code changes are expected in this task. If a drill failed, fix the cause in the owning file, re-run **all** drills, and commit with a message naming the drill. Otherwise nothing to commit.

---

### Task 18: Turn the dock on for the user + manual checklist

- [ ] **Step 1: Preconditions**

All Task 17 drills passed in this session. If not, stop here and report; the dock stays off.

- [ ] **Step 2: Enable**

```powershell
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
powershell -ExecutionPolicy Bypass -File scripts\restore-taskbar.ps1
powershell -ExecutionPolicy Bypass -File scripts\dock-enable.ps1
Start-Process "shell:AppsFolder\PCustom_vv8hhyfc46ywj!App"; Start-Sleep -Seconds 6
powershell -ExecutionPolicy Bypass -File scripts\taskbar-status.ps1
```
Expected: `visible=False abmState=1`, guard present, two processes.

- [ ] **Step 3: Hand the user this checklist (in Spanish, in the final report)**

Para comprobar con el ratón (no se puede automatizar):
1. Lleva el ratón al borde inferior del monitor principal y déjalo quieto: la barra sube en ~0,2 s; al salir de ella baja.
2. Clic en una app abierta que no está delante: pasa al frente. Clic otra vez: se minimiza. Con varias ventanas de la misma app: cada clic cambia a la siguiente.
3. Clic en una app anclada cerrada: se abre. Clic central: nueva instancia. Clic derecho: menú Anclar/Desanclar y Cerrar ventana.
4. Bandeja: clic izquierdo y derecho en OneDrive / volumen; el menú aparece junto al icono y la barra no se esconde mientras está abierto. Flecha `^`: fila de iconos ocultos.
5. Botón Inicio abre el menú Inicio; el reloj abre el centro de notificaciones.
6. Una ventana maximizada no esconde ni la barra ni el widget; un juego/vídeo a pantalla completa sí.
7. Ajustes del widget → "Barra de tareas propia" desactivado: la barra de Windows vuelve al instante.
8. Si alguna vez desaparece la barra de Windows sin la de PCustom: Win+R → `powershell -ExecutionPolicy Bypass -File C:\Users\mlara\Music\PCustom\scripts\restore-taskbar.ps1` (añade `-RestartExplorer` si sigue sin aparecer). Manual: Configuración > Personalización > Barra de tareas > Comportamientos > desmarcar "Ocultar automáticamente".

- [ ] **Step 4: Nothing to commit** (settings live in the user's AppData).
