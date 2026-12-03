use std::path::PathBuf;
use std::process::Command;

fn main() {
    let upstream = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../upstream/ffx-rust");
    let output = Command::new("git")
        .args(["rev-parse", "HEAD"])
        .current_dir(&upstream)
        .output()
        .ok()
        .filter(|o| o.status.success());
    let commit = output
        .as_ref()
        .and_then(|o| std::str::from_utf8(&o.stdout).ok())
        .unwrap_or("unknown")
        .trim();
    println!("cargo::rustc-env=FFX_RUST_COMMIT={commit}");
    println!("cargo::rerun-if-changed=../../upstream/ffx-rust/.git/HEAD");
    println!("cargo::rerun-if-changed=../../upstream/ffx-rust/.git/refs");
    println!("cargo::rerun-if-changed=../../.git/index");
    // ffx-host's heap can say where its last block ends once it splits and joins its blocks (`Heap::used`,
    // docs/upstream/ffx-host-resource-leak.md). A walk of the blocks no longer finds that place then, so
    // `ffxu_host_memory` asks the heap instead (`abi/diagnostics.rs`).
    println!("cargo::rustc-check-cfg=cfg(ffx_host_heap_used)");
    println!("cargo::rerun-if-changed=../../upstream/ffx-rust/crates/ffx-host/src/imports.rs");
    let imports = upstream.join("crates/ffx-host/src/imports.rs");
    if std::fs::read_to_string(imports).is_ok_and(|s| s.contains("pub fn used(&self) -> u32")) {
        println!("cargo::rustc-cfg=ffx_host_heap_used");
    }
    println!("cargo::rerun-if-changed=tests/smoke.c");
    println!("cargo::rerun-if-changed=../include");
    if std::env::var_os("HOST") == std::env::var_os("TARGET") {
        cc::Build::new()
            .include("../include")
            .file("tests/smoke.c")
            .warnings_into_errors(true)
            .compile("ffxu_c_smoke");
    }
}
