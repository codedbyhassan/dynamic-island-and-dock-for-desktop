# Dynamic Island and Dock for Desktop

A Dynamic Island and a dock for Windows 11. It replaces the Windows taskbar with:

- a **Dynamic Island** at the top of the screen, for music, notifications, battery and system status;
- a **dock** at the bottom that appears when you need it.

It also has its own **Files** window, a sleeker File Explorer in three styles.

It is a native WPF app written from scratch in C#: no Rainmeter, no skins, no third-party shell.

<p align="center">
  <img src="docs/screenshots/island-downloads.png" width="420" alt="Island: Downloads tab with a download in progress">
  <img src="docs/screenshots/island-system.png" width="420" alt="Island: System tab with CPU, RAM, disk and a live network graph">
</p>
<p align="center">
  <img src="docs/screenshots/island-download.png" width="300" alt="Island pill showing a download at 62%">
  <img src="docs/screenshots/island-mic.png" width="260" alt="Island pill showing the microphone in use">
</p>
<p align="center">
  <img src="docs/screenshots/files-dashboard-light.png" width="860" alt="Files window, Dashboard style, light">
</p>
<p align="center">
  <img src="docs/screenshots/dock.png" width="860" alt="The dock">
</p>

> Screenshots use sample files and a sample download.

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
- makes folders open in File Explorer again;
- removes start-with-Windows, the shortcuts and the app files.

Add `-KeepSettings` to keep `%APPDATA%\IslandDock`.

**If the Windows taskbar is ever missing:** open Start and run **Restore Windows taskbar**, or run `Island.exe --restore-taskbar`.

---

## Features

### Dynamic Island

- **Clock pill.** It morphs into Live Activities for:
  - now playing;
  - **downloads**: name, percentage and a progress line, then a "Saved" check when it finishes (Chrome, Edge, Brave, Firefox, other browsers and Internet Download Manager);
  - **microphone or camera in use**: which app, and for how long;
  - **volume**: a short bar whenever the volume changes, from keys, the mixer or any app;
  - **Wi‑Fi**: when you connect, switch network or drop off;
  - charging;
  - low battery at 20% and 10%;
  - notifications.
- **Tabs** when the island is expanded: Music, Notifications, **Downloads** (active downloads with size, speed and time left, plus your newest downloads), **System** (CPU, RAM, disk, a live network graph and what's using the mic or camera) and Battery.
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

### Files

A File Explorer replacement that keeps what Explorer does and changes how it looks.

| Dashboard | Midnight | Minimal |
|---|---|---|
| <img src="docs/screenshots/files-dashboard-light.png" alt="Dashboard, light"> | <img src="docs/screenshots/files-midnight-light.png" alt="Midnight, light"> | <img src="docs/screenshots/files-minimal-light.png" alt="Minimal, light"> |
| <img src="docs/screenshots/files-dashboard-dark.png" alt="Dashboard, dark"> | <img src="docs/screenshots/files-midnight-dark.png" alt="Midnight, dark"> | <img src="docs/screenshots/files-minimal-dark.png" alt="Minimal, dark"> |

- **Three styles**, picked from the palette button: **Dashboard** (sidebar, folder cards, recent files and storage), **Midnight** (icon rail, wide address bar) and **Minimal** (Finder-like sidebar).
- **Light and dark.** Each style follows Windows' light/dark setting as it changes, or you can fix it to light or dark.
- **Home page**: your folders with item counts, recent files and drive storage. **This PC** lists drives and folders.
- Views: icons, list, details (sortable columns) and gallery, with real thumbnails.
- Tabs (Ctrl+T, Ctrl+W, middle-click), back/forward, an editable address bar, and search in the current folder and below.
- Everything Explorer does with files, using Windows' own operations, so progress, conflict dialogs and **Undo** work as usual: copy, cut, paste, rename (F2), delete or delete permanently, new folder or file, drag and drop (Ctrl copies, Shift moves, Alt makes a shortcut), and Properties.
- **Windows' own right-click menu**, so items added by other apps (7-Zip, WinRAR, VS Code…) are there.
- Details pane, hidden files and file name extensions toggles, pin folders to the sidebar, open in Terminal or File Explorer.
- **Opens instead of File Explorer**: from the dock's File Explorer and Downloads icons, from **Win+E**, and when you open a folder anywhere in Windows. Recycle Bin, Control Panel and Network still open in File Explorer. Right-click the dock → untick **Open folders in Files** to go back; the uninstaller puts it back too.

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
| `FilesReplaceExplorer` | `true` | The dock's File Explorer and Downloads icons and Win+E open the Files window |
| `FilesOpenFolders` | `true` | Folders opened anywhere in Windows open in the Files window |
| `FilesStyle` | `"dashboard"` | `dashboard`, `midnight` or `minimal` |
| `FilesTheme` | `"system"` | `system` (follows Windows), `light` or `dark` |
| `FilesView` | `"icons"` | `icons`, `list`, `details` or `gallery` |
| `FilesHidden` / `FilesExtensions` | `false` / `true` | Show hidden files / file name extensions |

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

The app reads Windows' notification database **read-only**. To show a download's full size it reads a temporary copy of Chrome, Edge or Brave's download list, on your PC only.

## Contributing

Issues and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)
