// The overlay: a black, semi-transparent window that lies exactly on top of a taskbar and
// thereby dims it. There is one per taskbar, i.e. one per monitor.
//
// - Mouse clicks pass through the window, so the taskbar stays fully usable.
// - The window is a little larger than the taskbar: towards the centre of the screen the dimming
//   fades out in a gradient, so there is no hard edge.
// - The image is drawn only once. When fading in and out, only the overall opacity of the window
//   changes afterwards, which costs next to no CPU time.

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarDimmer
{
    // Screen edge a taskbar is docked to.
    enum Edge { Left, Top, Right, Bottom }

    sealed class Overlay : NativeWindow, IDisposable
    {
        public const string Title = "TaskbarDimmer.Overlay";

        // ---- State read and set by the Dimmer ----

        public readonly IntPtr Taskbar;     // window of the taskbar this overlay belongs to
        public RECT TaskbarRect;            // visible part of the taskbar (screen coordinates)
        public RECT Monitor;                // the monitor the taskbar is on
        public bool Usable;                 // the taskbar is on screen (not auto-hidden)
        public bool Covered;                // a fullscreen window is on top of the taskbar
        public bool Raised;                 // the taskbar is in a higher band (Start menu open)
        public bool Lowered;                // the Dimmer has put the taskbar behind a browser video
        public double Current;              // opacity right now, 0 to 255
        public int Target;                  // opacity currently being faded to
        public bool Snap;                   // apply the next target at once, without fading
        public readonly int Band;           // band of the overlay itself (see Native.BandOf)

        // The shell reports that a fullscreen application has started (true) or ended (false).
        public event Action<bool> FullscreenChanged;

        // ---- Internal ----

        const int AppBarMessage = Native.WM_APP + 0x4D;     // arbitrarily chosen message number
        bool appBarRegistered;

        // The finished image (gradient) and what it was drawn for.
        IntPtr memDc, bitmap, previousBitmap;
        int imageWidth, imageHeight, imageMargin;
        Edge imageEdge;

        RECT bounds;            // position of the window on screen
        POINT imageOffset;      // which part of the image is visible in the window
        bool needsRedraw = true;
        bool visible;
        int appliedAlpha = -1;

        public Overlay(IntPtr taskbar)
        {
            Taskbar = taskbar;

            CreateParams cp = new CreateParams();
            cp.Caption = Title;
            cp.Style = Native.WS_POPUP;
            cp.ExStyle = Native.WS_EX_LAYERED          // semi-transparent
                       | Native.WS_EX_TRANSPARENT      // mouse clicks pass through
                       | Native.WS_EX_TOPMOST          // above normal windows, like the taskbar
                       | Native.WS_EX_TOOLWINDOW       // no entry in the taskbar or Alt+Tab
                       | Native.WS_EX_NOACTIVATE;      // never takes the keyboard focus
            CreateHandle(cp);
            Band = Native.BandOf(Handle);

            // Register as an "AppBar" without reserving any screen space. The only purpose: the
            // shell notifies registered windows immediately when a fullscreen application comes
            // or goes (ABN_FULLSCREENAPP).
            APPBARDATA data = AppBarData();
            appBarRegistered = Native.SHAppBarMessage(Native.ABM_NEW, ref data) != IntPtr.Zero;
        }

        APPBARDATA AppBarData()
        {
            APPBARDATA data = new APPBARDATA();
            data.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            data.hWnd = Handle;
            data.uCallbackMessage = AppBarMessage;
            return data;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == AppBarMessage)
            {
                if (m.WParam.ToInt64() == Native.ABN_FULLSCREENAPP && FullscreenChanged != null)
                    FullscreenChanged(m.LParam != IntPtr.Zero);
                return;
            }
            base.WndProc(ref m);
        }

        // The taskbar is not on screen: hide the overlay until SetLayout is called again.
        public void SetUnusable()
        {
            Usable = false;
            Current = 0;
            Target = 0;
            SetAlpha(0);
        }

        // Sets position and size.
        //   bar     rectangle of the taskbar
        //   monitor rectangle of the monitor it is on
        //   edge    screen edge it is docked to
        //   margin  width of the gradient towards the centre of the screen
        public void SetLayout(RECT bar, RECT monitor, Edge edge, int margin)
        {
            // An auto-hidden taskbar only sticks out a few pixels into the screen.
            RECT visiblePart = RECT.Intersect(bar, monitor);
            if (visiblePart.Width <= 4 || visiblePart.Height <= 4) { SetUnusable(); return; }

            // The overlay covers the taskbar plus the gradient margin towards the screen centre.
            RECT full = bar;
            switch (edge)
            {
                case Edge.Left: full.Right += margin; break;
                case Edge.Top: full.Bottom += margin; break;
                case Edge.Right: full.Left -= margin; break;
                default: full.Top -= margin; break;
            }
            RECT onScreen = RECT.Intersect(full, monitor);

            TaskbarRect = visiblePart;
            Monitor = monitor;
            Usable = true;

            // The image depends only on size, edge and margin. When the taskbar slides in or out,
            // only the visible part moves; nothing is redrawn.
            if (full.Width != imageWidth || full.Height != imageHeight || edge != imageEdge || margin != imageMargin)
            {
                DrawImage(full.Width, full.Height, edge, margin);
                needsRedraw = true;
            }
            POINT offset = new POINT(onScreen.Left - full.Left, onScreen.Top - full.Top);
            if (!onScreen.Same(bounds) || offset.X != imageOffset.X || offset.Y != imageOffset.Y)
            {
                bounds = onScreen;
                imageOffset = offset;
                needsRedraw = true;
            }
            if (needsRedraw) Present(visible ? appliedAlpha : 0);
        }

        // Sets the opacity (0 to 255). At 0 the window is hidden completely, so Windows does not
        // have to composite it at all.
        public void SetAlpha(int alpha)
        {
            if (alpha <= 0)
            {
                if (visible) { Native.ShowWindow(Handle, Native.SW_HIDE); visible = false; }
                appliedAlpha = 0;
                return;
            }
            if (!visible || needsRedraw)
            {
                Present(alpha);
                if (!visible)
                {
                    Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
                    visible = true;
                    KeepAboveTaskbar();
                }
                return;
            }
            if (alpha == appliedAlpha) return;

            // The normal case during a fade: change only the overall opacity.
            BLENDFUNCTION blend = Blend(alpha);
            if (Native.UpdateLayeredAlpha(Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, Native.ULW_ALPHA))
                appliedAlpha = alpha;
            else
                Present(alpha);
        }

        // Places the overlay directly above its taskbar in the window order, not at the very top.
        // That way thumbnails, tooltips and menus opening from the taskbar stay bright.
        public void KeepAboveTaskbar()
        {
            if (!visible) return;
            const int flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE |
                              Native.SWP_NOOWNERZORDER | Native.SWP_NOSENDCHANGING;

            // For a fullscreen application Windows takes the "always on top" state away from the
            // taskbar, and the overlay slides behind the fullscreen window with it. When the
            // taskbar comes back, the overlay needs that state again as well.
            if (Native.IsTopMost(Taskbar) && !Native.IsTopMost(Handle))
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, flags);

            IntPtr above = Native.GetWindow(Taskbar, Native.GW_HWNDPREV);
            if (above == Handle) return;
            Native.SetWindowPos(Handle, above == IntPtr.Zero ? Native.HWND_TOPMOST : above, 0, 0, 0, 0, flags);
        }

        // The overlay is visible but no longer directly above the taskbar.
        public bool OutOfPlace
        {
            get { return visible && Native.GetWindow(Taskbar, Native.GW_HWNDPREV) != Handle; }
        }

        static BLENDFUNCTION Blend(int alpha)
        {
            BLENDFUNCTION blend;
            blend.BlendOp = Native.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, alpha));
            blend.AlphaFormat = Native.AC_SRC_ALPHA;
            return blend;
        }

        // Hands image, position and opacity over to the window.
        void Present(int alpha)
        {
            if (memDc == IntPtr.Zero || bounds.Width <= 0 || bounds.Height <= 0) return;
            POINT position = new POINT(bounds.Left, bounds.Top);
            SIZE size;
            size.Cx = bounds.Width;
            size.Cy = bounds.Height;
            POINT source = imageOffset;
            BLENDFUNCTION blend = Blend(alpha);
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref position, ref size, memDc, ref source, 0, ref blend, Native.ULW_ALPHA);
            appliedAlpha = alpha;
            needsRedraw = false;
        }

        // Draws the image: black, fully opaque over the taskbar, fading out linearly in the margin.
        // How dark it ends up on screen is decided later by the overall opacity of the window.
        void DrawImage(int width, int height, Edge edge, int margin)
        {
            FreeImage();
            imageWidth = width; imageHeight = height; imageEdge = edge; imageMargin = margin;
            if (width <= 0 || height <= 0) return;

            IntPtr screen = Native.GetDC(IntPtr.Zero);
            memDc = Native.CreateCompatibleDC(screen);
            Native.ReleaseDC(IntPtr.Zero, screen);

            BITMAPINFOHEADER info = new BITMAPINFOHEADER();
            info.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            info.biWidth = width;
            info.biHeight = -height;    // negative: the first row is the top one
            info.biPlanes = 1;
            info.biBitCount = 32;
            IntPtr pixels;
            bitmap = Native.CreateDIBSection(memDc, ref info, 0, out pixels, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero) { Native.DeleteDC(memDc); memDc = IntPtr.Zero; return; }
            previousBitmap = Native.SelectObject(memDc, bitmap);

            // The gradient changes in one direction only: from row to row for a taskbar at the
            // top or bottom, from column to column for one at the left or right.
            bool changesPerRow = edge == Edge.Top || edge == Edge.Bottom;
            int length = changesPerRow ? height : width;
            margin = Math.Max(0, Math.Min(margin, length));

            // Every pixel is black (colour channels 0); the top byte holds the opacity.
            int[] ramp = new int[length];
            for (int i = 0; i < length; i++)
            {
                // Distance from the overlay's edge that faces the centre of the screen.
                int distance = (edge == Edge.Bottom || edge == Edge.Right) ? i : length - 1 - i;
                int alpha = distance >= margin ? 255 : 255 * (distance + 1) / (margin + 1);
                ramp[i] = alpha << 24;
            }

            int[] row = new int[width];
            if (!changesPerRow) Array.Copy(ramp, row, width);
            for (int y = 0; y < height; y++)
            {
                if (changesPerRow)
                {
                    int value = ramp[y];
                    for (int x = 0; x < width; x++) row[x] = value;
                }
                Marshal.Copy(row, 0, new IntPtr(pixels.ToInt64() + (long)y * width * 4), width);
            }
        }

        void FreeImage()
        {
            if (memDc != IntPtr.Zero)
            {
                if (previousBitmap != IntPtr.Zero) Native.SelectObject(memDc, previousBitmap);
                Native.DeleteDC(memDc);
            }
            if (bitmap != IntPtr.Zero) Native.DeleteObject(bitmap);
            memDc = bitmap = previousBitmap = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                if (appBarRegistered)
                {
                    APPBARDATA data = AppBarData();
                    Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
                }
                DestroyHandle();
            }
            FreeImage();
        }
    }
}
