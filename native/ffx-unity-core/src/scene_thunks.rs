//! Scene global-dispatch thunks missing from the pinned ffx-rust function table (lane B220).
//!
//! `YnMapChain_clearBit0_0091a200` / `YnMapChain_setBit0_0091a220` (Atel natives `0x802d` /
//! `0x802c`, ported in `ffx_prender::m5m_b::chain_bit0`) tail-call two `mov ecx, [g_PhyreScene];
//! jmp <method>` thunks (`0x00638f50` / `0x00638f80`) whose targets
//! (`PhyreScene_resetMapObjects_0065f0e0` / `PhyreScene_linkMapObjects_0066f380`) are already
//! ported, while the thunks themselves were never registered in `ffx_host::ports::table()`.
//!
//! Without Unicorn, reaching the Farplane entrance (`ikai01`, map 257, story 1132) calls native
//! `0x802d` -> `0x00638f50` and stops the game thread at an unported address.

use std::sync::atomic::{AtomicBool, Ordering};

use ffx_bridge::Mem;
use ffx_host::exec::Exec;
use ffx_host::table::{Args, Conv, Entry, Port, Ret, Table};

static LOGGED_CLEAR: AtomicBool = AtomicBool::new(false);
static LOGGED_SET: AtomicBool = AtomicBool::new(false);

/// `g_PhyreScene`, the scene singleton pointer (`ffx_prender::glue::SCENE`).
pub const G_PHYRE_SCENE: u32 = 0x00cc_b9d8;
/// Thunk `mov ecx, [g_PhyreScene]; jmp PhyreScene_resetMapObjects_0065f0e0` (`ffx_prender::m5m_b::SCENE_CALL_CLEAR`).
pub const SCENE_CALL_CLEAR: u32 = 0x0063_8f50;
/// Thunk `mov ecx, [g_PhyreScene]; jmp PhyreScene_linkMapObjects_0066f380` (`ffx_prender::m5m_b::SCENE_CALL_SET`).
pub const SCENE_CALL_SET: u32 = 0x0063_8f80;
/// Target of [`SCENE_CALL_CLEAR`]: `PhyreScene_resetMapObjects_0065f0e0` (thiscall, 0 stack words).
pub const RESET_MAP_OBJECTS: u32 = 0x0065_f0e0;
/// Target of [`SCENE_CALL_SET`]: `PhyreScene_linkMapObjects_0066f380` (thiscall, 0 stack words).
pub const LINK_MAP_OBJECTS: u32 = 0x0066_f380;

pub fn register(table: &mut Table) {
    assert!(
        table.get(RESET_MAP_OBJECTS).is_some(),
        "missing target PhyreScene_resetMapObjects_0065f0e0 ({RESET_MAP_OBJECTS:#x})"
    );
    assert!(
        table.get(LINK_MAP_OBJECTS).is_some(),
        "missing target PhyreScene_linkMapObjects_0066f380 ({LINK_MAP_OBJECTS:#x})"
    );
    table.register(
        SCENE_CALL_CLEAR,
        Entry {
            name: "PhyreScene_resetMapObjects_thunk_00638f50",
            conv: Conv::Cdecl,
            words: 0,
            port: Port::Exec(scene_call_clear),
        },
    );
    table.register(
        SCENE_CALL_SET,
        Entry {
            name: "PhyreScene_linkMapObjects_thunk_00638f80",
            conv: Conv::Cdecl,
            words: 0,
            port: Port::Exec(scene_call_set),
        },
    );
}

/// Memory and thiscall dispatch seam so the thunks can be tested without booting the game.
trait ThunkHost {
    fn read_word(&mut self, at: u32) -> u32;
    fn call_thiscall(&mut self, target: u32, ecx: u32) -> Ret;
}

impl ThunkHost for Exec {
    fn read_word(&mut self, at: u32) -> u32 {
        self.mem().read(at)
    }

    fn call_thiscall(&mut self, target: u32, ecx: u32) -> Ret {
        let args = Args {
            ecx,
            ..Args::default()
        };
        self.call(target, Conv::Thiscall, &args)
            .unwrap_or(Ret::eax(0))
    }
}

/// Loads `ecx = [global]` and forwards to `target` as a 0-word `thiscall`; returns `0` when the
/// global pointer is null.
fn call_on_global(host: &mut impl ThunkHost, global: u32, target: u32) -> Ret {
    let scene = host.read_word(global);
    if scene == 0 {
        return Ret::eax(0);
    }
    host.call_thiscall(target, scene)
}

