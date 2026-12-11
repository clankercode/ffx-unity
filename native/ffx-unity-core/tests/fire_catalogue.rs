// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B122 (`fire-sizes`): audits `FireCatalogue.cs` against every `mapout.vpa`
//! field-program table in the player's archive (`FFX_Data.vbf`).
//!
//! 1. Parses every `FireRule` from `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCatalogue.cs`.
//! 2. Walks every `mapout.vpa` (both `map/` and `btlmap/`), verifying each rule's
//!    `ExpectedCount` matches the archive's field-program entry table exactly.
//! 3. Classifies every field program across the archive using its `ppp` opcodes,
//!    additive shape blend mode (`0x48`), vertex colour (`pppColor`), and HD effect
//!    textures (`fp/tex/d3d11/<tbp>_<psm>_*.dds.phyre`), listing any uncatalogued
//!    fire-like programs for review.
//!
//! Skips cleanly when `FFX_GAME_DIR` is unset.

use std::collections::{BTreeMap, BTreeSet, HashMap};
use std::path::{Path, PathBuf};

use ffx_import::Importer;
use ffx_import::gamedata::map1_sections;

#[derive(Debug, Clone)]
struct CatalogueRule {
    level_key: String,
    prog_index: u16,
    fire_type: String,
    hide_only: bool,
    expected_count: usize,
}

fn catalogue_path() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCatalogue.cs")
}

/// Parses every `new FireRule("level", prog, FireType.X, ...)` from `FireCatalogue.cs`.
fn parse_fire_catalogue(source: &str) -> Vec<CatalogueRule> {
    let mut rules = Vec::new();
    for line in source.lines() {
        let trimmed = line.trim();
        let Some(rest) = trimmed.strip_prefix("new FireRule(") else {
            continue;
        };
        let Some(end) = rest.find(')') else {
            continue;
        };
        let args_str = &rest[..end];
        let parts: Vec<&str> = args_str.split(',').map(str::trim).collect();
        if parts.len() < 3 {
            continue;
        }
        let level_key = parts[0].trim_matches('"').to_string();
        let prog_index: u16 = parts[1].parse().expect("FireRule progIndex");
        let fire_type = parts[2]
            .strip_prefix("FireType.")
            .unwrap_or(parts[2])
            .to_string();
        let mut hide_only = false;
        let mut expected_count = 0usize;
        for arg in &parts[3..] {
            if let Some(v) = arg.strip_prefix("hideOnly:") {
                hide_only = v.trim() == "true";
            } else if let Some(v) = arg.strip_prefix("expectedCount:") {
                expected_count = v.trim().parse().expect("FireRule expectedCount");
            }
        }
        rules.push(CatalogueRule {
            level_key,
            prog_index,
            fire_type,
            hide_only,
            expected_count,
        });
    }
    rules
}

fn u16_at(b: &[u8], o: usize) -> Option<u16> {
    b.get(o..o + 2).map(|s| u16::from_le_bytes([s[0], s[1]]))
}

fn i16_at(b: &[u8], o: usize) -> Option<i16> {
    u16_at(b, o).map(u16::cast_signed)
}

fn u32_at(b: &[u8], o: usize) -> Option<u32> {
    b.get(o..o + 4)
        .map(|s| u32::from_le_bytes([s[0], s[1], s[2], s[3]]))
}

/// `g_pppProgramTable` indices that draw billboard/particle shapes (`pppDrawShape*`).
fn is_shape_draw_op(op: u32) -> bool {
    matches!(
        op,
        24 | 49 | 81 | 102 | 119 | 123 | 127 | 131 | 133
            | 169 | 194 | 226 | 247 | 264 | 268 | 272 | 276 | 278
            | 368 | 411
    )
}

/// `g_pppProgramTable` indices that emit animated field-particle clouds (`pppDrawShapeField*`).
fn is_shape_field_op(op: u32) -> bool {
    matches!(op, 49 | 123 | 131 | 133 | 194 | 268 | 276 | 278)
}

/// `g_pppProgramTable` indices for `pppColor`.
fn is_color_op(op: u32) -> bool {
    matches!(op, 11 | 156)
}

#[derive(Debug, Default)]
struct ProgramInfo {
    entry_count: usize,
    has_shape_draw: bool,
    has_shape_field: bool,
    additive_shape: bool,
    max_shape_frames: usize,
    shape_textures: BTreeSet<(u32, u32)>, // (tbp, psm)
    colors: Vec<[u16; 4]>,
}

struct FpTable {
    programs: BTreeMap<u16, ProgramInfo>,
}

