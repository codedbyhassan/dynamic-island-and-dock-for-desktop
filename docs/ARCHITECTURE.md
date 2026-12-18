# Architecture

The app is a single WPF process (`Island.exe`, .NET 10, `net10.0-windows10.0.19041.0` with C#/WinRT). It draws everything itself in code-only WPF, with no XAML. Its windows are layered, transparent overlay windows, styled `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, so they never steal focus or appear in Alt+Tab.

```
App.cs ──┬── IslandWindow   (top: pill, Live Activities, expanded tabs, toasts)
         │     ├── NoteCard      (notification card used by banners and the tab)
         │     ├── IslandVideo   (LibVLC video surface)
         │     └── LiveVideo     (DWM thumbnail fallback)
         ├── DockWindow     (bottom: pinned + running apps, auto-hide)
         │     └── WindowPicker  (live previews when an app has several windows)
         ├── PanelWindow    (Control Centre)
         ├── Media          (now playing: SMTC, VLC web remote, media keys)
         ├── Notifications  (Windows notifications: listener + database + activation)
         └── Services / Connectivity / Native / WinKey / UI
```

## Files

| File | Role |
|---|---|
| `App.cs` | Entry point, single-instance mutex, diagnostic switches, creates the windows, 1-second tick |
| `IslandWindow.cs` | The island: pill states (`Clock`, `Music`, `Charging`, `Alert`, `Toast`, `LowBattery`, `Bar`), expanded tabs (Music, Notifications, System, Battery), animations |
| `NoteCard.cs` | Builds a notification card from a parsed toast (header, images, text, progress, inputs, buttons, ⋯ menu) |
| `Notifications.cs` | Reads, parses and activates Windows notifications |
| `Media.cs` | Now-playing source of truth, plus VLC web-remote setup |
| `IslandVideo.cs` | Plays the same file as VLC, muted, in a child surface, kept in sync with VLC |
| `LiveVideo.cs` | DWM-thumbnail mirror of a player window's video area (fallback when the file isn't local) |
| `DockWindow.cs` | Dock: pins, running windows, drag-to-reorder, auto-hide, menus |
| `WindowPicker.cs` | Popup with DWM thumbnails, used to pick or close one of an app's windows |
| `PanelWindow.cs` | Control Centre: Wi‑Fi, Bluetooth, volume, per-app audio, brightness, battery |
| `Connectivity.cs` | Wi‑Fi (`WiFiAdapter`) and Bluetooth (`DeviceInformation` pairing) |
| `Services.cs` | Settings (`%APPDATA%\IslandDock\settings.json`), battery, brightness (WMI), audio, taskbar hide/restore, icons, start-with-Windows |
| `WinKey.cs` | Low-level keyboard hook: a lone Windows-key tap reveals the dock (Win+X combos are ignored) |
| `Native.cs` | Win32 interop |
| `UI.cs` | Colours, fonts, shared controls (seek bar, thin slider, glyph icons, clock, battery) |

## Media

`Media.Poll()` picks the best source:

1. **VLC web remote** (`http://127.0.0.1:<port>/requests/status.json`, Basic auth with a random password). It is set up once in `vlcrc`, and a backup of the original is kept. It gives an exact `position`, the length, the art and the current file (via `playlist.json`).
2. **System Media Transport Controls** (`GlobalSystemMediaTransportControlsSessionManager`): Spotify, browsers, Media Player and others.
3. **Media keys**, as a last resort.

When VLC plays a local file, `IslandVideo` opens the **same file** with LibVLC, muted (`:no-audio`), in a borderless surface window placed over the island's video box. Every frame, it compares its time with VLC's: it seeks if they drift more than 1.2 s apart, and otherwise nudges the playback rate (0.93 or 1.07) until they line up. VLC's own window can stay minimised.

## Notifications

Windows exposes notifications in two layers, and the app uses both:

1. **`UserNotificationListener`** (WinRT). It provides the list, add and remove events, `RemoveNotification` and `ClearNotifications`. It gives only the app's name, icon and text.
2. **The notification database** at `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db` (SQLite), opened **read-only**. Its `Notification.Payload` holds the full toast XML, and `Notification.Id` equals the listener's id. From that XML the app reads:
   - `launch`, `activationType`, `scenario` and `duration`;
   - text including attribution, images (app-logo override, hero, inline) and progress;
   - inputs and actions (with `hint-inputId`, `hint-buttonStyle`, `placement="contextMenu"`) and the header.

**Activation** (clicking a banner, or pressing one of its buttons) mirrors Windows:

- `activationType="protocol"`: open the URI.
- An app with a COM activator: the CLSID comes from `HKCU\Software\Classes\AppUserModelId\<AUMID>\CustomActivator`, or from the shortcut property `System.AppUserModel.ToastActivatorCLSID`. The app creates it and calls `INotificationActivationCallback.Activate(aumid, arguments, inputs)`. This is how Chrome, Edge and most desktop apps receive clicks.
- Packaged apps (an AUMID containing `!`): `IApplicationActivationManager.ActivateApplication`.
- Otherwise: `explorer shell:AppsFolder\<AUMID>`.

While island banners are on, the app sets `ShowBanner=0` for each app it shows, under `HKCU\...\Notifications\Settings\<AUMID>`. Notifications still reach Action Centre. The changed apps are recorded in `QuietedApps` and restored on quit, when the option is turned off, or by `uninstall.ps1`.

Banner duration follows Windows:

- 7 s by default;
- 25 s for `duration="long"`;
- sticky for `scenario` reminder, alarm or incomingCall;
- held open while hovered or while you type.

## Taskbar

`Taskbar.Hide()` does two things:

- it switches the taskbar to auto-hide (`SHAppBarMessage(ABM_SETSTATE)`), so maximised and full-screen windows get the whole screen;
- it hides `Shell_TrayWnd` and `Shell_SecondaryTrayWnd`.

A WinEvent hook hides them again if Explorer tries to show them.

`Taskbar.Restore()`, which `--restore-taskbar` also runs, shows the taskbars and turns auto-hide back off.

## Releases

`.github/workflows/release.yml` runs on every push to `main`:

1. It reads `<Version>` from `src/Island.csproj`.
2. If no release `v<Version>` exists yet, it publishes self-contained `win-x64` and `win-arm64` builds and creates that release with the zips.

To ship a new version, bump `<Version>` and push.
