// TaskbarDimmer - dims the Windows taskbar and brightens it again as soon as the mouse is on it.
//
// A standalone re-implementation of the "Adjust Taskbar Brightness" feature of Samsung Easy
// Setting Box. The idea: a black, semi-transparent window lies on top of every taskbar, and
// mouse clicks pass straight through it.
//
// Source layout:
//   Program.cs   program start (this file)
//   Dimmer.cs    control: find the taskbars, watch the mouse, fade, notification area
//   Overlay.cs   the dimming window
//   Settings.cs  command line, stored settings, log
//   Releases.cs  asks GitHub for the newest released version
//   Win32.cs     the Windows functions used
//
// Build: build.cmd. License: GNU General Public License v3.0, see LICENSE.

using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("TaskbarDimmer")]
[assembly: AssemblyProduct("TaskbarDimmer")]
[assembly: AssemblyDescription("Dims the Windows taskbar while the mouse is not on it.")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace TaskbarDimmer
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Settings settings = Settings.Load(args);

            if (settings.Help)
            {
                MessageBox.Show(Settings.Usage, "TaskbarDimmer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            if (settings.Quit)
            {
                // The running instance can be recognised by its invisible window.
                IntPtr running = Native.FindWindow(null, MessageSink.Title);
                if (running == IntPtr.Zero) return 1;
                Native.PostMessage(running, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }

            // Two instances would dim twice, so only one may run.
            bool isFirstInstance;
            using (new Mutex(true, "Local\\TaskbarDimmer.SingleInstance", out isFirstInstance))
            {
                if (!isFirstInstance) return 1;

                if (settings.LogPath != null) Log.Open(settings.LogPath);
                Native.EnableDpiAwareness();
                Application.EnableVisualStyles();
                using (Dimmer dimmer = new Dimmer(settings))
                    Application.Run(dimmer);
            }
            return 0;
        }
    }
}
