# Tray Displays

A small Windows 10 / 11 tray application to manage your monitors without opening the display settings.

![Panel showing three displays](docs/panel.png)

## Features

- See your display layout from the notification area (the tray icon mirrors it).
- **Drag** a display to move it.
- **Double-click** a display to turn it off or back on.
- **Right-click** a display to make it the main one.
- Turn every display back on in one click.
- Available in English (US), French and German.
- Updates itself from GitHub releases, after asking you.

| A display turned off | Tray menu |
|---|---|
| ![Panel with one display turned off](docs/panel-display-off.png) | ![Tray menu with the language submenu](docs/menu.png) |

## Install

Download the `windows-x64.zip` from the [latest release](https://github.com/sebsebseb1982/tray-displays/releases/latest), unzip it and run `TrayDisplays.exe`. No installer, no administrator rights.

Left-click the tray icon to open the panel, right-click it for the menu.

## Language

The application follows the Windows display language and falls back to English. You can pick another one in the tray menu under **Language**, or for a single run:

```powershell
TrayDisplays.exe --lang de
```

## Build

No SDK or NuGet needed, only the C# compiler shipped with .NET Framework 4.x:

```powershell
.\build.ps1
```

The executable is written to `bin\`. `bin\TrayDisplays.exe --selftest` validates the possible display changes without applying any, and writes `bin\selftest.log`.

Commits follow [Conventional Commits](https://www.conventionalcommits.org/): releases are published automatically from them.

## Support

To support the project financially, see [SPONSORING.md](SPONSORING.md).
