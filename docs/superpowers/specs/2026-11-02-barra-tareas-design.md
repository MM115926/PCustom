# PCustom — Own taskbar ("dock", phase 2) design

Date: 2026-11-02. Status: approved for planning. Plan: `docs/superpowers/plans/2026-11-02-barra-tareas.md`.

Confidence tags: **[Seguro]** verified on this machine or in the library source; **[Probable]** strong inference, not confirmed; **[Suponiendo]** assumption without evidence.

## Goal

Replace the native Windows 11 taskbar on the primary monitor with a PCustom dock that:

- is hidden by default and slides up (slide + fade) when the cursor reaches the bottom edge of the primary monitor, like the phase-1 edge widget reveals itself;
- floats above the bottom edge with rounded corners and the same dark acrylic look as the WhatsApp edge panel (`Backdrop.Apply(AccentAcrylic)`, `App.xaml` brushes and fonts);
- contains, in v1: a Start button, pinned + running apps, the notification area (tray) with click forwarding and an overflow row, and a clock;
- is **solid**: whatever happens to PCustom (normal exit, crash, kill, hang, explorer restart, sign-out), the native taskbar comes back.

## Non-goals (v1)

Window thumbnails/previews, jump lists, drag-to-reorder, search box, Widgets button, show-desktop corner, a dock on secondary monitors (their native taskbars stay), keyboard navigation of the dock, Task View button, badges/progress on icons.

## Constraints and known limitations

- **[Seguro]** Monitor layout: primary `\\.\DISPLAY5` 0,0 1920x1080 (work area bottom 1048, native taskbar 32 px), left `DISPLAY1` X=-2560 (150 %), right `DISPLAY2` X=1920 Y=46. The primary's bottom edge is a hard edge (no monitor below), so a 2-pixel reveal zone at the bottom works across its full width.
- **[Seguro]** `SHAppBarMessage(ABM_GETSTATE)` returns **0** on this machine for the visible, default taskbar (not `ABS_ALWAYSONTOP`=2). The restore fallback state is therefore 0.
- **[Seguro]** Auto-hide (`ABM_SETSTATE` with `ABS_AUTOHIDE`) is shell-wide: secondary-monitor taskbars become auto-hide too. Accepted: they keep working and reveal on hover. Hiding them is out of scope.
- **[Seguro]** Explorer persists auto-hide in `HKCU\...\Explorer\StuckRects3` (`Settings[8]`: 3 = auto-hide, 2 = not). Restarting explorer alone shows the taskbar but **keeps auto-hide**; the rescue script rewrites the byte.
- **[Seguro]** While ManagedShell's tray service runs, apps register their tray icons with **our** `Shell_TrayWnd`; explorer's tray is stale until we dispose (which broadcasts `TaskbarCreated`). If PCustom dies, icons stay registered to a dead window until someone broadcasts `TaskbarCreated` — every recovery path does.
- **[Seguro]** `CopyFromScreen` fails (`Controlador no válido`) while the displays are asleep/the user is away; `PrintWindow(PW_RENDERFULLCONTENT)` works but does not include the DWM blur. Visual verification while the user is away is content-only.
- **[Seguro]** The user forbade cursor automation. Every verification step uses flag files, logs, window-state probes and screenshots, never `SetCursorPos`/`SendInput`.
- **[Probable]** Activating another app's window from the dock can hit the foreground lock; the dock clicks are real user input (the dock window gets the click), which normally grants foreground rights. Fallback `SwitchToThisWindow` after 150 ms.
- **[Probable]** Windows 11 Start menu opens at its usual (centered, bottom) position even with the taskbar hidden; it is invoked by synthesizing the Win key (`ShellHelper.ShowStartMenu`).
- **[Suponiendo]** UWP/WinUI apps in true fullscreen (F11) are detected by the existing bounds rule (no caption, not maximized); not measured.
- Norton blocked new exe creation before. The design adds no new executable: the watchdog is the same `PCustom.App.exe` with an argument; `Add-Type` in PowerShell worked **[Seguro]**.

## Technology

