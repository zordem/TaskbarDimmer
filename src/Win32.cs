// The Windows (Win32) functions TaskbarDimmer calls directly, with their structures and
// constants. Names and values are taken from the Windows documentation, so they can be looked
// up there.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarDimmer
{
    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X, Y;
        public POINT(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE
    {
        public int Cx, Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }

        public bool Contains(POINT p)
        {
            return p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
        }

        public bool Same(RECT o)
        {
            return Left == o.Left && Top == o.Top && Right == o.Right && Bottom == o.Bottom;
        }

        // Intersection of two rectangles. If they do not overlap, the result is empty
        // (width or height 0).
        public static RECT Intersect(RECT a, RECT b)
        {
            RECT r;
            r.Left = Math.Max(a.Left, b.Left);
            r.Top = Math.Max(a.Top, b.Top);
            r.Right = Math.Min(a.Right, b.Right);
            r.Bottom = Math.Min(a.Bottom, b.Bottom);
            if (r.Right < r.Left) r.Right = r.Left;
            if (r.Bottom < r.Top) r.Bottom = r.Top;
            return r;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uCallbackMessage;
        public int uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    static class Native
    {
        // Window classes of the taskbar: the main one and the ones on additional monitors.
        public const string TaskbarClass = "Shell_TrayWnd";
        public const string SecondaryTaskbarClass = "Shell_SecondaryTrayWnd";

        // ---- Windows ----

        public const int GWL_EXSTYLE = -20;
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80;
        public const int WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
        public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
        public const int SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
        public const int SWP_NOOWNERZORDER = 0x200, SWP_NOSENDCHANGING = 0x400;
        public const uint GW_HWNDPREV = 3;
        public const uint GA_ROOT = 2;
        public const int MONITOR_DEFAULTTONEAREST = 2;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        public const int WM_CLOSE = 0x10, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E;
        public const int WM_DPICHANGED = 0x2E0, WM_APP = 0x8000;

        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsChild(IntPtr parent, IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);

        // See MonitorOfTaskbar().
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd, string name);

        // Undocumented, but present since Windows 8. See BandOf().
        [DllImport("user32.dll")] static extern bool GetWindowBand(IntPtr hwnd, out int band);

        // ---- Keyboard, and which program a window belongs to ----

        public const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;    // the two Windows keys
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        public static bool IsKeyDown(int key)
        {
            return (GetAsyncKeyState(key) & 0x8000) != 0;
        }

        // Name of the program a process is running, without path and ".exe", for example
        // "explorer". Empty if Windows does not tell.
        public static string ProgramOf(uint pid)
        {
            IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return "";

            StringBuilder path = new StringBuilder(1024);
            int size = path.Capacity;
            bool found = QueryFullProcessImageName(process, 0, path, ref size);
            CloseHandle(process);
            return found ? Path.GetFileNameWithoutExtension(path.ToString()) : "";
        }

        // ---- Semi-transparent windows and bitmaps ----

        public const int ULW_ALPHA = 2;
        public const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;

        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);

        // The same function, but everything except the opacity stays NULL: position, size and
        // image of the window are left alone, only its overall opacity changes.
        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")] public static extern bool UpdateLayeredAlpha(IntPtr hwnd, IntPtr hdcDst, IntPtr dst, IntPtr size, IntPtr hdcSrc, IntPtr src, int key, ref BLENDFUNCTION blend, int flags);

        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, int usage, out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

        // ---- Notifications about other programs' windows (WinEvents) ----

        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        public const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;

        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc cb, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

        // ---- AppBar registration (for the shell's fullscreen notification) ----

        public const int ABM_NEW = 0, ABM_REMOVE = 1, ABN_FULLSCREENAPP = 2;

        [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA data);

        // ---- Display scaling (DPI) ----

        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        // Without this, Windows converts all coordinates on scaled monitors, and the overlay
        // would not line up with the taskbar pixel for pixel.
        public static void EnableDpiAwareness()
        {
            IntPtr perMonitorV2 = new IntPtr(-4);
            try { if (SetProcessDpiAwarenessContext(perMonitorV2)) return; }
            catch (EntryPointNotFoundException) { }     // Windows older than 10 (1703)
            SetProcessDPIAware();
        }

        // ---- Helpers for finding the taskbar ----

        public static string ClassOf(IntPtr hwnd)
        {
            StringBuilder name = new StringBuilder(64);
            return GetClassName(hwnd, name, name.Capacity) > 0 ? name.ToString() : "";
        }

        public static bool IsTaskbar(IntPtr hwnd)
        {
            string cls = ClassOf(hwnd);
            return cls == TaskbarClass || cls == SecondaryTaskbarClass;
        }

        // The desktop (wallpaper and icons). It is a single window spanning all monitors.
        public static bool IsDesktop(IntPtr hwnd)
        {
            string cls = ClassOf(hwnd);
            return cls == "Progman" || cls == "WorkerW";
        }

        // "Always on top": the state the taskbar normally has and loses for a fullscreen application.
        public static bool IsTopMost(IntPtr hwnd)
        {
            return (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        }

        // Returns all taskbar windows.
        //
        // Since Windows 11 26H2, EnumWindows alone is not enough: while the Start menu is open,
        // the main taskbar sits in a higher "band" (see BandOf) and is missing from the
        // enumeration. FindWindowEx still finds it.
        public static List<IntPtr> FindTaskbars()
        {
            List<IntPtr> found = new List<IntPtr>();
            foreach (string cls in new string[] { TaskbarClass, SecondaryTaskbarClass })
            {
                IntPtr hwnd = IntPtr.Zero;
                for (int i = 0; i < 64; i++)    // the limit only guards against an endless loop
                {
                    hwnd = FindWindowEx(IntPtr.Zero, hwnd, cls, null);
                    if (hwnd == IntPtr.Zero) break;
                    if (!found.Contains(hwnd)) found.Add(hwnd);
                }
            }
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                if (IsTaskbar(hwnd) && !found.Contains(hwnd)) found.Add(hwnd);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // The monitor a taskbar belongs to. An auto-hidden taskbar can lie mostly on a neighbouring
        // monitor, so its position alone is misleading. Explorer notes the right monitor on the
        // window (undocumented); without a valid note, the position has to do.
        public static IntPtr MonitorOfTaskbar(IntPtr taskbar)
        {
            IntPtr noted = GetProp(taskbar, "TaskbarMonitor");
            MONITORINFO info = new MONITORINFO();
            info.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (noted != IntPtr.Zero && GetMonitorInfo(noted, ref info)) return noted;
            return MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST);
        }

        static bool bandApiAvailable = true;

        // Windows stacks windows in several layers ("bands"). Ordinary programs are always in
        // band 1; the Start menu, the lock screen and the like are in higher bands and therefore
        // above anything an ordinary program can show.
        // Returns the band number, or 0 if it cannot be determined.
        public static int BandOf(IntPtr hwnd)
        {
            if (!bandApiAvailable) return 0;
            try
            {
                int band;
                return GetWindowBand(hwnd, out band) ? band : 0;
            }
            catch (EntryPointNotFoundException)
            {
                bandApiAvailable = false;
                return 0;
            }
        }
    }
}
