# Agent Instructions for MaijieController

## Project Context

MaijieController（迈杰中控）is a Windows desktop controller for Maijie classroom central controllers. It connects over USB-serial, reads/writes controller storage, receives controller events, shows an OEM-style HUD, and runs local automations.

Repository: <https://github.com/SHXZ-OSS/MaijieController>

**Stack**:

- .NET 11, `net11.0-windows10.0.19041.0`, x64
- WinUI 3 / Windows App SDK 2.7, unpackaged (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`)
- CommunityToolkit `SettingsCard`, System.IO.Ports
- Inno Setup 6 installer
- App manifest: `requireAdministrator`

Reference material is kept outside the repository at `D:\Programming\Projects\MaijieController-reference`. The canonical, checked-in protocol document is `docs/PROTOCOL.md`.

## Domain Invariants

1. **`docs/PROTOCOL.md` is authoritative.** Accept both shutdown codes for firmware compatibility; do not drop the legacy-code handler.
2. The serial link is single-owner, 115200 8N1, no flow control. Use a rolling receive buffer; frames fragment, coalesce, and may have leading garbage. `EventParser` must slice the raw frame at the matched offset and consume `index + length`, never from the buffer head.
3. **PC → controller serial traffic is limited to**: handshake, storage read/write (`BB 23` / `BB 30`), controller power (`AA BB 30 36 30 30/31 FE 1F`), and MAC read (`AA BB 00 01 02 05 FE 1F`). Do not invent camera, microphone, or projector serial commands.
4. Camera `2A` frames are **inbound only**. The PC must not send camera frames over serial. Any camera/whiteboard service integration is out of scope for this app.
5. Shutdown is Windows-driven: `shutdown.exe -s -f -t <seconds> -c "中控请求关机"`. Cancel with `shutdown.exe -a`. The app must never run its own countdown dialog for shutdown. Both shutdown codes are accepted; repeated frames are idempotent.
6. **Old/new controller** refers to the control-code storage format, not firmware version or shutdown code:
   - New: `03 C0 00`, 50-byte blocks, mapping at `03 C4 00`.
   - Old: `03 74 00`, 64-byte slots.
   - Detection: read `03 C0 00` (5 regions); bytes at frame offset 2073–2080 equal `16 00 40 19 01 00 A0 8C` means old.
7. On connect, read **basic info only**: version (`03 C8 00`, short timeout). Empty version is treated as old and skips new-only reads. New controllers read server (`03 DA 00`) and MAC. Do **not** auto-read card info, card list, control codes, or record codes; those belong to the Cards/Codes pages and are read on demand.
8. Cards are a plain number whitelist. No names, phone numbers, or per-card roles. Unknown cards are enrolled via “刷卡采集” (swipe capture), not file import/export.
9. Event pipeline order is fixed: **log → HUD → automation → UI**. HUD shows received events and connected/disconnected transitions only. HUD rendering is asynchronous and must never block serial processing or shutdown.
10. Automations are one unified list. Built-ins are toggle-only; custom rules are editable. `SendSerial` requires developer mode. No cooldown field, no per-rule description text.
11. Dashboard “设备信息” contains only version, type, MAC, and server. Card area and control-code tiles live on their own pages.

## Window / Tray / Elevation

- Closing the main window always hides it silently to the tray. No balloon notification.
- Tray context menu is the native Win32 menu. Do not reintroduce the WinUI `MenuFlyout` tray window.
- No taskbar jump list. The app clears leftover jump-list entries at startup.
- Do not request notification-area promotion (`IsPromoted`).
- The app runs elevated (`requireAdministrator`). Manual launch shows UAC once; this is expected.
- Auto-start is an `ONLOGON` scheduled task named `MaijieController` with `/RL HIGHEST`, created/deleted by the app. Do not use `HKCU\...\Run`; a Run entry would prompt UAC at login. Process priority is raised to `Normal` at startup because Task Scheduler defaults lower.
- Settings auto-save. There are no “保存并应用 / 重新载入 / 以管理员身份重启” buttons.

## UI Rules

- Reference layout: local `WinUI-Gallery` repo, `WinUIGallery/Pages/SettingsPage.xaml`.
- Page chrome: title `MaxWidth=1064`, `Margin=36,24,36,0`, `TitleTextBlockStyle`; scroll content padding `36,0,36,0`; content `StackPanel MaxWidth=1064 Spacing=4`.
- Section headers: `BodyStrongTextBlockStyle` with `Margin=1,30,0,6`.
- Cards: `ctk:SettingsCard`, 4px spacing, `CornerRadius=ControlCornerRadius`. Custom borders use `CardBackgroundFillColorDefaultBrush`.
- Full-window Mica (`<MicaBackdrop />`), transparent page/pane/content backgrounds. The NavigationView resource overrides live in `NavigationView.Resources` because app-level theme dictionaries were shadowed.
- Title bar uses the WinUI `TitleBar` control (`PreferredHeightOption=Tall`); connection status is its `Subtitle`. Do not put status back into `NavigationView.PaneFooter`.
- No secondary/explainer text under page titles or in cards. Keep titles, fields, buttons, and status only.
- Buttons that perform serial work show a `ProgressRing` busy state via `Services/ButtonBusy.cs`. Dialog-opening buttons must not spin.
- HUD: 300×150 DIP, centered on the work area, opaque `#1C1C1C`, large icon + 18px text, borderless, rounded, click-through, no focus steal, 2s. No transparency/acrylic.

## Architecture

```text
App.xaml.cs                 startup, single instance, tray, auto-start task, jump-list cleanup
MainWindow.xaml(.cs)        NavigationView, TitleBar, close-to-tray
Core/Protocol/              frames, parsers, checksums, model records
Core/Engine/                ControllerEngine: serial loop, transactions, basic info, power, shutdown
Core/Events/EventParser     rolling-buffer event extraction
Core/Events/EventPipeline   log → HUD → automation → UI
Features/Automation/        built-in/custom rules, execution, developer gating
Features/Whiteboard/        SetupAPI HID touchscreen enable/disable
Pages/                      Dashboard, Automation, Cards, Settings, developer pages
Services/                   HudService, TrayService, ButtonBusy, Win32, Dialogs
installer/                  Inno Setup script
docs/PROTOCOL.md            canonical protocol spec
```

Serial work runs on a dedicated worker thread. UI updates marshal through `DispatcherQueue`. Do not perform serial transactions on the UI thread.

## Build & Package

Build environment on this machine: C: is nearly full. Use:

```bash
export NUGET_PACKAGES=/d/nuget-packages
export NUGET_HTTP_CACHE_PATH=/d/nuget-http-cache
export TEMP=/d/temp TMP=/d/temp
```

Kill `MaijieController.exe` before building if it is running (the exe is locked).

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish/MaijieController
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\MaijieController.iss
```

- Framework-dependent publish; target machine needs .NET 11 runtime.
- `MaijieController.csproj` has a target that adds all `$(OutDir)**/*.xbf` and `$(TargetName).pri` to the publish output. Do not remove it; `dotnet publish` otherwise omits them and the app crashes when creating the main window.
- Unused Windows App SDK AI/ML/Search/Widgets components are excluded with package-level `ExcludeAssets="all"`, plus a `NuGetPackageId`-based publish filter. Do not replace this with hand-written file-name lists.
- Installer output: `dist/MaijieController-Setup-1.0.0.exe`. Inno metadata points to the GitHub repo; AppId GUID must stay stable for upgrades.

## Change Boundaries

Do not reintroduce:

- 展台/camera UI, camera serial commands, or the 9110 camera service.
- Meeting-desk/conference-desk pages or dashboard event displays.
- Card file import/export, card names/roles, or per-card functions.
- Auto-reading card/control/record data on connect.
- Dashboard 卡号区 / 控制码 tiles.
- Automation descriptions, cooldown, or a separate built-in list.
- Save/reload/admin-restart buttons, settings that require pressing Save.
- Jump list, WinUI tray menu, tray hide notification, icon promotion.
- WPF/WPF-UI/Fyne/WebView-based UI.
- Brand “迈捷”; user-facing name is **迈杰中控**.

## Verification

- If a change “didn't apply”, check the first build error before blaming caching. A failed build leaves the old exe running.
- The app requires UAC. From a non-elevated agent shell you can build/publish, but launching it may fail or prompt. Prefer asking the user to run it after packaging.
- Check `%APPDATA%\MaijieController\logs\YYYY-MM-DD.log` for handshake, read retries, shutdown, and parser behavior.
- Protocol questions: use `docs/PROTOCOL.md`. Historical reference material is outside the repo.