- **ManagedShell 0.0.374** (NuGet, Apache-2.0, commit `855222035e927910ca53fd3215caef056337a048`), referenced only by `PCustom.App`. The net9 project resolves `lib/net6.0-windows7.0` **[Seguro, project.assets.json]**; compile and the full test suite pass with it **[Seguro]**. Runtime on net9 not yet exercised (spike task) **[Probable]**. It references `System.Windows.Forms`, present in the `Microsoft.WindowsDesktop.App` shared framework; `UseWindowsForms` must **not** be set (ImplicitUsings ambiguities).
- Used APIs (verified in source at that commit): `ShellManager(ShellConfig)`, `ShellManager.DefaultShellConfig` (`AutoStartTasksService`, `AutoStartTrayService`, `TaskIconSize`, `PinnedNotifyIcons`), `Tasks.Initialize(bool)`, `Tasks.GroupedWindows` (`TasksService.Windows` is internal), `ApplicationWindow` (`Handle`, `AppUserModelID`, `WinFileName`, `Title`, `Icon`, `State`, `IsMinimized`, `BringToFront`, `Minimize`, `Close`), `NotificationArea` (`TrayIcons`, `PinnedIcons`, `UnpinnedIcons`, `Initialize`, `IsFailed`, `SetTrayHostSizeData`), `NotifyIcon` (`Pin`, `IconMouseEnter/Leave/Move/Down/Up`, `Placement`), `ShellHelper` (`ShowStartMenu`, `ShowNotificationCenter`, `GetAppUserModelIdForHandle`, `ActivateApplication`), `ShellItem`, `ShellLinkHelper.GetLinkTarget`, `ShellLogger`.
- Not used: `ExplorerHelper.HideExplorerTaskbar` (hides **all** taskbars and runs its own 100 ms loop; we need primary only and our own guard-first invariant).

## Visual design

- Floating bar, centered horizontally on the primary monitor, 8 DIP above the work-area bottom, height ~54 DIP (44 DIP buttons + padding), width = content (capped to monitor width − 16 DIP; task list scrolls horizontally with the wheel).
- `DockRoot` border `#66202024` on DWM acrylic, 1 px `Divider` border, `CornerRadius` 8 + DWM `CornerRound`.
- Left to right: Start (four `#4CC2FF` squares) · divider · task buttons (24 px icon; running = 6x3 pill `#99FFFFFF`; active = 16 px pill in `Accent` green; flashing = 16 px pill `#FFB900`) · divider · overflow chevron (`E70E`) · promoted tray icons (16 px) · clock (`HH:mm` 12 pt over `dd/MM/yyyy` 11 pt subtle).
- Overflow: a second row above the main row, inside the dock, right-aligned wrap panel of the non-promoted tray icons (max width 196 DIP).
- Context menu on task buttons: small dark menu (`#F2202024`, radius 8): Anclar/Desanclar, Cerrar ventana / Cerrar todas las ventanas.

## Behavior

- **Reveal:** cursor in the bottom 2 physical rows of the primary monitor, full width, and at rest (moved less than 12 DIP since the last tick, phase-1 `HoverController` with dwell 0, grace 600 ms). Animation: `SetWindowPos` per frame (`CompositionTarget.Rendering`) from below the monitor to the shown position + opacity, 180 ms EaseOut; hide 140 ms EaseIn, then `Hide()`.
- **Stay open** while the cursor is over the shown dock (its rect extended down to the monitor bottom), while the overflow row is open, while our context menu is open, while any `#32768` popup menu is visible (tray app menus), or while the debug `dock-show` hold is set.
- **Click semantics** (`TaskbarClick`): no window → launch the pin; foreground window of the group → minimize (single window) or cycle to the next (several); otherwise activate the first window. Middle click → new instance. Right click → context menu. Start → Start menu. Clock → notification center.
- **Tray:** left click forwards Down+Up on mouse up; right/middle forward Down on mouse down and Up on mouse up (RetroBar pattern). `Placement` is the icon cell in physical pixels so menus open next to it. `SetTrayHostSizeData(bottom edge, shown rect)` so apps that ask for the taskbar position (`ABM_GETTASKBARPOS`) place popups at the bottom.
- **Tray promotion:** icons whose executable path is promoted in `HKCU\Control Panel\NotifyIconSettings\*\IsPromoted=1` are pinned (shown inline); others go to the overflow row. ManagedShell's default pinned GUIDs (volume, network, power, health) stay pinned.
- **Fullscreen:** the dock hides (never reveals) while the phase-1 `FullscreenPolicy` says the primary monitor is fullscreen.
- **Explorer restart:** on `TaskbarCreated`, re-apply hiding (new tray hwnd → auto-hide again) and reload the window list.

## Pins

- Own list in settings: `Dock.Pins` (`PinnedApp(Kind, Target)`; `Shortcut` = `.lnk` path, `AppId` = AUMID). Null until seeded.
- **Seed once** from the Windows pins: `.lnk` files in `%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar` plus AUMIDs found in the UTF-16 `HKCU\...\Explorer\Taskband\Favorites` blob; order = position of the AUMID / `.lnk` file name in that blob, unknown last by name **[Seguro, data observed: Brave, File Explorer, Chrome, PyCharm, Terminal, Store, Claude …]**.
- At every start, pins whose `.lnk` file no longer exists are dropped (not saved until the next change).
- Matching windows to pins: by AUMID **or** by executable path (a Chrome `.lnk` targets `chrome.exe` while Chrome windows carry their own AUMID). A window joins the first matching pin only; unpinned windows group by AUMID, else exe path, else stay alone.

