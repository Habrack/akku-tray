# AkkuTray

A lightweight, zero-dependency Windows system tray utility that displays live battery levels of your wireless devices right in the taskbar.

## Features

- **Universal Device Discovery:**
  - **Windows Bluetooth / BLE:** Automatically detects any Bluetooth device reporting battery levels to Windows (headsets, headphones, mice, keyboards, gamepads, etc.).
  - **Logitech HID++ 2.0:** Reads battery and charging status from compatible Logitech devices via Bolt, Unifying, Lightspeed receivers, or direct USB.
  - **Jabra USB / Link Dongles:** Optional support via `libjabra.dll` (when Jabra Direct is installed), with automatic deduplication against Bluetooth.
- **Per-Device Taskbar Icons:** Renders a crisp, color-coded icon with percentage, battery bar, charging indicator, and device glyph for each selected device.
- **Settings Dialog:** Right-click any tray icon → *Settings...* (or double-click an icon):
  - Select or deselect which detected devices appear in the taskbar
  - Switch UI language between **English**, **German (Deutsch)**, or **Automatic (System)**
  - Configure low-battery warning threshold and polling interval
  - **Start with Windows (opt-in):** When enabled in Settings, copies `AkkuTray.exe` to `%LOCALAPPDATA%\AkkuTray\AkkuTray.exe` and manages the per-user autostart entry (`HKCU\...\Run`).
- **Persistent Configuration:** Device visibility and preferences are stored atomically in `%LOCALAPPDATA%\AkkuTray\config.ini`.

## Download & Run

Download the latest `AkkuTray.exe` from the [Releases](https://github.com/Habrack/akku-tray/releases) page and run it — no installer or extra runtime required (uses Windows' built-in .NET Framework 4.x).

## Build from Source

Requires only the built-in Windows C# compiler (`csc.exe` from .NET Framework 4.x):

```powershell
.\build.ps1
```

Then launch `AkkuTray.exe`.
