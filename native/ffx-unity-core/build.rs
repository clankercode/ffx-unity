use std::path::{Path, PathBuf};
use std::process::Command;

/// Locate the `ffx-rust` directory actually compiled for `ffx-host`:
/// 1. the `ffx-host` patch path in `native/.cargo/config.toml` (authoritative for Cargo,
///    always written as an absolute path by `tools/ffx-rust-source.sh --write-config`),
/// 2. `FFX_RUST_DIR` if `config.toml` is absent,
/// 3. the unpatched submodule `upstream/ffx-rust`.
fn active_ffx_rust_dir(manifest_dir: &Path, upstream: &Path) -> PathBuf {
    let cargo_cfg = manifest_dir.join("../.cargo/config.toml");
    if let Ok(text) = std::fs::read_to_string(&cargo_cfg) {
        for line in text.lines() {
            let trimmed = line.trim();
            if let Some(rest) = trimmed.strip_prefix("ffx-host")
                && rest.starts_with([' ', '\t', '='])
                && let Some(start) = rest.find("path = \"")
                && let Some(end) = rest[start + "path = \"".len()..].find('"')
            {
                let host_path = &rest[start + "path = \"".len()..][..end];
                if let Some(root) = Path::new(host_path).parent().and_then(Path::parent) {
                    return root.to_path_buf();
                }
            }
        }
    }
    if let Some(dir) = std::env::var_os("FFX_RUST_DIR").filter(|v| !v.is_empty()) {
        return PathBuf::from(dir);
    }
    upstream.to_path_buf()
}

/// Resolve a Git metadata path from the repository that owns it. A worktree's `.git` is a file, so a
/// literal `.git/index` (or an upstream clone's path, when the submodule is a link file) need not exist;
/// watching a missing path makes Cargo rerun this script on every build.
fn git_path(repo: &Path, name: &str) -> Option<PathBuf> {
    let output = Command::new("git")
        .args(["rev-parse", "--git-path", name])
        .current_dir(repo)
        .output()
        .ok()
        .filter(|o| o.status.success())?;
    let path = std::str::from_utf8(&output.stdout).ok()?.trim();
    if path.is_empty() {
        return None;
    }
    let path = PathBuf::from(path);
    Some(if path.is_absolute() { path } else { repo.join(path) })
}

fn main() {
    let manifest_dir = PathBuf::from(env!("CARGO_MANIFEST_DIR"));
    let upstream = manifest_dir.join("../../upstream/ffx-rust");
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
    // This script reads no state from the checkout's own Git index, so don't watch it. A worktree's
    // `.git` is a file, which made the old literal `../../.git/index` nonexistent and forced Cargo to
    // rerun this script on every build. Upstream's metadata is different: it supplies the embedded
    // commit and the symbol table, so resolve those paths for checkouts and worktrees alike (the
    // worktree copies are clones, and a submodule's .git can be a link file).
    for name in ["HEAD", "refs", "packed-refs"] {
        if let Some(path) = git_path(&upstream, name).filter(|p| p.exists()) {
            println!("cargo::rerun-if-changed={}", path.display());
        }
    }
    // ffx-host's heap can say where its last block ends once it splits and joins its blocks (`Heap::used`,
    // docs/upstream/ffx-host-resource-leak.md). A walk of the blocks no longer finds that place then, so
    // `ffxu_host_memory` asks the heap instead (`abi/diagnostics.rs`).
    println!("cargo::rustc-check-cfg=cfg(ffx_host_heap_used)");
    println!("cargo::rerun-if-env-changed=FFX_RUST_DIR");
    println!("cargo::rerun-if-changed=../.cargo/config.toml");
    let active = active_ffx_rust_dir(&manifest_dir, &upstream);
    // Say which carried patches are in: a patched copy is .build/ffx-rust-patched/<rev>-<patch hash>
    // (tools/ffx-rust-source.sh), so `ffxu_version` reads e.g. "<commit>+patched-3961ab61f9cb".
    let patched_ready = active.join(".ffxu-patched-ready");
    let patches = active
        .file_name()
        .and_then(|n| n.to_str())
        .filter(|_| patched_ready.is_file())
        .and_then(|n| n.rsplit_once('-'))
        .map_or_else(|| "+unpatched".to_owned(), |(_, hash)| format!("+patched-{hash}"));
    println!("cargo::rustc-env=FFX_RUST_COMMIT={commit}{patches}");
    if patched_ready.exists() {
        println!("cargo::rerun-if-changed={}", patched_ready.display());
    }
    let imports = active.join("crates/ffx-host/src/imports.rs");
    println!("cargo::rerun-if-changed={}", imports.display());
    if std::fs::read_to_string(&imports).is_ok_and(|s| s.contains("pub fn used(&self) -> u32")) {
        println!("cargo::rustc-cfg=ffx_host_heap_used");
    }
    // Lane B68 (atel-view): compact address -> name table of .text functions from symbols/ffx.sym
    // (strips comments; used lazily by ffxu_atel_disasm to name native function handlers).
    let sym_path = {
        let p = active.join("symbols/ffx.sym");
        if p.is_file() {
            p
        } else {
            upstream.join("symbols/ffx.sym")
        }
    };
    println!("cargo::rerun-if-changed={}", sym_path.display());
    let out_dir = PathBuf::from(std::env::var_os("OUT_DIR").expect("OUT_DIR"));
    let mut compact = String::new();
    if let Ok(sym_text) = std::fs::read_to_string(&sym_path) {
        use std::fmt::Write as _;
        for line in sym_text.lines() {
            let head = line.split('#').next().unwrap_or("");
            let mut words = head.split_whitespace();
            let (Some(addr_s), Some(kind), Some(name)) = (words.next(), words.next(), words.next())
            else {
                continue;
            };
            if kind != "function" {
                continue;
            }
            let Ok(addr) = u32::from_str_radix(addr_s.trim_start_matches("0x"), 16) else {
                continue;
            };
            if (0x0040_1000..0x00b0_bc00).contains(&addr) {
                let _ = writeln!(compact, "{addr:08x}\t{name}");
            }
        }
    }
    std::fs::write(out_dir.join("ffx_symbols.tsv"), compact).expect("write ffx_symbols.tsv");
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