## Safety (the core of "sólido")

Invariant: **the native taskbar is never hidden unless a guard file is on disk first.** If the guard cannot be written, the dock still runs but nothing is hidden.

Guard: `taskbar-guard.json` `{OriginalState, Pid, HiddenAtUtc}` in `%LocalAppData%\PCustom` (MSIX-redirected for the packaged app). Every reader checks both the unpackaged path and `%LocalAppData%\Packages\PCustom_*\LocalCache\Local\PCustom` (the rescue exe run directly has no package identity **[Seguro, phase-1 rule]**). Corrupt guard → restore with fallback state 0.

Hiding: `ABM_SETSTATE(original | ABS_AUTOHIDE)` on explorer's primary `Shell_TrayWnd` (found by owner pid == `GetShellWindow` pid, because ManagedShell creates a second `Shell_TrayWnd` in our process), then `ShowWindowAsync(SW_HIDE)`; a 200 ms timer re-hides when explorer shows it (Win key, Win+number, notifications). Hiding happens **before** ManagedShell starts and restoring **after** it is disposed, so AppBar messages reach explorer directly.

Restore layers, in order of normality:

| Situation | What restores |
|---|---|
| Toggle off / normal exit | `DockHost.Stop`: close dock, dispose ManagedShell (broadcasts `TaskbarCreated`), `ABM_SETSTATE(original)`, show, delete guard |
| Sign-out / shutdown | `SessionEnding` → `Stop` |
| Dock window closed from outside (`WM_CLOSE`, e.g. `taskkill` without `/F`) | `DockWindow.Closed` → `Stop` |
| Unhandled exception (any thread) | `EmergencyShow` (non-blocking `ShowWindowAsync`); guard kept for full restore |
| `ProcessExit` with the dock running | `EmergencyShow` |
| Kill / FailFast / stack overflow | watchdog process (`PCustom.App.exe --watchdog <pid> <hwnd>`) sees the parent exit → full restore + `TaskbarCreated` broadcast |
| UI thread hung (5 pings × 2 s, `SendMessageTimeout WM_NULL SMTO_ABORTIFHUNG`) while a guard exists | watchdog kills PCustom, then full restore |
| Both processes killed (e.g. `dev-register.ps1`) | next start: `RestoreFromGuards` before anything else; `dev-register.ps1` runs `restore-taskbar.ps1` right after killing |
| Everything else | `scripts\restore-taskbar.ps1` (Win+R) or `PCustom.App.exe --restore-taskbar`; `-RestartExplorer` rewrites `StuckRects3` and restarts explorer. Manual: Settings > Personalization > Taskbar > Taskbar behaviors > untick "Automatically hide the taskbar". |

**Default off.** `Dock.Enabled` defaults to `false` in code, so a missing, corrupt or reset settings file always leaves the native taskbar visible. The toggle "Barra de tareas propia" in the phase-1 settings view turns it on; the last plan task turns it on for this user after the verification checklist passes.

## Interaction with phase 1

