// Tests for the parts of TaskbarDimmer that write to the registry or talk to GitHub.
// Run them with test.cmd.
//
// They are built with TEST, so Settings uses the name "TaskbarDimmerTest" for its settings and
// its autostart entry. For a moment that autostart entry points to this test program; it is
// removed again at the end. One test asks GitHub for the newest release, so it needs a network.

using System;
using System.Net;
using System.Windows.Forms;
using Microsoft.Win32;
using TaskbarDimmer;

static class Tests
{
    const string Name = "TaskbarDimmerTest";
    const string KeyPath = @"Software\" + Name;
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    static int failed;

    static void Check(string what, bool ok)
    {
        if (!ok) failed++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    // ---- Reading and setting up the registry ----

    static string Entry()
    {
        using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunPath))
            return run.GetValue(Name) as string;
    }

    static void SetEntry(string command)
    {
        using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunPath))
        {
            if (command == null) run.DeleteValue(Name, false);
            else run.SetValue(Name, command);
        }
    }

    static byte[] Note()
    {
        using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedPath))
            return approved == null ? null : approved.GetValue(Name) as byte[];
    }

    // What Task Manager writes when an autostart entry is switched on (2) or off (3).
    // A negative number removes the note.
    static void SetNote(int firstByte)
    {
        using (RegistryKey approved = Registry.CurrentUser.CreateSubKey(ApprovedPath))
        {
            if (firstByte < 0) { approved.DeleteValue(Name, false); return; }
            byte[] note = new byte[12];
            note[0] = (byte)firstByte;
            approved.SetValue(Name, note, RegistryValueKind.Binary);
        }
    }

    // All stored settings in one line, for example "Alpha=64 Enabled=1".
    static string Stored()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
        {
            if (key == null) return "";
            string[] names = key.GetValueNames();
            Array.Sort(names);
            string all = "";
            foreach (string name in names) all += name + "=" + key.GetValue(name) + " ";
            return all.Trim();
        }
    }

    static void RemoveEverything()
    {
        SetEntry(null);
        SetNote(-1);
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false);
    }

    // ---- The tests ----

    static void StartWithWindows()
    {
        string me = "\"" + Application.ExecutablePath + "\"";

        Check("no entry: not ticked", !Settings.Autostart);
        Settings.Autostart = true;
        Check("ticking writes the path of this EXE in quotes", Entry() == me && Settings.Autostart);

        SetEntry("\"C:\\Somewhere\\Else\\TaskbarDimmer.exe\"");
        Check("entry points to another place (the EXE was moved): not ticked", !Settings.Autostart);
        Settings.Autostart = true;
        Check("ticking again repairs the entry", Entry() == me && Settings.Autostart);

        SetEntry(me + " --alpha 100");
        Check("entry with options after the path: ticked", Settings.Autostart);
        SetEntry(me.ToUpperInvariant());
        Check("path in other letter case: ticked", Settings.Autostart);
        SetEntry(Application.ExecutablePath);
        Check("path without quotes: not ticked", !Settings.Autostart);

        SetEntry(me);
        SetNote(3);
        Check("switched off in Task Manager: not ticked", !Settings.Autostart);
        Settings.Autostart = true;
        Check("ticking again switches it on", Note() == null && Settings.Autostart);
        SetNote(2);
        Check("switched on in Task Manager: ticked", Settings.Autostart);

        SetNote(3);
        Settings.Autostart = false;
        Check("unticking removes the entry and the note", Entry() == null && Note() == null);
    }

    static void StoredSettings()
    {
        Settings s = Settings.Load(new string[] { "--alpha", "0", "--no-video-fix", "--no-update-check" });
        Check("the command line applies to this run", s.MaxAlpha == 0 && !s.BehindVideo && !s.UpdateCheck && s.Enabled);

        s.Save("Enabled", false);
        Check("a change in the menu stores only itself", Stored() == "Enabled=0");

        Settings next = Settings.Load(new string[0]);
        Check("the next start has the defaults plus that change",
            next.MaxAlpha == 128 && next.BehindVideo && next.UpdateCheck && !next.Enabled);

        s.Save("Alpha", 64);
        s.Save("BehindVideo", false);
        s.Save("UpdateCheck", false);
        next = Settings.Load(new string[0]);
        Check("every value of the menu is read back",
            next.MaxAlpha == 64 && !next.BehindVideo && !next.UpdateCheck && !next.Enabled);

        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
            key.SetValue("Alpha", "abc", RegistryValueKind.String);
        next = Settings.Load(new string[0]);
        Check("a value that is not a number does not take the others down with it",
            next.MaxAlpha == 128 && !next.BehindVideo && !next.UpdateCheck && !next.Enabled);

        s.LastUpdateCheck = new DateTime(2026, 12, 11, 10, 0, 0);
        s.LatestVersion = "9.9.9";
        s.SaveUpdateResult();
        next = Settings.Load(new string[0]);
        Check("the answer of the update check is stored and read",
            next.LatestVersion == "9.9.9" && next.LastUpdateCheck == s.LastUpdateCheck);

        next = Settings.Load(new string[] { "--alpha", "999", "--poll", "1" });
        Check("values out of range are pulled back into it", next.MaxAlpha == 255 && next.PollMs == 15);
        Check("an unknown option asks for the help text", Settings.Load(new string[] { "--nonsense" }).Help);
    }

    static void UpdateCheck()
    {
        Version latest = Releases.Latest();
        Check("GitHub names the newest release (" + latest + ")", latest != null);
        Check("only TLS 1.2 is allowed for it", ServicePointManager.SecurityProtocol == SecurityProtocolType.Tls12);
    }

    static int Main()
    {
        RemoveEverything();
        try
        {
            StartWithWindows();
            StoredSettings();
            UpdateCheck();
        }
        finally { RemoveEverything(); }

        Console.WriteLine(failed == 0 ? "All tests passed." : failed + " test(s) failed.");
        return failed;
    }
}