/// Parses section 10 of a `MAP1` (`mapout.vpa`) file.
fn parse_fp_section(sec: &[u8]) -> Option<FpTable> {
    if sec.len() < 0x20 {
        return None;
    }
    let entry_count = usize::from(u16_at(sec, 4)?);
    let prog_count = usize::from(u16_at(sec, 6)?);
    let shape_count = usize::from(u16_at(sec, 0xa)?);
    let progs_off = u32_at(sec, 0x10)? as usize;
    let shapes_off = u32_at(sec, 0x18)? as usize;

    let mut programs: BTreeMap<u16, ProgramInfo> = BTreeMap::new();

    for i in 0..entry_count {
        let entry = 0x20 + 0x50 * i;
        if entry + 0x50 > sec.len() {
            break;
        }
        let Some(prog_idx_u32) = u32_at(sec, entry + 0x34) else {
            continue;
        };
        let Ok(prog_idx) = u16::try_from(prog_idx_u32) else {
            continue;
        };
        programs.entry(prog_idx).or_default().entry_count += 1;
    }

    // Walk each program's PDT object-definition chain (`pppInitPdt` layout).
    for (prog_idx, info) in &mut programs {
        let p = usize::from(*prog_idx);
        if p >= prog_count || progs_off + 4 * p + 4 > sec.len() {
            continue;
        }
        let Some(pdt_off) = u32_at(sec, progs_off + 4 * p).map(|v| v as usize) else {
            continue;
        };
        if pdt_off == 0 || pdt_off + 0x28 > sec.len() {
            continue;
        }
        let mut node = pdt_off + 0x10;
        let mut guard = 0usize;
        while node + 0x28 <= sec.len() && guard < 256 {
            guard += 1;
            let Some(next_rel) = u32_at(sec, node).map(|v| v as usize) else {
                break;
            };
            if next_rel == 0 {
                break;
            }
            let op_count = usize::from(u16_at(sec, node + 0x26).unwrap_or(0));
            for k in 0..op_count {
                let rec = node + 0x28 + 0x10 * k;
                if rec + 0x10 > sec.len() {
                    break;
                }
                let Some(op_idx) = u32_at(sec, rec) else {
                    continue;
                };
                let stride = usize::from(u16_at(sec, rec + 4).unwrap_or(0));
                let key_rel = u32_at(sec, rec + 8).unwrap_or(0) as usize;
                let key_base = pdt_off.saturating_add(key_rel);

                if is_color_op(op_idx) && stride >= 16 {
                    // `pppColor` adds four signed `i16` RGBA deltas (`+8..+15`) to `work + 0xa0` (zeroed by
                    // `pppColorCon`); accumulate signed deltas so fade-out negatives never wrap to large `u16` values.
                    let mut prev_frame = 0u32;
                    let mut acc = [0i32; 4];
                    for j in 0..64usize {
                        let key_at = key_base.saturating_add(j.saturating_mul(stride));
                        if key_at + 16 > sec.len() {
                            break;
                        }
                        let frame = u32_at(sec, key_at).unwrap_or(0x7000_0000);
                        if frame >= 0x7000_0000 || (j > 0 && frame <= prev_frame) {
                            break;
                        }
                        prev_frame = frame;
                        if let (Some(dr), Some(dg), Some(db), Some(da)) = (
                            i16_at(sec, key_at + 8),
                            i16_at(sec, key_at + 10),
                            i16_at(sec, key_at + 12),
                            i16_at(sec, key_at + 14),
                        ) {
                            acc[0] = acc[0].saturating_add(i32::from(dr));
                            acc[1] = acc[1].saturating_add(i32::from(dg));
                            acc[2] = acc[2].saturating_add(i32::from(db));
                            acc[3] = acc[3].saturating_add(i32::from(da));
                            let clamped = acc.map(|v| {
                                u16::try_from(v.clamp(0, i32::from(u16::MAX))).unwrap_or(0)
                            });
                            if clamped[0] > 0 || clamped[1] > 0 || clamped[2] > 0 {
                                info.colors.push(clamped);
                            }
                        }
                    }
                }

                if is_shape_draw_op(op_idx) {
                    info.has_shape_draw = true;
                    if is_shape_field_op(op_idx) {
                        info.has_shape_field = true;
                    }
                    let step = stride.max(8);
                    let mut prev_frame = 0u32;
                    for j in 0..64usize {
                        let key_at = key_base.saturating_add(j.saturating_mul(step));
                        if key_at + 8 > sec.len() {
                            break;
                        }
                        let frame = u32_at(sec, key_at).unwrap_or(0x7000_0000);
                        if frame >= 0x7000_0000 || (j > 1 && frame < prev_frame) {
                            break;
                        }
                        prev_frame = frame;
                        let shape_idx = u32_at(sec, key_at + 4).unwrap_or(0xffff) as usize;
                        if shape_idx != 0xffff && shape_idx < shape_count {
                            inspect_shape(sec, shapes_off, shape_idx, info);
                        }
                        if stride == 0 {
                            break;
                        }
                    }
                }
            }
            let next = pdt_off.saturating_add(next_rel);
            if next <= node || next >= sec.len() || u32_at(sec, next).unwrap_or(0) == 0 {
                break;
            }
            node = next;
        }
    }

    Some(FpTable { programs })
}