- **FullscreenPolicy:** with the native taskbar on auto-hide (no work-area reservation) an ordinary **maximized** window covers the whole monitor, which the bounds rule would treat as fullscreen and hide both the widget and the dock. `ForegroundInfo` gains `IsMaximized` (`IsZoomed`) and `HasCaption` (`WS_CAPTION`); such windows never count as fullscreen by bounds. Exclusive D3D/presentation mode still hides. The dock calls the same policy with the primary monitor. `ForegroundReader` (moved out of `EdgeWindow`) is shared.
- **Bottom edge:** move mode lets the widget sit on any edge. While the dock is enabled, a widget placed on the **primary monitor's Bottom** edge is shown on the **Right** edge of that monitor instead (`DockCoexistence.WidgetEdge`). The saved setting is not changed, so disabling the dock puts the widget back where the user put it. `EdgeWindow` reads the effective edge through an `Edge` property everywhere it used `_settings.Edge`.
- **Settings:** new section "Barra de tareas" with the toggle; `EdgeWindow.SettingsChanged` lets `App` apply it live (start/stop the dock without restart).
- **Single instance:** unchanged; `--restore-taskbar` and `--watchdog` run before the mutex check so they work while PCustom runs.
- **Focus:** the dock is `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, `ShowActivated=false`, so clicking it never steals focus from the app the user is about to switch from (required for the minimize/cycle semantics).

## Architecture

`PCustom.Core` (pure, unit-tested):
- `Shell/FullscreenPolicy` (maximized/caption rule), `Shell/DockCoexistence`.
- `Settings/DockSettings` (`Enabled`, `Pins`), `AppSettings.Dock`, `SettingsStore` null-repair.
- `Dock/DockGeometry` (placement for a reveal fraction, reveal zone, over-dock test), `Dock/TaskbarGrouping` (pins + windows → items), `Dock/TaskbarClick`, `Dock/PinSeed`, `Dock/TaskbarGuard` (+ file I/O, candidate paths), `Dock/TrayPromotion`, `Dock/DockText`.

`PCustom.App`:
- `Interop/TaskbarNative` (AppBar, window, broadcast P/Invoke; separate from `Native.cs` to avoid conflicts with phase-1 work).
- `Shell/ForegroundReader`, `Diagnostics/DebugFlags`.
- `Dock/TaskbarRecovery` (find explorer tray, get/set state, `EmergencyShow`, `RestoreFromGuards`, `RunRescue`), `Dock/TaskbarHider`, `Dock/Watchdog`.
- `Dock/ShellServices` (ManagedShell owner, tray promotion, log bridge **Error only** because ManagedShell's debug lines contain window/tray titles), `Dock/PinCatalog` (seed, icons, names, launch), `Dock/DockItem`, `Dock/DockWindow` (XAML + code), `Dock/DockHost` (start/stop orchestration).
- `App.xaml` dock styles; `App.xaml.cs` helper modes, handlers, wiring.

Scripts: `taskbar-status.ps1` (read-only probe), `dock-debug.ps1` (flag files), `dock-shot.ps1` (screen or PrintWindow capture), `restore-taskbar.ps1` (rescue), `dev-register.ps1` (calls the rescue after killing PCustom).

## Data flow

ManagedShell `GroupedWindows` change / window `PropertyChanged` → `DockWindow.QueueRefresh` (dispatcher, background priority) → build `WindowInfo` (handle, AUMID, exe path, minimized) → `TaskbarGrouping.Build(pins, windows)` → in-place sync of the `ObservableCollection<DockItem>` by key (no flicker, no rebuild). Tray: `PinnedIcons` / `UnpinnedIcons` views bound directly. 16 ms tick: debug flags, fullscreen (every 25 ticks), cursor → `HoverController` → reveal/conceal animation.

## Error handling

- Dock start failure (any exception) → logged, `Stop()` → native taskbar restored; the widget keeps running.
- ManagedShell tray failure (`IsFailed`) → logged; dock runs without tray.
- Every `Stop` step is individually guarded so a failure in one does not skip the restore.
- Logs never contain window titles, tray tooltips or message contents: class names, exe file names, counts and handles only.

## Testing

- Unit tests (xUnit, Core): geometry, reveal zone, grouping (Chrome dual-key, packaged apps, keyless windows), click decisions, pin seeding order, guard round-trip/corruption/fallback/candidate paths, tray promotion paths, clock text, coexistence, fullscreen maximized/caption cases, settings defaults and phase-1 file compatibility. 443 tests pass in the verified scratch build **[Seguro]**.
- Agent verification without moving the cursor: `dock-dryrun` (dock runs, nothing hidden), `dock-show` / `dock-hide` / `dock-overflow` / `dock-start` / `dock-dump` one-shot flags, `taskbar-status.ps1` (explorer tray visible, `abmState`, `Shell_TrayWnd` count, dock rect/visible, guards, processes), `dock-shot.ps1`, logs.
- Crash drills: `Stop-Process` of the main process (watchdog restores), kill both (next start restores), rescue script, `--restore-taskbar`.
- Manual checklist for the user (needs a real mouse): reveal feel, task clicks/minimize/cycle, tray menus, Start, clock, maximized window does not hide the dock.

## Risks

- Foreground lock on activation **[Probable]** — fallback `SwitchToThisWindow`, logged when used.
- Explorer re-shows its taskbar on Win key/Win+number; up to 200 ms flicker **[Probable]**.
- `TasksService` calls `SetTaskmanWindow(our hwnd)` and does not undo it on dispose **[Seguro, source]**; effect after stop unknown **[Suponiendo: none visible, explorer keeps its own shell hook]**.
- Watchdog kills PCustom after ~10–20 s of UI hang while hiding; a long legitimate stall (debugger break) also triggers it.
- Child-process package identity for the watchdog **[Probable inherits]**; both guard paths are read regardless.
- ManagedShell targets net6 and runs on net9 **[Seguro compile, Probable runtime]**; the spike task proves it before anything is hidden.