fn scene_call_clear(e: &mut Exec, _args: &Args) -> Ret {
    let scene: u32 = e.mem().read(G_PHYRE_SCENE);
    if !LOGGED_CLEAR.swap(true, Ordering::Relaxed) {
        eprintln!("ffx: scene_thunk {SCENE_CALL_CLEAR:#010x} -> resetMapObjects (scene={scene:#010x})");
    }
    call_on_global(e, G_PHYRE_SCENE, RESET_MAP_OBJECTS)
}

fn scene_call_set(e: &mut Exec, _args: &Args) -> Ret {
    let scene: u32 = e.mem().read(G_PHYRE_SCENE);
    if !LOGGED_SET.swap(true, Ordering::Relaxed) {
        eprintln!("ffx: scene_thunk {SCENE_CALL_SET:#010x} -> linkMapObjects (scene={scene:#010x})");
    }
    call_on_global(e, G_PHYRE_SCENE, LINK_MAP_OBJECTS)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::{BTreeMap, BTreeSet, HashMap};
    use std::path::{Path, PathBuf};

    struct FakeHost {
        words: HashMap<u32, u32>,
        calls: Vec<(u32, u32)>,
        ret: u32,
    }

    impl FakeHost {
        fn new(scene: u32, ret: u32) -> Self {
            let mut words = HashMap::new();
            words.insert(G_PHYRE_SCENE, scene);
            Self {
                words,
                calls: Vec::new(),
                ret,
            }
        }
    }

    impl ThunkHost for FakeHost {
        fn read_word(&mut self, at: u32) -> u32 {
            self.words.get(&at).copied().unwrap_or(0)
        }

        fn call_thiscall(&mut self, target: u32, ecx: u32) -> Ret {
            self.calls.push((target, ecx));
            Ret::eax(self.ret)
        }
    }

    #[test]
    fn clear_thunk_calls_reset_with_fake_scene_and_skips_null() {
        let mut live = FakeHost::new(0x1234_5678, 0x42);
        let r = call_on_global(&mut live, G_PHYRE_SCENE, RESET_MAP_OBJECTS);
        assert_eq!(r.eax, 0x42);
        assert_eq!(live.calls, vec![(RESET_MAP_OBJECTS, 0x1234_5678)]);

        let mut null = FakeHost::new(0, 0x42);
        let r = call_on_global(&mut null, G_PHYRE_SCENE, RESET_MAP_OBJECTS);
        assert_eq!(r.eax, 0);
        assert!(null.calls.is_empty());
    }

    #[test]
    fn set_thunk_calls_link_with_fake_scene_and_skips_null() {
        let mut live = FakeHost::new(0x0abc_def0, 0x99);
        let r = call_on_global(&mut live, G_PHYRE_SCENE, LINK_MAP_OBJECTS);
        assert_eq!(r.eax, 0x99);
        assert_eq!(live.calls, vec![(LINK_MAP_OBJECTS, 0x0abc_def0)]);

        let mut null = FakeHost::new(0, 0x99);
        let r = call_on_global(&mut null, G_PHYRE_SCENE, LINK_MAP_OBJECTS);
        assert_eq!(r.eax, 0);
        assert!(null.calls.is_empty());
    }

    #[test]
    fn register_adds_both_scene_thunks_to_host_table() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(SCENE_CALL_CLEAR).is_none(),
            "upstream table already has {SCENE_CALL_CLEAR:#x}; drop local workaround"
        );
        assert!(
            table.get(SCENE_CALL_SET).is_none(),
            "upstream table already has {SCENE_CALL_SET:#x}; drop local workaround"
        );
        register(&mut table);
        let clear = table.get(SCENE_CALL_CLEAR).expect("clear thunk registered");
        let set = table.get(SCENE_CALL_SET).expect("set thunk registered");
        assert_eq!(clear.conv, Conv::Cdecl);
        assert_eq!(clear.words, 0);
        assert_eq!(set.conv, Conv::Cdecl);
        assert_eq!(set.words, 0);
    }

    // ---- Missing call-target census (lane B220, Fix the class) ----

    fn ffx_rust_root() -> PathBuf {
        if let Some(dir) = std::env::var_os("FFX_RUST_DIR") {
            let p = PathBuf::from(dir);
            if p.join("crates/ffx-host-ports/Cargo.toml").is_file() {
                return p;
            }
        }
        Path::new(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .unwrap()
            .parent()
            .unwrap()
            .join("upstream/ffx-rust")
    }

    fn strip_line_comments_and_tests(raw: &str) -> String {
        let cut = raw.find("#[cfg(test)]").unwrap_or(raw.len());
        let mut out = String::with_capacity(cut);
        for line in raw[..cut].lines() {
            if let Some(i) = line.find("//") {
                out.push_str(&line[..i]);
            } else {
                out.push_str(line);
            }
            out.push('\n');
        }
        out
    }

    fn parse_hex_u32(s: &str) -> Option<u32> {
        let body = s.strip_prefix("0x").or_else(|| s.strip_prefix("0X"))?;
        let clean: String = body.chars().filter(|&c| c != '_').collect();
        u32::from_str_radix(&clean, 16).ok()
    }

    fn collect_rs_files(dir: &Path, out: &mut Vec<PathBuf>) {
        let Ok(entries) = std::fs::read_dir(dir) else {
            return;
        };
        for entry in entries.flatten() {
            let p = entry.path();
            if p.is_dir() {
                collect_rs_files(&p, out);
            } else if p.extension().is_some_and(|e| e == "rs") {
                out.push(p);
            }
        }
    }

    fn parse_const_u32s(code: &str, out: &mut HashMap<String, u32>) {
        // Matches `const NAME: u32 = 0x...;` and `const NAME: Thunk = Thunk { ..., target: 0x..., ... };`
        let bytes = code.as_bytes();
        let mut i = 0;
        while let Some(pos) = code[i..].find("const ") {
            let start = i + pos + 6;
            i = start;
            if start > 6 && bytes[start - 7].is_ascii_alphanumeric() {
                continue;
            }
            let rest = &code[start..];
            let name_len = rest
                .bytes()
                .take_while(|b| b.is_ascii_alphanumeric() || *b == b'_')
                .count();
            if name_len == 0 {
                continue;
            }
            let name = &rest[..name_len];
            let after_name = rest[name_len..].trim_start();
            let Some(after_colon) = after_name.strip_prefix(':') else {
                continue;
            };
            let after_colon = after_colon.trim_start();
            if let Some(after_ty) = after_colon.strip_prefix("u32") {
                let after_ty = after_ty.trim_start();
                if let Some(after_eq) = after_ty.strip_prefix('=') {
                    let rhs = after_eq.trim_start();
                    let tok_len = rhs
                        .bytes()
                        .take_while(|b| b.is_ascii_hexdigit() || *b == b'x' || *b == b'X' || *b == b'_')
                        .count();
                    if let Some(val) = parse_hex_u32(&rhs[..tok_len]) {
                        out.insert(name.to_owned(), val);
                    }
                }
            } else if after_colon.starts_with("Thunk")
                && let Some(end) = after_colon.find(';')
                && let Some(tpos) = after_colon[..end].find("target:")
            {
                let rhs = after_colon[tpos + 7..end].trim_start();
                let tok_len = rhs
                    .bytes()
                    .take_while(|b| b.is_ascii_hexdigit() || *b == b'x' || *b == b'X' || *b == b'_')
                    .count();
                if let Some(val) = parse_hex_u32(&rhs[..tok_len]) {
                    out.insert(format!("{name}.target"), val);
                }
            }
        }
    }

    fn split_top_level_args(s: &str) -> Vec<&str> {
        let mut out = Vec::new();
        let mut depth = 0i32;
        let mut start = 0;
        for (idx, b) in s.bytes().enumerate() {
            match b {
                b'(' | b'[' | b'{' => depth += 1,
                b')' | b']' | b'}' => {
                    if depth == 0 {
                        out.push(s[start..idx].trim());
                        return out;
                    }
                    depth -= 1;
                }
                b',' if depth == 0 => {
                    out.push(s[start..idx].trim());
                    start = idx + 1;
                }
                _ => {}
            }
        }
        out
    }

    fn resolve_token(tok: &str, file_consts: &HashMap<String, u32>, crate_consts: &HashMap<String, u32>) -> Option<u32> {
        let tok = tok.trim();
        if let Some(v) = parse_hex_u32(tok) {
            return Some(v);
        }
        let short = tok.rsplit("::").next().unwrap_or(tok);
        file_consts.get(short).or_else(|| crate_consts.get(short)).copied()
    }

    fn scan_call_targets(
        code: &str,
        file_consts: &HashMap<String, u32>,
        crate_consts: &HashMap<String, u32>,
        rel: &str,
        out: &mut BTreeMap<u32, Vec<String>>,
    ) {
        // (callee token ending just before `(`, indices of target argument(s))
        const HELPERS: &[(&str, &[usize])] = &[
            ("call_sym(", &[0]),
            ("call_sym_u64(", &[0]),
            ("call_sym_st0(", &[0]),
            ("call_sym_st0_f64(", &[0]),
            ("call_sym_wide(", &[0]),
            ("cdecl(", &[1]),
            ("thiscall(", &[1]),
            ("this_call(", &[1]),
            ("stdcall(", &[1]),
            ("fastcall(", &[1]),
            ("on_global(", &[2]),
            ("on_instance(", &[1, 2]),
            ("instance(", &[1]),
            ("scene_call(", &[1]),
            ("method(", &[1]),
            ("forward(", &[1]),
            ("forward1(", &[1]),
            ("tail_dtor(", &[1]),
            ("destruct_with(", &[2]),
            ("call_at(", &[1]),
            ("call(", &[1]),
        ];

        let bytes = code.as_bytes();
        for &(pat, arg_idxs) in HELPERS {
            let mut pos = 0;
            while let Some(rel_idx) = code[pos..].find(pat) {
                let start = pos + rel_idx;
                pos = start + pat.len();
                // Require an identifier boundary before the helper name
                if start > 0 {
                    let prev = bytes[start - 1];
                    if prev.is_ascii_alphanumeric() || prev == b'_' {
                        continue;
                    }
                    // For `call(`, distinguish `h.call(sym, ...)` (arg 0) vs `call(h, sym, ...)` (arg 1)
                    if pat == "call(" && prev == b'.' {
                        let args = split_top_level_args(&code[pos..]);
                        if let Some(&arg) = args.first()
                            && let Some(addr) = resolve_token(arg, file_consts, crate_consts)
                            && (0x0040_1000..0x00b0_c000).contains(&addr)
                        {
                            out.entry(addr).or_default().push(format!("{rel} (.call {arg})"));
                        }
                        continue;
                    }
                }
                let args = split_top_level_args(&code[pos..]);
                for &idx in arg_idxs {
                    if let Some(&arg) = args.get(idx)
                        && let Some(addr) = resolve_token(arg, file_consts, crate_consts)
                        && (0x0040_1000..0x00b0_c000).contains(&addr)
                    {
                        out.entry(addr)
                            .or_default()
                            .push(format!("{rel} ({}{arg})", &pat[..pat.len() - 1]));
                    }
                }
            }
        }
    }

    /// Minimal read-only PE `.text` view of `FFX.exe` for resolving jump thunks, leaves, and
    /// `mov ecx, [global]; jmp` thunks without starting Unicorn.
    struct ExeText {
        va_start: u32,
        bytes: Vec<u8>,
    }

    impl ExeText {
        fn load(exe_path: &Path) -> Option<Self> {
            let data = std::fs::read(exe_path).ok()?;
            if data.len() < 0x40 {
                return None;
            }
            let pe = u32::from_le_bytes(data[0x3c..0x40].try_into().ok()?) as usize;
            let num_sec = u16::from_le_bytes(data[pe + 6..pe + 8].try_into().ok()?) as usize;
            let opt_size = u16::from_le_bytes(data[pe + 20..pe + 22].try_into().ok()?) as usize;
            let image_base = u32::from_le_bytes(data[pe + 24 + 28..pe + 24 + 32].try_into().ok()?);
            let sec_off = pe + 24 + opt_size;
            for i in 0..num_sec {
                let o = sec_off + i * 40;
                if &data[o..o + 5] == b".text" {
                    let vaddr = u32::from_le_bytes(data[o + 12..o + 16].try_into().ok()?);
                    let rsize = u32::from_le_bytes(data[o + 16..o + 20].try_into().ok()?) as usize;
                    let rptr = u32::from_le_bytes(data[o + 20..o + 24].try_into().ok()?) as usize;
                    return Some(Self {
                        va_start: image_base + vaddr,
                        bytes: data[rptr..rptr + rsize].to_vec(),
                    });
                }
            }
            None
        }

        fn slice(&self, va: u32, len: usize) -> Option<&[u8]> {
            let off = va.checked_sub(self.va_start)? as usize;
            self.bytes.get(off..off + len)
        }

        fn is_code(&self, va: u32) -> bool {
            self.slice(va, 1).is_some()
        }

        /// Mirrors `ffx_host::exec::Shared::resolve_call` (jmp rel32 and jmp [iat]).
        fn resolve(&self, table: &Table, va: u32) -> (u32, &'static str) {
            let mut at = va;
            for _ in 0..8 {
                if table.get(at).is_some() {
                    return (at, "table");
                }
                if let Some(b) = self.slice(at, 6)
                    && b[0] == 0xff
                    && b[1] == 0x25
                {
                    return (at, "import_thunk");
                }
                if let Some(b) = self.slice(at, 5)
                    && b[0] == 0xe9
                {
                    let rel = i32::from_le_bytes([b[1], b[2], b[3], b[4]]);
                    at = at.wrapping_add(5).wrapping_add_signed(rel);
                    continue;
                }
                break;
            }
            if self.is_leaf_or_store_wrapper(at) {
                return (at, "leaf");
            }
            (at, "missing")
        }

        fn is_leaf_or_store_wrapper(&self, va: u32) -> bool {
            let Some(b) = self.slice(va, 16) else {
                return false;
            };
            let ret_at = |i: usize| b[i] == 0xc3 || b[i] == 0xc2;
            let leaf = b[0] == 0xc3
                || b[0] == 0xc2
                || (b[0] == 0x33 && b[1] == 0xc0 && ret_at(2))
                || (b[0] == 0x83 && b[1] == 0xc8 && b[2] == 0xff && ret_at(3))
                || (b[0] == 0xb0 && ret_at(2))
                || (b[0] == 0xb8 && ret_at(5))
                || (b[0] == 0xa1 && ret_at(5))
                || (b[0] == 0x8b && b[1] == 0x01 && ret_at(2))
                || (b[0] == 0x8b && b[1] == 0x41 && ret_at(3))
                || (b[0] == 0x8a && b[1] == 0x01 && ret_at(2))
                || (b[0] == 0x8a && b[1] == 0x41 && ret_at(3))
                || (b[0] == 0x8b && b[1] == 0xc1 && ret_at(2))
                || (b[0] == 0x8d && b[1] == 0x41 && ret_at(3))
                || (b[0] == 0x8d && b[1] == 0x81 && ret_at(6));
            if leaf {
                return true;
            }
            if b[..6] == [0x55, 0x8b, 0xec, 0x8b, 0x45, 0x08] {
                let ret_ebp = |i: usize| b[i] == 0x5d && (b[i + 1] == 0xc3 || b[i + 1] == 0xc2);
                if ret_ebp(6)
                    || (b[6] == 0x83 && b[7] == 0xc0 && ret_ebp(9))
                    || (b[6] == 0x05 && ret_ebp(11))
                {
                    return true;
                }
            }
            if let Some(s) = self.slice(va, 23)
                && s[..7] == [0x55, 0x8b, 0xec, 0xff, 0x75, 0x08, 0xe8]
                && s[11..23]
                    == [
                        0x8b, 0x4d, 0x0c, 0x83, 0xc4, 0x04, 0x89, 0x01, 0x5d, 0xc2, 0x08, 0x00,
                    ]
            {
                return true;
            }
            false
        }

        /// A stub that loads a global into a register and jumps straight on: `mov reg, [imm32]` (`8b` with the
        /// absolute form of the modrm) or `mov eax, [imm32]` (`a1`), then `jmp rel32` (target `Some`) or
        /// `jmp [imm32]` (target `None`). Returns the global's address and the jump target.
        ///
        /// The Farplane's `0x00638f50` / `0x00638f80` are `mov ecx, [g_PhyreScene]; jmp`, but every register
        /// counts: a sibling that loads another register must not slip past the census.
        fn global_load_jmp(&self, va: u32) -> Option<(u32, Option<u32>)> {
            let b = self.slice(va, 6)?;
            let (global, next) = match b[0] {
                0xa1 => (u32::from_le_bytes([b[1], b[2], b[3], b[4]]), 5),
                // `8b /r`: mod = 00 and r/m = 101 is `[imm32]`, whatever the reg field says.
                0x8b if b[1] & 0xC7 == 0x05 => (u32::from_le_bytes([b[2], b[3], b[4], b[5]]), 6),
                _ => return None,
            };
            let rest = self.slice(va.wrapping_add(next), 6)?;
            match (rest[0], rest[1]) {
                (0xe9, _) => {
                    let rel = i32::from_le_bytes([rest[1], rest[2], rest[3], rest[4]]);
                    Some((
                        global,
                        Some(va.wrapping_add(next + 5).wrapping_add_signed(rel)),
                    ))
                }
                (0xff, 0x25) => Some((global, None)),
                _ => None,
            }
        }

        /// The unregistered stub behind a call target, if there is one: a `global_load_jmp` stub with a fixed
        /// (`jmp rel32`) target, at the call target itself or at a hop of the `jmp rel32` chain it leads to. It
        /// must be in the table whatever the chain ends in (a ported function, a leaf, an import): without the
        /// entry the chain runs on to the target with no `this` loaded. Returns (stub, global, target).
        fn unported_thunk(&self, table: &Table, va: u32) -> Option<(u32, u32, u32)> {
            let mut at = va;
            for _ in 0..8 {
                if table.get(at).is_some() {
                    return None;
                }
                if let Some((global, Some(target))) = self.global_load_jmp(at) {
                    return Some((at, global, target));
                }
                let b = self.slice(at, 5)?;
                if b[0] != 0xe9 {
                    return None;
                }
                let rel = i32::from_le_bytes([b[1], b[2], b[3], b[4]]);
                at = at.wrapping_add(5).wrapping_add_signed(rel);
            }
            None
        }
    }

    #[test]
    fn census_ported_call_targets_against_table() {
        let root = ffx_rust_root();
        let cargo_toml = std::fs::read_to_string(root.join("crates/ffx-host-ports/Cargo.toml"))
            .expect("read ffx-host-ports/Cargo.toml");
        let crates: Vec<&str> = cargo_toml
            .lines()
            .filter_map(|l| l.trim().strip_suffix(".workspace = true"))
            .filter(|c| c.starts_with("ffx-"))
            .collect();
        assert!(!crates.is_empty(), "no ported crates parsed");

        let mut targets: BTreeMap<u32, Vec<String>> = BTreeMap::new();
        for c in &crates {
            let src = root.join("crates").join(c).join("src");
            let mut files = Vec::new();
            collect_rs_files(&src, &mut files);
            files.sort();
            let mut crate_consts = HashMap::new();
            let mut parsed_files = Vec::with_capacity(files.len());
            for f in files {
                let raw = std::fs::read_to_string(&f).unwrap_or_default();
                let code = strip_line_comments_and_tests(&raw);
                let mut fc = HashMap::new();
                parse_const_u32s(&code, &mut fc);
                for (k, &v) in &fc {
                    crate_consts.insert(k.clone(), v);
                }
                parsed_files.push((f, code, fc));
            }
            for (f, code, fc) in &parsed_files {
                let rel = f
                    .strip_prefix(root.join("crates"))
                    .unwrap_or(f)
                    .to_string_lossy();
                scan_call_targets(code, fc, &crate_consts, &rel, &mut targets);
            }
        }
        assert!(
            targets.len() > 4000,
            "expected >4000 distinct call targets across ported crates, got {}",
            targets.len()
        );

        let mut table = ffx_host::ports::table();
        register(&mut table);

        // Both Farplane thunks must be in the table now.
        assert!(table.get(SCENE_CALL_CLEAR).is_some());
        assert!(table.get(SCENE_CALL_SET).is_some());

        // If FFX.exe is available, resolve jmp thunks, import thunks, and leaves against the
        // actual binary and verify zero unregistered `mov ecx, [global]; jmp` thunks remain.
        let Some(game_dir) =
            crate::test_support::game_dir("scene_thunks::census_ported_call_targets_against_table")
        else {
            return;
        };
        let exe_path = game_dir.join("FFX.exe");
        let Some(exe) = ExeText::load(&exe_path) else {
            crate::test_support::skipped("scene_thunks::census_ported_call_targets_against_table");
            return;
        };

        let mut table_hits = 0usize;
        let mut leaf_hits = 0usize;
        let mut import_hits = 0usize;
        let mut missing_all: BTreeSet<u32> = BTreeSet::new();
        let mut unported_thunks: BTreeSet<(u32, u32, u32)> = BTreeSet::new();

        for &addr in targets.keys() {
            if !exe.is_code(addr) {
                continue;
            }
            let (_dst, status) = exe.resolve(&table, addr);
            match status {
                "table" => table_hits += 1,
                "leaf" => leaf_hits += 1,
                "import_thunk" => import_hits += 1,
                _ => {
                    missing_all.insert(addr);
                }
            }
            if let Some(thunk) = exe.unported_thunk(&table, addr) {
                unported_thunks.insert(thunk);
            }
        }

        eprintln!(
            "ffxu call-target census: {} code targets -> {} table, {} leaf, {} import_thunk, {} missing ({} unported global-load stubs)",
            table_hits + leaf_hits + import_hits + missing_all.len(),
            table_hits,
            leaf_hits,
            import_hits,
            missing_all.len(),
            unported_thunks.len(),
        );
        // The missing targets are listed, not counted: a pinned ffx-rust that ports one, or calls a new
        // address, changes this list and must not fail the test. What must hold is the line after it.
        for addr in &missing_all {
            let sites = targets.get(addr).map_or(&[][..], Vec::as_slice);
            eprintln!(
                "ffxu call-target census: unported {addr:#010x}, {} call site(s), first {}",
                sites.len(),
                sites.first().map_or("", String::as_str),
            );
        }
        assert!(
            unported_thunks.is_empty(),
            "global-load stubs that are not in the table (the callee runs with no `this` loaded): {unported_thunks:#x?}"
        );
    }

    #[test]
    fn global_load_stub_shape_and_registration() {
        // 0x1000 mov ecx,[0x00cc0000]; jmp +1      (a stub, any register)
        // 0x100b mov eax,[0x00cc0004]; jmp [0]     (an indirect tail: an import, not a stub to port)
        // 0x1017 mov eax,[0x00cc0008]; jmp +0      (the `a1` form)
        // 0x1021 mov ecx,[ebp+8]; jmp +0           (a plain method: the load is not from a global)
        // 0x1029 mov eax,[0x00cc0008]; test eax,eax (no jump: a plain function)
        // 0x1030 jmp 0x1000
        let exe = ExeText {
            va_start: 0x1000,
            bytes: vec![
                0x8b, 0x0d, 0x00, 0x00, 0xcc, 0x00, 0xe9, 0x01, 0x00, 0x00, 0x00, //
                0x8b, 0x05, 0x04, 0x00, 0xcc, 0x00, 0xff, 0x25, 0x00, 0x00, 0x00, 0x00, //
                0xa1, 0x08, 0x00, 0xcc, 0x00, 0xe9, 0x00, 0x00, 0x00, 0x00, //
                0x8b, 0x4d, 0x08, 0xe9, 0x00, 0x00, 0x00, 0x00, //
                0xa1, 0x08, 0x00, 0xcc, 0x00, 0x85, 0xc0, //
                0xe9, 0xcb, 0xff, 0xff, 0xff,
            ],
        };
        assert_eq!(exe.global_load_jmp(0x1000), Some((0x00cc_0000, Some(0x100c))));
        assert_eq!(exe.global_load_jmp(0x100b), Some((0x00cc_0004, None)));
        assert_eq!(exe.global_load_jmp(0x1017), Some((0x00cc_0008, Some(0x1021))));
        assert_eq!(exe.global_load_jmp(0x1021), None);
        assert_eq!(exe.global_load_jmp(0x1029), None);

        // Unregistered: the stub itself, and a `jmp` that leads to it.
        let empty = ffx_host::ports::table();
        let stub = Some((0x1000, 0x00cc_0000, 0x100c));
        assert_eq!(exe.unported_thunk(&empty, 0x1000), stub);
        assert_eq!(exe.unported_thunk(&empty, 0x1030), stub);
        assert_eq!(exe.unported_thunk(&empty, 0x1017), Some((0x1017, 0x00cc_0008, 0x1021)));
        assert_eq!(exe.unported_thunk(&empty, 0x100b), None);

        // Registered: neither is reported any more.
        let mut table = ffx_host::ports::table();
        table.register(
            0x1000,
            Entry {
                name: "stub",
                conv: Conv::Cdecl,
                words: 0,
                port: Port::Exec(scene_call_clear),
            },
        );
        assert_eq!(exe.unported_thunk(&table, 0x1000), None);
        assert_eq!(exe.unported_thunk(&table, 0x1030), None);
    }
}
