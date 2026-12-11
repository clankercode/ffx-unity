#!/usr/bin/env python3
"""Grab the X11 window of a specific player PID on a specific DISPLAY.

Used by `tools/xleft.sh shot` to capture a player window from outside the player
process. Touches only mapped X11 windows whose _NET_WM_PID equals PID (and, when
EXPECTED_EXE is given, verifies /proc/<PID>/cmdline argv[0] matches it).

Usage:
  x11-grab.py DISPLAY PID OUT.png [EXPECTED_EXE]
"""
import ctypes
import ctypes.util
import os
import sys
from PIL import Image

x11 = ctypes.CDLL(ctypes.util.find_library("X11") or "libX11.so.6")
Window = ctypes.c_ulong
Atom = ctypes.c_ulong
Display = ctypes.c_void_p


class XWindowAttributes(ctypes.Structure):
    _fields_ = [
        ("x", ctypes.c_int), ("y", ctypes.c_int),
        ("width", ctypes.c_int), ("height", ctypes.c_int),
        ("border_width", ctypes.c_int), ("depth", ctypes.c_int),
        ("visual", ctypes.c_void_p), ("root", Window),
        ("c_class", ctypes.c_int), ("bit_gravity", ctypes.c_int),
        ("win_gravity", ctypes.c_int), ("backing_store", ctypes.c_int),
        ("backing_planes", ctypes.c_ulong), ("backing_pixel", ctypes.c_ulong),
        ("save_under", ctypes.c_int), ("colormap", ctypes.c_ulong),
        ("map_installed", ctypes.c_int), ("map_state", ctypes.c_int),
        ("all_event_masks", ctypes.c_long), ("your_event_mask", ctypes.c_long),
        ("do_not_propagate_mask", ctypes.c_long), ("override_redirect", ctypes.c_int),
        ("screen", ctypes.c_void_p),
    ]


class XImage(ctypes.Structure):
    _fields_ = [
        ("width", ctypes.c_int), ("height", ctypes.c_int),
        ("xoffset", ctypes.c_int), ("format", ctypes.c_int),
        ("data", ctypes.c_void_p), ("byte_order", ctypes.c_int),
        ("bitmap_unit", ctypes.c_int), ("bitmap_bit_order", ctypes.c_int),
        ("bitmap_pad", ctypes.c_int), ("depth", ctypes.c_int),
        ("bytes_per_line", ctypes.c_int), ("bits_per_pixel", ctypes.c_int),
        ("red_mask", ctypes.c_ulong), ("green_mask", ctypes.c_ulong),
        ("blue_mask", ctypes.c_ulong),
    ]


x11.XOpenDisplay.argtypes, x11.XOpenDisplay.restype = [ctypes.c_char_p], Display
x11.XDefaultRootWindow.argtypes, x11.XDefaultRootWindow.restype = [Display], Window
x11.XInternAtom.argtypes, x11.XInternAtom.restype = [Display, ctypes.c_char_p, ctypes.c_int], Atom
x11.XQueryTree.argtypes = [
    Display, Window, ctypes.POINTER(Window), ctypes.POINTER(Window),
    ctypes.POINTER(ctypes.POINTER(Window)), ctypes.POINTER(ctypes.c_uint),
]
x11.XGetWindowProperty.argtypes = [
    Display, Window, Atom, ctypes.c_long, ctypes.c_long, ctypes.c_int, Atom,
    ctypes.POINTER(Atom), ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_ulong),
    ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.POINTER(ctypes.c_ubyte)),
]
x11.XGetWindowAttributes.argtypes = [Display, Window, ctypes.POINTER(XWindowAttributes)]
x11.XGetImage.argtypes = [
    Display, Window, ctypes.c_int, ctypes.c_int, ctypes.c_uint, ctypes.c_uint,
    ctypes.c_ulong, ctypes.c_int,
]
x11.XGetImage.restype = ctypes.POINTER(XImage)
x11.XDestroyImage.argtypes = [ctypes.POINTER(XImage)]
x11.XDestroyImage.restype = ctypes.c_int
x11.XFree.argtypes = [ctypes.c_void_p]
x11.XCloseDisplay.argtypes = [Display]


