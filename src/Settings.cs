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

        // What the menu of the icon changes is stored here (HKEY_CURRENT_USER).
        const string KeyPath = @"Software\TaskbarDimmer";

        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TaskbarDimmer";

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
                        s.MaxAlpha = Convert.ToInt32(key.GetValue("Alpha", s.MaxAlpha));
                        s.Enabled = Convert.ToInt32(key.GetValue("Enabled", 1)) != 0;
                        s.BehindVideo = Convert.ToInt32(key.GetValue("BehindVideo", 1)) != 0;
                        s.UpdateCheck = Convert.ToInt32(key.GetValue("UpdateCheck", 1)) != 0;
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

        public void Save()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    key.SetValue("Alpha", MaxAlpha, RegistryValueKind.DWord);
                    key.SetValue("Enabled", Enabled ? 1 : 0, RegistryValueKind.DWord);
                    key.SetValue("BehindVideo", BehindVideo ? 1 : 0, RegistryValueKind.DWord);
                    key.SetValue("UpdateCheck", UpdateCheck ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch (Exception) { }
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

        // "Start with Windows": an entry under ...\CurrentVersion\Run of the signed-in user.
        public static bool Autostart
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunPath))
                        return key != null && key.GetValue(RunName) != null;
                }
                catch (Exception) { return false; }
            }
            set
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunPath))
                    {
                        if (value) key.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                        else key.DeleteValue(RunName, false);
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
            if (writer != null) writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "\t" + text);
        }
    }
}
