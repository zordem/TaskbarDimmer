// The control logic: finds the taskbars, creates an overlay for each of them and keeps deciding
// how dark it should be.
//
// The flow in short:
//   1. DetectTaskbars() looks for all taskbars and puts an overlay on top of each.
//   2. A timer checks the mouse position. If the mouse is on a taskbar, that taskbar's target is
//      0 (bright), otherwise the configured strength. UpdateTargets() decides this. All
//      taskbars are bright as well while they are used without the mouse: Windows key, Start
//      menu, a flyout (see IsShellInUse).
//   3. The fade timer moves the actual opacity smoothly towards the target.
//   4. CheckTaskbars() hides an overlay while a fullscreen window covers the taskbar, and
//      otherwise makes sure it sits directly above the taskbar.
//   5. One thing goes beyond dimming: if a browser video loses its fullscreen state only
//      because the desktop was clicked, CheckTaskbars() puts the taskbar back behind the video
//      (see IsVideoInBackground).
//
// To cost nothing in the background, as little as possible runs on speculation: Windows reports
// window switches and fullscreen changes by itself, and the timers slow down or stop when there
// is nothing to do.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace TaskbarDimmer
{
    sealed class Dimmer : ApplicationContext
    {
        const int FadeTickMs = 15;      // step interval of the fade
        const int CheckMs = 500;        // check covering and window order while nothing is going on
        const int WatchTickMs = 30;     // ... and this often right after a window switch
        const int WatchMs = 1200;       // how long that close watch lasts
        const int IdleAfterMs = 2000;   // once the mouse has been still this long, check it less often
        const int RescanMs = 2000;      // check whether taskbars have appeared or disappeared
        const int KeyboardMs = 8000;    // stay bright this long after the taskbar got the keyboard focus

        // The update check keeps out of the way while the computer starts, and afterwards
        // looks once an hour whether a day has passed since the last answer.
        const int UpdateDelayMs = 10 * 60 * 1000;
        const int UpdateTickMs = 60 * 60 * 1000;

        // The version of this program with three numbers, like the ones on GitHub ("1.2.0").
        static readonly Version ThisVersion =
            new Version(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));

        // The programs that show the Start menu, the search, the quick settings, the
        // notification centre and the widgets.
        static readonly string[] ShellPrograms =
        {
            "startmenuexperiencehost", "searchhost", "shellexperiencehost", "shellhost", "widgets", "widgetboard"
        };
        const string TaskViewClass = "XamlExplorerHostIslandWindow";

        readonly Settings settings;
        List<Overlay> overlays = new List<Overlay>();
        readonly MessageSink sink = new MessageSink();
        readonly Stopwatch clock = Stopwatch.StartNew();

        readonly Timer mouseTimer = new Timer();
        readonly Timer fadeTimer = new Timer();
        readonly Timer detectTimer = new Timer();   // delays a re-detection by a moment
        readonly Timer watchTimer = new Timer();
        long watchUntil;

        readonly Timer updateTimer = new Timer();
        readonly BackgroundWorker updateWorker = new BackgroundWorker();    // asks GitHub off the main thread

        // Notifications about other programs' windows. The delegate has to live in a field,
        // otherwise the runtime collects it while Windows is still calling it.
        readonly Native.WinEventProc winEventProc;
        readonly List<IntPtr> explorerHooks = new List<IntPtr>();
        IntPtr foregroundHook;
        uint explorerPid, taskbarThread;

        // See IsShellInUse.
        bool shellInUse;
        IntPtr activeWindow;
        long keyboardUntil;
        readonly Dictionary<uint, bool> shellProcesses = new Dictionary<uint, bool>();

        NotifyIcon tray;
        IntPtr trayIcon;

        POINT cursor;
        long lastMouseMove, lastCheck, lastFadeStep, lastRescan;

        public Dimmer(Settings settings)
        {
            this.settings = settings;
            winEventProc = OnWinEvent;
            sink.TaskbarsMayHaveChanged += DetectSoon;
            sink.QuitRequested += ExitThread;

            Native.GetCursorPos(out cursor);
            foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);

            detectTimer.Interval = 300;
            detectTimer.Tick += delegate { detectTimer.Stop(); DetectTaskbars(); };
            fadeTimer.Interval = FadeTickMs;
            fadeTimer.Tick += OnFadeTimer;
            watchTimer.Interval = WatchTickMs;
            watchTimer.Tick += delegate
            {
                CheckTaskbars();
                if (clock.ElapsedMilliseconds > watchUntil) watchTimer.Stop();
            };
            mouseTimer.Interval = settings.PollMs;
            mouseTimer.Tick += OnMouseTimer;

            updateTimer.Interval = UpdateDelayMs;
            updateTimer.Tick += delegate
            {
                updateTimer.Interval = UpdateTickMs;
                CheckForUpdate();
            };
            updateWorker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = Releases.Latest(); };
            updateWorker.RunWorkerCompleted += OnUpdateAnswer;

            if (settings.Tray) CreateTrayIcon();
            DetectTaskbars();
            mouseTimer.Start();
            if (settings.Tray) updateTimer.Start();     // the menu is the only place the result shows
        }

        // ---- Finding the taskbars ----

        // Re-detect in 300 ms. Windows often reports a change several times in a row and before
        // the windows have settled; this way the search runs once and at the right moment.
        void DetectSoon()
        {
            detectTimer.Stop();
            detectTimer.Start();
        }

        Overlay OverlayFor(IntPtr taskbar)
        {
            foreach (Overlay o in overlays)
                if (o.Taskbar == taskbar) return o;
            return null;
        }

        void DetectTaskbars()
        {
            lastRescan = clock.ElapsedMilliseconds;
            List<IntPtr> taskbars = Native.FindTaskbars();
            if (Log.Enabled)
            {
                StringBuilder line = new StringBuilder("detected " + taskbars.Count + " taskbar(s):");
                foreach (IntPtr hwnd in taskbars) line.Append(" " + hwnd + " (band " + Native.BandOf(hwnd) + ")");
                Log.Write(line.ToString());
            }

            // Keep the overlays of known taskbars, so nothing flickers on a re-detection.
            List<Overlay> current = new List<Overlay>();
            foreach (IntPtr hwnd in taskbars)
            {
                Overlay o = OverlayFor(hwnd);
                if (o == null)
                {
                    o = new Overlay(hwnd);
                    IntPtr taskbar = hwnd;
                    o.FullscreenChanged += delegate(bool started)
                    {
                        WatchClosely("shell reports fullscreen " + (started ? "started" : "ended") + " (taskbar " + taskbar + ")");
                    };
                }
                current.Add(o);
            }
            foreach (Overlay o in overlays)
                if (!current.Contains(o)) o.Dispose();
            overlays = current;

            // The taskbars belong to Explorer. If it was restarted, it has a new process ID and
            // the notifications have to be registered again.
            uint pid = 0;
            taskbarThread = taskbars.Count > 0 ? Native.GetWindowThreadProcessId(taskbars[0], out pid) : 0;
            if (pid != explorerPid)
            {
                explorerPid = pid;
                HookExplorer();
            }

            foreach (Overlay o in overlays) UpdateGeometry(o);
            CheckTaskbars();
            UpdateTargets();
        }

        // Subscribes to Explorer's window events: created, destroyed, moved.
        // Deliberately for that one process only. System-wide, every mouse movement would arrive
        // here as a "moved" event, among other things.
        void HookExplorer()
        {
            foreach (IntPtr hook in explorerHooks) Native.UnhookWinEvent(hook);
            explorerHooks.Clear();
            if (explorerPid == 0) return;

            uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
            explorerHooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_DESTROY,
                IntPtr.Zero, winEventProc, explorerPid, 0, flags));
            explorerHooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE,
                IntPtr.Zero, winEventProc, explorerPid, 0, flags));
        }

        void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            try
            {
                if (ev == Native.EVENT_SYSTEM_FOREGROUND)
                {
                    WatchClosely(Log.Enabled ? "foreground window changed to " + Describe(hwnd) : "");
                    CheckShellUse();
                    return;
                }

                // Only events about the window itself, not about buttons etc. inside it.
                if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;

                if (ev == Native.EVENT_OBJECT_LOCATIONCHANGE)
                {
                    Overlay o = OverlayFor(hwnd);
                    if (o != null) { UpdateGeometry(o); UpdateTargets(); }
                }
                else if (ev == Native.EVENT_OBJECT_DESTROY)
                {
                    if (OverlayFor(hwnd) != null) DetectSoon();
                }
                else if (ev == Native.EVENT_OBJECT_CREATE)
                {
                    if (Native.IsTaskbar(hwnd)) DetectSoon();
                }
            }
            catch (Exception) { }   // an exception must not escape into the caller (Windows)
        }

        // For the log: window class and program a window belongs to, e.g. "Chrome_WidgetWin_1 (chrome)".
        static string Describe(IntPtr hwnd)
        {
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            return Native.ClassOf(hwnd) + " (" + Native.ProgramOf(pid) + ")";
        }

        // ---- Position of the taskbar ----

        // Works out where the taskbar is and which screen edge it is docked to, and aligns the
        // overlay accordingly.
        void UpdateGeometry(Overlay o)
        {
            RECT bar;
            MONITORINFO monitor = new MONITORINFO();
            monitor.cbSize = Marshal.SizeOf(typeof(MONITORINFO));

            if (!Native.IsWindowVisible(o.Taskbar) || !Native.GetWindowRect(o.Taskbar, out bar) ||
                !Native.GetMonitorInfo(Native.MonitorFromWindow(o.Taskbar, Native.MONITOR_DEFAULTTONEAREST), ref monitor))
            {
                o.SetUnusable();
                return;
            }

            // A horizontal taskbar is as wide as the monitor, a vertical one as tall.
            RECT screen = monitor.rcMonitor;
            Edge edge = Edge.Bottom;
            if (bar.Width == screen.Width) edge = bar.Top == screen.Top ? Edge.Top : Edge.Bottom;
            else if (bar.Height == screen.Height) edge = bar.Left == screen.Left ? Edge.Left : Edge.Right;

            o.SetLayout(bar, screen, edge, settings.Margin);
        }

        // ---- Fullscreen, Start menu and window order ----

        // A window switch is the moment a fullscreen application can appear or disappear. The
        // notification arrives before the windows have settled, though. So check at once and then
        // keep checking at short intervals for a good second.
        void WatchClosely(string reason)
        {
            Log.Write("trigger: " + reason);
            watchUntil = clock.ElapsedMilliseconds + WatchMs;
            if (!watchTimer.Enabled) watchTimer.Start();
            CheckTaskbars();
        }

        // Is another window (typically a fullscreen one) on top of the taskbar?
        // The check looks at which window is topmost at each of the four corners. If it is not
        // the taskbar at any corner, the taskbar counts as covered.
        static bool IsCovered(Overlay o)
        {
            RECT r = o.TaskbarRect;
            return !(IsTaskbarAt(o.Taskbar, r.Left + 1, r.Top + 1) || IsTaskbarAt(o.Taskbar, r.Right - 1, r.Top + 1) ||
                     IsTaskbarAt(o.Taskbar, r.Left + 1, r.Bottom - 1) || IsTaskbarAt(o.Taskbar, r.Right - 1, r.Bottom - 1));
        }

        static bool IsTaskbarAt(IntPtr taskbar, int x, int y)
        {
            IntPtr hwnd = Native.WindowFromPoint(new POINT(x, y));
            return hwnd == taskbar || Native.IsChild(taskbar, hwnd);
        }

        // Chromium browsers (Chrome, Edge, Brave ...) make a fullscreen window one pixel row
        // shorter as soon as another window on the same monitor becomes active, so that Windows
        // shows the taskbar again. To them the desktop counts as "on the same monitor", even
        // when the click went to the desktop of another monitor. The result: the taskbar lies
        // across a video that is still playing.
        //
        // This recognises that situation: the window seen in the middle of the monitor fills it
        // except for the bottom pixel row, and the active window is the desktop or is on
        // another monitor.
        static bool IsVideoInBackground(Overlay o)
        {
            RECT m = o.Monitor;
            POINT middle = new POINT((m.Left + m.Right) / 2, (m.Top + m.Bottom) / 2);
            IntPtr seen = Native.GetAncestor(Native.WindowFromPoint(middle), Native.GA_ROOT);
            if (!FillsMonitor(seen, m, 1)) return false;

            IntPtr active = Native.GetForegroundWindow();
            if (active == IntPtr.Zero) return o.Lowered;    // between two windows: leave things as they are
            if (Native.IsDesktop(active)) return true;
            return Native.MonitorFromWindow(active, Native.MONITOR_DEFAULTTONEAREST) !=
                   Native.MonitorFromWindow(o.Taskbar, Native.MONITOR_DEFAULTTONEAREST);
        }

        // Does the window fill the monitor, apart from the given number of pixel rows at the bottom?
        static bool FillsMonitor(IntPtr window, RECT monitor, int missingRows)
        {
            RECT r;
            return window != IntPtr.Zero && Native.GetWindowRect(window, out r) &&
                   r.Left == monitor.Left && r.Top == monitor.Top &&
                   r.Right == monitor.Right && r.Bottom == monitor.Bottom - missingRows;
        }

        // Moves the taskbar to the back (HWND_BOTTOM) or to the front again (HWND_TOPMOST).
        static void MoveTaskbar(Overlay o, IntPtr where)
        {
            Native.SetWindowPos(o.Taskbar, where, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        void CheckTaskbars()
        {
            bool changed = false;
            foreach (Overlay o in overlays)
            {
                if (!Native.IsWindow(o.Taskbar))
                {
                    // This runs more often than every 300 ms; restarting the timer would starve it.
                    if (!detectTimer.Enabled) DetectSoon();
                    return;
                }
                if (!o.Usable) continue;

                // Since Windows 11 26H2, Windows lifts the main taskbar into a higher band while
                // the Start menu is open. No ordinary window can be above it there. The overlay
                // is hidden for that time; otherwise only its gradient margin would be left.
                int band = Native.BandOf(o.Taskbar);
                bool raised = band != 0 && o.Band != 0 && band != o.Band;
                if (raised != o.Raised)
                {
                    o.Raised = raised;
                    changed = true;
                    Log.Write((raised ? "raised (band " + band + "): " : "back in the normal band: ") + "taskbar " + o.Taskbar);
                }
                if (raised) continue;

                bool behindVideo = settings.BehindVideo && IsVideoInBackground(o);
                if (behindVideo && (!o.Lowered || Native.IsTopMost(o.Taskbar)))
                {
                    // Do what Windows does for a fullscreen application: taskbar to the back.
                    MoveTaskbar(o, Native.HWND_BOTTOM);
                    o.Lowered = true;
                    Log.Write("put behind a browser video: taskbar " + o.Taskbar);
                }
                else if (!behindVideo && o.Lowered)
                {
                    // Bring it back, unless the video itself is active again: then it fills the
                    // monitor once more and Windows keeps the taskbar behind it by itself.
                    o.Lowered = false;
                    IntPtr active = Native.GetForegroundWindow();
                    if (!FillsMonitor(active, o.Monitor, 0) && !FillsMonitor(active, o.Monitor, 1))
                    {
                        MoveTaskbar(o, Native.HWND_TOPMOST);
                        Log.Write("brought back to the front: taskbar " + o.Taskbar);
                    }
                }

                bool covered = behindVideo || IsCovered(o);
                if (covered != o.Covered)
                {
                    o.Covered = covered;
                    changed = true;
                    Log.Write((covered ? "covered: " : "uncovered: ") + "taskbar " + o.Taskbar);
                }
                o.KeepAboveTaskbar();
            }
            if (changed) UpdateTargets();
        }

        // ---- Use of the taskbar without the mouse on it ----

        // The taskbar is also in use
        //   - while a Windows key is held,
        //   - while the Start menu or a flyout is open or the mouse is on one,
        //   - for a few seconds after the keyboard focus went to the taskbar (Win+T, Win+B).
        bool IsShellInUse()
        {
            if (Native.IsKeyDown(Native.VK_LWIN) || Native.IsKeyDown(Native.VK_RWIN)) return true;

            IntPtr active = Native.GetForegroundWindow();
            if (active != activeWindow)
            {
                activeWindow = active;
                // A taskbar that becomes the active window while the mouse is elsewhere was
                // reached with the keyboard. With the mouse, being on it is what counts.
                bool byKeyboard = OverlayFor(active) != null && !IsMouseOnTaskbar();
                keyboardUntil = byKeyboard ? clock.ElapsedMilliseconds + KeyboardMs : 0;
            }
            if (clock.ElapsedMilliseconds < keyboardUntil) return true;

            IntPtr underMouse = Native.GetAncestor(Native.WindowFromPoint(cursor), Native.GA_ROOT);
            return IsFlyout(active) || IsFlyout(underMouse);
        }

        // Does the window belong to the taskbar without being one: Start menu, search, quick
        // settings, notification centre, widgets, hidden icons, thumbnails, jump lists?
        bool IsFlyout(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || OverlayFor(hwnd) != null) return false;

            uint pid;
            uint thread = Native.GetWindowThreadProcessId(hwnd, out pid);

            // Explorer also shows the desktop and the folder windows. Only what it shows from
            // the thread of the taskbar belongs to the taskbar. The exception is the flyout of
            // the Task View button. The Alt+Tab switcher is the same kind of window, but it is
            // the active window while it shows, and it has nothing to do with the taskbar.
            if (pid == explorerPid)
                return thread == taskbarThread || (hwnd != activeWindow && Native.ClassOf(hwnd) == TaskViewClass);

            bool isShellProgram;
            if (!shellProcesses.TryGetValue(pid, out isShellProgram))
            {
                string program = Native.ProgramOf(pid).ToLowerInvariant();
                isShellProgram = Array.IndexOf(ShellPrograms, program) >= 0;
                shellProcesses[pid] = isShellProgram;
            }
            return isShellProgram;
        }

        bool IsMouseOnTaskbar()
        {
            foreach (Overlay o in overlays)
            {
                RECT bar = o.TaskbarRect;
                if (o.Usable && bar.Contains(cursor)) return true;
            }
            return false;
        }

        void CheckShellUse()
        {
            bool inUse = IsShellInUse();
            if (inUse == shellInUse) return;

            shellInUse = inUse;
            Log.Write(inUse ? "in use without the mouse (Windows key, Start menu or a flyout)" : "no longer in use without the mouse");
            UpdateTargets();
        }

        // ---- Mouse and fading ----

        void OnMouseTimer(object sender, EventArgs e)
        {
            long now = clock.ElapsedMilliseconds;

            POINT position;
            if (Native.GetCursorPos(out position) && (position.X != cursor.X || position.Y != cursor.Y))
            {
                cursor = position;
                lastMouseMove = now;
                UpdateTargets();
            }
            CheckShellUse();

            // Normally check every CheckMs. While something is going on (taskbar covered or
            // raised, overlay out of place), check on every tick.
            bool check = now - lastCheck >= CheckMs;
            for (int i = 0; !check && i < overlays.Count; i++)
            {
                Overlay o = overlays[i];
                check = o.Usable && (o.Covered || o.Raised || o.OutOfPlace);
            }
            if (check)
            {
                lastCheck = now;
                CheckTaskbars();
            }

            // Safety net: if a notification from Windows ever fails to arrive, this is where it
            // gets noticed that a taskbar has appeared, disappeared or moved.
            if (now - lastRescan >= RescanMs)
            {
                lastRescan = now;
                shellProcesses.Clear();     // process IDs get reused, so do not remember them for long
                List<IntPtr> taskbars = Native.FindTaskbars();
                bool same = taskbars.Count == overlays.Count;
                for (int i = 0; same && i < taskbars.Count; i++) same = OverlayFor(taskbars[i]) != null;
                if (!same)
                {
                    Log.Write("rescan: the set of taskbars has changed");
                    DetectTaskbars();
                }
                else
                {
                    foreach (Overlay o in overlays) UpdateGeometry(o);
                    UpdateTargets();
                }
            }

            // While the mouse is still, a quarter of the polling rate is enough.
            int interval = now - lastMouseMove > IdleAfterMs ? settings.PollMs * 4 : settings.PollMs;
            if (mouseTimer.Interval != interval) mouseTimer.Interval = interval;
        }

        // Decides for every overlay how dark it should become and starts the fade if needed.
        void UpdateTargets()
        {
            bool fadeNeeded = false;
            foreach (Overlay o in overlays)
            {
                if (!o.Usable || o.Covered || o.Raised)
                {
                    // Gone at once, without fading. After fullscreen the dimming is also back at
                    // once (Snap); after the Start menu it fades in smoothly.
                    o.Target = 0;
                    o.Current = 0;
                    o.Snap = o.Usable && !o.Raised;
                    o.SetAlpha(0);
                    continue;
                }

                RECT bar = o.TaskbarRect;
                bool mouseOnTaskbar = bar.Contains(cursor);
                o.Target = settings.Enabled && !mouseOnTaskbar && !shellInUse ? settings.MaxAlpha : 0;

                if (o.Snap)
                {
                    o.Snap = false;
                    o.Current = o.Target;
                    o.SetAlpha(o.Target);
                    continue;
                }
                if (o.Current != o.Target) fadeNeeded = true;
            }
            if (fadeNeeded && !fadeTimer.Enabled)
            {
                lastFadeStep = clock.ElapsedMilliseconds;
                fadeTimer.Start();
            }
        }

        // Runs only during a fade and stops again afterwards.
        void OnFadeTimer(object sender, EventArgs e)
        {
            // The step size follows the time that has actually passed, so the fade still takes
            // FadeMs even if the timer fires late.
            long now = clock.ElapsedMilliseconds;
            double step = settings.FadeMs <= 0
                ? 255
                : (now - lastFadeStep) * Math.Max(settings.MaxAlpha, 32) / (double)settings.FadeMs;
            lastFadeStep = now;

            bool stillFading = false;
            foreach (Overlay o in overlays)
            {
                if (o.Current < o.Target) o.Current = Math.Min(o.Target, o.Current + step);
                else if (o.Current > o.Target) o.Current = Math.Max(o.Target, o.Current - step);
                o.SetAlpha((int)Math.Round(o.Current));
                if (o.Current != o.Target) stillFading = true;
            }
            if (!stillFading) fadeTimer.Stop();
        }

        // ---- Is there a newer version? ----

        // Asks GitHub, unless it has already answered within the last day. The time of the last
        // answer is stored, so restarting the program or the computer does not ask again.
        void CheckForUpdate()
        {
            if (!settings.UpdateCheck || updateWorker.IsBusy) return;

            TimeSpan sinceLastAnswer = (DateTime.UtcNow - settings.LastUpdateCheck).Duration();
            if (sinceLastAnswer < TimeSpan.FromDays(1)) return;

            updateWorker.RunWorkerAsync();
        }

        // Back on the main thread with the answer.
        void OnUpdateAnswer(object sender, RunWorkerCompletedEventArgs e)
        {
            Version latest = e.Result as Version;
            Log.Write("update check: " + (latest == null ? "no answer" : "the newest release is " + latest));
            if (latest == null) return;     // no network or the like: the next tick tries again

            settings.LastUpdateCheck = DateTime.UtcNow;
            settings.LatestVersion = latest.ToString();
            settings.SaveUpdateResult();
        }

        // The newest version GitHub has reported, if it is newer than this program. Otherwise null.
        Version NewerVersion()
        {
            Version latest;
            bool known = Version.TryParse(settings.LatestVersion, out latest);
            return known && latest > ThisVersion ? latest : null;
        }

        // ---- Icon in the notification area ----

        void CreateTrayIcon()
        {
            // The icon is drawn rather than loaded, so the EXE needs no resource file: a small
            // screen with a dark bar along the bottom.
            using (Bitmap image = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(image))
                {
                    g.Clear(Color.Transparent);
                    g.FillRectangle(Brushes.LightSteelBlue, 3, 5, 26, 16);
                    g.FillRectangle(Brushes.Black, 3, 21, 26, 6);
                    g.DrawRectangle(Pens.DimGray, 3, 5, 25, 21);
                }
                trayIcon = image.GetHicon();
            }

            ContextMenuStrip menu = new ContextMenuStrip();

            // First line: name and version, for information only.
            ToolStripMenuItem about = new ToolStripMenuItem("TaskbarDimmer " + ThisVersion);
            about.Enabled = false;
            menu.Items.Add(about);

            // Second line, only there once a newer version has been found: a click opens the
            // page it can be downloaded from.
            ToolStripMenuItem update = new ToolStripMenuItem();
            update.Click += delegate
            {
                try { Process.Start(Releases.Page); }
                catch (Exception) { }
            };
            menu.Items.Add(update);
            menu.Opening += delegate
            {
                Version newer = NewerVersion();
                update.Visible = newer != null;
                if (newer != null) update.Text = "Version " + newer + " is available";
            };
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem enabled = new ToolStripMenuItem("Dim taskbar");
            enabled.Checked = settings.Enabled;
            enabled.Click += delegate
            {
                settings.Enabled = !settings.Enabled;
                enabled.Checked = settings.Enabled;
                settings.Save("Enabled", settings.Enabled);
                UpdateTargets();
            };
            menu.Items.Add(enabled);

            ToolStripMenuItem strength = new ToolStripMenuItem("Strength");
            foreach (int percent in new int[] { 25, 50, 75, 90 })
            {
                int alpha = percent == 50 ? 128 : (int)Math.Round(percent * 255 / 100.0);
                ToolStripMenuItem item = new ToolStripMenuItem(percent + " %" + (percent == 50 ? " (default)" : ""));
                item.Tag = alpha;
                item.Click += delegate
                {
                    settings.MaxAlpha = alpha;
                    settings.Save("Alpha", alpha);
                    UpdateTargets();
                };
                strength.DropDownItems.Add(item);
            }
            strength.DropDownOpening += delegate
            {
                foreach (ToolStripMenuItem item in strength.DropDownItems)
                    item.Checked = (int)item.Tag == settings.MaxAlpha;
            };
            menu.Items.Add(strength);

            // See IsVideoInBackground. Switched off, the taskbar is left where Windows puts it.
            ToolStripMenuItem behindVideo = new ToolStripMenuItem("Keep taskbar behind browser video");
            behindVideo.Checked = settings.BehindVideo;
            behindVideo.Click += delegate
            {
                settings.BehindVideo = !settings.BehindVideo;
                behindVideo.Checked = settings.BehindVideo;
                settings.Save("BehindVideo", settings.BehindVideo);
                CheckTaskbars();
            };
            menu.Items.Add(behindVideo);

            ToolStripMenuItem updateCheck = new ToolStripMenuItem("Check for updates once a day");
            updateCheck.Checked = settings.UpdateCheck;
            updateCheck.Click += delegate
            {
                settings.UpdateCheck = !settings.UpdateCheck;
                updateCheck.Checked = settings.UpdateCheck;
                settings.Save("UpdateCheck", settings.UpdateCheck);
            };
            menu.Items.Add(updateCheck);

            ToolStripMenuItem autostart = new ToolStripMenuItem("Start with Windows");
            autostart.Click += delegate { Settings.Autostart = !Settings.Autostart; };
            menu.Opening += delegate { autostart.Checked = Settings.Autostart; };
            menu.Items.Add(autostart);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitThread(); });

            tray = new NotifyIcon();
            tray.Icon = Icon.FromHandle(trayIcon);
            tray.Text = "TaskbarDimmer";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
        }

        // ---- Shutting down ----

        protected override void ExitThreadCore()
        {
            mouseTimer.Stop();
            fadeTimer.Stop();
            detectTimer.Stop();
            watchTimer.Stop();
            updateTimer.Stop();
            if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook);
            foreach (IntPtr hook in explorerHooks) Native.UnhookWinEvent(hook);
            foreach (Overlay o in overlays)
            {
                // Do not leave a taskbar behind that this program has moved to the back.
                if (o.Lowered && Native.IsWindow(o.Taskbar)) MoveTaskbar(o, Native.HWND_TOPMOST);
                o.Dispose();
            }
            overlays.Clear();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (trayIcon != IntPtr.Zero) Native.DestroyIcon(trayIcon);
            sink.DestroyHandle();
            base.ExitThreadCore();
        }
    }

    // Invisible window that receives broadcasts from Windows (Explorer restarted, monitor plugged
    // in or removed, settings changed) and through which "--quit" closes the running instance.
    sealed class MessageSink : NativeWindow
    {
        public const string Title = "TaskbarDimmer.MessageSink";

        public event Action TaskbarsMayHaveChanged;
        public event Action QuitRequested;

        // Explorer sends this message to all windows as soon as it has (re)created its taskbar.
        readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

        public MessageSink()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = Title;
            cp.Style = Native.WS_POPUP;
            cp.ExStyle = Native.WS_EX_TOOLWINDOW;
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLOSE)
            {
                if (QuitRequested != null) QuitRequested();
                return;
            }
            if (m.Msg == taskbarCreated || m.Msg == Native.WM_DISPLAYCHANGE ||
                m.Msg == Native.WM_SETTINGCHANGE || m.Msg == Native.WM_DPICHANGED)
            {
                if (TaskbarsMayHaveChanged != null) TaskbarsMayHaveChanged();
            }
            base.WndProc(ref m);
        }
    }
}
