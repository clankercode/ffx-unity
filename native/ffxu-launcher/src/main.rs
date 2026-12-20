//! FFXU one-file launcher (lane B574). Finds the player packed onto the end of this program, unpacks it
//! once into the user's cache folder, and runs it with this program's arguments, returning its exit code.
//!
//! Environment (all optional):
//! - `FFXU_LAUNCHER_CACHE`: cache folder instead of the default (see `cache_base`).
//! - `FFXU_LAUNCHER_INFO=1`: unpack if needed, print the build id, player path and what happened, exit 0.
//! - `FFXU_LAUNCHER_KEEP`: how many build folders to keep (default 2, at least 1).
//! - `FFXU_LAUNCHER_NO_GUI=1`: never open a progress or error window (also implied by `-batchmode` or
//!   `-nographics` among the arguments, and on Linux by having no display); messages go to stderr.
//!
//! The player gets `FFXU_LAUNCHER=<this file>` so its log can say how it was started.

#![cfg_attr(windows, windows_subsystem = "windows")]

use std::path::PathBuf;
use std::process::ExitCode;
use std::sync::mpsc;
use std::time::Duration;

use ffxu_launcher::{Error, Outcome, cache_base, ensure_extracted};

const TITLE: &str = "FFX Unity";
/// Progress shows only when unpacking takes longer than this.
const PROGRESS_AFTER: Duration = Duration::from_millis(1000);

enum Msg {
    Progress(u64, u64),
    Done(Result<(PathBuf, String, Outcome), Error>),
}

fn main() -> ExitCode {
    match run() {
        Ok(code) => code,
        Err(e) => {
            ui::error(&e.0);
            ExitCode::from(120)
        }
    }
}

fn run() -> Result<ExitCode, Error> {
    let me = std::env::current_exe().map_err(|e| Error(format!("Could not find this program's own file: {e}")))?;
    let cache = cache_base()?;
    let keep = std::env::var("FFXU_LAUNCHER_KEEP").ok().and_then(|v| v.parse().ok()).unwrap_or(2usize).max(1);

    // Unpack on a worker so the main thread can show progress (and, on Windows, run a window).
    let (tx, rx) = mpsc::channel();
    let me2 = me.clone();
    std::thread::spawn(move || {
        let ptx = tx.clone();
        let mut last = 0u64;
        let mut progress = move |done: u64, total: u64| {
            // About 200 updates over the whole unpack.
            if total > 0 && (done == total || done - last >= total / 200) {
                last = done;
                let _ = ptx.send(Msg::Progress(done, total));
            }
        };
        let r = ensure_extracted(&me2, &cache, keep, &mut progress).map(|(exe, p, o)| (exe, p.build_id(), o));
        let _ = tx.send(Msg::Done(r));
    });

    let (exe, id, outcome) = ui::wait(&rx)?;

    if std::env::var_os("FFXU_LAUNCHER_INFO").is_some_and(|v| v == "1") {
        let what = match outcome {
            Outcome::Reused => "reused".to_string(),
            Outcome::Extracted(files, bytes) => format!("extracted {files} files, {bytes} bytes"),
        };
        println!("build-id {id}\nplayer {}\n{what}", exe.display());
        return Ok(ExitCode::SUCCESS);
    }
    launch(&me, &exe)
}

#[cfg(unix)]
fn launch(me: &std::path::Path, exe: &std::path::Path) -> Result<ExitCode, Error> {
    use std::os::unix::process::CommandExt;
    // exec: the player takes this process over, so its exit code and signals are the launcher's own.
    let err = std::process::Command::new(exe).args(std::env::args_os().skip(1)).env("FFXU_LAUNCHER", me).exec();
    Err(Error(format!("Could not start {}: {err}", exe.display())))
}

#[cfg(windows)]
fn launch(me: &std::path::Path, exe: &std::path::Path) -> Result<ExitCode, Error> {
    let mut child = std::process::Command::new(exe)
        .args(std::env::args_os().skip(1))
        .env("FFXU_LAUNCHER", me)
        .spawn()
        .map_err(|e| Error(format!("Could not start {}: {e}", exe.display())))?;
    let status = child.wait().map_err(|e| Error(format!("Lost track of the game: {e}")))?;
    // Windows exit codes are 32-bit; ExitCode::from takes u8, so exit directly to keep all of it.
    std::process::exit(status.code().unwrap_or(1));
}

