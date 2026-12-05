// FFXU (lane B61, background-power): whether the player's window is minimized or active, read off the main thread.
#nullable enable
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Asks the window system, a few times a second on its own thread, what state the player's window is in. Unity has
    /// no portable "minimized" event, and on Linux its focus events alone are not trusted (the KDE focus flaps of lane
    /// B20). Two readers:
    /// <list type="bullet">
    /// <item>X11 (and XWayland, which is what Unity's player picks on the owner's KDE and test-box's GNOME): a second,
    /// private connection through libxcb finds the window whose <c>_NET_WM_PID</c> is this process in the root's
    /// <c>_NET_CLIENT_LIST</c>, then reads its <c>WM_STATE</c> (ICCCM Iconic is minimized) and <c>_NET_WM_STATE</c>
    /// (<c>_NET_WM_STATE_HIDDEN</c>: minimized or shaded, by EWMH; not another virtual desktop) and the root's <c>_NET_ACTIVE_WINDOW</c>.
    /// Three small round trips every 250 ms (100 ms while hidden, for a quick return).</item>
    /// <item>Windows: <c>IsIconic</c> and the foreground window, for the process's <c>UnityWndClass</c> window.</item>
    /// </list>
    /// Elsewhere (a Wayland window, macOS, no display) <see cref="Start"/> returns null and only Unity's focus counts.
    /// </summary>
    internal sealed class WindowWatch : IDisposable
    {
        private readonly Thread _thread;
        private readonly Backend _backend;
        private volatile bool _stop;
        private volatile int _probe = (int)WindowProbe.Unknown;
        /// <summary>0: nothing; 1: minimize; 2: restore. Carried out on the watch's thread (its connection is its own).</summary>
        private int _request;
        internal string Kind => _backend.Kind;
        internal WindowProbe Probe => (WindowProbe)_probe;

        private WindowWatch(Backend backend)
        {
            _backend = backend;
            _thread = new Thread(Run) { IsBackground = true, Name = "FFXU window watch", Priority = System.Threading.ThreadPriority.BelowNormal };
            _thread.Start();
        }

        internal static WindowWatch? Start()
        {
            Backend? backend = null;
            try
            {
                if (Application.platform == RuntimePlatform.LinuxPlayer) backend = X11.Open();
                else if (Application.platform == RuntimePlatform.WindowsPlayer) backend = new Win32();
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
            {
                UnityEngine.Debug.Log($"ffx: background: no window-system reader ({e.GetType().Name})");
            }
            return backend == null ? null : new WindowWatch(backend);
        }

        internal bool Minimize() { Interlocked.Exchange(ref _request, 1); return true; }
        internal bool Restore() { Interlocked.Exchange(ref _request, 2); return true; }

        private void Run()
        {
            int failures = 0;
            while (!_stop)
            {
                try
                {
                    switch (Interlocked.Exchange(ref _request, 0))
                    {
                        case 1: _backend.Minimize(); break;
                        case 2: _backend.Restore(); break;
                    }
                    _probe = (int)_backend.Read();
                    failures = 0;
                }
                catch (Exception e)
                {
                    _probe = (int)WindowProbe.Unknown;
                    if (++failures == 1) UnityEngine.Debug.LogWarning($"ffx: background: the window watch failed ({e.GetType().Name}: {e.Message})");
                    if (failures > 20) break; // the display went away: Unity's focus alone from here
                }
                Thread.Sleep(_probe == (int)WindowProbe.Hidden ? 100 : 250);
            }
        }

        public void Dispose()
        {
            _stop = true;
            // a thread still in an X call (a stalled server) keeps the connection: leaked at quit, never freed under it
            if (_thread.IsAlive && !_thread.Join(500)) return;
            _backend.Dispose();
        }

        private abstract class Backend : IDisposable
        {
            internal abstract string Kind { get; }
            internal abstract WindowProbe Read();
            internal abstract void Minimize();
            internal abstract void Restore();
            public virtual void Dispose() { }
        }

        /// <summary>The X11 reader through libxcb (thread-safe, and a connection of its own: Unity's is never touched).</summary>
        private sealed class X11 : Backend
        {
            private const string Xcb = "libxcb.so.1";
            private const uint AnyType = 0, AtomType = 4, WindowType = 33, CardinalType = 6;
            private const uint IconicState = 3, NormalState = 1;
            private const uint SubstructureNotify = 0x80000, SubstructureRedirect = 0x100000;
            private IntPtr _c;
            private readonly uint _root;
            private readonly uint _wmState, _netWmState, _hidden, _active, _clientList, _pid, _changeState;
            private uint _window;
            private double _nextFind, _findEvery = 1;
            internal override string Kind => _window != 0 ? $"X11 (xcb, window 0x{_window:x})" : "X11 (xcb, window not found yet)";

            private X11(IntPtr c, uint root)
            {
                _c = c; _root = root;
                _wmState = Atom("WM_STATE"); _netWmState = Atom("_NET_WM_STATE"); _hidden = Atom("_NET_WM_STATE_HIDDEN");
                _active = Atom("_NET_ACTIVE_WINDOW"); _clientList = Atom("_NET_CLIENT_LIST"); _pid = Atom("_NET_WM_PID");
                _changeState = Atom("WM_CHANGE_STATE");
                Find();
            }

            internal static X11? Open()
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) return null;
                IntPtr c = xcb_connect(null, out int screen);
                if (c == IntPtr.Zero || xcb_connection_has_error(c) != 0)
                {
                    if (c != IntPtr.Zero) xcb_disconnect(c);
                    return null;
                }
                var it = xcb_setup_roots_iterator(xcb_get_setup(c));
                for (int i = 0; i < screen && it.rem > 0; i++) xcb_screen_next(ref it);
                if (it.data == IntPtr.Zero) { xcb_disconnect(c); return null; }
                uint root = (uint)Marshal.ReadInt32(it.data); // xcb_screen_t starts with its root window
                return new X11(c, root);
            }

            public override void Dispose()
            {
                if (_c != IntPtr.Zero) xcb_disconnect(_c);
                _c = IntPtr.Zero;
            }

            internal override WindowProbe Read()
            {
                if (xcb_connection_has_error(_c) != 0) throw new InvalidOperationException("the X connection closed");
                // nothing is selected on this connection, so only X errors (a window gone between two requests) queue as
                // events: drop them, or they would pile up
                IntPtr ev;
                while ((ev = xcb_poll_for_event(_c)) != IntPtr.Zero) free(ev);
                double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                // one round trip per client: every second at first, then less often (a Wayland window is never found)
                if (_window == 0 && now >= _nextFind) { Find(); _nextFind = now + _findEvery; _findEvery = Math.Min(_findEvery * 2, 16); }
                if (_window == 0) return WindowProbe.Unknown;
                var wmState = Cards(_window, _wmState, AnyType, 2);
                if (wmState == null)
                {
                    // gone (an X error): look for it again (a mode change can make Unity create a new window)
                    _window = 0;
                    return WindowProbe.Unknown;
                }
                if (wmState.Length > 0 && wmState[0] == IconicState) return WindowProbe.Hidden;
                var states = Cards(_window, _netWmState, AtomType, 32);
                if (states != null) foreach (uint s in states) if (s == _hidden) return WindowProbe.Hidden;
                var active = Cards(_root, _active, WindowType, 1);
                return active is { Length: > 0 } && active[0] == _window ? WindowProbe.Active : WindowProbe.Inactive;
            }

            internal override void Minimize()
            {
                if (_window == 0) return;
                // ICCCM 4.1.4: a client asks to be iconified with WM_CHANGE_STATE IconicState sent to the root
                Send(_window, _changeState, IconicState, 0, 0);
            }

            internal override void Restore()
            {
                if (_window == 0) return;
                xcb_map_window(_c, _window);
                // EWMH: _NET_ACTIVE_WINDOW, source 2 (a pager: window managers honour it over focus-stealing prevention)
                Send(_window, _active, 2, 0, 0);
            }

            private void Send(uint window, uint type, uint d0, uint d1, uint d2)
            {
                var e = new byte[32];
                e[0] = 33; // XCB_CLIENT_MESSAGE
                e[1] = 32; // format
                BitConverter.GetBytes(window).CopyTo(e, 4);
                BitConverter.GetBytes(type).CopyTo(e, 8);
                BitConverter.GetBytes(d0).CopyTo(e, 12);
                BitConverter.GetBytes(d1).CopyTo(e, 16);
                BitConverter.GetBytes(d2).CopyTo(e, 20);
                xcb_send_event(_c, 0, _root, SubstructureRedirect | SubstructureNotify, e);
                xcb_flush(_c);
            }

            private void Find()
            {
                int pid = Process.GetCurrentProcess().Id;
                var clients = Cards(_root, _clientList, WindowType, 4096);
                if (clients == null) return;
                foreach (uint w in clients)
                {
                    var p = Cards(w, _pid, CardinalType, 1);
                    if (p is { Length: > 0 } && p[0] == (uint)pid) { _window = w; return; }
                }
            }

            private uint Atom(string name)
            {
                var cookie = xcb_intern_atom(_c, 0, (ushort)name.Length, name);
                IntPtr reply = xcb_intern_atom_reply(_c, cookie, IntPtr.Zero);
                if (reply == IntPtr.Zero) return 0;
                try { return (uint)Marshal.ReadInt32(reply, 8); }
                finally { free(reply); }
            }

            /// <summary>A 32-bit property's values (empty when the window hasn't the property), or null on an X error
            /// (the window is gone).</summary>
            private uint[]? Cards(uint window, uint property, uint type, uint longs)
            {
                var cookie = xcb_get_property(_c, 0, window, property, type, 0, longs);
                IntPtr reply = xcb_get_property_reply(_c, cookie, IntPtr.Zero);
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
            [DllImport(Xcb)] private static extern uint xcb_send_event(IntPtr c, byte propagate, uint destination, uint mask, byte[] e);
            [DllImport(Xcb)] private static extern uint xcb_map_window(IntPtr c, uint window);
            [DllImport(Xcb)] private static extern int xcb_flush(IntPtr c);
            [DllImport(Xcb)] private static extern IntPtr xcb_poll_for_event(IntPtr c);
            [DllImport("libc.so.6")] private static extern void free(IntPtr p);
        }

        /// <summary>Windows: the process's Unity window, <c>IsIconic</c> and the foreground window.</summary>
        private sealed class Win32 : Backend
        {
            private IntPtr _window;
            internal override string Kind => "Windows (IsIconic)";

            internal override WindowProbe Read()
            {
                if (_window == IntPtr.Zero || !IsWindow(_window)) _window = Find();
                if (_window == IntPtr.Zero) return WindowProbe.Unknown;
                if (IsIconic(_window) || !IsWindowVisible(_window)) return WindowProbe.Hidden;
                return GetForegroundWindow() == _window ? WindowProbe.Active : WindowProbe.Inactive;
            }

            internal override void Minimize() { if (_window != IntPtr.Zero) ShowWindowAsync(_window, 6); }  // SW_MINIMIZE
            internal override void Restore() { if (_window != IntPtr.Zero) { ShowWindowAsync(_window, 9); SetForegroundWindow(_window); } } // SW_RESTORE

            private static IntPtr Find()
            {
                uint pid = (uint)Process.GetCurrentProcess().Id;
                IntPtr w = IntPtr.Zero;
                while ((w = FindWindowExW(IntPtr.Zero, w, "UnityWndClass", null)) != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(w, out uint owner);
                    if (owner == pid) return w;
                }
                return IntPtr.Zero;
            }

            [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
            [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr w);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr w);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr w);
            [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindowAsync(IntPtr w, int cmd);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr w);
        }
    }
}
