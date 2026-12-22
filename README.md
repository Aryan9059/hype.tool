<p align="center">
  <img src="docs/images/hero.svg" alt="The hype.tool panel open above the Windows system tray" width="880">
</p>

# hype.tool

A small Windows 11 system-tray app for people who switch networks often. Turn a proxy on or off for Windows, your terminal, Claude Code and Git from one panel, with a few everyday utilities beside it. Built with WPF and .NET 8.

> The pictures in this README are illustrations of the interface, not screenshots.

**Contents:** [Features](#features) · [Getting started](#getting-started) · [How to use it](#how-to-use-it) · [Proxy switches](#what-each-proxy-switch-changes) · [Privacy and safety](#privacy-and-safety) · [Troubleshooting](#troubleshooting)

## Features

<p align="center">
  <img src="docs/images/panel.svg" alt="The panel with its header, proxy switches, toggles, traffic meter, settings button and action buttons labelled" width="880">
</p>

| Item | Type | What it does |
| --- | --- | --- |
| **Settings Proxy** | Switch | Turns the Windows Internet Settings proxy on or off |
| **EV Proxy** | Switch | Sets or removes the proxy environment variables for your user |
| **Claude Proxy** | Switch | Writes the proxy into Claude Code's `settings.json` |
| **Git Proxy** | Switch | Moves Git and GitHub Desktop between the proxy and a direct connection |
| **Low Refresh Rate** | Switch | Lowers the primary display's refresh rate (60 Hz by default) to save battery; off restores the highest rate |
| **Color Picker** | Button | Picks any colour on screen and copies its hex code |
| **Lock Keyboard** | Switch | Blocks the keyboard while the trackpad keeps working, for cleaning |
| **Recycle Bin** | Button | Opens the Recycle Bin |
| **Globe Icon** | Switch | Shows a globe in place of the taskbar's network icon |
| **Open Folder** | Button | Opens a folder you choose |

Also included:

- A live download and upload speed meter while the panel is open.
- A Settings window to set up the proxy and to rename, reorder, remove or restore panel items.
- Start with Windows, a single running instance, and no administrator rights needed.

## Getting started

### Requirements

- Windows 11, x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Visual Studio or Build Tools with the **Desktop development with C++** workload (used to compile `native/globe.cpp`)
- [Git](https://git-scm.com/) on `PATH`, only for the Git Proxy switch

### Build and run

In PowerShell, from the project folder:

```powershell
dotnet build -c Release
dotnet run -c Release
```

The exe is written to `bin\Release\net8.0-windows\hype.tool.exe`. The machine running it needs the .NET 8 Desktop Runtime.

### Publish a single file

```powershell
# Self-contained: one exe, no runtime needed, around 70 MB
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish

# Smaller: needs the .NET 8 Desktop Runtime
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish-small
```

The exe is in `publish\` (or `publish-small\`). Avoid `PublishTrimmed`, which can break WPF apps.

## How to use it

### 1. Open the panel

Run `hype.tool.exe`. It sits in the system tray.

| Action | Result |
| --- | --- |
| Left-click the tray icon | Opens the panel |
| Click anywhere else | Hides the panel; the app keeps running |
| Right-click the tray icon | **Start with Windows**, **Settings**, **Exit** |

**Start with Windows is turned on the first time you run the app.** Untick it in the tray menu if you don't want that.

### 2. Set up your proxy

Click the gear in the panel, fill in the proxy, then press **Save**.

<p align="center">
  <img src="docs/images/settings.svg" alt="The Settings window with proxy fields, panel item list, folder, refresh rate and shortcut" width="520">
</p>

- **Host** is a name or IP address only, without `http://` or a port.
- **Username** and **Password** are optional.
- **Panel items** can be renamed, moved up or down, removed, or added back.
- **Other** sets the folder for Open Folder, the low refresh rate and the colour picker shortcut.

If you change the proxy later, every place where the old one was switched on moves to the new one.

### 3. Flip the switches

Each switch applies at once and a short message above the panel confirms it.

### 4. Pick a colour

Press <kbd>Win</kbd> + <kbd>Shift</kbd> + <kbd>C</kbd> (changeable in Settings) or click **Pick**.

<p align="center">
  <img src="docs/images/color-picker.svg" alt="The colour picker loupe magnifying pixels and showing a hex code" width="620">
</p>

Left-click copies the hex code. Right-click or <kbd>Esc</kbd> cancels.

### 5. Clean your keyboard

Turn on **Lock Keyboard**. Unlock it by turning the switch off with the trackpad or mouse; exiting the app also unlocks. No app can block <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Del</kbd>.

## What each proxy switch changes

```mermaid
flowchart LR
    P[Proxy in Settings] --> W[Settings Proxy]
    P --> E[EV Proxy]
    P --> C[Claude Proxy]
    P --> G[Git Proxy]
    W --> W1[Windows Internet Settings]
    E --> E1[User environment variables]
    C --> C1["%USERPROFILE%\.claude\settings.json"]
    G --> G1[Global Git config]
```

| Switch | On | Off | Takes effect |
| --- | --- | --- | --- |
| Settings Proxy | Sets host and port, enables the proxy | Disables the proxy | Right away |
| EV Proxy | Sets `HTTP_PROXY`, `HTTPS_PROXY`, their lowercase forms and `NODE_USE_ENV_PROXY=1` | Removes them | In newly started terminals and apps |
| Claude Proxy | Sets the four proxy variables under `env` | Sets them to empty strings | After restarting Claude Code |
| Git Proxy | Sets `http.proxy` to the proxy | Sets `http.proxy` to empty, meaning connect directly | On the next Git command |

Notes:

- The Windows setting gets only the host and port, because it does not accept a username or password in the address.
- Claude Code's existing settings are copied to `settings.json.bak` before each change.
- Git Proxy off overrides the EV and Windows proxies for Git.
- Git Proxy covers Git operations only. GitHub Desktop's own requests to the GitHub API follow the Windows proxy setting.
- When you turn Git Proxy on and the proxy can't be reached, the app warns you.

## Privacy and safety

- Settings are stored in `%APPDATA%\hype.tool\settings.json`, with the proxy password encrypted for your Windows account.
- **The EV, Claude and Git switches write the full proxy URL, password included, in plain text** to environment variables, Claude Code settings (and its backup) and the Git config.
- The app changes only the current user's settings.
- **Globe Icon** loads a small helper DLL into Explorer through the XAML diagnostics API. It relies on the taskbar's internal layout, so a Windows update can stop it working. It stays on after the app exits, and is applied again if Explorer restarts while the app is running. Turn the switch off to restore the normal icon.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "Set up your proxy in Settings first." | Enter a host in Settings and save |
| A terminal ignores EV Proxy | Close it and open a new one |
| "Git was not found on PATH." | Install Git, then restart hype.tool |
| Git fails with the proxy on | You are probably off the proxy's network; turn Git Proxy off |
| The colour picker shortcut does nothing | Another app may own it; choose a different one in Settings |
| Build fails on `globe.cpp` | Install the C++ x64 build tools |
| Globe Icon turned itself off | Explorer restarted twice in quick succession; turn it on again |

## Project layout

| Path | Contents |
| --- | --- |
| `App.xaml(.cs)` | Tray icon, hotkey, autostart and shared styles |
| `MainWindow.xaml(.cs)` | The panel |
| `SettingsWindow.xaml(.cs)`, `Settings.cs` | Settings window and storage |
| `ProxyManager.cs` | The four proxy switches |
| `DisplayManager.cs` | Refresh rate |
| `ColorPickerWindow.xaml(.cs)` | Colour picker |
| `KeyboardLocker.cs` | Keyboard lock |
| `GlobeIconManager.cs`, `native/` | Taskbar globe icon |
| `docs/images/` | README illustrations |
