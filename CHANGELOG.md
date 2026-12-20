# Changelog

## Unreleased

- **Move the dock and the island anywhere**: drag the dock by its background (between or around the icons) and the island by its pill. Each moves on its own and stays where you leave it; a moved dock stays on screen with the clock beside it. Put either back from its right-click menu or Settings › Dock › Position.
- Fixed: quick downloads (an image, a small PDF) finished before the app noticed them, so the island and the Save box never showed. New files in Downloads with the browser's "from the internet" mark now count.
- **Island downloads: Move toâ€¦** Each finished download has a Move toâ€¦ button. Pick Desktop, Documents, Pictures, Videos, Music, a drive or a folder you used before; â€º looks inside a folder. Names are never overwritten ("photo (2).jpg"), and a "Moved to â€¦" note with Show appears for a few seconds.
- **Files**: naming a new folder (or renaming) happens right on the item's row or tile inside the window, where it will sit once saved. List view shows Date modified and Size in their own columns. Pictures, videos and PDFs show their own picture as the icon in every view.
- **Run box** (Win+R) and **quick links menu** (Win+X) in the island's style, replacing Windows' old ones while "Replace Windows flyouts" is on. The Run box suggests past commands, apps and paths; Ctrl+Shift+Enter runs as administrator.
- **Files**: typing a path in the address bar suggests matching folders (â†‘/â†“ to pick, Tab to complete, Enter or click to go).
- **Several monitors**: push the mouse to the bottom of any screen and the dock moves there; the island and Control Centre follow it.
- **Files**: copies (and moves to another drive) show real progress in a new card: percent done, a segmented bar, files or size done, speed, time left, and a â‹¯ menu to pause, resume or cancel. Details view columns can be resized by dragging; tabs can be dragged to reorder, or out of the window to open in their own window.
- Fixed: in the Settings window only the first page worked; tabs, switches and buttons now respond.
- Control Centre: **Running in the background** shows apps that have an icon in Windows' tray, with their icons; click to open one. A **Battery** card shows power in use, time left from the real drain, and battery health.
- Fixed: the Sound page found no devices and the Mic tile stayed grey.
- **Control Centre**: more quick toggles (Airplane mode, Energy saver, Night light, Focus, Mobile hotspot, Microphone) and shortcuts (Cast, Nearby sharing, Live captions, Accessibility). A **Sound** page to pick the speakers, headphones or microphone in use, a **Power** page (Lock, Sleep, Sign out, Restart, Shut down; the last three need a second click) and a month **calendar** behind the date tile.
- **Settings window** in the app's own style (General, Dock, Files, Notifications, About), replacing editing settings.json in Notepad. Pinned apps can be added, reordered and removed there, and muted apps unmuted. It opens once as a welcome, from the dock menus and from the gear in the Control Centre.
- Update check: once a day the app asks GitHub for a newer release and says so in the island. Settings â€º About also has "Check for updates".
- **Focus**: keeps notification banners quiet; they still collect in the Notifications tab.
- Notifications tab: grouped by app as a stack you can open, with Clear and Mute for each app.
- Dock: recent files (recent folders for File Explorer) in each app's right-click menu, "New private window" for browsers, an orange dot and a bounce when an app wants attention, and **Win+1â€¦9** open the dock's apps while the Windows taskbar is hidden.
- **Files**: a Recycle Bin page (put back, delete for good, restore all, empty), a preview in the details pane (text and code, the first page of PDFs, audio and video), type a name to jump to it, Ctrl+mouse wheel switches between Details, List, Icons and Gallery, Ctrl+Shift+T reopens a closed tab, and pictures can be rotated or set as the desktop background.

