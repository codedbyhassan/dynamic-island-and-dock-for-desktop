# Contributing

Thanks for helping out!

## Set up

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Clone the repo and run `dotnet build src\Island.csproj`, or `.\build.ps1` for a self-contained copy.
3. Install VLC 3.x (64-bit) if you work on the video parts.

**If the Windows taskbar disappears while you're testing,** run `Island.exe --restore-taskbar`.

## Diagnostic switches

| Switch | What it does |
|---|---|
| `--restore-taskbar` | Shows the Windows taskbar again and exits |
| `--toast-test` | Shows a sample notification banner in the island |
| `--expand-test [notes]` | Starts with the island expanded (on the Notifications tab with `notes`) |
| `--show-panel` | Opens the Control Centre at start |
| `--notif-test` | Writes notification-listener status to `notif-test.txt` |
| `--notifdb-test` | Dumps the notification database schema and recent payloads to `notifdb-test.txt` |
| `--media-test <file>` | Media diagnostics |

## Style

- The UI is code-only WPF, with no XAML; shared styling lives in `UI.cs`.
- Keep animations at 60 fps, and avoid work on the UI thread in timers.
- Never change system state without a way back. Anything the app changes must be undone on quit or by `uninstall.ps1`: taskbar, notification banners, VLC settings.

## Pull requests

- Keep each PR focused on one change.
- Describe how you tested it, ideally with a screenshot or GIF for UI changes.
- Make sure `dotnet build -c Release` passes with no new warnings.