/// True when no window may open: automated and headless runs.
fn no_gui() -> bool {
    if std::env::var_os("FFXU_LAUNCHER_NO_GUI").is_some_and(|v| v == "1") {
        return true;
    }
    if std::env::args_os().skip(1).any(|a| a == "-batchmode" || a == "-nographics") {
        return true;
    }
    cfg!(unix) && std::env::var_os("DISPLAY").is_none() && std::env::var_os("WAYLAND_DISPLAY").is_none()
}

fn percent(done: u64, total: u64) -> u64 {
    if total == 0 { 100 } else { done.saturating_mul(100) / total }
}

#[cfg(unix)]
mod ui {
    use super::*;
    use std::io::{IsTerminal, Write};
    use std::process::{Child, Command, Stdio};

    /// A progress line on a terminal, or a zenity progress window when there is no terminal (a double-click
    /// on the Deck or a desktop) and zenity is installed; nothing otherwise.
    enum Shown {
        Term,
        Zenity(Child),
        Nothing,
    }

    pub fn wait(rx: &mpsc::Receiver<Msg>) -> Result<(PathBuf, String, Outcome), Error> {
        let mut shown: Option<Shown> = None;
        let mut latest = (0u64, 0u64);
        let start = std::time::Instant::now();
        loop {
            let msg = rx.recv_timeout(Duration::from_millis(100));
            match msg {
                Ok(Msg::Done(r)) => {
                    finish(shown);
                    return r;
                }
                Ok(Msg::Progress(d, t)) => latest = (d, t),
                Err(mpsc::RecvTimeoutError::Timeout) => {}
                Err(mpsc::RecvTimeoutError::Disconnected) => {
                    finish(shown);
                    return Err(Error("The unpacker stopped unexpectedly.".into()));
                }
            }
            if shown.is_none() && start.elapsed() >= PROGRESS_AFTER {
                shown = Some(open());
            }
            if let Some(s) = shown.as_mut() {
                show(s, percent(latest.0, latest.1));
            }
        }
    }

    fn open() -> Shown {
        if std::io::stderr().is_terminal() {
            return Shown::Term;
        }
        if no_gui() {
            return Shown::Nothing;
        }
        Command::new("zenity")
            .args(["--progress", "--auto-close", "--no-cancel", "--title", TITLE, "--text", "Unpacking FFX Unity (first run only)…"])
            .stdin(Stdio::piped())
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .map(Shown::Zenity)
            .unwrap_or(Shown::Nothing)
    }

    fn show(s: &mut Shown, pct: u64) {
        match s {
            Shown::Term => eprint!("\rUnpacking FFX Unity (first run only)… {pct:3}%"),
            Shown::Zenity(c) => {
                if let Some(i) = c.stdin.as_mut() {
                    let _ = writeln!(i, "{}", pct.min(99));
                }
            }
            Shown::Nothing => {}
        }
    }

    fn finish(s: Option<Shown>) {
        match s {
            Some(Shown::Term) => eprintln!("\rUnpacking FFX Unity (first run only)… done"),
            Some(Shown::Zenity(mut c)) => {
                if let Some(mut i) = c.stdin.take() {
                    let _ = writeln!(i, "100");
                }
                let _ = c.wait();
            }
            _ => {}
        }
    }

    pub fn error(text: &str) {
        eprintln!("{TITLE}: {text}");
        if !std::io::stderr().is_terminal() && !no_gui() {
            let _ = Command::new("zenity")
                .args(["--error", "--title", TITLE, "--no-wrap", "--text", text])
                .stdout(Stdio::null())
                .stderr(Stdio::null())
                .status();
        }
    }
}

#[cfg(windows)]
mod ui {
    use super::*;
    use windows_sys::Win32::Foundation::HWND;
    use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
    use windows_sys::Win32::UI::WindowsAndMessaging::*;

