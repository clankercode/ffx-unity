// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B419, mimic-look): the C ABI of `crate::mesh_matrices`.
//
// Header block: native/include/ffx_unity_mesh_matrices.h.

//! Off-world character slots and `graphicAddMeshMatrix` draws.
use super::{Buf, with_game};
use crate::game::Game;

/// The off-world character slots (`ClassCharacter +0x20 != 0`) and extra mesh
/// instances pushed through `graphicAddMeshMatrix` as of `update` (the snapshot
/// the caller draws; negative: the newest), in `crate::mesh_matrices::encode_into`'s
/// encoding; 0 with an empty buffer when none was recorded for that update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mesh_matrices(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::mesh_matrices::copy_into(u32::try_from(update).ok(), &mut g.mesh_matrices);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.mesh_matrices);
            i32::from(!out.ptr.is_null())
        })
    }
}
