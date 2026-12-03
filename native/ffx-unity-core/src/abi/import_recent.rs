// SPDX-License-Identifier: MIT OR Apache-2.0
//! B8's loading screen: the classic importer's recent work, for "Preparing the next area".
use super::Buf;
use super::classic::{archive_bytes, boundary};
use crate::classic::classic;
use serde_json::json;

/// The latest classic imports (at most 256, oldest first) as UTF-8 JSON rows
/// `{"seq": n, "kind": "map"|"map2d"|"chr"|"chr-motions", "name": "...", "state": "asked"|"running"|"done"|"failed"}`.
/// Safe on any thread; an empty array before the archive is open.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_recent(out: *mut Buf) -> i32 {
    boundary(0, || {
        let rows: Vec<_> = classic()
            .recent()
            .into_iter()
            .map(|r| json!({ "seq": r.seq, "kind": r.kind.name(), "name": r.name, "state": r.state.name() }))
            .collect();
        // SAFETY: The caller supplies one writable result slot, or null (then 0).
        unsafe { archive_bytes(out, serde_json::Value::Array(rows).to_string().into_bytes()) }
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn recent_is_an_empty_array_before_the_archive_opens() {
        let mut out = Buf::default();
        assert_eq!(unsafe { ffxu_classic_recent(&mut out) }, 1);
        let rows: serde_json::Value = serde_json::from_slice(unsafe {
            std::slice::from_raw_parts(out.ptr, out.len as usize)
        })
        .unwrap();
        assert!(rows.is_array());
        assert_eq!(unsafe { ffxu_classic_recent(std::ptr::null_mut()) }, 0);
    }
}
