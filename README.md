# Dynamic Island and Dock for Desktop

A Dynamic Island and a dock for Windows 11. It replaces the Windows taskbar with:

- a **Dynamic Island** at the top of the screen, for music, notifications, battery and system status;
- a **dock** at the bottom that appears when you need it.

It is a native WPF app written from scratch in C#: no Rainmeter, no skins, no third-party shell.

> Windows 10 (version 2004 / build 19041) and newer are supported. Built and tested on Windows 11.

---

## Install

### Option 1: one-line install (recommended)

Open **PowerShell** (no admin needed) and run:

```powershell
irm https://raw.githubusercontent.com/codedbyhassan/dynamic-island-and-dock-for-desktop/main/install.ps1 | iex
```

The installer:

1. downloads the latest release from GitHub;
2. installs it to `%LOCALAPPDATA%\Programs\IslandDock` (just for your user, no admin rights);
3. adds Start Menu shortcuts: **Island & Dock** and **Restore Windows taskbar**;
4. starts the app.

The release is self-contained, so you do **not** need .NET installed.

### Option 2: download the zip

1. Go to [Releases](https://github.com/codedbyhassan/dynamic-island-and-dock-for-desktop/releases/latest).
2. Download `IslandDock-win-x64.zip` and unzip it anywhere.
3. Run `Island.exe`.

### Option 3: build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/codedbyhassan/dynamic-island-and-dock-for-desktop.git
cd dynamic-island-and-dock-for-desktop
.\build.ps1          # builds a self-contained copy into .\publish
.\publish\Island.exe
```

Or open `src\Island.csproj` in Visual Studio 2022 or newer, or in VS Code with the C# Dev Kit, and press Run.

### Optional: VLC for video in the island

Music from Spotify, browsers and other media apps works with no setup.

For **VLC**, install [VLC 3.x (64-bit)](https://www.videolan.org/vlc/). Then expand the island while VLC plays and click **Turn on** once. That enables VLC's local web remote, which listens only on `127.0.0.1` and uses a random password. With it:

- the island plays the same video in sync, even while VLC is minimised;
- the controls work, including seek, ±10 s and volume.

---

## Uninstall

```powershell
irm https://raw.githubusercontent.com/codedbyhassan/dynamic-island-and-dock-for-desktop/main/uninstall.ps1 | iex
```

Or run `uninstall.ps1` from the install folder.

The uninstaller:

- brings back the Windows taskbar;
- turns Windows notification banners back on for the apps the island had taken over;
- removes start-with-Windows, the shortcuts and the app files.

Add `-KeepSettings` to keep `%APPDATA%\IslandDock`.

**If the Windows taskbar is ever missing:** open Start and run **Restore Windows taskbar**, or run `Island.exe --restore-taskbar`.

---

## Features

### Dynamic Island

- **Clock pill.** It morphs into Live Activities for:
  - now playing;
  - charging;
  - low battery at 20% and 10%;
  - notifications.
- **Mini player.** Expand the island to get:
  - album art, title and artist, and a seek bar;
  - back 10 s, previous, play/pause, next and forward 10 s;
  - a volume slider.
- **Video.** When VLC plays a local file, the island plays the same video in sync, without showing VLC's window.
- **Notification banners**, in the island's own style but with everything Windows' banners have:
  - app, site attribution, time and sender picture;
  - title and body, hero and inline images, progress bars;
  - **reply boxes**, choice lists, up to 5 buttons (with success and danger styles), and the app's own ⋯ menu items.
  - **Clicking a banner takes you to it.** The island activates the app the same way Windows does: COM activator, packaged-app activation, or protocol launch.
- **Notifications tab.** Lists every Windows notification, newest first. You can open one, clear one or clear all; clearing also removes it from Windows' notification centre.
- **Stays visible.** The island stays on top even over full-screen apps.
- **Hide.** Right-click → **Hide the island**, or press **–**, and it shrinks to a small bar; click the bar to bring it back.
- **Control Centre** opens from the island's sliders button or its right-click menu.

### Dock

- **Pinned apps and running windows.** Drag to reorder; right-click to pin or unpin.
- **Multiple windows of one app.** Click the icon to get a picker with live previews. Choose a window, or close one with ✕.
- **Auto-hide**, like the taskbar: it appears when the mouse touches the bottom edge or when you tap the **Windows key**.
- **Control Centre** on the right:
  - Wi‑Fi list with password entry;
  - Bluetooth pairing;
  - volume and per-app audio;
  - brightness;
  - battery.

### Icons

- The app has its own icon set, drawn in code: glassy folders, each with a tab, paper peeking out and a frosted front, plus rounded glass cards for system items.
- The dock uses it for Start, File Explorer, Terminal, Settings, Downloads and the Recycle Bin, which shows as empty or full.
- **Use Island icons in Windows.** Right-click the dock to put the set on Windows itself:
  - for you only: your Desktop, Documents, Downloads, Music, Pictures and Videos folders, plus This PC, Recycle Bin, Network, Control Panel and your user folder;
  - for the whole PC, after one admin prompt: plain folders and drives.
- Untick it to put every original icon back. The original values are backed up in `%LOCALAPPDATA%\IslandDock\icons`, and the uninstaller undoes it too.
- Some folders keep their old icon until Explorer restarts or you sign out again.

### Settings

Right-click the dock → **Edit pinned apps (settings.json)** to open `%APPDATA%\IslandDock\settings.json`.

| Setting | Default | What it does |
|---|---|---|
| `HideWindowsTaskbar` | `true` | Hides the Windows taskbar while the app runs |
| `DockAutoHide` | `true` | Dock slides away until you need it (right-click → **Keep dock on screen** turns this off) |
| `WindowsIcons` | `false` | The app's icon set is applied to Windows' own folders, drives and desktop items |
| `IslandToasts` | `true` | Shows notifications in the island instead of Windows' banners |
| `IslandHidden` | `false` | Island shrunk to a bar |
| `MutedApps` | `[]` | Apps whose notifications don't pop up in the island |
| `StartWithWindows` | `true` | Starts automatically when you sign in |
| `VlcPort` | `8089` | Port for VLC's local web remote |

---

## How it works

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for how the parts fit together:

- the windows: island, dock and Control Centre;
- media: SMTC, VLC web remote and LibVLC;
- notifications: `UserNotificationListener` plus Windows' notification database, and activation through `INotificationActivationCallback`.

## Privacy

Everything stays on your PC. The app makes **no** network requests except:

- to VLC's web remote on `127.0.0.1`;
- to fetch images that a notification itself points at.

The app reads Windows' notification database **read-only**.

## Contributing

Issues and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)
