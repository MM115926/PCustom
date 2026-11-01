# PCustom — Edge widget (phase 1) design

Date: 2026-11-01
Status: approved by user in brainstorming session

## Goal

A Windows 11 desktop customization app. Phase 1 delivers a small, non-intrusive edge
widget that expands on hover and shows WhatsApp messages (read from Windows
notifications), plus optional modules. Phase 2 (separate spec) adds a custom taskbar
replacement in the same app.

Primary quality bar: it must look native to Windows 11 and never get in the way.

## Non-goals (phase 1)

- Replying to messages or opening a specific chat (not possible via notifications; see Constraints).
- Reading WhatsApp history or messages that never produced a Windows notification.
- Any change to the native Windows taskbar (phase 2).
- Multi-monitor placement (primary monitor only).

## Constraints and known limitations

- WhatsApp has no API for personal accounts. Source of truth is Windows notifications
  from WhatsApp Desktop (Store app, package family name starts with `5319275A.WhatsAppDesktop`),
  read with `Windows.UI.Notifications.Management.UserNotificationListener`.
- `UserNotificationListener` requires package identity: the app ships as MSIX and declares
  the `userNotificationListener` capability.
- When the WhatsApp window is focused, WhatsApp shows no toast, so the widget does not see
  that message. Accepted and documented.
- Clicking a toast's action from another app is not possible, and `whatsapp://` deep links need
  a phone number the toast does not carry. Clicking a message brings WhatsApp Desktop to the
  foreground (launch by AUMID/protocol); the user picks the chat.
- `NotificationChanged` events are unreliable for desktop (non-UWP) apps; the module polls
  `GetNotificationsAsync(NotificationKinds.Toast)` once per second instead.

## Technology

- WPF on .NET 9 (`net9.0-windows10.0.19041.0` for WinRT projections), C#.
- MSIX packaging (single-project MSIX or Windows Application Packaging Project), with a
  `StartupTask` for launch at sign-in.
- Acrylic: `DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW)` plus
  `DWMWA_USE_IMMERSIVE_DARK_MODE` and DWM rounded corners (DWM rounds all four corners; one-sided
  rounding is not available), on a window with transparent WPF background. Because the window is
  never activated, DWM may render the inactive (flat) fallback; if verification shows that, switch
  to the `SetWindowCompositionAttribute` accent-acrylic path (`BackdropKind.AccentAcrylic`), which
  does not depend on activation.
- ManagedShell (Apache-2.0, WPF) is the chosen base for phase 2; phase 1 may use its
  `FullScreenHelper` for fullscreen detection, otherwise `SHQueryUserNotificationState`.
- Tests: xUnit, logic only.

## Visual design (chosen in mockups)

- Shape: thin edge tab (option B). Collapsed: 6 x 70 px strip on the right edge of the primary
  monitor, vertically centered-high. Edge side (left/right) configurable.
- Style: dark acrylic, Windows 11 native look (option A). Segoe UI Variable, 12 px body,
  12 px corner radius on the screen-facing side only, subtle 1 px white 8% border, soft shadow.
- Expanded: ~300 px wide, height fits content (max ~70% of work area, then scrolls).
  Header row per module; messages show avatar initial (color hashed from sender), sender, time,
  one-line preview with ellipsis.
- Accent: WhatsApp green `#25D366`.

## Behavior

- Hover-to-expand after 250 ms dwell; collapse 400 ms after the pointer leaves.
- Never steals focus: `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, topmost, not in taskbar or Alt+Tab.
  Clicks inside the panel act without activating the window.
- Indicator: collapsed strip is neutral gray when nothing is pending; turns green while any
  module reports pending items. On each new WhatsApp message it blinks once (short brightness
  pulse), then stays green.
- Hidden while a fullscreen app (game, video, presentation) is in the foreground on the same monitor.
- Settings via a gear icon in the panel: module on/off toggles, edge side, launch at startup.

## Architecture

```
App (WPF, MSIX)
├── Shell/
│   ├── EdgeWindow            borderless topmost no-activate window; collapsed/expanded states
│   ├── HoverController       dwell/grace timing state machine (pure, testable with fake clock)
│   ├── Backdrop              DWM acrylic/dark-mode/corner interop
│   └── FullscreenWatcher     raises Hidden/Visible
├── Modules/
│   ├── IWidgetModule         Id, DisplayName, IsEnabled, View (UserControl), HasPending,
│   │                         event PendingChanged, event Pulse (new item), Start/Stop
│   ├── ModuleHost            loads modules, applies enabled set, aggregates HasPending/Pulse
│   ├── WhatsApp/
│   │   ├── INotificationSource      abstraction over UserNotificationListener (fakeable)
│   │   ├── ToastReader              UserNotification -> ToastMessage (title, body, time, id)
│   │   ├── NotificationDiff         previous vs current id sets -> Added/Removed (pure)
│   │   └── WhatsAppModule           polling loop, mirrors Action Center, raises Pulse per Added
│   ├── Media/   (off by default) GlobalSystemMediaTransportControlsSessionManager
│   ├── Clock/   (off by default)
│   └── System/  (off by default) CPU, RAM, battery (volume deferred: needs Core Audio COM)
└── Settings/
    └── SettingsStore         JSON at %LocalAppData%\PCustom\settings.json; corrupt/missing -> defaults
```

Each module is self-contained: the host only knows `IWidgetModule`. Phase 2's taskbar is a
separate top-level component, not a module, but reuses `Backdrop`, `SettingsStore`, and the
hover state machine.

## Data flow (WhatsApp)

1. Poll every 1 s: `GetNotificationsAsync(Toast)`, filter by WhatsApp `AppInfo.PackageFamilyName`.
2. `ToastReader` extracts text elements: first = title (contact or group), rest = body.
   Group body arrives as `Sender: text` and is shown as-is. Hidden preview -> body shown as
   "Nuevo mensaje".
3. `NotificationDiff` compares with the previous id set. Added -> insert at top + `Pulse`.
   Removed (user read/dismissed it in Windows or WhatsApp) -> remove from list.
4. `HasPending` = list not empty -> strip green.
5. First poll after startup populates the list without pulsing.

## Error handling

All shown as one inline line in the affected module, never a dialog:

| Condition | Shown | Action |
|---|---|---|
| Listener access Denied/Unspecified | "Permite leer notificaciones" | button opens `ms-settings:privacy-notifications` |
| No WhatsApp messages (incl. not installed / toasts disabled; indistinguishable from outside) | "Sin mensajes nuevos." + hint link | link opens `ms-settings:notifications` |
| Poll throws | keep last list, log, retry next tick | — |
| Settings file corrupt/missing | nothing | load defaults, rewrite file |
| DPI / work-area change | nothing | reposition window |

Logging: rolling text log in `%LocalAppData%\PCustom\logs`, never message contents.

## Testing

Automated (xUnit): `NotificationDiff`, `ToastReader` parsing (direct, group, hidden preview,
empty), `SettingsStore` round-trip and corrupt file, `HoverController` timings with fake clock,
`ModuleHost` pending aggregation with fake modules.

Manual checklist on the real machine:
- Message from phone -> strip blinks once, stays green; panel shows it.
- Open that chat in WhatsApp -> item disappears within ~1 s.
- Typing in Notepad while hovering/clicking the panel -> focus stays in Notepad.
- Fullscreen video -> widget hidden; exit -> visible.
- Toggle modules in settings -> panel updates, persists across restart.
- Revoke notification permission -> inline message with working settings button.
