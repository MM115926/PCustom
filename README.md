# PCustom

Windows 11 customization in one small app (WPF, .NET 9): an edge widget, your own taskbar (dock),
a floating clock and info panel, a launcher with search, desktop boxes, and system indicators and
notices.

## Features

- **Edge widget**: a thin strip on the screen edge with a lit pill per chat app (WhatsApp, Instagram)
  that opens a panel with unread messages, PC stats and more. Every feature has a switch in Settings.
- **Dock (own taskbar)**: one dock per monitor, shown by the pointer or the Windows key, with live
  window previews, unread badges, per-app volume on the mouse wheel and window actions like the
  Windows taskbar. The native taskbar always comes back, even if PCustom dies.
- **Floating clock and info panel**: clock with seconds that fades near the pointer; a pill showing
  the microphone or camera in use, the next alarm and the stopwatch; weather, internet speed and ping.
- **Launcher and search**: most-used apps, screen time, Spotify with synced lyrics, alarms, timers,
  a task list, notes, and a global search box with unit and currency conversion.
- **Desktop boxes**: folders and notes as boxes on the desktop, rules to organize files, hide-all.
- **Indicators and notices**: volume, brightness, lock keys and microphone indicators replacing the
  Windows flyout; notices for battery, Bluetooth/USB devices, network, finished downloads, low disk
  space, a hot GPU and eye breaks, all kept quiet while something runs full screen.
- **Claude Code integration** (full edition only): session alerts, projects and token usage.

Two editions are built: **Full** and **Lite** (no Claude Code integration and no crypto prices).

## Install

Download `PCustomSetup.exe` (or `PCustomSetup-Lite.exe`) from the
[Releases](https://github.com/MM115926/PCustom/releases) page and run it. Everything is included,
nothing else is downloaded, and **no administrator rights are needed**.

- If Windows already trusts the package's signing certificate, PCustom is installed as an MSIX
  package for the current user.
- Otherwise it is copied to `%LOCALAPPDATA%\Programs\PCustom`, with a Start menu shortcut and an
  entry in *Installed apps*. In this mode PCustom cannot read Windows notifications, so the WhatsApp
  and Instagram modules are unavailable (reading other apps' notifications needs package identity,
  and trusting the signature needs an administrator).

PCustom starts with Windows and checks GitHub releases for updates. Settings live in
`%LOCALAPPDATA%\PCustom` and survive updates and uninstalling.

Requires Windows 10 (version 2004) or Windows 11, x64.

### Uninstall

*Settings › Apps › Installed apps › PCustom*, or run `PCustomSetup.exe --uninstall` from the install
folder (per-user install). A package install is removed from Settings in the usual way.

## Build

Requirements: Windows, the .NET 9 SDK and the Windows 10/11 SDK (`makeappx.exe`, `signtool.exe`).

```powershell
dotnet test tests/PCustom.Tests          # unit tests
scripts\dev-register.ps1 -Launch         # build and register a debug package for development
build-installer.bat                      # artifacts\release\PCustomSetup.exe (full)
build-installer-lite.bat                 # artifacts\release\PCustomSetup-Lite.exe
```

The installer script publishes the app self-contained, packs and signs the MSIX with a self-signed
`CN=PCustom` certificate kept in your user certificate store (created on first run and never written
to the repository), and embeds both in a single setup exe. Pass `-Version 1.0.3.0` to the script to
raise the version.

## Layout

| Path | What |
| --- | --- |
| `src/PCustom.App` | The WPF application |
| `src/PCustom.Core` | Settings and logic without UI |
| `installer/PCustom.Setup` | The single-file setup |
| `packaging` | MSIX manifest and assets |
| `scripts` | Build and development scripts |
| `tests` | Unit tests |
