// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lanes B138, B232): delegate to `ffx_import::test_support` so every game-gated native
// test across the workspace reports skips to `FFXU_TEST_SKIPS` and fails on a missing configured
// `FFX_GAME_DIR` in one place.

pub use ffx_import::test_support::{game_dir, skipped};

/// Whether this process runs the unit test `name` (its full path) alone. If not, runs it in a process of its own and
/// asserts that it passed. For tests that change what the whole library shares.
pub fn alone(name: &str) -> bool {
    const CHILD: &str = "FFXU_UNIT_TEST_ALONE";
    if std::env::var(CHILD).is_ok_and(|v| v == name) {
        return true;
    }
    let status = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--exact", name, "--nocapture", "--test-threads=1"])
        .env(CHILD, name)
        .status()
        .unwrap();
    assert!(status.success(), "{name}: {status}");
    false
}

/// Builds a minimal in-process `ffx_host::exec::Exec` over a synthetic PE32
/// image (`0x0040_0000..0x0277_d000` zeroed in the arena) with `table`, without
/// needing `FFX.exe` on disk. Used by hook unit tests to exercise real
/// `Table::chain` dispatch and `ffx-rust` ports.
pub fn test_exec(table: ffx_host::table::Table) -> ffx_host::exec::Exec {
    use std::sync::Arc;
    let mut pe = vec![0u8; 0x180];
    pe[0..2].copy_from_slice(b"MZ");
    pe[0x3c..0x40].copy_from_slice(&0x40u32.to_le_bytes());
    pe[0x40..0x44].copy_from_slice(b"PE\0\0");
    // COFF header at 0x44 (20 bytes): x86, 0 sections, 0xe0 optional header
    pe[0x44..0x46].copy_from_slice(&0x014cu16.to_le_bytes());
    pe[0x54..0x56].copy_from_slice(&0x00e0u16.to_le_bytes());
    pe[0x56..0x58].copy_from_slice(&0x0102u16.to_le_bytes());
    // Optional header PE32 at 0x58
    let opt = 0x58;
    pe[opt..opt + 2].copy_from_slice(&0x010bu16.to_le_bytes());
    pe[opt + 0x1c..opt + 0x20].copy_from_slice(&ffx_bridge::IMAGE_BASE.to_le_bytes());
    pe[opt + 0x20..opt + 0x24].copy_from_slice(&0x1000u32.to_le_bytes());
    pe[opt + 0x24..opt + 0x28].copy_from_slice(&0x200u32.to_le_bytes());
    pe[opt + 0x38..opt + 0x3c].copy_from_slice(&ffx_host::image::SIZE_OF_IMAGE.to_le_bytes());
    pe[opt + 0x3c..opt + 0x40].copy_from_slice(&0x180u32.to_le_bytes());
    pe[opt + 0x5c..opt + 0x60].copy_from_slice(&16u32.to_le_bytes());

    let arena = Arc::new(ffx_host::arena::Arena::new().expect("arena"));
    let img = ffx_host::image::load(&arena, &pe).expect("synthetic PE");
    let shared = ffx_host::exec::Shared::new(
        arena,
        img,
        Vec::new(),
        table,
        ffx_host::files::Files::new(&std::env::temp_dir()),
    )
    .expect("shared");
    ffx_host::exec::Exec::new(shared).expect("exec")
}