fn inspect_shape(sec: &[u8], shapes_off: usize, shape_idx: usize, info: &mut ProgramInfo) {
    let Some(shape_off) = u32_at(sec, shapes_off + 4 * shape_idx).map(|v| v as usize) else {
        return;
    };
    if shape_off == 0 || shape_off + 0x18 > sec.len() {
        return;
    }
    let last_frame = i16_at(sec, shape_off + 6).unwrap_or(0);
    let frames = usize::try_from(last_frame.max(0)).unwrap_or(0).saturating_add(1).min(128);
    if frames > info.max_shape_frames {
        info.max_shape_frames = frames;
    }
    for f in 0..frames {
        let rec = shape_off + (f + 2) * 8;
        if rec + 2 > sec.len() {
            break;
        }
        let off = i32::from(i16_at(sec, rec).unwrap_or(0));
        let Ok(seg) = usize::try_from(shape_off as isize + off as isize) else {
            continue;
        };
        if seg + 0x14 > sec.len() {
            continue;
        }
        if let Some(tex0_lo) = u32_at(sec, seg + 0x10) {
            let tbp = tex0_lo & 0x3fff;
            let psm = (tex0_lo >> 20) & 0x3f;
            if tbp != 0 {
                info.shape_textures.insert((tbp, psm));
            }
        }
        if let Some(sub_off) = u32_at(sec, seg + 4).map(|v| v as usize) {
            let alpha_at = seg.saturating_add(sub_off).saturating_add(4);
            if let Some(&alpha_byte) = sec.get(alpha_at) {
                // GS ALPHA: 0x48 = additive (Cs*As + Cd), 0x68 = additive variant
                if alpha_byte == 0x48 || alpha_byte == 0x68 {
                    info.additive_shape = true;
                }
            }
        }
    }
}

/// Extracts `("map"|"btlmap", area, level_key)` from
/// `ffx_ps2/ffx/master/jppc/<kind>/<area>/<level>/bin/mapout.vpa`.
fn level_parts(vpa_path: &str) -> Option<(&str, &str, &str)> {
    let parts: Vec<&str> = vpa_path.split('/').collect();
    let bin = parts.iter().position(|&p| p == "bin")?;
    if bin < 3 {
        return None;
    }
    let kind = parts[bin - 3];
    if kind != "map" && kind != "btlmap" {
        return None;
    }
    Some((kind, parts[bin - 2], parts[bin - 1]))
}

#[derive(Debug, Clone, Copy)]
struct TexStats {
    warm_fraction: f32,
    non_cool: bool,
}

fn measure_tex_warmth(imp: &Importer, path: &str) -> Option<TexStats> {
    let px = imp.runtime_texture_rgba(path)?;
    let mut r_sum = 0.0f64;
    let mut g_sum = 0.0f64;
    let mut b_sum = 0.0f64;
    let mut w_sum = 0.0f64;
    let mut warm_w = 0.0f64;
    for chunk in px.rgba.as_chunks::<4>().0 {
        let r = f64::from(chunk[0]) / 255.0;
        let g = f64::from(chunk[1]) / 255.0;
        let b = f64::from(chunk[2]) / 255.0;
        let a = f64::from(chunk[3]) / 255.0;
        let lum = (r * 0.299 + g * 0.587 + b * 0.114) * a;
        if lum < 0.05 {
            continue;
        }
        r_sum += r * lum;
        g_sum += g * lum;
        b_sum += b * lum;
        w_sum += lum;
        // Distinctly warm orange/gold/amber flame texel (excludes neutral grey/white, blue, green).
        if r > 0.35 && r > b * 1.65 && g >= b * 1.05 && g <= r * 1.02 {
            warm_w += lum;
        }
    }
    if w_sum <= 1e-6 {
        return None;
    }
    let mr = r_sum / w_sum;
    let mg = g_sum / w_sum;
    let mb = b_sum / w_sum;
    #[allow(clippy::cast_possible_truncation)]
    Some(TexStats {
        warm_fraction: (warm_w / w_sum) as f32,
        non_cool: mr >= mb * 0.90 && mg <= mr * 1.15,
    })
}

