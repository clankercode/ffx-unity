// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx; see THIRD-PARTY-NOTICES.md.

//! Unity's real-time callback: stereo interleaved at the host's fixed rate.
use crate::platform::{AUDIO_RATE, Bridge};
use std::sync::Arc;

pub(crate) fn latency(queued: usize, mean_queued: usize) -> (f64, f64) {
    let ms = |n| 1000.0 * f64::from(u32::try_from(n).unwrap_or(u32::MAX)) / f64::from(AUDIO_RATE);
    (ms(queued), ms(mean_queued))
}

pub(crate) unsafe fn pull(bridge: Option<&Arc<Bridge>>, dst: *mut f32, frames: i32) -> i32 {
    let Ok(frames) = usize::try_from(frames) else {
        return 0;
    };
    let Some(len) = frames.checked_mul(2) else {
        return 0;
    };
    if len == 0 || dst.is_null() || len > isize::MAX as usize / size_of::<f32>() {
        return 0;
    }
    // SAFETY: Unity provides a writable, properly aligned stereo buffer.
    let out = unsafe { std::slice::from_raw_parts_mut(dst, len) };
    match bridge {
        Some(bridge) => i32::try_from(bridge.audio.fill(out)).unwrap_or(0),
        None => {
            out.fill(0.0);
            0
        }
    }
}
