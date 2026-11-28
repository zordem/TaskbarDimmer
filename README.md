# TaskbarDimmer

Dims the Windows taskbar and brightens it again as soon as the mouse is on it.
Handy on OLED monitors, for example, where a permanently bright taskbar is a nuisance.

The program is a standalone re-implementation of the **"Adjust Taskbar Brightness"** feature of
Samsung Easy Setting Box. It needs neither Easy Setting Box nor a Samsung monitor.

## Download and run

1. Download `TaskbarDimmer.exe` from the [releases page](https://github.com/zordem/TaskbarDimmer/releases/latest).
2. Run it. There is no installer; the file can live in any folder.

Requires Windows 10 or 11. The .NET Framework 4.x it needs is already part of Windows.

The EXE is not signed, so Windows SmartScreen asks on first start
("More info" → "Run anyway").

If Easy Setting Box is running, turn off "Adjust Taskbar Brightness" there, otherwise the taskbar
is dimmed twice.

## Usage

An icon appears in the notification area (next to the clock). Right-click it for:

- **Dim taskbar** – on/off
- **Strength** – 25, 50, 75 or 90 %
- **Keep taskbar behind browser video** – on/off, see [below](#browser-video-and-a-click-on-the-desktop)
- **Start with Windows**
- **Exit**

The first line of the menu shows the version. These choices are remembered under `HKEY_CURRENT_USER\Software\TaskbarDimmer`.

### Command-line options

```
TaskbarDimmer.exe [--alpha N] [--fade MS] [--margin PX] [--poll MS] [--no-tray] [--log FILE]
TaskbarDimmer.exe --quit
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--alpha` | 128 | Dimming strength, 0–255 (128 = 50 %) |
| `--fade` | 500 | Duration of the fade in milliseconds |
| `--margin` | 30 | Width of the gradient the dimming fades out with towards the screen centre (pixels) |
| `--poll` | 50 | Time between two checks of the mouse position in milliseconds |
| `--no-tray` | – | No icon in the notification area |
| `--no-video-fix` | – | Leave the taskbar alone when a browser video loses fullscreen (see below) |
| `--log FILE` | – | Write events with timestamps to a file (for troubleshooting) |
| `--quit` | – | Close the running program |

## How it works

A black, semi-transparent window lies on top of every taskbar. Mouse clicks pass through that
window, so the taskbar can be used as usual.

- While the mouse is on the taskbar the window is faded out, otherwise it is faded in.
- When a fullscreen application (game, video) covers the taskbar, the window disappears at once
  and is back at once afterwards.
- Multiple monitors, a taskbar on another screen edge and different display scaling per monitor
  are taken into account.

The source code is in [`src/`](src); the top of [`Program.cs`](src/Program.cs) says what lives
in which file.

### Browser video and a click on the desktop

Chromium browsers (Chrome, Edge, Brave ...) give up fullscreen in the background: when another
window on the same monitor becomes active, they make their window one pixel row shorter, and
Windows puts the taskbar across the video. A click on the desktop triggers this too, even on
another monitor, because the desktop is a single window spanning all monitors.

TaskbarDimmer recognises that case and puts the taskbar back behind the video, the way Windows
does it for a fullscreen application. As soon as a window on the video's monitor becomes active
or TaskbarDimmer exits, the taskbar is back in front. One pixel row of the taskbar stays visible
at the bottom edge, because the browser window really is that much shorter.

This can be switched off: untick "Keep taskbar behind browser video" in the menu of the icon, or
start the program with `--no-video-fix`. TaskbarDimmer then only dims and never moves the
taskbar.

### Limitation on Windows 11 26H2

While the Start menu is open, Windows puts the main taskbar into a higher window layer. An
ordinary program cannot place a window above it there. During that time the main taskbar is
therefore not dimmed; once the Start menu closes, it is dimmed again with a smooth fade.

## Building it yourself

```
build.cmd
```

The script uses the C# compiler that ships with Windows (.NET Framework 4.x). Nothing has to be
installed. That is why the source code sticks to C# 5.

## Differences from the original

The behaviour follows the original: same strength (50 %), same fade duration (500 ms), same
gradient margin (30 px). Under the hood TaskbarDimmer is more economical:

| | Easy Setting Box | TaskbarDimmer |
| --- | --- | --- |
| Mouse polling | 40×/s, all the time | 20×/s, 5×/s after 2 s without movement |
| Detecting fullscreen | polled 40×/s | Windows reports the change; additionally polled 2×/s |
| Fading | image redrawn on every step | image drawn once, then only the opacity changes |
| Not dimmed | window stays around, invisible | window is hidden |
| Window events | system-wide, all of them | from Explorer only, just the ones needed |
| Window order | overlay at the very top | overlay directly above the taskbar; thumbnails and menus stay bright |
| Finding taskbars | on window events only | additionally rechecked every 2 s |
| Display scaling | one scale for all monitors | per monitor |
| Size | part of Easy Setting Box | a single 30 KB EXE |

An auto-hidden taskbar has not been tested.

## License

[GNU General Public License v3.0](LICENSE).

TaskbarDimmer is a private project and is not affiliated with Samsung.
"Samsung" and "Easy Setting Box" are trademarks of their respective owners.