    fn wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(Some(0)).collect()
    }

    const SS_CENTER: u32 = 1;
    const COLOR_WINDOW_BRUSH: isize = 5 + 1; // COLOR_WINDOW + 1, the system brush convention

    pub fn wait(rx: &mpsc::Receiver<Msg>) -> Result<(PathBuf, String, Outcome), Error> {
        // Most launches reuse the unpacked copy and finish well inside the wait, so no window ever shows.
        let mut latest = (0u64, 0u64);
        let deadline = std::time::Instant::now() + PROGRESS_AFTER;
        let quiet = no_gui();
        loop {
            let left = if quiet { Duration::from_secs(3600) } else { deadline.saturating_duration_since(std::time::Instant::now()) };
            match rx.recv_timeout(left) {
                Ok(Msg::Done(r)) => return r,
                Ok(Msg::Progress(d, t)) => latest = (d, t),
                Err(mpsc::RecvTimeoutError::Timeout) if quiet => {}
                Err(mpsc::RecvTimeoutError::Timeout) => break,
                Err(mpsc::RecvTimeoutError::Disconnected) => {
                    return Err(Error("The unpacker stopped unexpectedly.".into()));
                }
            }
        }
        // A small titled window with a one-line STATIC child, updated on a 100 ms timer by this thread.
        let (frame, text) = unsafe { open() };
        let timer = unsafe { SetTimer(std::ptr::null_mut(), 0, 100, None) };
        let mut shown_pct = u64::MAX;
        let mut msg: MSG = unsafe { std::mem::zeroed() };
        let result = loop {
            let mut done = None;
            loop {
                match rx.try_recv() {
                    Ok(Msg::Progress(d, t)) => latest = (d, t),
                    Ok(Msg::Done(r)) => {
                        done = Some(r);
                        break;
                    }
                    Err(mpsc::TryRecvError::Empty) => break,
                    Err(mpsc::TryRecvError::Disconnected) => {
                        done = Some(Err(Error("The unpacker stopped unexpectedly.".into())));
                        break;
                    }
                }
            }
            if let Some(r) = done {
                break r;
            }
            let pct = percent(latest.0, latest.1);
            if pct != shown_pct && !text.is_null() {
                shown_pct = pct;
                let t = wide(&format!("Unpacking FFX Unity (first run only)… {pct}%"));
                unsafe { SetWindowTextW(text, t.as_ptr()) };
            }
            if unsafe { GetMessageW(&mut msg, std::ptr::null_mut(), 0, 0) } <= 0 {
                break rx
                    .recv()
                    .map_err(|_| Error("The unpacker stopped unexpectedly.".into()))
                    .and_then(|m| match m {
                        Msg::Done(r) => r,
                        Msg::Progress(..) => Err(Error("The unpacker stopped unexpectedly.".into())),
                    });
            }
            unsafe {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        };
        unsafe {
            KillTimer(std::ptr::null_mut(), timer);
            if !frame.is_null() {
                DestroyWindow(frame);
            }
        }
        result
    }

    unsafe fn open() -> (HWND, HWND) {
        unsafe {
            let inst = GetModuleHandleW(std::ptr::null());
            let class = wide("FFXULauncherProgress");
            let wc = WNDCLASSW {
                style: 0,
                lpfnWndProc: Some(DefWindowProcW),
                cbClsExtra: 0,
                cbWndExtra: 0,
                hInstance: inst,
                hIcon: std::ptr::null_mut(),
                hCursor: LoadCursorW(std::ptr::null_mut(), IDC_ARROW),
                hbrBackground: COLOR_WINDOW_BRUSH as _,
                lpszMenuName: std::ptr::null(),
                lpszClassName: class.as_ptr(),
            };
            RegisterClassW(&wc);
            let title = wide(TITLE);
            let frame = CreateWindowExW(
                WS_EX_TOPMOST,
                class.as_ptr(),
                title.as_ptr(),
                WS_OVERLAPPED | WS_CAPTION | WS_VISIBLE,
                CW_USEDEFAULT,
                CW_USEDEFAULT,
                440,
                110,
                std::ptr::null_mut(),
                std::ptr::null_mut(),
                inst,
                std::ptr::null(),
            );
            if frame.is_null() {
                return (frame, frame);
            }
            let stat = wide("STATIC");
            let empty = wide("");
            let text = CreateWindowExW(
                0,
                stat.as_ptr(),
                empty.as_ptr(),
                WS_CHILD | WS_VISIBLE | SS_CENTER,
                10,
                24,
                404,
                24,
                frame,
                std::ptr::null_mut(),
                inst,
                std::ptr::null(),
            );
            (frame, text)
        }
    }

    pub fn error(text: &str) {
        // A windows-subsystem program has no console, but stderr still reaches a redirect or a pipe.
        eprintln!("{TITLE}: {text}");
        if no_gui() {
            return;
        }
        let t = wide(text);
        let c = wide(TITLE);
        unsafe { MessageBoxW(std::ptr::null_mut(), t.as_ptr(), c.as_ptr(), MB_OK | MB_ICONERROR) };
    }
}
