# PCustom Edge Widget (Phase 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A WPF/.NET 9 MSIX-packaged Windows 11 app that shows a 6 px edge strip which expands on hover into a dark acrylic panel with toggleable modules: WhatsApp (from Windows notifications), media, clock, system.

**Architecture:** `PCustom.Core` holds all pure logic (diffing, parsing, hover state machine, settings, signal aggregation, CPU math) and is unit-tested. `PCustom.App` (WPF) holds Win32/DWM interop, the edge window, and module views; WinRT access goes through thin adapters. The app runs with package identity via loose-file MSIX registration (`Add-AppxPackage -Register`, Developer Mode is ON on this machine), required by `UserNotificationListener`.

**Tech Stack:** .NET 9 SDK 9.0.316, WPF, C# 13, `net9.0-windows10.0.19041.0` (WinRT projections), xUnit, Windows SDK 10.0.26100 (makeappx/signtool available, not needed for dev).

**Spec:** `docs/superpowers/specs/2026-11-01-widget-borde-design.md`

**Facts verified on this machine (2026-11-01):**
- WhatsApp package family: `5319275A.WhatsAppDesktop_cv1g1gvanyjgm`, AUMID `5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App`.
- Developer Mode: `AllowDevelopmentWithoutDevLicense = 1`.
- Templates available: `wpf`, `classlib`, `xunit`.

**Important runtime rule:** the app only has package identity when launched through its AUMID (`shell:AppsFolder\<PFN>!App`, done by `scripts/dev-register.ps1 -Launch`). Running `PCustom.App.exe` directly has NO identity and the notification listener throws.

**Log location:** MSIX full-trust apps may have `%LocalAppData%` writes redirected. Check both `%LocalAppData%\PCustom\logs` and `%LocalAppData%\Packages\PCustom_*\LocalCache\Local\PCustom\logs`.

---

## File Structure

```
PCustom.sln
.gitignore
README.md
scripts/
  make-assets.ps1          generates packaging/Assets/*.png
  dev-register.ps1         publish -> copy manifest/assets -> Add-AppxPackage -Register [-Launch]
packaging/
  AppxManifest.xml
  Assets/StoreLogo.png, Square150x150Logo.png, Square44x44Logo.png
src/PCustom.Core/
  PCustom.Core.csproj
  Notifications/NotificationDiff.cs     id-set diff
  Notifications/ToastMessage.cs         ToastMessage record + ToastReader
  Notifications/NotificationSource.cs   ListenerAccess, RawToast, INotificationSource
  Notifications/WhatsAppTracker.cs      mirrors Action Center for WhatsApp toasts
  Shell/HoverController.cs              dwell/grace state machine
  Settings/AppSettings.cs               AppSettings, EdgeSide
  Settings/SettingsStore.cs             JSON load/save with fallback
  Modules/ModuleSignals.cs              IModuleSignals + ModuleSignalAggregator
  Presentation/AvatarStyle.cs           initial, palette index, time text
  Sys/CpuMath.cs                        CPU usage from GetSystemTimes deltas
src/PCustom.App/
  PCustom.App.csproj
  app.manifest                          PerMonitorV2 DPI
  App.xaml / App.xaml.cs                styles + composition root
  Diagnostics/Log.cs
  Interop/Native.cs                     P/Invoke
  Shell/Backdrop.cs                     DWM / accent acrylic
  Shell/EdgeWindow.xaml(.cs)            strip + panel window
  Shell/StartupRegistration.cs          MSIX StartupTask
  Modules/IWidgetModule.cs
  Modules/ModuleHost.cs
  Modules/WhatsApp/WindowsNotificationSource.cs
  Modules/WhatsApp/WhatsAppModule.cs
  Modules/WhatsApp/WhatsAppView.xaml(.cs)
  Modules/Media/MediaModule.cs
  Modules/Media/MediaView.xaml(.cs)
  Modules/Clock/ClockModule.cs
  Modules/SystemInfo/SystemModule.cs
  Modules/SystemInfo/SystemView.xaml(.cs)
  Settings/SettingsView.xaml(.cs)
tests/PCustom.Tests/
  PCustom.Tests.csproj
  NotificationDiffTests.cs, ToastReaderTests.cs, WhatsAppTrackerTests.cs,
  HoverControllerTests.cs, SettingsStoreTests.cs, ModuleSignalAggregatorTests.cs,
  AvatarStyleTests.cs, CpuMathTests.cs
```

Naming constraints: the system module lives in namespace `PCustom.App.Modules.SystemInfo` (a `...Modules.System` namespace shadows `System` inside XAML-generated code), and XAML elements must not be named after WPF types (`PanelRoot`, `MessageList`, not `Panel`, `List`).

