# IslandX

A Dynamic Island for Windows 10 and 11.

This folder holds two versions:

* **C# / WPF (v0.9)**: `IslandX.sln`. This is the version
  being extended (music, notifications, system monitor...).
* **Native C++ (v0.3, reference)**: `src/`, `build.bat`. The C# version
  ports its behavior.

## C# / WPF version

Requirements: the .NET 10 SDK.

```
dotnet build IslandX.sln -c Release      :: build
dotnet test IslandX.Tests                :: unit tests
dotnet run --project IslandX.App         :: run
IslandX.exe --exit                       :: close a running IslandX (used by the installer)
```

Installer (needs the Windows 10/11 SDK for makeappx and signtool):

```
powershell -ExecutionPolicy Bypass -File packaging/build.ps1
```

This makes `artifacts/IslandX-<version>.zip`: a signed, self-contained MSIX
package with `Install.cmd` / `Uninstall.cmd`. The package is signed with a
self-signed certificate (`CN=IslandX`, created once in your user certificate
store), so `Install.cmd` asks for administrator permission once to trust it.
The installed version has package identity, which Windows requires for
notifications and the calendar; run from a folder, those two are unavailable.

Starting IslandX while it runs opens the running instance's Settings. The built app is
`IslandX.App\bin\Release\net10.0-windows10.0.22621.0\IslandX.exe`.

| Project | Role |
|---|---|
| `IslandX.App` | WPF app: island window, tray icon, startup |
| `IslandX.Core` | Settings model, JSON store, spring animation (no Windows dependency) |
| `IslandX.Services` | Windows integrations: monitors (names, refresh rates, DPI), foreground and fullscreen detection, startup (Run key or MSIX startup task), media sessions, audio peak level and volume, brightness (WMI, DDC/CI), Wi-Fi/Bluetooth, battery, system monitor, clipboard, weather (Open-Meteo), notifications, calendar |
| `IslandX.Tests` | xUnit tests for Core |

Settings: `%LOCALAPPDATA%\IslandX\settings.json`, applied live when saved.
Errors are logged to `islandx-app.log` in the same folder. The C# and C++
versions refuse to run at the same time.

## C++ version

A native C++ desktop app. It renders on the GPU and uses no CPU while idle.

### Build

Requirements: Visual Studio 2022 or the **Build Tools for Visual Studio 2022**
with the "Desktop development with C++" workload. Python 3 is needed only if
`res/islandx.ico` is missing.

```
build.bat            :: release build -> build\release\IslandX.exe
build.bat debug      :: debug build   -> build\debug\IslandX.exe
```

The C runtime is linked statically, so `IslandX.exe` is a single
self-contained file with no redistributable to install.

## Use

Run `IslandX.exe`. The island appears at the top of the screen, and an icon
appears in the notification area.

| Action | Result |
|---|---|
| Hover over the island | Preview the expanded island |
| Click the island | Open it (click outside, press Esc, or click again to close) |
| Right-click the island or the tray icon | Menu: open/close, hide/show, Settings, Start with Windows, Exit |
| Left-click the tray icon | Open or close the island |
| Ctrl+Alt+I | Open or close (configurable) |
| Ctrl+Alt+Shift+I | Hide or show (configurable) |
| Start IslandX again | Opens the Settings window of the running instance |

Activities: charger connected/disconnected (with a charging animation), low
battery and critical battery.

## Settings

Settings are stored in `%LOCALAPPDATA%\IslandX\settings.ini`. You can change
them in two ways:

* **The Settings window**: General, Appearance, Animation, Battery and Clock
  tabs, with a tooltip on every option, color pickers and "Reset to
  defaults".
* **Editing the file directly**: it is commented, and IslandX applies your
  changes when you save it.

"Start with Windows" adds an `IslandX` value under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. This needs no
administrator rights.

A log of the current session is written to `%LOCALAPPDATA%\IslandX\islandx.log`.
To trace what wakes the app, start it with the environment variable
`ISLANDX_TRACE=1`.

## Architecture

| File | Role |
|---|---|
| `src/main.cpp` | Single instance, tray icon and menu, settings file watcher, startup |
| `src/island.cpp` | The island: GPU renderer, spring animations, interaction, activities, fullscreen detection |
| `src/settings.cpp` | Settings schema (labels, defaults, ranges), INI load/save, validation, autostart |
| `src/settings_window.cpp` | Settings window, generated from the schema |
| `src/common.cpp` | String helpers, paths, logging |

* **Rendering**: Direct3D 11, then Direct2D 1.1, then a DirectComposition
  swap chain (premultiplied alpha). It uses the power-saving GPU and falls
  back to WARP. Frames are drawn only while something moves, paced by the
  swap chain's frame-latency waitable. When idle, the thread sleeps in
  `MsgWaitForMultipleObjectsEx`.
* **Two windows**: a click-through visual window covers the island plus its
  shadow and glow (`WS_EX_LAYERED | WS_EX_TRANSPARENT`). An invisible input
  window sits exactly over the island and follows its size during
  animations. Clicks next to the island go to the app below it.
* **Fullscreen**: the island hides during fullscreen games, videos and
  presentations, and while apps from the exclusion list are in front. This
  is detected through a foreground-change event and a coalesced 2-second
  check.
* **Settings schema**: each setting is declared once in `settings.cpp`. The
  settings window, the INI file comments, parsing and validation all come
  from that declaration.

## Known limitations

* The settings window uses the classic light Win32 controls. It does not
  follow dark mode.
* Monitor selection is a number (0 = primary, 1, 2... = Windows enumeration
  order), not a list of monitor names.
* Synthetic keyboard input (for example from automation tools) can't trigger
  the shortcuts while an elevated app such as Task Manager is in front. This
  is a Windows security rule (UIPI). Real key presses work.
