// Settings (command line and registry) and the optional log.

using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TaskbarDimmer
{
    sealed class Settings
    {
        public int MaxAlpha = 128;      // dimming strength, 0 (none) to 255 (black)
        public int FadeMs = 500;        // duration of the fade
        public int Margin = 30;         // width of the gradient the dimming fades out with
        public int PollMs = 50;         // time between two checks of the mouse position
        public bool Enabled = true;
        public bool BehindVideo = true; // put the taskbar back behind a browser video in the background
        public bool UpdateCheck = true; // ask GitHub once a day whether there is a newer version
        public DateTime LastUpdateCheck;    // when GitHub last answered (UTC)
        public string LatestVersion;        // ... and what the newest version was, e.g. "1.2.0"
        public bool Tray = true;        // show an icon in the notification area
        public bool Quit;               // --quit: close the running instance
        public bool Help;               // --help or invalid arguments
        public string LogPath;

        // The tests (test.cmd) are built with TEST. They get a name of their own, so they cannot
        // touch the real settings or the real autostart entry.
#if TEST
        const string Name = "TaskbarDimmerTest";
#else
        const string Name = "TaskbarDimmer";
#endif

        // What the menu of the icon changes is stored here (HKEY_CURRENT_USER).
        const string KeyPath = @"Software\" + Name;

        // "Start with Windows" is an entry under Run. Task Manager can switch such an entry off
        // without removing it, and notes that under StartupApproved.
        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string RunName = Name;

        public const string Usage =
            "TaskbarDimmer [options]\n\n" +
            "  --alpha N    dimming strength 0-255 (default 128 = 50 %)\n" +
            "  --fade MS    duration of the fade in ms (default 500)\n" +
            "  --margin PX  gradient margin towards the screen centre in pixels (default 30)\n" +
            "  --poll MS    interval for checking the mouse position in ms (default 50)\n" +
            "  --no-tray    no icon in the notification area\n" +
            "  --no-video-fix  leave the taskbar alone when a browser video loses fullscreen\n" +
            "  --no-update-check  never ask GitHub whether there is a newer version\n" +
            "  --log FILE   write events (fullscreen detected etc.) to a file\n" +
            "  --quit       close the running instance";

        // Read the stored values first, then the command line: it takes precedence.
        public static Settings Load(string[] args)
        {
            Settings s = new Settings();
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (key != null)
                    {
                        // A value that is missing or not a number counts as not set. It must
                        // not take the values after it down with it.
                        s.MaxAlpha = key.GetValue("Alpha") as int? ?? s.MaxAlpha;
                        s.Enabled = (key.GetValue("Enabled") as int? ?? 1) != 0;
                        s.BehindVideo = (key.GetValue("BehindVideo") as int? ?? 1) != 0;
                        s.UpdateCheck = (key.GetValue("UpdateCheck") as int? ?? 1) != 0;
                        s.LatestVersion = key.GetValue("LatestVersion") as string;
                        DateTime.TryParse(key.GetValue("LastUpdateCheck") as string, CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out s.LastUpdateCheck);
                    }
                }
            }
            catch (Exception) { }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].ToLowerInvariant();
                bool hasValue = i + 1 < args.Length;

                if (arg == "--no-tray") s.Tray = false;
                else if (arg == "--no-video-fix") s.BehindVideo = false;
                else if (arg == "--no-update-check") s.UpdateCheck = false;
                else if (arg == "--quit") s.Quit = true;
                else if (arg == "--help" || arg == "-h" || arg == "/?") s.Help = true;
                else if (arg == "--log" && hasValue) s.LogPath = args[++i];
                else
                {
                    // All remaining options expect a number.
                    int value;
                    if (!hasValue || !int.TryParse(args[i + 1], out value)) { s.Help = true; continue; }
                    if (arg == "--alpha") s.MaxAlpha = value;
                    else if (arg == "--fade") s.FadeMs = value;
                    else if (arg == "--margin") s.Margin = value;
                    else if (arg == "--poll") s.PollMs = value;
                    else { s.Help = true; continue; }
                    i++;
                }
            }

            s.MaxAlpha = Clamp(s.MaxAlpha, 0, 255);
            s.FadeMs = Clamp(s.FadeMs, 0, 5000);
            s.Margin = Clamp(s.Margin, 0, 300);
            s.PollMs = Clamp(s.PollMs, 15, 1000);
            return s;
        }

        static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        // Stores the one value that was just changed in the menu, under the name Load() reads it
        // by. Only that one: what came from the command line is meant for this run and must
        // not end up in the registry along with it.
        public void Save(string name, int value)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                    key.SetValue(name, value, RegistryValueKind.DWord);
            }
            catch (Exception) { }
        }

        public void Save(string name, bool value)
        {
            Save(name, value ? 1 : 0);
        }

        // Stores the answer of the daily update check. Kept apart from Save(), because this
        // happens without the user having changed anything in the menu.
        public void SaveUpdateResult()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    key.SetValue("LastUpdateCheck", LastUpdateCheck.ToString("s", CultureInfo.InvariantCulture));
                    key.SetValue("LatestVersion", LatestVersion);
                }
            }
            catch (Exception) { }
        }

        // What the Run entry contains: the path of this EXE in quotes.
        static string RunCommand
        {
            get { return "\"" + Application.ExecutablePath + "\""; }
        }

        // "Start with Windows". True only if Windows really starts this EXE: the entry has to
        // point to it (not to a place it was moved away from), and it must not be switched off
        // in Task Manager. Setting it to true writes the entry anew and switches it on.
        public static bool Autostart
        {
            get
            {
                try
                {
                    using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunPath))
                    {
                        // Options somebody added after the path are fine.
                        string command = run == null ? null : run.GetValue(RunName) as string;
                        if (command == null || !command.StartsWith(RunCommand, StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                    using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedPath))
                    {
                        // No note means on. Otherwise the first byte tells: even is on, odd is off.
                        byte[] note = approved == null ? null : approved.GetValue(RunName) as byte[];
                        return note == null || note.Length == 0 || note[0] % 2 == 0;
                    }
                }
                catch (Exception) { return false; }
            }
            set
            {
                try
                {
                    using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunPath))
                    {
                        if (value) run.SetValue(RunName, RunCommand);
                        else run.DeleteValue(RunName, false);
                    }
                    using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedPath, true))
                    {
                        if (approved != null) approved.DeleteValue(RunName, false);
                    }
                }
                catch (Exception) { }
            }
        }
    }

    // Log for troubleshooting (--log FILE). Each line: date, time and the event. Without --log
    // nothing happens here.
    static class Log
    {
        static StreamWriter writer;

        public static bool Enabled { get { return writer != null; } }

        public static void Open(string path)
        {
            try
            {
                // Append, so an earlier run's events survive a restart.
                writer = new StreamWriter(path, true);
                writer.AutoFlush = true;
                Write("TaskbarDimmer started");
            }
            catch (Exception) { writer = null; }
        }

        public static void Write(string text)
        {
            if (writer == null) return;
            try { writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "\t" + text); }
            catch (Exception) { writer = null; }    // disk full or drive gone: stop logging, keep dimming
        }
    }
}
