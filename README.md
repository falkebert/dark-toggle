# Dark Toggle

A small Windows tray app that switches between light and dark mode with one click, or automatically with the sun.

## Install

Download or clone this repository, then run this in its folder:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

This builds the app with the C# compiler that ships with 64-bit Windows, so there is nothing else to install. It goes to `%LOCALAPPDATA%\DarkToggle` and gets a Start menu entry. Run the command again to update.

Windows 11 may hide the new icon behind the `^` arrow. Drag it onto the taskbar to keep it visible.

## Use

- **Left-click** the icon to switch. A moon means dark mode, a sun means light mode.
- **Right-click** for the menu:
  - **Dark mode** switches, just like a left-click.
  - **Follow the sun** turns dark mode on once the sun has fully set and off at sunrise. It is on by default, and the next switching time is shown below it. If you switch manually, your choice stays until the next sunrise or sunset.
  - **Start with Windows** is off by default.
- `DarkToggle.exe --toggle` switches once and exits, which is handy for shortcuts and scripts.

## Location and privacy

"Follow the sun" needs your location. The app asks Windows for it, rounds it to about 10 km and stores it only in your registry. The app itself sends nothing over the network. If location access is off in Windows Settings, automatic switching stays inactive until a location is available.

## Uninstall

1. Turn off **Start with Windows** in the menu, then choose **Exit**.
2. Delete the folder `%LOCALAPPDATA%\DarkToggle` and the Start menu entry "Dark Toggle".
3. Optionally, delete the registry key `HKEY_CURRENT_USER\Software\DarkToggle`.

## License

[MIT](LICENSE)
