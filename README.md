# ConMon (Controller-Monitor)
A tiny Windows tray app that shows the battery level of connected game controllers.

- **Hover** the tray icon for each controller's battery; **click** it for the menu.
- The icon is a gray controller with a battery inside it. The fill colour follows the
  lowest controller: green ≥ 60%, yellow ≥ 30%, orange ≥ 15%, red below. A lightning bolt
  means charging; a red X means no controller is connected.
- A notification appears when a controller drops to 15%.
- Starts with Windows (toggle in the menu). Idles at under 1 MB of RAM (see [Performance](#performance)).

## Performance

Measured over 5 minutes (10 scans) with a DualSense connected over USB, on Windows 11:

| | |
|---|---|
| CPU | under 0.01% of one core: 16 ms of CPU time in 5 minutes |
| RAM in use | 0.7 MB idle, up to 2.4 MB for a moment during a scan |
| RAM reserved | 13.5 MB, mostly the .NET runtime, which Windows keeps paged out while idle |

ConMon only wakes to scan, every 30 seconds or when a device is plugged in or removed, and
hands its unused memory back to Windows after each scan.

## Supported controllers

| Controller | Source | Precision |
|---|---|---|
| DualSense, DualSense Edge, DualShock 4 (USB or Bluetooth) | HID input reports | 10% steps |
| Xbox and other Bluetooth gamepads | Battery level Windows tracks for the device | 1% |
| Xbox controllers on the Xbox Wireless Adapter | XInput | Empty / Low / Medium / Full |

A PlayStation controller connected over USB and Bluetooth at once is shown once (matched by
its Bluetooth address). Virtual pads from DS4Windows/ViGEm are ignored.

**PlayStation over Bluetooth:** the controller only sends battery data in its "full report"
mode. Steam normally enables it; otherwise ConMon does (the same request Steam and SDL make).
Some old DirectInput-only games may not see the controller until it reconnects. Turn off
*Enable PlayStation battery reports over Bluetooth* in the menu to prevent this.

## Rainbow road

Tick *Rainbow Road (Playstation)* in the menu to smoothly cycle the lightbar of every connected DualSense,
DualSense Edge and DualShock 4 through the colour wheel (USB or Bluetooth). The setting is
remembered; turning it off, or exiting, sets the lightbars back to blue. While on, ConMon sends
about 30 small lightbar updates a second per controller. Only the lightbar is changed; rumble
and the other lights are untouched. A game or Steam that sets the lightbar itself will fight
over it, so turn the mode off while playing those. Over Bluetooth this also switches the
controller to full reports, just like the battery option above.

## Build

Requires the .NET SDK (any recent version) and the .NET Framework 4.8 targeting pack
(included with Visual Studio / Rider, or the "Developer Pack" download).

```powershell
dotnet build -c Release                                          # -> src\ConMon\bin\Release\net48\ConMon.exe
dotnet publish src\ConMon\ConMon.csproj -c Release -o publish    # -> publish\ConMon.exe
```

The app targets .NET Framework 4.8, which ships with Windows 10/11, so the exe runs anywhere
without installing a runtime. Exit the running app (tray menu → Exit) before republishing over it.

Run the exe once from wherever you keep it: the startup entry updates itself to that path.

## Command line

```text
ConMon.exe           run in the tray (one instance per user)
ConMon.exe --dump    print detected controllers and diagnostics
```

## Icons

The tray icons are ordinary `.ico` files in `src/ConMon/Icons`, embedded into the exe at build
time. Edit them in any icon editor and rebuild.

| File | Shown when |
|---|---|
| `battery-000.ico` … `battery-100.ico` | the lowest controller is at that level (10% steps, rounded down) |
| `charging-000.ico` … `charging-100.ico` | the same, while charging |
| `none.ico` | no controller is connected |
| `Light/<name>.ico` | optional: replaces `<name>.ico` on a light taskbar |

Each file holds 16, 20, 24, 32, 40 and 48 px images (100% to 300% display scaling). ConMon uses
the image matching the tray icon size, or else the next larger one, scaled down. A file missing
from `Light/` falls back to the one in `Icons/`.

The exe's own file icon is `src/ConMon/Resources/ConMon.ico`.

`tools/IconGenerator` draws all of these from code, in one of two styles. Running it **deletes and
replaces** every icon, including manual edits:

```powershell
dotnet run --project tools\IconGenerator                          # plain battery (current)
dotnet run --project tools\IconGenerator -- --style controller    # gray controller with a battery inside
```

The battery style's outline follows the taskbar theme, so every icon has a `Light/` version. The
controller style only needs them for the charging icons, where the bolt changes colour.

## Project layout

```text
src/ConMon/
  Program.cs              entry point and command line
  Icons/                  tray icons (.ico), embedded at build time
  Resources/ConMon.ico    the exe's file icon
  Controllers/            battery sources and the scanner that combines them
  Devices/                HID enumeration, overlapped HID reads, PnP device tree helpers
  Tray/                   hidden window, message loop, tray icon, menu, icon loading
  Settings/               registry-backed settings (HKCU\Software\ConMon, Run key)
  Diagnostics/            --dump logging
  Interop/                P/Invoke declarations, grouped by DLL
  Polyfills/              IsExternalInit (C# init accessors on .NET Framework)
tools/IconGenerator/      draws the icons in src/ConMon/Icons from code (optional)
assets/                   controller artwork (PNG)
```

Settings live in `HKCU\Software\ConMon`; the startup entry is
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\ConMon`.