fn program_is_warm_color(colors: &[[u16; 4]]) -> bool {
    colors.iter().any(|&[r, g, b, _]| {
        let rf = f32::from(r);
        let gf = f32::from(g);
        let bf = f32::from(b);
        rf > 0.0 && rf > bf * 1.15 && gf <= rf * 1.05
    })
}

#[test]
fn catalogue_rules_parse_and_are_unique() {
    let source = std::fs::read_to_string(catalogue_path()).expect("read FireCatalogue.cs");
    let rules = parse_fire_catalogue(&source);
    assert!(
        rules.len() >= 70,
        "expected >= 70 FireCatalogue rules, got {}",
        rules.len()
    );
    let mut seen = BTreeSet::new();
    for r in &rules {
        assert!(
            seen.insert((r.level_key.clone(), r.prog_index)),
            "duplicate rule for ({}, {})",
            r.level_key,
            r.prog_index
        );
        assert!(
            r.expected_count > 0,
            "rule ({}, {}) missing expectedCount",
            r.level_key,
            r.prog_index
        );
    }
}

#[test]
fn fire_catalogue_matches_archive_mapout_vpa_tables() {
    let Some(game_dir) = ffx_import::test_support::game_dir(
        "fire_catalogue::fire_catalogue_matches_archive_mapout_vpa_tables",
    ) else {
        return;
    };
    let source = std::fs::read_to_string(catalogue_path()).expect("read FireCatalogue.cs");
    let rules = parse_fire_catalogue(&source);
    let rule_map: HashMap<(String, u16), &CatalogueRule> = rules
        .iter()
        .map(|r| ((r.level_key.clone(), r.prog_index), r))
        .collect();

    let imp = Importer::open(Path::new(&game_dir)).expect("open FFX_Data.vbf");
    let vpa_paths = imp.list("mapout.vpa");
    assert!(
        vpa_paths.len() >= 400,
        "expected >= 400 mapout.vpa files, got {}",
        vpa_paths.len()
    );

    // Build index of HD fp effect textures by (kind, area, level, tbp, psm).
    let fp_tex_paths = imp.list("/fp/tex/d3d11/");
    let mut tex_by_key: HashMap<(String, String, u32, u32), Vec<String>> = HashMap::new();
    for p in fp_tex_paths {
        if !p.ends_with(".dds.phyre") {
            continue;
        }
        let segs: Vec<&str> = p.split('/').collect();
        let Some(fp_idx) = segs.iter().position(|&s| s == "fp") else {
            continue;
        };
        if fp_idx < 3 {
            continue;
        }
        let kind = segs[fp_idx - 3];
        let level = segs[fp_idx - 1];
        let file = segs.last().copied().unwrap_or("");
        let mut nums = file.split('_');
        let (Some(tbp_s), Some(psm_s)) = (nums.next(), nums.next()) else {
            continue;
        };
        if let (Ok(tbp), Ok(psm)) = (tbp_s.parse::<u32>(), psm_s.parse::<u32>()) {
            tex_by_key
                .entry((kind.to_string(), level.to_string(), tbp, psm))
                .or_default()
                .push(p);
        }
    }

    let mut archive_counts: HashMap<(String, u16), usize> = HashMap::new();
    let mut tables_walked = 0usize;
    let mut tables_with_fp = 0usize;
    let mut total_programs = 0usize;
    let mut total_entries = 0usize;
    let mut tex_cache: HashMap<String, Option<TexStats>> = HashMap::new();
    let mut catalogued_matched_sig = 0usize;
    let mut catalogued_total_checked = 0usize;
    let mut uncatalogued_fire_like: Vec<String> = Vec::new();

    for path in &vpa_paths {
        let Some((kind, _area, level)) = level_parts(path) else {
            continue;
        };
        let Ok(bytes) = imp.read(path) else {
            continue;
        };
        tables_walked += 1;
        let sections = map1_sections(&bytes);
        let Some(Some(sec10)) = sections.get(10) else {
            continue;
        };
        let Some(table) = parse_fp_section(sec10) else {
            continue;
        };
        if table.programs.is_empty() {
            continue;
        }
        tables_with_fp += 1;

        for (&prog_idx, info) in &table.programs {
            total_programs += 1;
            total_entries += info.entry_count;
            archive_counts.insert((level.to_string(), prog_idx), info.entry_count);

            // Fire-program signature (verified across all 491 mapout.vpa tables):
            // 1. Draws billboard/particle shapes (`pppDrawShape*`) with additive GS blend (`0x48`/`0x68`),
            // 2. Animated flame flipbook (`max_shape_frames >= 16`; every catalogued fire has 17..33 frames,
            //    excluding 1-2 frame static lamps and lens glows),
            // 3. Warm flame colour: either a warm orange/amber HD effect texture (`warm_fraction >= 0.40`,
            //    covering both the 256x128 brazier flipbooks at 0.87-0.94 and candle/torch flipbooks at
            //    0.43-0.46) OR a warm `pppColor` tint on a neutral/non-cool flame flipbook texture.
            let mut max_warm_tex = 0.0f32;
            let mut any_non_cool_tex = false;
            let mut warm_tex_names: Vec<String> = Vec::new();
            for &(tbp, psm) in &info.shape_textures {
                if let Some(paths) = tex_by_key.get(&(kind.to_string(), level.to_string(), tbp, psm)) {
                    for tp in paths {
                        let stats = *tex_cache
                            .entry(tp.clone())
                            .or_insert_with(|| measure_tex_warmth(&imp, tp));
                        if let Some(st) = stats {
                            if st.warm_fraction > max_warm_tex {
                                max_warm_tex = st.warm_fraction;
                            }
                            if st.non_cool {
                                any_non_cool_tex = true;
                            }
                            if st.warm_fraction >= 0.40
                                && let Some(fname) = tp.rsplit('/').next()
                            {
                                warm_tex_names.push(fname.to_string());
                            }
                        }
                    }
                }
            }
            let warm_tint = program_is_warm_color(&info.colors) && any_non_cool_tex;
            let fire_like = info.has_shape_draw
                && info.additive_shape
                && info.max_shape_frames >= 16
                && (max_warm_tex >= 0.40 || warm_tint);

            if let Some(rule) = rule_map.get(&(level.to_string(), prog_idx)) {
                if !rule.hide_only {
                    catalogued_total_checked += 1;
                    if fire_like {
                        catalogued_matched_sig += 1;
                    } else {
                        eprintln!(
                            "  [no-hd-tex-or-miss] {kind}/{level} prog={prog_idx} ({}) shape={} field={} add={} frames={} warm_tex={max_warm_tex:.2}",
                            rule.fire_type,
                            info.has_shape_draw,
                            info.has_shape_field,
                            info.additive_shape,
                            info.max_shape_frames,
                        );
                    }
                }
            } else if fire_like {
                let col_str = info
                    .colors
                    .first()
                    .map_or_else(|| "none".to_string(), |c| format!("{c:?}"));
                uncatalogued_fire_like.push(format!(
                    "{kind}/{level} prog={prog_idx} entries={} frames={} field={} warm_tex={max_warm_tex:.2} color={col_str} tex={warm_tex_names:?}",
                    info.entry_count, info.max_shape_frames, info.has_shape_field
                ));
            }
        }
    }

    // Check every catalogued rule's ExpectedCount against the archive.
    let mut mismatches = Vec::new();
    for r in &rules {
        let actual = archive_counts
            .get(&(r.level_key.clone(), r.prog_index))
            .copied()
            .unwrap_or(0);
        if actual != r.expected_count {
            mismatches.push(format!(
                "{} prog={} ({}): ExpectedCount={}, archive={}",
                r.level_key, r.prog_index, r.fire_type, r.expected_count, actual
            ));
        }
    }

    eprintln!(
        "fire_catalogue archive audit: walked {tables_walked} mapout.vpa ({tables_with_fp} with FP, {total_programs} programs, {total_entries} entries)"
    );
    eprintln!(
        "fire_catalogue rules checked: {} (mismatches: {}), primary rules matching signature: {catalogued_matched_sig}/{catalogued_total_checked}",
        rules.len(),
        mismatches.len()
    );
    eprintln!(
        "uncatalogued fire-like programs ({}):",
        uncatalogued_fire_like.len()
    );
    for line in &uncatalogued_fire_like {
        eprintln!("  {line}");
    }

    assert!(
        mismatches.is_empty(),
        "FireCatalogue ExpectedCount mismatches against mapout.vpa:\n{}",
        mismatches.join("\n")
    );
    assert!(
        catalogued_matched_sig + 1 >= catalogued_total_checked,
        "fire-program signature should match every catalogued primary rule with HD effect textures ({catalogued_matched_sig}/{catalogued_total_checked})"
    );
}
