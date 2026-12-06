// FFXU (lane B11, viewport): the player's own X11 window, read and adjusted through a private xcb connection.
#nullable enable
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// A private xcb connection to the display the player's window is on (X11, or XWayland as on KDE and GNOME), and that
    /// window, found by its <c>_NET_WM_PID</c>. Unity's own connection is never touched. Used by
    /// <see cref="ResizeGuard"/> (the window's bit gravity, so a resize keeps the last picture instead of clearing it) and
    /// by the resize self-check (what the X server holds for the window between Unity's frames). xcb is thread-safe: one
    /// thread may read pictures while another asks for a resize.
    /// </summary>
    internal sealed class WindowX11 : IDisposable
    {
        private const string Xcb = "libxcb.so.1";
        private const uint WindowType = 33, CardinalType = 6, AtomType = 4;
        /// <summary>xcb's <c>XCB_CW_BIT_GRAVITY</c> and <c>XCB_GRAVITY_NORTH_WEST</c>.</summary>
        internal const uint CwBackPixmap = 0x1, CwBitGravity = 0x10, NorthWest = 1, BackgroundNone = 0;
        private IntPtr _c;
        private readonly uint _root;
        internal uint Window { get; private set; }

        private WindowX11(IntPtr c, uint root) { _c = c; _root = root; }

        /// <summary>A connection with the window found, or null (no X display, no libxcb, or the window isn't listed yet).</summary>
        internal static WindowX11? Open()
        {
            if (Application.platform != RuntimePlatform.LinuxPlayer) return null;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) return null;
            try
            {
                IntPtr c = xcb_connect(null, out int screen);
                if (c == IntPtr.Zero || xcb_connection_has_error(c) != 0)
                {
                    if (c != IntPtr.Zero) xcb_disconnect(c);
                    return null;
                }
                var it = xcb_setup_roots_iterator(xcb_get_setup(c));
                for (int i = 0; i < screen && it.rem > 0; i++) xcb_screen_next(ref it);
                if (it.data == IntPtr.Zero) { xcb_disconnect(c); return null; }
                var x = new WindowX11(c, (uint)Marshal.ReadInt32(it.data));
                if (!x.Find()) { x.Dispose(); return null; }
                return x;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            if (_c != IntPtr.Zero) xcb_disconnect(_c);
            _c = IntPtr.Zero;
        }

        /// <summary>Unity's window (WM_CLASS FFXUnity) is a client of the window manager: its <c>_NET_WM_PID</c> is ours.</summary>
        private bool Find()
        {
            int pid = Process.GetCurrentProcess().Id;
            uint list = Atom("_NET_CLIENT_LIST"), pidAtom = Atom("_NET_WM_PID");
            var clients = Cards(_root, list, WindowType, 4096);
            if (clients == null) return false;
            foreach (uint w in clients)
            {
                var p = Cards(w, pidAtom, CardinalType, 1);
                if (p is { Length: > 0 } && p[0] == (uint)pid) { Window = w; return true; }
            }
            return false;
        }

        /// <summary>The window's bit gravity and backing store (<c>GetWindowAttributes</c>), or (-1, -1).</summary>
        internal (int BitGravity, int BackingStore) Attributes()
        {
            IntPtr reply = xcb_get_window_attributes_reply(_c, xcb_get_window_attributes(_c, Window), IntPtr.Zero);
            if (reply == IntPtr.Zero) return (-1, -1);
            try { return (Marshal.ReadByte(reply, 14), Marshal.ReadByte(reply, 1)); }
            finally { free(reply); }
        }

        /// <summary>The window's size as the X server has it (<c>GetGeometry</c>), or (0, 0).</summary>
        internal (int Width, int Height) Size()
        {
            IntPtr reply = xcb_get_geometry_reply(_c, xcb_get_geometry(_c, Window), IntPtr.Zero);
            if (reply == IntPtr.Zero) return (0, 0);
            try { return ((ushort)Marshal.ReadInt16(reply, 16), (ushort)Marshal.ReadInt16(reply, 18)); }
            finally { free(reply); }
        }

        /// <summary>Sets the window's bit gravity (a resize keeps the window's contents at that corner instead of
        /// clearing them). Any client may change another's window attributes, event masks aside.</summary>
        internal void SetBitGravity(uint gravity)
        {
            xcb_change_window_attributes(_c, Window, CwBitGravity, new[] { gravity });
            xcb_flush(_c);
        }

        /// <summary>
        /// Background None (the server paints nothing into an exposed area: a grown edge keeps what was on screen there
        /// instead of the window's black background) and the bit gravity, in one request (values in mask-bit order).
        /// </summary>
        internal void SetResizeAttributes(uint gravity)
        {
            xcb_change_window_attributes(_c, Window, CwBackPixmap | CwBitGravity, new[] { BackgroundNone, gravity });
            xcb_flush(_c);
        }

        /// <summary>The window's protocols (<c>WM_PROTOCOLS</c>) include <paramref name="name"/>.</summary>
        internal bool HasProtocol(string name)
        {
            uint want = Atom(name);
            var list = Cards(Window, Atom("WM_PROTOCOLS"), AtomType, 32);
            if (list == null) return false;
            foreach (uint a in list) if (a == want) return true;
            return false;
        }

        /// <summary>The window has a <c>_NET_WM_SYNC_REQUEST_COUNTER</c> (the window manager can wait for its redraw).</summary>
        internal bool HasSyncCounter() => Cards(Window, Atom("_NET_WM_SYNC_REQUEST_COUNTER"), CardinalType, 2) is { Length: > 0 };

        /// <summary>
        /// Asks the window manager to resize the window as a pager would (EWMH <c>_NET_MOVERESIZE_WINDOW</c>, source 2):
        /// the window manager configures it, as for a drag, rather than the client resizing itself.
        /// </summary>
        internal void ManagerResize(int width, int height)
        {
            var e = new byte[32];
            e[0] = 33; // XCB_CLIENT_MESSAGE
            e[1] = 32;
            BitConverter.GetBytes(Window).CopyTo(e, 4);
            BitConverter.GetBytes(Atom("_NET_MOVERESIZE_WINDOW")).CopyTo(e, 8);
            // gravity 0 (the window's), width and height given (bits 10, 11), source 2 (a pager)
            BitConverter.GetBytes(0x0c00u | 0x2000u).CopyTo(e, 12);
            BitConverter.GetBytes((uint)width).CopyTo(e, 24);
            BitConverter.GetBytes((uint)height).CopyTo(e, 28);
            xcb_send_event(_c, 0, _root, 0x100000 | 0x80000, e);
            xcb_flush(_c);
        }

        /// <summary>
        /// The window's pixels in a rectangle as the X server holds them (<c>GetImage</c>, ZPixmap; 32 bits a pixel,
        /// B G R X), into <paramref name="into"/> (grown as needed). The byte count, or 0 (out of the window, or gone).
        /// </summary>
        internal int Image(int x, int y, int width, int height, ref byte[] into)
        {
            if (width <= 0 || height <= 0) return 0;
            var cookie = xcb_get_image(_c, 2, Window, (short)x, (short)y, (ushort)width, (ushort)height, uint.MaxValue);
            IntPtr reply = xcb_get_image_reply(_c, cookie, IntPtr.Zero);
            if (reply == IntPtr.Zero) return 0;
            try
            {
                int n = xcb_get_image_data_length(reply);
                if (n <= 0) return 0;
                if (into.Length < n) into = new byte[n];
                Marshal.Copy(xcb_get_image_data(reply), into, 0, n);
                return n;
            }
            finally { free(reply); }
        }

        /// <summary>Drops the X errors queued on this connection (nothing is selected, so only errors arrive).</summary>
        internal void DrainErrors()
        {
            IntPtr ev;
            while ((ev = xcb_poll_for_event(_c)) != IntPtr.Zero) free(ev);
        }

        private uint Atom(string name)
        {
            IntPtr reply = xcb_intern_atom_reply(_c, xcb_intern_atom(_c, 0, (ushort)name.Length, name), IntPtr.Zero);
            if (reply == IntPtr.Zero) return 0;
            try { return (uint)Marshal.ReadInt32(reply, 8); }
            finally { free(reply); }
        }

        private uint[]? Cards(uint window, uint property, uint type, uint longs)
        {
            IntPtr reply = xcb_get_property_reply(_c, xcb_get_property(_c, 0, window, property, type, 0, longs), IntPtr.Zero);
            if (reply == IntPtr.Zero) return null;
            try
            {
                byte format = Marshal.ReadByte(reply, 1);
                uint gotType = (uint)Marshal.ReadInt32(reply, 8);
                if (gotType == 0 || format != 32) return Array.Empty<uint>();
                int bytes = xcb_get_property_value_length(reply);
                var values = new uint[Math.Max(0, bytes / 4)];
                IntPtr data = xcb_get_property_value(reply);
                for (int i = 0; i < values.Length; i++) values[i] = (uint)Marshal.ReadInt32(data, 4 * i);
                return values;
            }
            finally { free(reply); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenIterator { public IntPtr data; public int rem; public int index; }

        [DllImport(Xcb)] private static extern IntPtr xcb_connect(string? display, out int screen);
        [DllImport(Xcb)] private static extern int xcb_connection_has_error(IntPtr c);
        [DllImport(Xcb)] private static extern void xcb_disconnect(IntPtr c);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_setup(IntPtr c);
        [DllImport(Xcb)] private static extern ScreenIterator xcb_setup_roots_iterator(IntPtr setup);
        [DllImport(Xcb)] private static extern void xcb_screen_next(ref ScreenIterator it);
        [DllImport(Xcb)] private static extern uint xcb_intern_atom(IntPtr c, byte onlyIfExists, ushort length, string name);
        [DllImport(Xcb)] private static extern IntPtr xcb_intern_atom_reply(IntPtr c, uint cookie, IntPtr error);
        [DllImport(Xcb)] private static extern uint xcb_get_property(IntPtr c, byte delete, uint window, uint property, uint type, uint offset, uint length);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_property_reply(IntPtr c, uint cookie, IntPtr error);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_property_value(IntPtr reply);
        [DllImport(Xcb)] private static extern int xcb_get_property_value_length(IntPtr reply);
        [DllImport(Xcb)] private static extern uint xcb_get_window_attributes(IntPtr c, uint window);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_window_attributes_reply(IntPtr c, uint cookie, IntPtr error);
        [DllImport(Xcb)] private static extern uint xcb_get_geometry(IntPtr c, uint drawable);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_geometry_reply(IntPtr c, uint cookie, IntPtr error);
        [DllImport(Xcb)] private static extern uint xcb_change_window_attributes(IntPtr c, uint window, uint mask, uint[] values);
        [DllImport(Xcb)] private static extern uint xcb_get_image(IntPtr c, byte format, uint drawable, short x, short y, ushort width, ushort height, uint planeMask);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_image_reply(IntPtr c, uint cookie, IntPtr error);
        [DllImport(Xcb)] private static extern IntPtr xcb_get_image_data(IntPtr reply);
        [DllImport(Xcb)] private static extern int xcb_get_image_data_length(IntPtr reply);
        [DllImport(Xcb)] private static extern uint xcb_send_event(IntPtr c, byte propagate, uint destination, uint mask, byte[] e);
        [DllImport(Xcb)] private static extern int xcb_flush(IntPtr c);
        [DllImport(Xcb)] private static extern IntPtr xcb_poll_for_event(IntPtr c);
        [DllImport("libc.so.6")] private static extern void free(IntPtr p);
    }
}