Commits: every commit message ends with a blank line and `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

---

### Task 1: Solution scaffold

**Files:**
- Create: `PCustom.sln`, `src/PCustom.Core/PCustom.Core.csproj`, `src/PCustom.App/*` (template), `tests/PCustom.Tests/PCustom.Tests.csproj`
- Modify: `.gitignore`

- [ ] **Step 1: Create projects**

Run from `C:\Users\mlara\Music\PCustom` (bash):
```bash
dotnet new sln -n PCustom
dotnet new classlib -n PCustom.Core -o src/PCustom.Core -f net9.0
dotnet new wpf -n PCustom.App -o src/PCustom.App -f net9.0
dotnet new xunit -n PCustom.Tests -o tests/PCustom.Tests -f net9.0
rm -f src/PCustom.Core/Class1.cs tests/PCustom.Tests/UnitTest1.cs
dotnet sln add src/PCustom.Core/PCustom.Core.csproj src/PCustom.App/PCustom.App.csproj tests/PCustom.Tests/PCustom.Tests.csproj
dotnet add tests/PCustom.Tests reference src/PCustom.Core
dotnet add src/PCustom.App reference src/PCustom.Core
```

- [ ] **Step 2: Replace `src/PCustom.App/PCustom.App.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net9.0-windows10.0.19041.0</TargetFramework>
    <SupportedOSPlatformVersion>10.0.19041.0</SupportedOSPlatformVersion>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PlatformTarget>x64</PlatformTarget>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <SelfContained>false</SelfContained>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <AssemblyName>PCustom.App</AssemblyName>
    <RootNamespace>PCustom.App</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\PCustom.Core\PCustom.Core.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 3: Create `src/PCustom.App/app.manifest`**

```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="PCustom.App"/>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>
    </application>
  </compatibility>
</assembly>
```

- [ ] **Step 4: Append to `.gitignore`**

```
bin/
obj/
artifacts/
*.user
.vs/
```

- [ ] **Step 5: Build**

Run: `dotnet build PCustom.sln --nologo`
Expected: `Compilación correcta` / `Build succeeded`, 0 errors.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "chore: scaffold solution (Core, App, Tests)"
```

---

### Task 2: Packaging + listener spike (de-risk package identity)

**Files:**
- Create: `scripts/make-assets.ps1`, `scripts/dev-register.ps1`, `packaging/AppxManifest.xml`, `src/PCustom.App/Diagnostics/Log.cs`
- Modify: `src/PCustom.App/App.xaml`, `src/PCustom.App/App.xaml.cs`
- Delete: `src/PCustom.App/MainWindow.xaml`, `src/PCustom.App/MainWindow.xaml.cs`

- [ ] **Step 1: Create `scripts/make-assets.ps1`**

```powershell
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'packaging\Assets'
New-Item -ItemType Directory -Force $dir | Out-Null
foreach ($spec in @(@('StoreLogo', 50), @('Square150x150Logo', 150), @('Square44x44Logo', 44))) {
    $name = $spec[0]; $px = $spec[1]
    $bmp = New-Object System.Drawing.Bitmap $px, $px
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 40))
    $w = [math]::Max(2, [int]($px * 0.12)); $h = [int]($px * 0.5)
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 37, 211, 102))
    $g.FillRectangle($brush, [int]($px - $w - $px * 0.18), [int](($px - $h) / 2), $w, $h)
    $bmp.Save((Join-Path $dir "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $brush.Dispose(); $g.Dispose(); $bmp.Dispose()
}
Write-Host "Assets written to $dir"
```

Run: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/make-assets.ps1`
Expected: `Assets written to ...\packaging\Assets`, three PNGs exist.

- [ ] **Step 2: Create `packaging/AppxManifest.xml`**

```xml
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
  xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap3 desktop rescap">
  <Identity Name="PCustom" Publisher="CN=PCustom" Version="1.0.0.0" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>PCustom</DisplayName>
    <PublisherDisplayName>PCustom</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="es-es" />
  </Resources>
  <Applications>
    <Application Id="App" Executable="PCustom.App.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="PCustom" Description="PCustom"
        BackgroundColor="transparent"
        Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png" />
      <Extensions>
        <desktop:Extension Category="windows.startupTask" Executable="PCustom.App.exe" EntryPoint="Windows.FullTrustApplication">
          <desktop:StartupTask TaskId="PCustomStartup" Enabled="true" DisplayName="PCustom" />
        </desktop:Extension>
      </Extensions>
    </Application>
  </Applications>
  <Capabilities>
    <uap3:Capability Name="userNotificationListener" />
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
```

If registration later fails with a schema/ordering error on `<Capabilities>`, swap the two capability lines and retry.

- [ ] **Step 3: Create `scripts/dev-register.ps1`**

```powershell
param([switch]$Launch)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts\pkg'
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish (Join-Path $root 'src\PCustom.App\PCustom.App.csproj') -c Debug -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Copy-Item (Join-Path $root 'packaging\AppxManifest.xml') $out -Force
Copy-Item (Join-Path $root 'packaging\Assets') $out -Recurse -Force
Add-AppxPackage -Register (Join-Path $out 'AppxManifest.xml') -ForceApplicationShutdown
$pfn = (Get-AppxPackage -Name PCustom).PackageFamilyName
Write-Host "Registered $pfn"
if ($Launch) { Start-Process "shell:AppsFolder\$pfn!App" }
```

- [ ] **Step 4: Create `src/PCustom.App/Diagnostics/Log.cs`**

```csharp
using System.IO;

namespace PCustom.App.Diagnostics;

internal static class Log
{
    private static readonly object Gate = new();
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "logs");

    public static void Info(string message) => Write("INFO", message);

    // Never pass message contents (WhatsApp text) here: only context and exception type/message.
    public static void Error(string context, Exception ex) =>
        Write("ERROR", $"{context}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(Path.Combine(Dir, $"pcustom-{DateTime.Now:yyyyMMdd}.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // Logging must never crash the widget; a full disk or locked file is not actionable here.
        }
    }
}
```

- [ ] **Step 5: Delete MainWindow, write spike `App.xaml` / `App.xaml.cs`**

```bash
rm src/PCustom.App/MainWindow.xaml src/PCustom.App/MainWindow.xaml.cs
```

`src/PCustom.App/App.xaml`:
```xml
<Application x:Class="PCustom.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Application.Resources />
</Application>
```

`src/PCustom.App/App.xaml.cs` (temporary spike, replaced in Task 12):
```csharp
using System.Windows;
using PCustom.App.Diagnostics;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCustom.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            var count = -1;
            var whatsapp = -1;
            if (access == UserNotificationListenerAccessStatus.Allowed)
            {
                var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                count = list.Count;
                whatsapp = list.Count(n =>
                {
                    try { return (n.AppInfo?.PackageFamilyName ?? "").StartsWith("5319275A.WhatsAppDesktop"); }
                    catch { return false; }
                });
            }
            Log.Info($"SPIKE access={access} toasts={count} whatsapp={whatsapp}");
        }
        catch (Exception ex)
        {
            Log.Error("SPIKE", ex);
        }
        Shutdown();
    }
}
```

- [ ] **Step 6: Register and launch**

Run: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev-register.ps1 -Launch`
Expected: `Registered PCustom_<hash>`. Windows may show a consent prompt for notification access: the USER must click Allow (tell them before running).

- [ ] **Step 7: Read the spike result**

Run (PowerShell):
```powershell
Start-Sleep -Seconds 5
Get-ChildItem "$env:LOCALAPPDATA\PCustom\logs","$env:LOCALAPPDATA\Packages\PCustom_*\LocalCache\Local\PCustom\logs" -Filter *.log -Recurse -ErrorAction SilentlyContinue | Get-Content | Select-String SPIKE
```
Expected: `SPIKE access=Allowed toasts=<n> whatsapp=<m>`. If `access=Denied`: open `ms-settings:privacy-notifications`, enable access for apps / PCustom, rerun Step 6. If an exception mentions identity/`Element not found`, STOP and report: the packaging approach needs revisiting before any further task.

- [ ] **Step 8: Commit**

```bash
git add -A && git commit -m "feat: MSIX dev packaging and notification listener spike"
```

---

### Task 3: NotificationDiff

**Files:**
- Create: `src/PCustom.Core/Notifications/NotificationDiff.cs`
- Test: `tests/PCustom.Tests/NotificationDiffTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class NotificationDiffTests
{
    [Fact]
    public void Detects_added_and_removed_ids()
    {
        var r = NotificationDiff.Compute(new uint[] { 1, 2, 3 }, new uint[] { 2, 3, 4, 5 });
        Assert.Equal(new uint[] { 4, 5 }, r.Added);
        Assert.Equal(new uint[] { 1 }, r.Removed);
    }

    [Fact]
    public void Identical_sets_produce_no_changes()
    {
        var r = NotificationDiff.Compute(new uint[] { 7, 8 }, new uint[] { 8, 7 });
        Assert.Empty(r.Added);
        Assert.Empty(r.Removed);
    }

    [Fact]
    public void Empty_previous_means_everything_added()
    {
        var r = NotificationDiff.Compute(Array.Empty<uint>(), new uint[] { 1, 1, 2 });
        Assert.Equal(new uint[] { 1, 2 }, r.Added);
        Assert.Empty(r.Removed);
    }
}
```

- [ ] **Step 2: Run, expect FAIL (type missing)**

Run: `dotnet test tests/PCustom.Tests --nologo --filter NotificationDiffTests`
Expected: build error `CS0246 ... NotificationDiff`.

- [ ] **Step 3: Implement**

```csharp
namespace PCustom.Core.Notifications;

public sealed record DiffResult(IReadOnlyList<uint> Added, IReadOnlyList<uint> Removed);

public static class NotificationDiff
{
    public static DiffResult Compute(IReadOnlyCollection<uint> previous, IReadOnlyCollection<uint> current)
    {
        var prev = previous.ToHashSet();
        var cur = current.ToHashSet();
        var added = current.Where(id => !prev.Contains(id)).Distinct().ToList();
        var removed = previous.Where(id => !cur.Contains(id)).Distinct().ToList();
        return new DiffResult(added, removed);
    }
}
```

- [ ] **Step 4: Run, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo --filter NotificationDiffTests`
Expected: `Passed: 3`.

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat(core): notification id diff"
```

---

### Task 4: ToastReader, RawToast, INotificationSource

**Files:**
- Create: `src/PCustom.Core/Notifications/ToastMessage.cs`, `src/PCustom.Core/Notifications/NotificationSource.cs`
- Test: `tests/PCustom.Tests/ToastReaderTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class ToastReaderTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 1, 21, 4, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Direct_message_uses_first_text_as_title()
    {
        var m = ToastReader.Read(5, new[] { "Marta", "¿Al final quedamos a las 8?" }, T)!;
        Assert.Equal(5u, m.Id);
        Assert.Equal("Marta", m.Title);
        Assert.Equal("¿Al final quedamos a las 8?", m.Body);
        Assert.Equal(T, m.Time);
    }

    [Fact]
    public void Group_message_keeps_sender_prefix_and_joins_extra_lines()
    {
        var m = ToastReader.Read(1, new[] { "Familia", "Papá: mirad", "la foto" }, T)!;
        Assert.Equal("Familia", m.Title);
        Assert.Equal("Papá: mirad la foto", m.Body);
    }

    [Fact]
    public void Hidden_preview_gets_placeholder_body()
    {
        var m = ToastReader.Read(1, new[] { "Javi" }, T)!;
        Assert.Equal(ToastReader.HiddenPreviewBody, m.Body);
    }

    [Fact]
    public void Empty_or_blank_texts_return_null()
    {
        Assert.Null(ToastReader.Read(1, Array.Empty<string>(), T));
        Assert.Null(ToastReader.Read(1, new[] { " ", "" }, T));
    }
}
```

- [ ] **Step 2: Run, expect FAIL**

Run: `dotnet test tests/PCustom.Tests --nologo --filter ToastReaderTests`
Expected: build error, `ToastReader` not found.

- [ ] **Step 3: Implement `ToastMessage.cs`**

```csharp
namespace PCustom.Core.Notifications;

public sealed record ToastMessage(uint Id, string Title, string Body, DateTimeOffset Time);

public static class ToastReader
{
    public const string HiddenPreviewBody = "Nuevo mensaje";

    public static ToastMessage? Read(uint id, IReadOnlyList<string> texts, DateTimeOffset time)
    {
        var parts = texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList();
        if (parts.Count == 0) return null;
        var body = parts.Count > 1 ? string.Join(" ", parts.Skip(1)) : HiddenPreviewBody;
        return new ToastMessage(id, parts[0], body, time);
    }
}
```

- [ ] **Step 4: Implement `NotificationSource.cs`**

```csharp
namespace PCustom.Core.Notifications;

public enum ListenerAccess { Allowed, Denied, Unspecified }

public sealed record RawToast(uint Id, string AppFamilyName, IReadOnlyList<string> Texts, DateTimeOffset Time);

public interface INotificationSource
{
    Task<ListenerAccess> RequestAccessAsync();
    ListenerAccess GetAccess();
    Task<IReadOnlyList<RawToast>> GetToastsAsync();
}
```

- [ ] **Step 5: Run, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo --filter ToastReaderTests`
Expected: `Passed: 4`.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "feat(core): toast text reader and notification source contract"
```

---

### Task 5: WhatsAppTracker

**Files:**
- Create: `src/PCustom.Core/Notifications/WhatsAppTracker.cs`
- Test: `tests/PCustom.Tests/WhatsAppTrackerTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class WhatsAppTrackerTests
{
    private const string Wa = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 20, 0, 0, TimeSpan.Zero);

    private static RawToast Toast(uint id, string family, string title, int minute) =>
        new(id, family, new[] { title, "hola" }, T0.AddMinutes(minute));

    [Fact]
    public void First_apply_loads_existing_messages_without_new_count()
    {
        var t = new WhatsAppTracker();
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        Assert.True(u.Changed);
        Assert.Equal(0, u.NewMessages);
        Assert.Equal(new[] { "B", "A" }, t.Messages.Select(m => m.Title));
    }

    [Fact]
    public void Later_additions_count_as_new_and_go_on_top()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(3, Wa, "C", 5) });
        Assert.Equal(1, u.NewMessages);
        Assert.Equal("C", t.Messages[0].Title);
    }

    [Fact]
    public void Removed_from_action_center_disappears()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        var u = t.Apply(new[] { Toast(2, Wa, "B", 2) });
        Assert.True(u.Changed);
        Assert.Equal(0, u.NewMessages);
        Assert.Single(t.Messages);
        Assert.Equal("B", t.Messages[0].Title);
    }

    [Fact]
    public void Other_apps_are_ignored()
    {
        var t = new WhatsAppTracker();
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { Toast(9, "Microsoft.Outlook_8wekyb3d8bbwe", "Mail", 1) });
        Assert.False(u.Changed);
        Assert.Empty(t.Messages);
    }

    [Fact]
    public void No_change_when_same_set()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1) });
        Assert.False(u.Changed);
        Assert.Equal(0, u.NewMessages);
    }
}
```

- [ ] **Step 2: Run, expect FAIL**

Run: `dotnet test tests/PCustom.Tests --nologo --filter WhatsAppTrackerTests`
Expected: build error, `WhatsAppTracker` not found.

- [ ] **Step 3: Implement**

```csharp
namespace PCustom.Core.Notifications;

public sealed record TrackerUpdate(bool Changed, int NewMessages);

public sealed class WhatsAppTracker
{
    public const string FamilyPrefix = "5319275A.WhatsAppDesktop";

    private HashSet<uint>? _known;
    private readonly List<ToastMessage> _messages = new();

    public IReadOnlyList<ToastMessage> Messages => _messages;

    public TrackerUpdate Apply(IReadOnlyList<RawToast> toasts)
    {
        var mine = toasts
            .Where(t => t.AppFamilyName.StartsWith(FamilyPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var ids = mine.Select(t => t.Id).ToList();
        var firstRun = _known is null;
        var diff = NotificationDiff.Compute(_known ?? new HashSet<uint>(), ids);
        _known = ids.ToHashSet();

        var removed = diff.Removed.ToHashSet();
        _messages.RemoveAll(m => removed.Contains(m.Id));

        var added = diff.Added.ToHashSet();
        foreach (var t in mine.Where(t => added.Contains(t.Id)).OrderBy(t => t.Time))
        {
            var msg = ToastReader.Read(t.Id, t.Texts, t.Time);
            if (msg is not null) _messages.Insert(0, msg);
        }

        var changed = diff.Added.Count > 0 || diff.Removed.Count > 0;
        return new TrackerUpdate(changed, firstRun ? 0 : diff.Added.Count);
    }
}
```

- [ ] **Step 4: Run, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo --filter WhatsAppTrackerTests`
Expected: `Passed: 5`.

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat(core): WhatsApp tracker mirroring Action Center"
```

---

### Task 6: HoverController

**Files:**
- Create: `src/PCustom.Core/Shell/HoverController.cs`
- Test: `tests/PCustom.Tests/HoverControllerTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class HoverControllerTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
    private static HoverController New() => new(Ms(250), Ms(400));

    [Fact]
    public void Expands_only_after_dwell()
    {
        var h = New();
        Assert.False(h.Update(true, Ms(0)));
        Assert.False(h.Update(true, Ms(240)));
        Assert.True(h.Update(true, Ms(250)));
        Assert.Equal(HoverState.Expanded, h.State);
    }

    [Fact]
    public void Brief_pass_does_not_expand()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(false, Ms(100));
        Assert.False(h.Update(true, Ms(300)));
        Assert.Equal(HoverState.Collapsed, h.State);
    }

    [Fact]
    public void Collapses_after_grace_and_reentry_cancels()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(true, Ms(250));
        Assert.False(h.Update(false, Ms(300)));
        Assert.False(h.Update(true, Ms(600)));
        Assert.False(h.Update(false, Ms(700)));
        Assert.False(h.Update(false, Ms(1000)));
        Assert.True(h.Update(false, Ms(1100)));
        Assert.Equal(HoverState.Collapsed, h.State);
    }

    [Fact]
    public void ForceCollapse_resets()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(true, Ms(250));
        h.ForceCollapse();
        Assert.Equal(HoverState.Collapsed, h.State);
        Assert.False(h.Update(true, Ms(300)));
    }
}
```

- [ ] **Step 2: Run, expect FAIL**

Run: `dotnet test tests/PCustom.Tests --nologo --filter HoverControllerTests`
Expected: build error, `HoverController` not found.

- [ ] **Step 3: Implement**

```csharp
namespace PCustom.Core.Shell;

public enum HoverState { Collapsed, Expanded }

public sealed class HoverController
{
    private readonly TimeSpan _dwell;
    private readonly TimeSpan _grace;
    private TimeSpan? _insideSince;
    private TimeSpan? _outsideSince;

    public HoverController(TimeSpan dwell, TimeSpan grace)
    {
        _dwell = dwell;
        _grace = grace;
    }

    public HoverState State { get; private set; } = HoverState.Collapsed;

    /// <summary>Feeds one pointer sample. Returns true when <see cref="State"/> changed.</summary>
    public bool Update(bool pointerInside, TimeSpan now)
    {
        if (pointerInside)
        {
            _outsideSince = null;
            _insideSince ??= now;
            if (State == HoverState.Collapsed && now - _insideSince.Value >= _dwell)
            {
                State = HoverState.Expanded;
                return true;
            }
        }
        else
        {
            _insideSince = null;
            _outsideSince ??= now;
            if (State == HoverState.Expanded && now - _outsideSince.Value >= _grace)
            {
                State = HoverState.Collapsed;
                return true;
            }
        }
        return false;
    }

    public void ForceCollapse()
    {
        State = HoverState.Collapsed;
        _insideSince = null;
        _outsideSince = null;
    }
}
```

- [ ] **Step 4: Run, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo --filter HoverControllerTests`
Expected: `Passed: 4`.

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat(core): hover dwell/grace state machine"
```

---

### Task 7: Settings

**Files:**
- Create: `src/PCustom.Core/Settings/AppSettings.cs`, `src/PCustom.Core/Settings/SettingsStore.cs`
- Test: `tests/PCustom.Tests/SettingsStoreTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-tests-" + Guid.NewGuid());
    private string PathJson => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Missing_file_gives_defaults_and_writes_file()
    {
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.True(s.IsModuleEnabled("whatsapp"));
        Assert.False(s.IsModuleEnabled("media"));
        Assert.True(File.Exists(PathJson));
    }

    [Fact]
    public void Round_trip_preserves_values()
    {
        var store = new SettingsStore(PathJson);
        var s = store.Load();
        s.Edge = EdgeSide.Left;
        s.LaunchAtStartup = false;
        s.Modules["media"] = true;
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, loaded.Edge);
        Assert.False(loaded.LaunchAtStartup);
        Assert.True(loaded.IsModuleEnabled("media"));
        Assert.Contains("\"Left\"", File.ReadAllText(PathJson));
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults_and_is_rewritten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, "{ not json");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.Contains("whatsapp", File.ReadAllText(PathJson));
    }

    [Fact]
    public void Unknown_module_ids_default_to_off_except_whatsapp()
    {
        var s = new AppSettings { Modules = new Dictionary<string, bool>() };
        Assert.True(s.IsModuleEnabled("whatsapp"));
        Assert.False(s.IsModuleEnabled("clock"));
    }
}
```

- [ ] **Step 2: Run, expect FAIL**

Run: `dotnet test tests/PCustom.Tests --nologo --filter SettingsStoreTests`
Expected: build error, `SettingsStore` not found.

- [ ] **Step 3: Implement `AppSettings.cs`**

```csharp
namespace PCustom.Core.Settings;

public enum EdgeSide { Right, Left }

public sealed class AppSettings
{
    public EdgeSide Edge { get; set; } = EdgeSide.Right;
    public bool LaunchAtStartup { get; set; } = true;

    public Dictionary<string, bool> Modules { get; set; } = new()
    {
        ["whatsapp"] = true,
        ["media"] = false,
        ["clock"] = false,
        ["system"] = false,
    };

    public bool IsModuleEnabled(string id) =>
        Modules.TryGetValue(id, out var on) ? on : id == "whatsapp";
}
```

- [ ] **Step 4: Implement `SettingsStore.cs`**

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCustom.Core.Settings;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;

    public SettingsStore(string path) => _path = path;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options);
                if (s?.Modules is not null) return s;
            }
        }
        catch (JsonException)
        {
            // Corrupt file: fall through to defaults and overwrite it.
        }
        catch (IOException)
        {
            // Unreadable file: same recovery as corrupt.
        }

        var defaults = new AppSettings();
        Save(defaults);
        return defaults;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, _path, overwrite: true);
    }
}
```

- [ ] **Step 5: Run, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo --filter SettingsStoreTests`
Expected: `Passed: 4`.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "feat(core): settings with corrupt-file fallback"
```

---

### Task 8: ModuleSignalAggregator, AvatarStyle, CpuMath

**Files:**
- Create: `src/PCustom.Core/Modules/ModuleSignals.cs`, `src/PCustom.Core/Presentation/AvatarStyle.cs`, `src/PCustom.Core/Sys/CpuMath.cs`
- Test: `tests/PCustom.Tests/ModuleSignalAggregatorTests.cs`, `tests/PCustom.Tests/AvatarStyleTests.cs`, `tests/PCustom.Tests/CpuMathTests.cs`

- [ ] **Step 1: Write failing tests**

`ModuleSignalAggregatorTests.cs`:
```csharp
using PCustom.Core.Modules;

namespace PCustom.Tests;

public class ModuleSignalAggregatorTests
{
    private sealed class FakeModule : IModuleSignals
    {
        public FakeModule(string id) => Id = id;
        public string Id { get; }
        public bool HasPending { get; private set; }
        public event EventHandler? PendingChanged;
        public event EventHandler? Pulse;
        public void SetPending(bool v) { HasPending = v; PendingChanged?.Invoke(this, EventArgs.Empty); }
        public void DoPulse() => Pulse?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void Pending_only_counts_enabled_modules()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        a.SetPending(true);
        Assert.False(agg.HasPending);
        agg.SetEnabled("a", true);
        Assert.True(agg.HasPending);
    }

    [Fact]
    public void Pulse_forwarded_only_when_enabled()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        var pulses = 0;
        agg.Pulse += (_, _) => pulses++;
        a.DoPulse();
        agg.SetEnabled("a", true);
        a.DoPulse();
        Assert.Equal(1, pulses);
    }

    [Fact]
    public void Disabling_raises_pending_changed()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        agg.SetEnabled("a", true);
        var raised = 0;
        agg.PendingChanged += (_, _) => raised++;
        agg.SetEnabled("a", false);
        agg.SetEnabled("a", false);
        Assert.Equal(1, raised);
    }
}
```

`AvatarStyleTests.cs`:
```csharp
using PCustom.Core.Presentation;

namespace PCustom.Tests;

public class AvatarStyleTests
{
    [Theory]
    [InlineData("marta", "M")]
    [InlineData("  ✨Javi", "J")]
    [InlineData("🎉🎉", "#")]
    public void Initial_is_first_letter_or_hash(string name, string expected) =>
        Assert.Equal(expected, AvatarStyle.Initial(name));

    [Fact]
    public void Palette_index_is_stable_and_in_range()
    {
        var a = AvatarStyle.PaletteIndex("Marta", 6);
        Assert.Equal(a, AvatarStyle.PaletteIndex("Marta", 6));
        Assert.InRange(a, 0, 5);
    }

    [Fact]
    public void Time_text_today_is_hours_otherwise_date()
    {
        var now = new DateTimeOffset(2026, 11, 1, 22, 0, 0, TimeSpan.Zero).ToLocalTime();
        Assert.Equal(now.AddHours(-1).ToString("HH:mm"), AvatarStyle.TimeText(now.AddHours(-1), now));
        Assert.Equal(now.AddDays(-3).ToString("dd/MM"), AvatarStyle.TimeText(now.AddDays(-3), now));
    }
}
```

`CpuMathTests.cs`:
```csharp
using PCustom.Core.Sys;

namespace PCustom.Tests;

public class CpuMathTests
{
    [Fact]
    public void Usage_is_busy_fraction_of_total()
    {
        // kernel time includes idle time: total = dKernel + dUser = 100, idle = 25 -> 75%.
        Assert.Equal(0.75, CpuMath.Usage(0, 0, 0, 25, 60, 40), 3);
    }

    [Fact]
    public void Zero_elapsed_returns_zero()
    {
        Assert.Equal(0, CpuMath.Usage(10, 10, 10, 10, 10, 10));
    }
}
```

- [ ] **Step 2: Run, expect FAIL**

Run: `dotnet test tests/PCustom.Tests --nologo`
Expected: build errors for `ModuleSignalAggregator`, `AvatarStyle`, `CpuMath`.

- [ ] **Step 3: Implement `ModuleSignals.cs`**

```csharp
namespace PCustom.Core.Modules;

public interface IModuleSignals
{
    string Id { get; }
    bool HasPending { get; }
    event EventHandler? PendingChanged;
    event EventHandler? Pulse;
}

public sealed class ModuleSignalAggregator
{
    private readonly List<IModuleSignals> _modules = new();
    private readonly HashSet<string> _enabled = new();

    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public bool HasPending => _modules.Any(m => _enabled.Contains(m.Id) && m.HasPending);

    public void Add(IModuleSignals module)
    {
        _modules.Add(module);
        module.PendingChanged += (_, _) =>
        {
            if (_enabled.Contains(module.Id)) PendingChanged?.Invoke(this, EventArgs.Empty);
        };
        module.Pulse += (_, _) =>
        {
            if (_enabled.Contains(module.Id)) Pulse?.Invoke(this, EventArgs.Empty);
        };
    }

    public void SetEnabled(string id, bool enabled)
    {
        var changed = enabled ? _enabled.Add(id) : _enabled.Remove(id);
        if (changed) PendingChanged?.Invoke(this, EventArgs.Empty);
    }
}
```

- [ ] **Step 4: Implement `AvatarStyle.cs`**

```csharp
namespace PCustom.Core.Presentation;

public static class AvatarStyle
{
    public static string Initial(string name)
    {
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
        }
        return "#";
    }

    // FNV-1a: string.GetHashCode is randomized per process, colors must be stable across runs.
    public static int PaletteIndex(string name, int paletteSize)
    {
        uint h = 2166136261;
        foreach (var ch in name)
        {
            h ^= ch;
            h *= 16777619;
        }
        return (int)(h % (uint)paletteSize);
    }

    public static string TimeText(DateTimeOffset time, DateTimeOffset now)
    {
        var t = time.ToLocalTime();
        return t.Date == now.ToLocalTime().Date ? t.ToString("HH:mm") : t.ToString("dd/MM");
    }
}
```

- [ ] **Step 5: Implement `CpuMath.cs`**

```csharp
namespace PCustom.Core.Sys;

public static class CpuMath
{
    /// <summary>GetSystemTimes deltas. Kernel time already includes idle time.</summary>
    public static double Usage(ulong idle0, ulong kernel0, ulong user0, ulong idle1, ulong kernel1, ulong user1)
    {
        var idle = idle1 - idle0;
        var total = (kernel1 - kernel0) + (user1 - user0);
        if (total == 0) return 0;
        return Math.Clamp(1.0 - (double)idle / total, 0, 1);
    }
}
```

- [ ] **Step 6: Run all tests, expect PASS**

Run: `dotnet test tests/PCustom.Tests --nologo`
Expected: all pass (`Passed: 30`: 20 from Tasks 3–7 plus 10 here; each `[InlineData]` row counts as one test).

- [ ] **Step 7: Commit**

```bash
git add -A && git commit -m "feat(core): module signal aggregation, avatar style, cpu math"
```

---

### Task 9: Interop, backdrop, shared styles, module contracts

**Files:**
- Create: `src/PCustom.App/Interop/Native.cs`, `src/PCustom.App/Shell/Backdrop.cs`, `src/PCustom.App/Modules/IWidgetModule.cs`, `src/PCustom.App/Modules/ModuleHost.cs`
- Modify: `src/PCustom.App/App.xaml`

- [ ] **Step 1: Create `Interop/Native.cs`**

```csharp
using System.Runtime.InteropServices;

namespace PCustom.App.Interop;

internal static class Native
{
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const long WS_EX_NOACTIVATE = 0x08000000L;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out int state);

    [StructLayout(LayoutKind.Sequential)]
    public struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("user32.dll")]
    public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint Low, High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
            ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
```

- [ ] **Step 2: Create `Shell/Backdrop.cs`**

```csharp
using System.Runtime.InteropServices;
using PCustom.App.Interop;

namespace PCustom.App.Shell;

internal enum BackdropKind { DwmAcrylic, AccentAcrylic }

internal static class Backdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_TRANSIENTWINDOW = 3;
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    public const int CornerRound = 2;
    public const int CornerRoundSmall = 3;

    public static void Apply(IntPtr hwnd, BackdropKind kind)
    {
        var dark = 1;
        Native.DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (kind == BackdropKind.DwmAcrylic)
        {
            var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            var type = DWMSBT_TRANSIENTWINDOW;
            Native.DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
            return;
        }

        // Undocumented accent policy: unlike DWM system backdrops it does not fall back to a flat
        // color when the window is inactive, and this window is never activated.
        var accent = new Native.AccentPolicy
        {
            AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
            GradientColor = 0x99282420, // ABGR: alpha 0x99, rgb(32,36,40)
        };
        var size = Marshal.SizeOf(accent);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new Native.WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size,
            };
            Native.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public static void SetCorners(IntPtr hwnd, int preference) =>
        Native.DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
}
```

- [ ] **Step 3: Create `Modules/IWidgetModule.cs`**

```csharp
using System.Windows;
using PCustom.Core.Modules;

namespace PCustom.App.Modules;

public interface IWidgetModule : IModuleSignals
{
    string DisplayName { get; }
    FrameworkElement View { get; }
    void Start();
    void Stop();
}
```

- [ ] **Step 4: Create `Modules/ModuleHost.cs`**

```csharp
using System.Windows;
using PCustom.App.Diagnostics;
using PCustom.Core.Modules;
using PCustom.Core.Settings;

namespace PCustom.App.Modules;

public sealed class ModuleHost
{
    private readonly List<IWidgetModule> _modules;
    private readonly HashSet<string> _running = new();

    public ModuleHost(IEnumerable<IWidgetModule> modules)
    {
        _modules = modules.ToList();
        foreach (var m in _modules) Signals.Add(m);
    }

    public ModuleSignalAggregator Signals { get; } = new();
    public IReadOnlyList<IWidgetModule> Modules => _modules;

    /// <summary>Starts/stops modules to match settings; returns enabled views in display order.</summary>
    public IReadOnlyList<FrameworkElement> Apply(AppSettings settings)
    {
        var views = new List<FrameworkElement>();
        foreach (var m in _modules)
        {
            var on = settings.IsModuleEnabled(m.Id);
            if (on && _running.Add(m.Id)) Guard(m, "start", m.Start);
            if (!on && _running.Remove(m.Id)) Guard(m, "stop", m.Stop);
            Signals.SetEnabled(m.Id, on);
            if (on) views.Add(m.View);
        }
        return views;
    }

    public void StopAll()
    {
        foreach (var m in _modules.Where(m => _running.Contains(m.Id))) Guard(m, "stop", m.Stop);
        _running.Clear();
    }

    private static void Guard(IWidgetModule m, string action, Action call)
    {
        try { call(); }
        catch (Exception ex) { Log.Error($"module {m.Id} {action}", ex); }
    }
}
```

- [ ] **Step 5: Replace `App.xaml` with shared styles**

```xml
<Application x:Class="PCustom.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             ShutdownMode="OnExplicitShutdown">
    <Application.Resources>
        <SolidColorBrush x:Key="Accent" Color="#25D366"/>
        <SolidColorBrush x:Key="TextPrimary" Color="#F3F3F3"/>
        <SolidColorBrush x:Key="TextSubtle" Color="#B3F3F3F3"/>
        <SolidColorBrush x:Key="Divider" Color="#14FFFFFF"/>
        <SolidColorBrush x:Key="HoverFill" Color="#14FFFFFF"/>

        <Style x:Key="ModuleHeader" TargetType="TextBlock">
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="FontSize" Value="12.5"/>
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
        </Style>

        <Style x:Key="SubtleText" TargetType="TextBlock">
            <Setter Property="Foreground" Value="{StaticResource TextSubtle}"/>
            <Setter Property="FontSize" Value="11.5"/>
        </Style>

        <Style x:Key="IconButton" TargetType="Button">
            <Setter Property="Foreground" Value="#C8FFFFFF"/>
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="FontFamily" Value="Segoe Fluent Icons, Segoe MDL2 Assets"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="4" Padding="6,4">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="#1AFFFFFF"/>
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="#0FFFFFFF"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="RowButton" TargetType="Button">
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="6" Padding="6,6">
                            <ContentPresenter HorizontalAlignment="Stretch"/>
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

        <Style x:Key="LinkButton" TargetType="Button">
            <Setter Property="Foreground" Value="{StaticResource Accent}"/>
            <Setter Property="FontSize" Value="11.5"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <TextBlock x:Name="Tx" Text="{TemplateBinding Content}" TextWrapping="Wrap"/>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Tx" Property="TextDecorations" Value="Underline"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="Switch" TargetType="CheckBox">
            <Setter Property="Foreground" Value="{StaticResource TextPrimary}"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Margin" Value="0,4"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="CheckBox">
                        <DockPanel Background="Transparent">
                            <Border x:Name="Track" DockPanel.Dock="Right" Width="34" Height="18" CornerRadius="9"
                                    Background="#33FFFFFF" VerticalAlignment="Center">
                                <Ellipse x:Name="Knob" Width="12" Height="12" Fill="#E6FFFFFF"
                                         HorizontalAlignment="Left" Margin="3,0,0,0"/>
                            </Border>
                            <ContentPresenter VerticalAlignment="Center"/>
                        </DockPanel>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsChecked" Value="True">
                                <Setter TargetName="Track" Property="Background" Value="{StaticResource Accent}"/>
                                <Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right"/>
                                <Setter TargetName="Knob" Property="Margin" Value="0,0,3,0"/>
                                <Setter TargetName="Knob" Property="Fill" Value="#FF06260F"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="ThinBar" TargetType="ProgressBar">
            <Setter Property="Height" Value="4"/>
            <Setter Property="Minimum" Value="0"/>
            <Setter Property="Maximum" Value="100"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ProgressBar">
                        <Grid>
                            <Border x:Name="PART_Track" CornerRadius="2" Background="#22FFFFFF"/>
                            <Border x:Name="PART_Indicator" CornerRadius="2" Background="{StaticResource Accent}"
                                    HorizontalAlignment="Left"/>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Application.Resources>
</Application>
```

- [ ] **Step 6: Build**

Run: `dotnet build PCustom.sln --nologo`
Expected: 0 errors (spike `App.xaml.cs` still compiles; `ShutdownMode` does not affect it because it calls `Shutdown()` explicitly).

- [ ] **Step 7: Commit**

```bash
git add -A && git commit -m "feat(app): interop, backdrop, module host and shared styles"
```

---

### Task 10: EdgeWindow

**Files:**
- Create: `src/PCustom.App/Shell/EdgeWindow.xaml`, `src/PCustom.App/Shell/EdgeWindow.xaml.cs`, `src/PCustom.App/Settings/SettingsView.xaml`, `src/PCustom.App/Settings/SettingsView.xaml.cs`, `src/PCustom.App/Shell/StartupRegistration.cs`

- [ ] **Step 1: Create `Shell/EdgeWindow.xaml`**

```xml
<Window x:Class="PCustom.App.Shell.EdgeWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="PCustom"
        WindowStyle="None" ResizeMode="NoResize" ShowInTaskbar="False"
        Topmost="True" ShowActivated="False"
        Background="Transparent"
        FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="12"
        Foreground="{StaticResource TextPrimary}"
        Width="6" Height="70">
    <Grid>
        <Border x:Name="Strip" Background="#66FFFFFF"/>
        <Border x:Name="PanelRoot" Visibility="Collapsed" Opacity="0"
                Background="#66202024" BorderBrush="{StaticResource Divider}" BorderThickness="1"
                Padding="14,10,14,12">
            <DockPanel>
                <DockPanel DockPanel.Dock="Top" Margin="0,0,0,6">
                    <Button x:Name="GearButton" DockPanel.Dock="Right" Style="{StaticResource IconButton}"
                            Content="&#xE713;" ToolTip="Ajustes" Click="OnGearClick"/>
                    <TextBlock Text="PCustom" Style="{StaticResource SubtleText}" FontSize="11"
                               VerticalAlignment="Center"/>
                </DockPanel>
                <ScrollViewer x:Name="Scroller" VerticalScrollBarVisibility="Auto" Focusable="False">
                    <StackPanel x:Name="ModuleStack"/>
                </ScrollViewer>
            </DockPanel>
        </Border>
    </Grid>
</Window>
```

- [ ] **Step 2: Create `Shell/StartupRegistration.cs`**

```csharp
using PCustom.App.Diagnostics;
using Windows.ApplicationModel;

namespace PCustom.App.Shell;

internal static class StartupRegistration
{
    private const string TaskId = "PCustomStartup";

    public static async Task ApplyAsync(bool enabled)
    {
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (enabled && task.State == StartupTaskState.Disabled) await task.RequestEnableAsync();
            else if (!enabled && task.State == StartupTaskState.Enabled) task.Disable();
            Log.Info($"startup task state={task.State}");
        }
        catch (Exception ex)
        {
            Log.Error("startup task", ex);
        }
    }
}
```

- [ ] **Step 3: Create `Settings/SettingsView.xaml`**

```xml
<UserControl x:Class="PCustom.App.Settings.SettingsView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <TextBlock Text="Módulos" Style="{StaticResource ModuleHeader}" Margin="0,0,0,4"/>
        <StackPanel x:Name="ModuleToggles"/>
        <Border Height="1" Background="{StaticResource Divider}" Margin="0,10"/>
        <TextBlock Text="Posición" Style="{StaticResource ModuleHeader}" Margin="0,0,0,4"/>
        <CheckBox x:Name="LeftEdge" Style="{StaticResource Switch}" Content="Borde izquierdo"
                  Click="OnChanged"/>
        <CheckBox x:Name="Startup" Style="{StaticResource Switch}" Content="Iniciar con Windows"
                  Click="OnChanged"/>
        <Border Height="1" Background="{StaticResource Divider}" Margin="0,10"/>
        <Button Style="{StaticResource LinkButton}" Content="Cerrar PCustom" Click="OnExit"
                HorizontalAlignment="Left"/>
    </StackPanel>
</UserControl>
```

- [ ] **Step 4: Create `Settings/SettingsView.xaml.cs`**

```csharp
using System.Windows;
using System.Windows.Controls;
using PCustom.App.Modules;
using PCustom.Core.Settings;

namespace PCustom.App.Settings;

public partial class SettingsView : UserControl
{
    private readonly AppSettings _settings;
    private readonly Action _onChanged;
    private readonly Dictionary<string, CheckBox> _toggles = new();

    public SettingsView(AppSettings settings, IReadOnlyList<IWidgetModule> modules, Action onChanged)
    {
        InitializeComponent();
        _settings = settings;
        _onChanged = onChanged;
        foreach (var m in modules)
        {
            var box = new CheckBox
            {
                Content = m.DisplayName,
                Style = (Style)FindResource("Switch"),
                IsChecked = settings.IsModuleEnabled(m.Id),
            };
            box.Click += OnChanged;
            _toggles[m.Id] = box;
            ModuleToggles.Children.Add(box);
        }
        LeftEdge.IsChecked = settings.Edge == EdgeSide.Left;
        Startup.IsChecked = settings.LaunchAtStartup;
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        foreach (var (id, box) in _toggles) _settings.Modules[id] = box.IsChecked == true;
        _settings.Edge = LeftEdge.IsChecked == true ? EdgeSide.Left : EdgeSide.Right;
        _settings.LaunchAtStartup = Startup.IsChecked == true;
        _onChanged();
    }

    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
```

- [ ] **Step 5: Create `Shell/EdgeWindow.xaml.cs`**

```csharp
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Interop;
using PCustom.App.Modules;
using PCustom.App.Settings;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

public partial class EdgeWindow : Window
{
    // Switch to AccentAcrylic if the panel renders flat gray while another window has focus.
    internal const BackdropKind BackdropMode = BackdropKind.DwmAcrylic;

    private const double StripWidth = 6;
    private const double StripHeight = 70;
    private const double PanelWidth = 300;
    private const int FullscreenCheckEveryTicks = 25;

    private static readonly Brush IdleBrush = Frozen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly Brush PendingBrush = Frozen(Color.FromRgb(0x25, 0xD3, 0x66));

    private readonly ModuleHost _host;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly HoverController _hover = new(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(400));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IntPtr _hwnd;
    private int _ticks;
    private bool _fullscreenHidden;
    private bool _settingsOpen;

    public EdgeWindow(ModuleHost host, SettingsStore store, AppSettings settings)
    {
        InitializeComponent();
        _host = host;
        _store = store;
        _settings = settings;

        _host.Signals.PendingChanged += (_, _) => UpdateStrip();
        _host.Signals.Pulse += (_, _) => Blink();
        _timer.Tick += OnTick;
        SizeChanged += (_, _) => { if (_hover.State == HoverState.Expanded) ClampTop(); };
        DpiChanged += (_, _) => Relayout();
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.WorkArea)) Relayout();
        };

        RebuildModules();
        LayoutCollapsed();
        UpdateStrip();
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
        Backdrop.Apply(_hwnd, BackdropMode);
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
        _timer.Start();
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE;
        }
        return IntPtr.Zero;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (++_ticks % FullscreenCheckEveryTicks == 0) UpdateFullscreen();
        if (_fullscreenHidden) return;

        Native.GetCursorPos(out var p);
        Native.GetWindowRect(_hwnd, out var r);
        var inside = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        if (!_hover.Update(inside, _clock.Elapsed)) return;
        if (_hover.State == HoverState.Expanded) Expand();
        else Collapse();
    }

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        // QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4
        var fullscreen = state is 2 or 3 or 4;
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        if (fullscreen)
        {
            _hover.ForceCollapse();
            Collapse();
            Hide();
        }
        else
        {
            Show();
        }
    }

    private void Expand()
    {
        Strip.Visibility = Visibility.Collapsed;
        PanelRoot.Visibility = Visibility.Visible;
        LayoutExpanded();
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
        PanelRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    private void Collapse()
    {
        PanelRoot.BeginAnimation(OpacityProperty, null);
        PanelRoot.Opacity = 0;
        PanelRoot.Visibility = Visibility.Collapsed;
        Strip.Visibility = Visibility.Visible;
        if (_settingsOpen) ToggleSettings();
        LayoutCollapsed();
        if (_hwnd != IntPtr.Zero) Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
    }

    private void Relayout()
    {
        if (_hover.State == HoverState.Expanded) LayoutExpanded();
        else LayoutCollapsed();
    }

    private static double AnchorTop(Rect workArea) => workArea.Top + workArea.Height * 0.3;

    private void LayoutCollapsed()
    {
        var wa = SystemParameters.WorkArea;
        SizeToContent = SizeToContent.Manual;
        Width = StripWidth;
        Height = StripHeight;
        Left = _settings.Edge == EdgeSide.Right ? wa.Right - StripWidth : wa.Left;
        Top = AnchorTop(wa);
    }

    private void LayoutExpanded()
    {
        var wa = SystemParameters.WorkArea;
        MaxHeight = wa.Height * 0.7;
        Width = PanelWidth;
        SizeToContent = SizeToContent.Height;
        Left = _settings.Edge == EdgeSide.Right ? wa.Right - PanelWidth : wa.Left;
        ClampTop();
    }

    private void ClampTop()
    {
        var wa = SystemParameters.WorkArea;
        var top = AnchorTop(wa) - 20;
        if (top + ActualHeight > wa.Bottom) top = wa.Bottom - ActualHeight;
        Top = Math.Max(wa.Top, top);
    }

    private void UpdateStrip() =>
        Strip.Background = _host.Signals.HasPending ? PendingBrush : IdleBrush;

    private void Blink()
    {
        UpdateStrip();
        Strip.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(220)) { AutoReverse = true });
    }

    private void RebuildModules()
    {
        ModuleStack.Children.Clear();
        var views = _host.Apply(_settings);
        for (var i = 0; i < views.Count; i++)
        {
            if (views[i].Parent is Panel old) old.Children.Remove(views[i]);
            if (i > 0)
            {
                ModuleStack.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 8, 0, 8),
                    Background = (Brush)FindResource("Divider"),
                });
            }
            ModuleStack.Children.Add(views[i]);
        }
        UpdateStrip();
    }

    private void OnGearClick(object sender, RoutedEventArgs e) => ToggleSettings();

    private void ToggleSettings()
    {
        _settingsOpen = !_settingsOpen;
        Scroller.Content = _settingsOpen
            ? new SettingsView(_settings, _host.Modules, OnSettingsChanged)
            : ModuleStack;
        GearButton.Content = _settingsOpen ? "\uE711" : "\uE713";
    }

    private void OnSettingsChanged()
    {
        _store.Save(_settings);
        RebuildModules();
        _ = StartupRegistration.ApplyAsync(_settings.LaunchAtStartup);
        Relayout();
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
```

- [ ] **Step 6: Build**

Run: `dotnet build PCustom.sln --nologo`
Expected: 0 errors. (Window not yet shown; wired in Task 12.)

- [ ] **Step 7: Commit**

```bash
git add -A && git commit -m "feat(app): edge window with hover expand, blink, settings view"
```

---

### Task 11: WhatsApp module

**Files:**
- Create: `src/PCustom.App/Modules/WhatsApp/WindowsNotificationSource.cs`, `WhatsAppView.xaml`, `WhatsAppView.xaml.cs`, `WhatsAppModule.cs`

- [ ] **Step 1: Create `WindowsNotificationSource.cs`**

```csharp
using PCustom.Core.Notifications;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCustom.App.Modules.WhatsApp;

public sealed class WindowsNotificationSource : INotificationSource
{
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;

    public async Task<ListenerAccess> RequestAccessAsync() => Map(await _listener.RequestAccessAsync());

    public ListenerAccess GetAccess() => Map(_listener.GetAccessStatus());

    public async Task<IReadOnlyList<RawToast>> GetToastsAsync()
    {
        var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var result = new List<RawToast>(list.Count);
        foreach (var n in list)
        {
            string family;
            try
            {
                family = n.AppInfo?.PackageFamilyName ?? "";
            }
            catch (Exception)
            {
                // AppInfo throws for some unpackaged senders; they are never WhatsApp, so skip the id.
                family = "";
            }
            var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = binding?.GetTextElements().Select(t => t.Text ?? "").ToList() ?? new List<string>();
            result.Add(new RawToast(n.Id, family, texts, n.CreationTime));
        }
        return result;
    }

    private static ListenerAccess Map(UserNotificationListenerAccessStatus s) => s switch
    {
        UserNotificationListenerAccessStatus.Allowed => ListenerAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => ListenerAccess.Denied,
        _ => ListenerAccess.Unspecified,
    };
}
```

- [ ] **Step 2: Create `WhatsAppView.xaml`**

```xml
<UserControl x:Class="PCustom.App.Modules.WhatsApp.WhatsAppView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <StackPanel Orientation="Horizontal" Margin="0,0,0,4">
            <Ellipse Width="7" Height="7" Fill="{StaticResource Accent}" VerticalAlignment="Center" Margin="0,0,6,0"/>
            <TextBlock x:Name="Header" Style="{StaticResource ModuleHeader}" Text="WhatsApp"/>
        </StackPanel>

        <StackPanel x:Name="AccessPanel" Visibility="Collapsed" Margin="0,4">
            <TextBlock Style="{StaticResource SubtleText}" TextWrapping="Wrap"
                       Text="PCustom no tiene permiso para leer notificaciones."/>
            <Button Style="{StaticResource LinkButton}" Content="Permite leer notificaciones"
                    HorizontalAlignment="Left" Margin="0,4,0,0" Click="OnOpenPrivacySettings"/>
        </StackPanel>

        <StackPanel x:Name="EmptyPanel" Visibility="Collapsed" Margin="0,4">
            <TextBlock Style="{StaticResource SubtleText}" Text="Sin mensajes nuevos."/>
            <Button Style="{StaticResource LinkButton}" HorizontalAlignment="Left" Margin="0,4,0,0"
                    Content="¿No llegan nunca? Revisa los avisos de WhatsApp" Click="OnOpenNotificationSettings"/>
        </StackPanel>

        <ItemsControl x:Name="MessageList">
            <ItemsControl.ItemTemplate>
                <DataTemplate>
                    <Button Style="{StaticResource RowButton}" Click="OnMessageClick">
                        <DockPanel>
                            <Border DockPanel.Dock="Left" Width="26" Height="26" CornerRadius="13"
                                    Background="{Binding AvatarBrush}" Margin="0,0,9,0" VerticalAlignment="Top">
                                <TextBlock Text="{Binding Initial}" Foreground="White" FontSize="11" FontWeight="SemiBold"
                                           HorizontalAlignment="Center" VerticalAlignment="Center"/>
                            </Border>
                            <StackPanel>
                                <DockPanel>
                                    <TextBlock DockPanel.Dock="Right" Text="{Binding TimeText}"
                                               Style="{StaticResource SubtleText}" FontSize="10.5" Margin="6,0,0,0"/>
                                    <TextBlock Text="{Binding Title}" FontWeight="SemiBold" TextTrimming="CharacterEllipsis"/>
                                </DockPanel>
                                <TextBlock Text="{Binding Body}" Style="{StaticResource SubtleText}"
                                           TextTrimming="CharacterEllipsis"/>
                            </StackPanel>
                        </DockPanel>
                    </Button>
                </DataTemplate>
            </ItemsControl.ItemTemplate>
        </ItemsControl>
    </StackPanel>
</UserControl>
```

- [ ] **Step 3: Create `WhatsAppView.xaml.cs`**

```csharp
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Modules.WhatsApp;

public sealed record MessageVm(string Title, string Body, string TimeText, string Initial, Brush AvatarBrush);

public partial class WhatsAppView : UserControl
{
    public WhatsAppView() => InitializeComponent();

    public event EventHandler? MessageClicked;

    public void ShowAccessError()
    {
        AccessPanel.Visibility = Visibility.Visible;
        EmptyPanel.Visibility = Visibility.Collapsed;
        MessageList.ItemsSource = null;
        Header.Text = "WhatsApp";
    }

    public void Render(IReadOnlyList<MessageVm> messages)
    {
        AccessPanel.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageList.ItemsSource = messages;
        Header.Text = messages.Count == 0 ? "WhatsApp" : $"WhatsApp · {messages.Count}";
    }

    private void OnMessageClick(object sender, RoutedEventArgs e) => MessageClicked?.Invoke(this, EventArgs.Empty);

    private void OnOpenPrivacySettings(object sender, RoutedEventArgs e) => Open("ms-settings:privacy-notifications");

    private void OnOpenNotificationSettings(object sender, RoutedEventArgs e) => Open("ms-settings:notifications");

    private static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
}
```

- [ ] **Step 4: Create `WhatsAppModule.cs`**

```csharp
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Notifications;
using PCustom.Core.Presentation;

namespace PCustom.App.Modules.WhatsApp;

public sealed class WhatsAppModule : IWidgetModule
{
    private const string WhatsAppAumid = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App";

    private static readonly Brush[] Palette =
    {
        Frozen(0x7C, 0x4D, 0xFF), Frozen(0xEF, 0x6C, 0x00), Frozen(0x00, 0x89, 0x7B),
        Frozen(0xD8, 0x1B, 0x60), Frozen(0x1E, 0x88, 0xE5), Frozen(0x6D, 0x8B, 0x2F),
    };

    private readonly INotificationSource _source;
    private readonly WhatsAppTracker _tracker = new();
    private readonly WhatsAppView _view = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _polling;
    private bool _accessRequested;

    public WhatsAppModule(INotificationSource source)
    {
        _source = source;
        _view.MessageClicked += (_, _) => LaunchWhatsApp();
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public string Id => "whatsapp";
    public string DisplayName => "WhatsApp";
    public FrameworkElement View => _view;
    public bool HasPending => _tracker.Messages.Count > 0;
    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public void Start()
    {
        _timer.Start();
        _ = PollAsync();
    }

    public void Stop() => _timer.Stop();

    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var access = _accessRequested ? _source.GetAccess() : await _source.RequestAccessAsync();
            _accessRequested = true;
            if (access != ListenerAccess.Allowed)
            {
                _view.ShowAccessError();
                return;
            }

            var hadPending = HasPending;
            var update = _tracker.Apply(await _source.GetToastsAsync());
            if (update.Changed || _view.MessageList.ItemsSource is null) _view.Render(BuildViewModels());
            if (HasPending != hadPending) PendingChanged?.Invoke(this, EventArgs.Empty);
            if (update.NewMessages > 0) Pulse?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Error("whatsapp poll", ex);
        }
        finally
        {
            _polling = false;
        }
    }

    private List<MessageVm> BuildViewModels()
    {
        var now = DateTimeOffset.Now;
        return _tracker.Messages.Select(m => new MessageVm(
            m.Title,
            m.Body,
            AvatarStyle.TimeText(m.Time, now),
            AvatarStyle.Initial(m.Title),
            Palette[AvatarStyle.PaletteIndex(m.Title, Palette.Length)])).ToList();
    }

    private static void LaunchWhatsApp()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{WhatsAppAumid}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("launch whatsapp", ex);
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
```

Note: `_view.MessageList` is the `x:Name` field generated by XAML; it is `internal` by default, accessible within the assembly.

- [ ] **Step 5: Build**

Run: `dotnet build PCustom.sln --nologo`
Expected: 0 errors.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "feat(app): WhatsApp module over notification listener"
```

---

### Task 12: Composition root + first real run

**Files:**
- Modify: `src/PCustom.App/App.xaml.cs` (replace spike)

- [ ] **Step 1: Replace `App.xaml.cs`**

```csharp
using System.Windows;
using PCustom.App.Diagnostics;
using PCustom.App.Modules;
using PCustom.App.Modules.WhatsApp;
using PCustom.App.Shell;
using PCustom.Core.Settings;

namespace PCustom.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private ModuleHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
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

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        _host = new ModuleHost(CreateModules());
        var window = new EdgeWindow(_host, store, settings);
        MainWindow = window;
        window.Show();
        _ = StartupRegistration.ApplyAsync(settings.LaunchAtStartup);
    }

    private static IWidgetModule[] CreateModules() => new IWidgetModule[]
    {
        new WhatsAppModule(new WindowsNotificationSource()),
    };

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.StopAll();
        Log.Info("exit");
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
```

- [ ] **Step 2: Run tests + register + launch**

Run:
```bash
dotnet test tests/PCustom.Tests --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev-register.ps1 -Launch
```
Expected: tests all pass; `Registered PCustom_<hash>`; a 6x70 strip appears on the right edge, ~30% from the top.

- [ ] **Step 3: Verify window behavior (screenshot-based)**

Take a screenshot (PowerShell `System.Windows.Forms.Screen` + `Graphics.CopyFromScreen`) of the right edge region and look at it. Check:
1. Strip visible at right edge.
2. Move cursor onto the strip programmatically (PowerShell `[System.Windows.Forms.Cursor]::Position = ...`) and wait 500 ms: panel expands to 300 px, shows "WhatsApp" section.
3. Open Notepad, give it focus, hover the strip: Notepad stays the foreground window (`(Get-Process notepad).MainWindowHandle` equals `GetForegroundWindow()` via a small Add-Type).
4. With Notepad focused, look at the expanded panel screenshot: background must be translucent/blurred, not flat gray. If flat gray, change `BackdropMode` in `EdgeWindow.xaml.cs` to `BackdropKind.AccentAcrylic`, re-run dev-register, re-check, and record which mode was kept in the commit message.
5. Logs contain `startup` and no `ERROR` lines.

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "feat(app): wire composition root, edge widget runs packaged"
```

---

### Task 13: Media, clock and system modules

**Files:**
- Create: `src/PCustom.App/Modules/Media/MediaView.xaml`, `MediaView.xaml.cs`, `MediaModule.cs`, `src/PCustom.App/Modules/Clock/ClockModule.cs`, `src/PCustom.App/Modules/SystemInfo/SystemView.xaml`, `SystemView.xaml.cs`, `SystemModule.cs`
- Modify: `src/PCustom.App/App.xaml.cs` (`CreateModules`)

- [ ] **Step 1: Create `Media/MediaView.xaml`**

```xml
<UserControl x:Class="PCustom.App.Modules.Media.MediaView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <TextBlock Text="Música" Style="{StaticResource ModuleHeader}" Margin="0,0,0,6"/>
        <TextBlock x:Name="IdleText" Text="No suena nada." Style="{StaticResource SubtleText}"/>
        <DockPanel x:Name="NowPlaying" Visibility="Collapsed">
            <Border DockPanel.Dock="Left" Width="34" Height="34" CornerRadius="6" Margin="0,0,9,0" ClipToBounds="True">
                <Border.Background>
                    <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
                        <GradientStop Color="#FF7A59" Offset="0"/>
                        <GradientStop Color="#C2185B" Offset="1"/>
                    </LinearGradientBrush>
                </Border.Background>
                <Image x:Name="Cover" Stretch="UniformToFill"/>
            </Border>
            <StackPanel DockPanel.Dock="Right" Orientation="Horizontal" VerticalAlignment="Center">
                <Button Style="{StaticResource IconButton}" Content="&#xE892;" Click="OnPrevious"/>
                <Button x:Name="PlayPause" Style="{StaticResource IconButton}" Content="&#xE768;" Click="OnToggle"/>
                <Button Style="{StaticResource IconButton}" Content="&#xE893;" Click="OnNext"/>
            </StackPanel>
            <StackPanel VerticalAlignment="Center">
                <TextBlock x:Name="TitleText" FontWeight="SemiBold" TextTrimming="CharacterEllipsis"/>
                <TextBlock x:Name="ArtistText" Style="{StaticResource SubtleText}" TextTrimming="CharacterEllipsis"/>
            </StackPanel>
        </DockPanel>
    </StackPanel>
</UserControl>
```

- [ ] **Step 2: Create `Media/MediaView.xaml.cs`**

```csharp
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Modules.Media;

public partial class MediaView : UserControl
{
    public MediaView() => InitializeComponent();

    public event EventHandler? PreviousRequested;
    public event EventHandler? ToggleRequested;
    public event EventHandler? NextRequested;

    public void ShowIdle()
    {
        IdleText.Visibility = Visibility.Visible;
        NowPlaying.Visibility = Visibility.Collapsed;
    }

    public void Show(string title, string artist, bool playing, ImageSource? cover)
    {
        IdleText.Visibility = Visibility.Collapsed;
        NowPlaying.Visibility = Visibility.Visible;
        TitleText.Text = string.IsNullOrWhiteSpace(title) ? "Sin título" : title;
        ArtistText.Text = artist;
        PlayPause.Content = playing ? "\uE769" : "\uE768";
        Cover.Source = cover;
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => PreviousRequested?.Invoke(this, EventArgs.Empty);
    private void OnToggle(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke(this, EventArgs.Empty);
    private void OnNext(object sender, RoutedEventArgs e) => NextRequested?.Invoke(this, EventArgs.Empty);
}
```

- [ ] **Step 3: Create `Media/MediaModule.cs`**

```csharp
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using PCustom.App.Diagnostics;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PCustom.App.Modules.Media;

public sealed class MediaModule : IWidgetModule
{
    private readonly MediaView _view = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    public MediaModule()
    {
        _view.PreviousRequested += async (_, _) => { if (_session is not null) await _session.TrySkipPreviousAsync(); };
        _view.ToggleRequested += async (_, _) => { if (_session is not null) await _session.TryTogglePlayPauseAsync(); };
        _view.NextRequested += async (_, _) => { if (_session is not null) await _session.TrySkipNextAsync(); };
    }

    public string Id => "media";
    public string DisplayName => "Música";
    public FrameworkElement View => _view;
    public bool HasPending => false;
    public event EventHandler? PendingChanged { add { } remove { } }
    public event EventHandler? Pulse { add { } remove { } }

    public async void Start()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnSessionChanged;
            Attach(_manager.GetCurrentSession());
        }
        catch (Exception ex)
        {
            Log.Error("media start", ex);
        }
    }

    public void Stop()
    {
        if (_manager is not null) _manager.CurrentSessionChanged -= OnSessionChanged;
        Attach(null);
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e) =>
        _view.Dispatcher.InvokeAsync(() => Attach(m.GetCurrentSession()));

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnMediaChanged;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
        }
        _session = session;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnMediaChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
        }
        _ = RefreshAsync();
    }

    private void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        _view.Dispatcher.InvokeAsync(RefreshAsync);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) =>
        _view.Dispatcher.InvokeAsync(RefreshAsync);

    private async Task RefreshAsync()
    {
        var session = _session;
        if (session is null)
        {
            _view.ShowIdle();
            return;
        }
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            var playing = session.GetPlaybackInfo().PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var cover = props.Thumbnail is null ? null : await LoadCoverAsync(props.Thumbnail);
            _view.Show(props.Title, props.Artist, playing, cover);
        }
        catch (Exception ex)
        {
            Log.Error("media refresh", ex);
        }
    }

    private static async Task<BitmapImage?> LoadCoverAsync(IRandomAccessStreamReference reference)
    {
        using var winStream = await reference.OpenReadAsync();
        using var stream = winStream.AsStreamForRead();
        var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        memory.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 68;
        image.StreamSource = memory;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
```

- [ ] **Step 4: Create `Clock/ClockModule.cs`**

```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PCustom.App.Modules.Clock;

public sealed class ClockModule : IWidgetModule
{
    private static readonly CultureInfo Spanish = new("es-ES");
    private readonly StackPanel _view = new();
    private readonly TextBlock _time = new() { FontSize = 28, FontWeight = FontWeights.Light };
    private readonly TextBlock _date = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public ClockModule()
    {
        _date.SetResourceReference(FrameworkElement.StyleProperty, "SubtleText");
        _view.Children.Add(_time);
        _view.Children.Add(_date);
        _timer.Tick += (_, _) => Refresh();
    }

    public string Id => "clock";
    public string DisplayName => "Reloj";
    public FrameworkElement View => _view;
    public bool HasPending => false;
    public event EventHandler? PendingChanged { add { } remove { } }
    public event EventHandler? Pulse { add { } remove { } }

    public void Start()
    {
        Refresh();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void Refresh()
    {
        var now = DateTime.Now;
        _time.Text = now.ToString("HH:mm", Spanish);
        var date = now.ToString("dddd, d 'de' MMMM", Spanish);
        _date.Text = char.ToUpper(date[0], Spanish) + date[1..];
    }
}
```

- [ ] **Step 5: Create `SystemInfo/SystemView.xaml`**

```xml
<UserControl x:Class="PCustom.App.Modules.SystemInfo.SystemView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <TextBlock Text="Sistema" Style="{StaticResource ModuleHeader}" Margin="0,0,0,6"/>
        <DockPanel Margin="0,2">
            <TextBlock DockPanel.Dock="Right" x:Name="CpuText" Style="{StaticResource SubtleText}"/>
            <TextBlock Text="CPU"/>
        </DockPanel>
        <ProgressBar x:Name="CpuBar" Style="{StaticResource ThinBar}" Margin="0,2,0,6"/>
        <DockPanel Margin="0,2">
            <TextBlock DockPanel.Dock="Right" x:Name="RamText" Style="{StaticResource SubtleText}"/>
            <TextBlock Text="RAM"/>
        </DockPanel>
        <ProgressBar x:Name="RamBar" Style="{StaticResource ThinBar}" Margin="0,2,0,6"/>
        <StackPanel x:Name="BatteryRow">
            <DockPanel Margin="0,2">
                <TextBlock DockPanel.Dock="Right" x:Name="BatteryText" Style="{StaticResource SubtleText}"/>
                <TextBlock Text="Batería"/>
            </DockPanel>
            <ProgressBar x:Name="BatteryBar" Style="{StaticResource ThinBar}" Margin="0,2,0,0"/>
        </StackPanel>
    </StackPanel>
</UserControl>
```

- [ ] **Step 6: Create `SystemInfo/SystemView.xaml.cs`**

```csharp
using System.Windows;
using System.Windows.Controls;

namespace PCustom.App.Modules.SystemInfo;

public partial class SystemView : UserControl
{
    public SystemView() => InitializeComponent();

    public void Show(double cpuPercent, uint ramPercent, int? batteryPercent, bool charging)
    {
        CpuBar.Value = cpuPercent;
        CpuText.Text = $"{cpuPercent:0}%";
        RamBar.Value = ramPercent;
        RamText.Text = $"{ramPercent}%";
        BatteryRow.Visibility = batteryPercent is null ? Visibility.Collapsed : Visibility.Visible;
        if (batteryPercent is int b)
        {
            BatteryBar.Value = b;
            BatteryText.Text = charging ? $"{b}% · cargando" : $"{b}%";
        }
    }
}
```

- [ ] **Step 7: Create `SystemInfo/SystemModule.cs`**

```csharp
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using PCustom.App.Interop;
using PCustom.Core.Sys;

namespace PCustom.App.Modules.SystemInfo;

public sealed class SystemModule : IWidgetModule
{
    private const byte NoSystemBattery = 128;
    private const byte UnknownPercent = 255;

    private readonly SystemView _view = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private (ulong Idle, ulong Kernel, ulong User)? _last;

    public SystemModule() => _timer.Tick += (_, _) => Refresh();

    public string Id => "system";
    public string DisplayName => "Sistema";
    public FrameworkElement View => _view;
    public bool HasPending => false;
    public event EventHandler? PendingChanged { add { } remove { } }
    public event EventHandler? Pulse { add { } remove { } }

    public void Start()
    {
        _last = null;
        Refresh();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void Refresh()
    {
        double cpu = 0;
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var now = (idle.Value, kernel.Value, user.Value);
            if (_last is { } prev)
                cpu = 100 * CpuMath.Usage(prev.Idle, prev.Kernel, prev.User, now.Item1, now.Item2, now.Item3);
            _last = now;
        }

        var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        var ram = Native.GlobalMemoryStatusEx(ref mem) ? mem.dwMemoryLoad : 0u;

        int? battery = null;
        var charging = false;
        if (Native.GetSystemPowerStatus(out var power) &&
            power.BatteryFlag != NoSystemBattery && power.BatteryLifePercent != UnknownPercent)
        {
            battery = power.BatteryLifePercent;
            charging = power.ACLineStatus == 1;
        }

        _view.Show(cpu, ram, battery, charging);
    }
}
```

- [ ] **Step 8: Register modules in `App.xaml.cs`**

Replace `CreateModules` with:
```csharp
    private static IWidgetModule[] CreateModules() => new IWidgetModule[]
    {
        new WhatsAppModule(new WindowsNotificationSource()),
        new Modules.Media.MediaModule(),
        new Modules.Clock.ClockModule(),
        new Modules.SystemInfo.SystemModule(),
    };
```

- [ ] **Step 9: Build, register, verify**

Run:
```bash
dotnet build PCustom.sln --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev-register.ps1 -Launch
```
Expected: 0 errors. Then enable all modules by editing the settings JSON (both possible locations listed at top of plan) to set every module `true`, re-launch, hover, screenshot: clock shows time/date in Spanish, system bars move, media shows current track or "No suena nada.". Logs: no `ERROR`. Restore defaults afterwards (only whatsapp `true`).

- [ ] **Step 10: Commit**

```bash
git add -A && git commit -m "feat(app): media, clock and system modules"
```

---

### Task 14: README + final verification

**Files:**
- Create: `README.md`

- [ ] **Step 1: Write `README.md`**

```markdown
# PCustom

Windows 11 customization app. Phase 1: an edge widget that expands on hover and shows WhatsApp
messages (read from Windows notifications) plus optional media, clock and system modules.

## Requirements

- Windows 11, Developer Mode enabled (Settings > System > For developers).
- .NET 9 SDK.
- WhatsApp Desktop (Microsoft Store) with notifications enabled.

## Run (development)

    powershell -ExecutionPolicy Bypass -File scripts/dev-register.ps1 -Launch

The app must be started through its package (the script does this). Running `PCustom.App.exe`
directly has no package identity and cannot read notifications.

## Tests

    dotnet test

## Known limitations

- Messages received while the WhatsApp window is focused produce no Windows notification, so the
  widget does not see them.
- Clicking a message brings WhatsApp to the front; it cannot open a specific chat.
- Primary monitor only.
```

- [ ] **Step 2: Full test run**

Run: `dotnet test --nologo`
Expected: all tests pass (report the exact count).

- [ ] **Step 3: Manual checklist (needs the user)**

Report to the user the checklist from the spec; the controller (not the subagent) runs it with the user:
- Message from phone: strip blinks once, stays green, panel shows it.
- Open that chat in WhatsApp: item disappears within ~1 s.
- Typing in Notepad while hovering/clicking the panel: focus stays in Notepad.
- Fullscreen video: widget hidden; exit: visible.
- Toggle modules in settings: panel updates, persists across restart.

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "docs: README with run instructions and limitations"
```
