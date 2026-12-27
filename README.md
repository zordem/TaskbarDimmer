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
("More info" → "Run anyway"). How to make sure the file is the real one is described under
[Checking the download](#checking-the-download).

Whoever can write to the folder the EXE is in can replace it. If other people use the computer
too, put it where only you or only administrators can write, for example
`%LOCALAPPDATA%\Programs\TaskbarDimmer` or `C:\Program Files\TaskbarDimmer`. After moving the
file, tick "Start with Windows" again (see below).

If Easy Setting Box is running, turn off "Adjust Taskbar Brightness" there, otherwise the taskbar
is dimmed twice.

## Usage

An icon appears in the notification area (next to the clock). Right-click it for:

- **Dim taskbar** – on/off
- **Strength** – 25, 50, 75 or 90 %
- **Keep taskbar behind browser video** – on/off, see [below](#browser-video-and-a-click-on-the-desktop)
- **Check for updates once a day** – on/off, see [below](#update-check)
- **Start with Windows**
- **Exit**

The first line of the menu shows the version, and below it a line appears once a newer version
has been released; a click on that line opens the download page. These choices are remembered
under `HKEY_CURRENT_USER\Software\TaskbarDimmer`.

"Start with Windows" copies nothing: it notes the place of the EXE in the list of programs
Windows starts after sign-in (the one Task Manager shows under "Startup apps"). The menu item is
ticked only while that really works, that is, while the entry points to this EXE and is not
switched off in Task Manager. If the EXE has been moved, the item is no longer ticked; ticking it
again writes the new place.

### Command-line options

```
TaskbarDimmer.exe [--alpha N] [--fade MS] [--margin PX] [--poll MS] [--no-tray]
                  [--no-video-fix] [--no-update-check] [--log FILE]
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
| `--no-update-check` | – | Never ask GitHub whether there is a newer version (see below) |
| `--log FILE` | – | Write events with timestamps to a file (for troubleshooting) |
| `--quit` | – | Close the running program |

Options apply to the run they are given for and are not stored. Only what is changed in the menu
is.

The log is meant for troubleshooting. Every run adds to the file and nothing ever shortens it,
so start without `--log` again and delete the file once you are done.

## How it works

A black, semi-transparent window lies on top of every taskbar. Mouse clicks pass through that
window, so the taskbar can be used as usual.

- While the mouse is on the taskbar the window is faded out, otherwise it is faded in.
- All taskbars are also bright while they are used without the mouse being on them: while a
  Windows key is held, while the Start menu, the search, the quick settings, the notification
  centre, the widgets or the hidden icons are open, while the mouse is on a thumbnail or a jump
  list, and for 8 seconds after the keyboard focus went to the taskbar (Win+T, Win+B).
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

### Update check

Once a day TaskbarDimmer asks GitHub which version is the newest: it requests the address of
the [latest release](https://github.com/zordem/TaskbarDimmer/releases/latest) and reads where
it redirects to. Nothing is downloaded or installed, and nothing is sent apart from that
request, which is encrypted (HTTPS with TLS 1.2). The first request is made ten minutes after the program has started, so it does not
get in the way while the computer starts. The time of the last answer is stored, so a restart
does not ask again.

This can be switched off: untick "Check for updates once a day" in the menu of the icon, or
start the program with `--no-update-check`. Without the icon (`--no-tray`) there is no check
either.

### Windows 11 26H2

While the Start menu or Task View is open, Windows puts the taskbar into a higher window layer.
An ordinary program cannot place a window above it there, so the dimming window is hidden for
that time. With the Start menu this makes no difference, because the taskbar is bright then
anyway. In Task View it means that the taskbar is not dimmed.

## Checking the download

Releases newer than 1.2.0 are not built on the author's computer but by GitHub, with the
[workflow](.github/workflows/release.yml) in this repository. GitHub signs a statement
(attestation) saying which source the EXE was built from, and a published release can no longer
be changed. Both can be checked with the [GitHub CLI](https://cli.github.com); use the tag of
the release you downloaded:

```
gh attestation verify TaskbarDimmer.exe -R zordem/TaskbarDimmer
gh release verify-asset v1.2.1 TaskbarDimmer.exe -R zordem/TaskbarDimmer
```

The first command confirms that the file was built by this repository from the published
source, the second that it is exactly the file attached to that release.

Without the CLI, compare the SHA-256 value shown next to the file on the release page with the
output of `Get-FileHash TaskbarDimmer.exe` in PowerShell.

## Building it yourself

```
build.cmd
```

The script uses the C# compiler that ships with Windows (.NET Framework 4.x). Nothing has to be
installed. That is why the source code sticks to C# 5.

`test.cmd` builds and runs the tests in [`test/`](test). They check what is written to the
registry under a name of their own (`TaskbarDimmerTest`), so the real settings stay untouched,
and they ask GitHub once for the newest release.

## Differences from the original

The behaviour follows the original: same strength (50 %), same fade duration (500 ms), same
gradient margin (30 px). Under the hood TaskbarDimmer is more economical:

| | Easy Setting Box | TaskbarDimmer |
| --- | --- | --- |
| Bright while | the mouse is on the taskbar | also Windows key, Start menu, flyouts, keyboard focus |
| Mouse polling | 40×/s, all the time | 20×/s, 5×/s after 2 s without movement |
| Detecting fullscreen | polled 40×/s | Windows reports the change; additionally polled 2×/s |
| Fading | image redrawn on every step | image drawn once, then only the opacity changes |
| Not dimmed | window stays around, invisible | window is hidden |
| Window events | system-wide, all of them | from Explorer only, just the ones needed |
| Window order | overlay at the very top | overlay directly above the taskbar; thumbnails and menus stay bright |
| Finding taskbars | on window events only | additionally rechecked every 2 s |
| Display scaling | one scale for all monitors | per monitor |
| Size | part of Easy Setting Box | a single 40 KB EXE |

An auto-hidden taskbar has only been tested with a simulated taskbar window, not with the real one.

## License

[GNU General Public License v3.0](LICENSE).

TaskbarDimmer is a private project and is not affiliated with Samsung.
"Samsung" and "Easy Setting Box" are trademarks of their respective owners.