def verify_exe(pid, expected_exe):
    try:
        with open(f"/proc/{pid}/cmdline", "rb") as f:
            raw = f.read().split(b"\0")
    except OSError as exc:
        sys.exit(f"x11-grab: pid {pid} is not running ({exc})")
    if not raw or os.fsdecode(raw[0]) != expected_exe:
        actual = os.fsdecode(raw[0]) if raw else ""
        sys.exit(f"x11-grab: pid {pid} exe mismatch ({actual!r} != {expected_exe!r})")


def win_pid(dpy, win, net_pid):
    actual, fmt, nitems, left = Atom(), ctypes.c_int(), ctypes.c_ulong(), ctypes.c_ulong()
    prop = ctypes.POINTER(ctypes.c_ubyte)()
    x11.XGetWindowProperty(
        dpy, win, net_pid, 0, 1, 0, 0,
        ctypes.byref(actual), ctypes.byref(fmt),
        ctypes.byref(nitems), ctypes.byref(left), ctypes.byref(prop),
    )
    val = None
    if fmt.value == 32 and nitems.value == 1 and prop:
        val = ctypes.cast(prop, ctypes.POINTER(ctypes.c_ulong)).contents.value
    if prop:
        x11.XFree(prop)
    return val


def find_windows(dpy, win, net_pid, pid, out):
    if win_pid(dpy, win, net_pid) == pid:
        attrs = XWindowAttributes()
        if x11.XGetWindowAttributes(dpy, win, ctypes.byref(attrs)):
            if attrs.map_state == 2 and attrs.width >= 64 and attrs.height >= 64:
                out.append((win, attrs.width, attrs.height))
    r, p, ch, n = Window(), Window(), ctypes.POINTER(Window)(), ctypes.c_uint()
    if x11.XQueryTree(dpy, win, ctypes.byref(r), ctypes.byref(p), ctypes.byref(ch), ctypes.byref(n)):
        for i in range(n.value):
            find_windows(dpy, ch[i], net_pid, pid, out)
        if ch:
            x11.XFree(ch)


def main():
    if len(sys.argv) not in (4, 5):
        sys.exit("usage: x11-grab.py DISPLAY PID OUT.png [EXPECTED_EXE]")
    display, pid, out_path = sys.argv[1], int(sys.argv[2]), sys.argv[3]
    if len(sys.argv) == 5 and sys.argv[4]:
        verify_exe(pid, sys.argv[4])

    dpy = x11.XOpenDisplay(display.encode())
    if not dpy:
        sys.exit(f"x11-grab: cannot open display {display}")
    try:
        net_pid = x11.XInternAtom(dpy, b"_NET_WM_PID", 1)
        if not net_pid:
            sys.exit(f"x11-grab: _NET_WM_PID atom not present on {display}")
        root = x11.XDefaultRootWindow(dpy)
        wins = []
        find_windows(dpy, root, net_pid, pid, wins)
        if not wins:
            sys.exit(f"x11-grab: no mapped window for pid {pid} on {display}")
        wins.sort(key=lambda t: t[1] * t[2], reverse=True)
        win, w, h = wins[0]
        # ZPixmap = 2, AllPlanes = 0xFFFFFFFF
        img_p = x11.XGetImage(dpy, win, 0, 0, w, h, 0xFFFFFFFF, 2)
        if not img_p:
            sys.exit(f"x11-grab: XGetImage failed for window {win:#x} ({w}x{h})")
        try:
            img = img_p.contents
            bpp = img.bits_per_pixel // 8
            stride = img.bytes_per_line
            buf = ctypes.string_at(img.data, stride * h)
            if bpp == 4:
                pil = Image.frombuffer("RGB", (w, h), buf, "raw", "BGRX", stride, 1)
            elif bpp == 3:
                pil = Image.frombuffer("RGB", (w, h), buf, "raw", "BGR", stride, 1)
            else:
                sys.exit(f"x11-grab: unsupported bpp={img.bits_per_pixel}")
        finally:
            x11.XDestroyImage(img_p)
        os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
        pil.save(out_path)
        print(f"window {win:#x} {w}x{h} pid {pid} display {display} -> {out_path}")
    finally:
        x11.XCloseDisplay(dpy)


if __name__ == "__main__":
    main()