- **Files**: drag across empty space to box-select, and drag several selected items at once (with a preview that shows how many). Hovering a folder while dragging opens it; the folder under the pointer lights up.
- **Files**: a new right-click menu in the window's own style, with quick Cut / Copy / Rename / Copy path / Delete buttons, Duplicate, Move to, Copy to, Compress to ZIP, Extract here, Create shortcut, Pin, Open with and Delete permanently. Windows' full menu is still there under "Show more options" (or Shift+right-click).
- **Files**: a redesigned rename card that checks the name as you type (invalid characters, names already taken, reserved names), asks before changing a file's type, and Tab moves on to the next item. Renaming several items at once numbers them or finds and replaces.
- **Files**: its own dialogs instead of Windows' boxes: name clashes (Replace, Keep both, Skip), permanent delete, errors, and a new Properties sheet with live folder size and Read-only / Hidden switches. Copies, moves and deletes run in the background with a progress card, and toasts offer **Undo** (Ctrl+Z undoes renames, moves, copies, deletes and more). Cut items show faded. New shortcuts: Ctrl+Shift+C copy path, Ctrl+I invert selection, Esc clears the selection.
- No more doubled pop-ups: while the app runs, the **volume, mute and media keys**, **Win+A** (Control Centre) and **Win+N** (notifications) go to the island, so Windows' own flyouts don't appear next to it. Windows' notification banners are turned off for every app up front (given back on uninstall). One menu tick turns this off.
- Much lower idle CPU: nothing makes the app redraw continuously any more, and the slow once-a-second checks (network adapters, notifications, volume) were cut down.
- Fixed: the Downloads folder opened empty and the island's Downloads tab found nothing (the Downloads folder's path was read wrongly).
- Downloads from **Internet Download Manager** now show in the island with their real progress and speed, and the recent list includes IDM's category folders.
- The Downloads folder in Files is sorted newest first, with its own sort setting.
- Island: **Clear** button in the Downloads tab empties the list, and **âœ•** on a row removes just that one (files are not deleted). Simpler, centred empty state.
- **Files**: a new File Explorer window in three styles (Dashboard, Midnight, Minimal), each in light and dark, following Windows' theme. It has a Home page, This PC, tabs, search, four views with thumbnails, Windows' own right-click menu, file operations with Undo, drag and drop, and a details pane. It opens from the dock, Win+E and any folder opened in Windows; one dock menu tick turns that off.
- Island: new Live Activities for **downloads** (with a "Saved" check), **microphone/camera in use**, **volume** changes and **Wiâ€‘Fi** changes.
- Island: new **Downloads** tab, and the System tab now has a live network graph and shows what's using the mic or camera.
- Starts straight away at sign-in, so the Windows taskbar no longer shows first.
- README screenshots.

- New icon set drawn in code: glassy folders and glass cards. The dock uses it for Start, File Explorer, Terminal, Settings, Downloads and the Recycle Bin (empty or full).
- **Use Island icons in Windows**, with a full undo: applies the set to your folders, desktop items, and the PC's plain folder and drive icons. The PC-wide part needs one admin prompt.
- Dock: **Keep dock on screen** option, and smaller, sleeker icons.
- Dock: taskbar-style window previews on hover. Dragging something onto an app and holding opens its previews, and resting on a preview restores that window. Shift+click or middle-click opens a new copy of the app.
- Fixed **Clear all** in the Notifications tab.

## 1.0.0 â€” 2026-12-18

First public release.

- Dynamic Island with Live Activities: now playing, charging, low battery and notifications.
- Mini player with seek, Â±10 s, previous/next and volume. Video plays in the island in sync with VLC, even while VLC is minimised (LibVLC).
- Notification banners in the island with Windows' full feature set: attribution, images, progress, reply boxes, choice lists, buttons and context-menu items. Clicking a banner activates the app the same way Windows does.
- Notifications tab listing all Windows notifications, with open, clear and clear all.
- Island stays on top over full-screen apps and can shrink into a small bar.
- Auto-hiding dock: pinning, drag-to-reorder, and a window picker with live previews when an app has several windows. It appears at the bottom edge or when you tap the Windows key.
- Control Centre: Wiâ€‘Fi with password entry, Bluetooth pairing, volume, per-app audio, brightness and battery.
- 12-hour clock everywhere.
- One-line installer and uninstaller. The build is self-contained, so no .NET is needed.
