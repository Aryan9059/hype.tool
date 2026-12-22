# hype.tool

A Windows 11 system-tray utility built with WPF and .NET 8.

## Features

- A Settings window (gear button or tray menu) to set up the proxy and to add, rename, reorder or remove panel items.
- Toggle the current user's Windows Internet Settings proxy.
- Set or remove current-user HTTP_PROXY, HTTPS_PROXY, lowercase variants, and NODE_USE_ENV_PROXY.
- Add or remove the corresponding proxy entries in `%USERPROFILE%\.claude\settings.json`.
- Back up existing Claude Code settings to `settings.json.bak` before changes.
- Switch the Git command line and GitHub Desktop between the proxy and a direct connection with one toggle, using `http.proxy` in the global Git config.
- Open the Recycle Bin, or a folder you choose in Settings.
- Show a globe instead of the Windows 11 taskbar network icon (the Globe Icon switch). It stays on after the app exits and is applied again when Explorer restarts while the app is running.
- Lock the physical keyboard while the trackpad keeps working (e.g. for cleaning). Turn the switch off with the trackpad to unlock; exiting the app also unlocks. Ctrl+Alt+Del cannot be blocked by any app.
- Runs in the system tray; closing the window hides it. Use the tray menu to exit.

## Build

Install the .NET 8 SDK and the Visual Studio C++ x64 build tools (for `native/globe.cpp`) on Windows, then open PowerShell in this folder:

```powershell
dotnet build -c Release
dotnet run
```

The release exe is written to `bin\Release\net8.0-windows\hype.tool.exe`. It needs the .NET 8 Desktop Runtime on the machine that runs it.

To publish a self-contained x64 executable (no runtime needed, around 70 MB):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

The published files will be under `bin\Release\net8.0-windows\win-x64\publish`.

For a smaller single-file exe that relies on an installed .NET 8 Desktop Runtime, use `--self-contained false` instead. Avoid `PublishTrimmed`, which can break WPF apps.

## Notes

- Environment-variable changes apply to newly launched processes. Restart terminals and Claude Code after changing them.
- Git proxy changes apply to the next Git command, including in a GitHub Desktop that is already open. The toggle overrides the EV and Windows proxies for Git: off writes an empty `http.proxy`, which means connect directly.
- The toggle covers Git operations only. GitHub Desktop's own requests to the GitHub API follow the Windows proxy setting.
- The Windows proxy setting uses the host and port because Windows Internet Settings does not accept credential-bearing proxy URLs in its ProxyServer field.
- Settings are stored in `%APPDATA%\hype.tool\settings.json`. The proxy password is encrypted for your Windows account. Note that the switches write the full proxy URL, password included, to environment variables, the Git config and Claude Code settings.
- Changing the proxy updates every place where the old one was switched on.
- The Globe Icon switch loads a small helper DLL into Explorer through the XAML diagnostics API. It depends on the internal layout of the taskbar, so a Windows update can stop it working. x64 only.
- The app only changes the current user's registry and environment variables. It does not require administrator privileges.
