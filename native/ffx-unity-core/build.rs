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
