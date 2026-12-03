//! DirectInput scan codes arrive from Unity, not translated from virtual keys.
//! Common codes: Esc 01, Enter 1c, Space 39, arrows c8/d0/cb/cd.

pub(crate) fn scan_code(scan: i64) -> Option<u8> {
    u8::try_from(scan).ok()
}
