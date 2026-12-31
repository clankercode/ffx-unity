// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Copied from gd-ffx at dc64581; ffx-unity normalizes motion cache names,
// uses shared atomic GLB writes and reports a model without meshes as
// Error::None.

//! The game's characters for the remaster's character tools (gd-ffx's R6,
//! docs/remaster-editor.md "Characters"): every character model in the
//! archive with its kind and name, its PS2 attachment points, and its
//! motions as glTF animations (ffx-rust's `ffx-motion`, as `ffx model
//! export` writes them), for the editor's preview. Read from the player's
//! archive only; nothing here goes into git.

use std::fmt::Write as _;

use serde_json::{Value, json};

use crate::{Error, Importer, Result};

/// The `chr/` folders by a model name's first letter (ffx-rust's
/// docs/formats/motion.md, "Characters").
const KINDS: [(char, &str, &str); 7] = [
    ('c', "pc", "party"),
    ('m', "mon", "monster"),
    ('n', "npc", "person"),
    ('s', "sum", "aeon"),
    ('w', "wep", "weapon"),
    ('f', "obj", "object"),
    ('k', "skl", "skeleton"),
];

/// The party's `ply_save` records by model (records 0-6 the party, 7
/// Seymour, 8.. the aeons: ffx-rust's docs/formats/kernel.md).
const PARTY: [(&str, u16); 8] = [
    ("c001", 0),
    ("c002", 1),
    ("c003", 2),
    ("c004", 3),
    ("c005", 4),
    ("c006", 5),
    ("c007", 6),
    ("c008", 7),
];

/// A character model of the archive.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Character {
    /// The model name (`c001`), the game's `Actor.model`.
    pub name: String,
    /// Its kind (`party`, `monster`, `person`, `aeon`, `weapon`, `object`,
    /// `skeleton`).
    pub kind: &'static str,
    /// The archive path of its HD model.
    pub model: String,
    /// Whether it has motion groups of its own (`mot/resident0..3.mgrp`).
    pub motions: bool,
}

/// An element of a character's PS2 skeleton ([`Importer::character_skeleton`]).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Bone {
    pub parent: Option<u16>,
    pub translation: [f32; 3],
    pub rotation: [f32; 4],
    pub scale: [f32; 3],
}

/// An attachment point of a character's PS2 model (`Ch_ElemGetAttr`,
/// ffx-rust's `ffx_chara::attach`): the `.chr` file's 16-byte entries from
/// the offset at `+0x20`, count at `+0x24`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Point {
    /// The point id (`u16` bits 0..13): 9 the head (`Ch_Neck`), 13 the jaw
    /// (`Ch_Mouth`), 0x13 and 0x14 the shoulders.
    pub id: u16,
    /// The kind (bits 14..15): 1 with an offset, 2 element only, 0 none.
    pub kind: u8,
    /// The element (bone `SkeletonNode_<element>`).
    pub element: i16,
    /// The offset as stored (kind 1: scaled by the game at run time).
    pub offset: [f32; 3],
}

/// Lane B208: per-strand cloth simulation parameters from a character's PS2 `.chr`
/// model header (`Sg_ClothStep`, `0x24`-byte strand entries at `model + 0x1c`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ClothStrandParams {
    /// PS2 model index (`ffx_cloth[0]`).
    pub model: u16,
    /// Cloth strand index within the PS2 model (`ffx_cloth[1] % 100`).
    pub strand: u16,
    /// Gravity/lift force per tick (`s + 4`, PS2 units: 1000 = 1 bind unit).
    pub gravity: f32,
    /// Velocity retention per 30 Hz tick (`s + 0x18`, in `0..=1`).
    pub damping: f32,
    /// Fixed (pinned) point count (`s + 0`).
    pub fixed_pts: u16,
    /// Total simulated point count (`s + 0x1c`).
    pub total_pts: u16,
    /// Bone-attached anchor point count (`s + 0x13`).
    pub anchors: u8,
    /// Collision shape reference count (`s + 0x12`).
    pub collisions: u8,
    /// Max-length rod count (kinds 1 + 2: tension only, free to fold/compress).
    pub max_rods: u16,
    /// Min-length rod count (kinds 3 + 4: anti-collapse).
    pub min_rods: u16,
    /// Fixed-length rod count (kinds 5 + 6: stiff in stretch and compression).
    pub fix_rods: u16,
}

/// The model name's kind and `chr/` folder, `None` for another name.
fn kind_of(name: &str) -> Option<(&'static str, &'static str)> {
    let c = name.chars().next()?;
    KINDS
        .iter()
        .find(|(l, _, _)| *l == c)
        .map(|(_, dir, kind)| (*dir, *kind))
}

/// The PS2 `.chr` path of a model (`ffx_ps2/ffx/master/jppc/chr/pc/c001/mdl/c001.chr`).
#[must_use]
pub fn chr_path(name: &str) -> Option<String> {
    let (dir, _) = kind_of(name)?;
    Some(format!(
        "ffx_ps2/ffx/master/jppc/chr/{dir}/{name}/mdl/{name}.chr"
    ))
}

/// The PS2 `.chr` path of an FFX-2 model (`ffx_ps2/ffx2/master/jppc/chr/pc/c001/mdl/c001.chr`).
#[must_use]
pub fn x2_chr_path(name: &str) -> Option<String> {
    let (dir, _) = kind_of(name)?;
    Some(format!(
        "ffx_ps2/ffx2/master/jppc/chr/{dir}/{name}/mdl/{name}.chr"
    ))
}

/// A model's own motion groups (`resident0..3.mgrp`).
fn resident(dir: &str, name: &str) -> Vec<String> {
    (0..4)
        .map(|r| format!("ffx_ps2/ffx/master/jppc/chr/{dir}/{name}/mot/resident{r}.mgrp"))
        .collect()
}

/// An FFX-2 model's own motion groups (`resident0..3.mgrp`).
fn x2_resident(dir: &str, name: &str) -> Vec<String> {
    (0..4)
        .map(|r| format!("ffx_ps2/ffx2/master/jppc/chr/{dir}/{name}/mot/resident{r}.mgrp"))
        .collect()
}

/// Lane B252: the battle idle a model's `.chr` names, the motion number
/// (such as `0x109e`) it stands in from a battle's start and goes back to
/// after its turn. Header word `0x40` points at the model's system motion
/// table; that table's slot 1 begins `0x20` bytes in, and its first entry is
/// `character << 16 | motion`. `None` when the table is missing or the entry
/// names another character (models that borrow motions, or none).
#[must_use]
pub fn battle_idle_in(chr: &[u8], character: u16) -> Option<u16> {
    let u32_at = |o: usize| chr.get(o..o.checked_add(4)?).map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]));
    let table = usize::try_from(u32_at(0x40)?).ok()?;
    if table < 0x48 {
        return None;
    }
    let entry = u32_at(table.checked_add(0x20)?)?;
    let motion = (entry & 0xffff) as u16;
    (entry >> 16 == u32::from(character) && motion >= 0x1000).then_some(motion)
}

/// Lane B252: each model's base element in a PS2 `.chr` archive, in model
/// order: the element a rigid (unskinned) model's vertices are in (the first
/// `u16` of its model-table entry, ffx-rust's `ffx_chara` `base()`), as the
/// game draws it (`Ch_ModelMapping`). The table is the one
/// [`cloth_params_in`] reads: 40-byte entries from model version `0x1314`,
/// 24-byte ones before. Empty when the archive does not read.
#[must_use]
pub fn model_bases_in(chr: &[u8]) -> Vec<u16> {
    let u16_at = |o: usize| -> Option<u16> { Some(u16::from_le_bytes(chr.get(o..o.checked_add(2)?)?.try_into().ok()?)) };
    let u32_at = |o: usize| -> Option<u32> { Some(u32::from_le_bytes(chr.get(o..o.checked_add(4)?)?.try_into().ok()?)) };
    let read = || -> Option<Vec<u16>> {
        let (self_ptr, entries, e0) = (u32_at(0)?, u32_at(4)?, u32_at(0x10)?);
        if entries == 0 || entries > 64 || e0 == 0 || e0 < self_ptr {
            return None;
        }
        let hdr = usize::try_from(e0 - self_ptr).ok()?;
        let (h_self, ver, count) = (u32_at(hdr)?, u16_at(hdr.checked_add(4)?)?, u16_at(hdr.checked_add(6)?)?);
        let table = u32_at(hdr.checked_add(0x10)?)?;
        if count == 0 || count > 64 || table < h_self {
            return None;
        }
        let table = hdr.checked_add(usize::try_from(table - h_self).ok()?)?;
        let size = if ver >= 0x1314 { 40 } else { 24 };
        (0..usize::from(count)).map(|m| u16_at(table.checked_add(m * size)?)).collect()
    };
    read().unwrap_or_default()
}

/// The bone of this `.chr`'s model each channel of character `owner`'s motions
/// moves, `0xffff` for a channel it does not take. A model that borrows
/// another's motions (a story character a shared skeleton's, `k505`) lists
/// whose at the offset at `+0x30`, count at `+0x34`: file offsets of entries of
/// a `u16` character id, a `u16` channel count, four more bytes and a `u16` bone
/// a channel. The game takes it as it starts such a motion (`Ch_SetSequence`)
/// and goes by it for every bone (`SG_ApplyBones`, ffx-rust's `ffx_sg::seq`).
/// `None` without an entry for `owner`, or when it does not read whole: the
/// game does not play the motion then.
#[must_use]
pub fn channel_bones_in(chr: &[u8], owner: u16) -> Option<Vec<u16>> {
    let u16_at = |o: usize| -> Option<u16> { Some(u16::from_le_bytes(chr.get(o..o.checked_add(2)?)?.try_into().ok()?)) };
    let u32_at = |o: usize| -> Option<usize> {
        usize::try_from(u32::from_le_bytes(chr.get(o..o.checked_add(4)?)?.try_into().ok()?)).ok()
    };
    let (list, count) = (u32_at(0x30)?, u32_at(0x34)?);
    if list == 0 {
        return None;
    }
    let mut entries = (0..count.min(256)).map_while(|k| u32_at(list.checked_add(4 * k)?));
    let entry = entries.find(|&e| e != 0 && u16_at(e) == Some(owner))?;
    let channels = usize::from(u16_at(entry.checked_add(2)?)?);
    (0..channels).map(|k| u16_at(entry.checked_add(8 + 2 * k)?)).collect()
}

/// The attachment points in a `.chr` file (empty when it has none or they
/// do not read).
#[must_use]
pub fn points_in(chr: &[u8]) -> Vec<Point> {
    let u32_at = |o: usize| {
        chr.get(o..o + 4)
            .map(|s| u32::from_le_bytes(s.try_into().expect("4 bytes")) as usize)
    };
    let (Some(at), Some(n)) = (u32_at(0x20), u32_at(0x24)) else {
        return Vec::new();
    };
    if n > 256 {
        return Vec::new();
    }
    (0..n)
        .map_while(|k| {
            let e = chr.get(at + 16 * k..at + 16 * k + 16)?;
            let word = u16::from_le_bytes([e[0], e[1]]);
            let f = |o: usize| f32::from_le_bytes(e[o..o + 4].try_into().expect("4 bytes"));
            #[allow(clippy::cast_possible_truncation)] // two bits
            Some(Point {
                id: word & 0x3fff,
                kind: (word >> 14) as u8,
                element: i16::from_le_bytes([e[2], e[3]]),
                offset: [f(4), f(8), f(12)],
            })
        })
        .collect()
}

/// Counts max (1/2), min (3/4), and fixed (5/6) rod constraints in a strand's rod table.
fn count_strand_rods(chr: &[u8], mut r: usize) -> (u16, u16, u16) {
    let i16_at = |o: usize| -> Option<i16> {
        Some(i16::from_le_bytes(chr.get(o..o + 2)?.try_into().ok()?))
    };
    let (mut max_rods, mut min_rods, mut fix_rods) = (0u16, 0u16, 0u16);
    for _ in 0..64 {
        let (Some(kind), Some(rn_i)) = (i16_at(r), i16_at(r + 2)) else { break };
        if kind == 0 || !(0..=4096).contains(&rn_i) {
            break;
        }
        let rn = rn_i.cast_unsigned();
        let next_r = r.saturating_add(0xc).saturating_add(usize::from(rn) * 12);
        if next_r > chr.len() {
            break;
        }
        match kind {
            1 | 2 => max_rods = max_rods.saturating_add(rn),
            3 | 4 => min_rods = min_rods.saturating_add(rn),
            5 | 6 => fix_rods = fix_rods.saturating_add(rn),
            _ => {}
        }
        r = next_r;
    }
    (max_rods, min_rods, fix_rods)
}

/// Lane B208: the per-strand cloth parameters in a PS2 `.chr` archive
/// (`Ch_ModelMapping` / `Sg_ClothStep`); empty when the archive has none or is older
/// than model version `0x1314` (24-byte model entries without a cloth table).
#[must_use]
pub fn cloth_params_in(chr: &[u8]) -> Vec<ClothStrandParams> {
    let u16_at = |o: usize| -> Option<u16> {
        Some(u16::from_le_bytes(chr.get(o..o + 2)?.try_into().ok()?))
    };
    let i16_at = |o: usize| -> Option<i16> {
        Some(i16::from_le_bytes(chr.get(o..o + 2)?.try_into().ok()?))
    };
    let u32_at = |o: usize| -> Option<u32> {
        Some(u32::from_le_bytes(chr.get(o..o + 4)?.try_into().ok()?))
    };
    let f32_at = |o: usize| -> Option<f32> {
        Some(f32::from_le_bytes(chr.get(o..o + 4)?.try_into().ok()?))
    };

    let (Some(self_ptr), Some(entry_count), Some(e0)) = (u32_at(0), u32_at(4), u32_at(0x10)) else {
        return Vec::new();
    };
    if entry_count == 0 || entry_count > 64 || e0 == 0 || e0 < self_ptr {
        return Vec::new();
    }
    let hdr = (e0 - self_ptr) as usize;
    let (Some(h_self), Some(ver), Some(m_count)) = (u32_at(hdr), u16_at(hdr + 4), u16_at(hdr + 6)) else {
        return Vec::new();
    };
    if ver < 0x1314 || m_count == 0 || m_count > 64 {
        return Vec::new();
    }
    let hptr = |off: usize| -> Option<usize> {
        let v = u32_at(off)?;
        if v == 0 || v < h_self {
            return None;
        }
        let res = hdr.checked_add((v - h_self) as usize)?;
        (res <= chr.len()).then_some(res)
    };
    let Some(mtbl) = hptr(hdr + 0x10) else {
        return Vec::new();
    };

    let mut out = Vec::new();
    for mi in 0..usize::from(m_count) {
        let e = mtbl.saturating_add(mi * 40);
        let Some(c_count) = u16_at(e + 0x18) else { break };
        if c_count == 0 || c_count > 128 {
            continue;
        }
        let Some(ctbl) = hptr(e + 0x1c) else { continue };
        for ci in 0..usize::from(c_count) {
            let s = ctbl.saturating_add(ci * 0x24);
            if s.saturating_add(0x24) > chr.len() {
                break;
            }
            let (Some(fixed_i), Some(grav), Some(damp), Some(pts_i)) =
                (i16_at(s), f32_at(s + 4), f32_at(s + 0x18), i16_at(s + 0x1c))
            else {
                break;
            };
            if !grav.is_finite()
                || !(0.0..=5000.0).contains(&grav)
                || !damp.is_finite()
                || !(0.0..=1.0).contains(&damp)
                || pts_i <= 0
                || fixed_i < 0
            {
                continue;
            }
            let collisions = chr[s + 0x12].cast_signed().max(0).cast_unsigned();
            let anchors = chr[s + 0x13].cast_signed().max(0).cast_unsigned();
            let (max_rods, min_rods, fix_rods) = hptr(s + 0xc)
                .map_or((0, 0, 0), |r| count_strand_rods(chr, r));
            #[allow(clippy::cast_possible_truncation)]
            out.push(ClothStrandParams {
                model: mi as u16,
                strand: ci as u16,
                gravity: grav,
                damping: damp,
                fixed_pts: fixed_i.cast_unsigned(),
                total_pts: pts_i.cast_unsigned(),
                anchors,
                collisions,
                max_rods,
                min_rods,
                fix_rods,
            });
        }
    }
    out
}

/// Lane B145: one motion clip as plain floats, for a player that animates a
/// character without the game (the battle's reserve portraits).
#[derive(Debug, Clone, PartialEq)]
pub struct MotionClip {
    /// Frames a second (the clip's rate / 256; the game runs 30).
    pub fps: f32,
    pub frames: usize,
    pub bones: usize,
    /// `frames × bones × 10` floats: translation xyz, rotation quaternion
    /// xyzw, scale xyz, the bone's local pose (`SkeletonNode_<bone>`).
    pub values: Vec<f32>,
}

impl MotionClip {
    /// Floats per bone per frame.
    pub const STRIDE: usize = 10;

    fn from_clip(clip: &ffx_motion::Clip) -> Option<Self> {
        let frames = usize::from(clip.frames);
        let bones = clip.bones();
        if frames == 0 || bones == 0 || clip.rate == 0 {
            return None;
        }
        let count = frames.checked_mul(bones)?.checked_mul(Self::STRIDE)?;
        let mut values = Vec::with_capacity(count);
        for f in 0..frames {
            for b in 0..bones {
                let (t, r, s) = ffx_motion::trs(clip.bone_at(b, f));
                values.extend_from_slice(&t);
                values.extend_from_slice(&r);
                values.extend_from_slice(&s);
            }
        }
        Some(Self { fps: f32::from(clip.rate) / 256.0, frames, bones, values })
    }

    /// This clip on the bones of a model that borrows it: channel `k` moves
    /// bone `map[k]` ([`channel_bones_in`]), and a bone no channel moves keeps
    /// its `rest` pose. As the game does, it takes no more channels than the
    /// model has bones (`while k < count` in ffx-rust's `ffx-sg/src/seq.rs`),
    /// though the shared skeleton may have more: Cid's and Kinoc's last ones
    /// move nothing. Nor do channels past the map, and those whose bone is
    /// `0xffff` or not in `rest`.
    #[must_use]
    pub fn worn(&self, map: &[u16], rest: &[Bone]) -> Self {
        let still: Vec<f32> = rest
            .iter()
            .flat_map(|b| b.translation.into_iter().chain(b.rotation).chain(b.scale))
            .collect();
        let mut values = still.repeat(self.frames);
        for frame in 0..self.frames {
            for (channel, &bone) in map.iter().take(self.bones.min(rest.len())).enumerate() {
                let bone = usize::from(bone);
                if bone >= rest.len() {
                    continue; // 0xffff, the skipped channel, as well
                }
                let from = (frame * self.bones + channel) * Self::STRIDE;
                let to = (frame * rest.len() + bone) * Self::STRIDE;
                values[to..to + Self::STRIDE].copy_from_slice(&self.values[from..from + Self::STRIDE]);
            }
        }
        Self { fps: self.fps, frames: self.frames, bones: rest.len(), values }
    }

    /// Little-endian bytes: `u32` frames, `u32` bones, `f32` fps, then the
    /// values as `f32`.
    #[must_use]
    pub fn to_bytes(&self) -> Vec<u8> {
        let mut out = Vec::with_capacity(12 + self.values.len() * 4);
        for v in [self.frames, self.bones] {
            out.extend_from_slice(&u32::try_from(v).unwrap_or(0).to_le_bytes());
        }
        out.extend_from_slice(&self.fps.to_le_bytes());
        for v in &self.values {
            out.extend_from_slice(&v.to_le_bytes());
        }
        out
    }
}

/// The clips of `character`'s sequences in a motion group as glTF
/// animations, named `<group>/<clip>` with the motions that start by
/// playing them (as ffx-rust's `ffx model export` names them).
fn clip_animations(
    group: &ffx_motion::MotionGroup,
    stem: &str,
    character: u16,
) -> Vec<ffx_phyre::Animation> {
    let mut out = Vec::new();
    for seq in group.sequences.iter().filter(|s| s.character == character) {
        for (k, entry) in seq.clips.iter().enumerate() {
            let clip = &entry.clip;
            let mut motions: Vec<String> = seq
                .motions
                .iter()
                .filter(|m| {
                    m.script.first() == Some(&1)
                        && m.script
                            .get(1..3)
                            .map(|b| usize::from(u16::from_le_bytes([b[0], b[1]])))
                            == Some(k)
                })
                .map(|m| format!("{:04x}", m.number))
                .collect();
            motions.dedup();
            let mut name = format!("{stem}/{k}");
            if !motions.is_empty() {
                write!(name, " ({})", motions.join(" ")).expect("string");
            }
            let tracks = (0..clip.bones())
                .map(|bone| {
                    let mut track = ffx_phyre::Track {
                        node: format!("SkeletonNode_{bone}"),
                        ..Default::default()
                    };
                    for f in 0..usize::from(clip.frames) {
                        let (t, r, s) = ffx_motion::trs(clip.bone_at(bone, f));
                        track.translation.push(t);
                        track.rotation.push(r);
                        track.scale.push(s);
                    }
                    track
                })
                .collect();
            out.push(ffx_phyre::Animation {
                name,
                fps: f32::from(clip.rate) / 256.0,
                tracks,
            });
        }
    }
    out
}

impl Importer {
    /// Every character model in the archive (`chr/<kind>/<name>/mdl/d3d11/<name>.dae.phyre`),
    /// by name.
    #[must_use]
    pub fn characters(&self) -> Vec<Character> {
        let mut out: Vec<Character> = self
            .list("/chr/")
            .into_iter()
            .filter(|p| p.ends_with(".dae.phyre") && p.contains("/mdl/d3d11/"))
            .filter_map(|p| {
                let name = p
                    .rsplit('/')
                    .next()?
                    .strip_suffix(".dae.phyre")?
                    .to_string();
                let (dir, kind) = kind_of(&name)?;
                // the model's own folder (c001's model in chr/pc/c001/)
                if !p.contains(&format!("/chr/{dir}/{name}/")) {
                    return None;
                }
                let motions = resident(dir, &name).iter().any(|g| self.has(g));
                Some(Character {
                    name,
                    kind,
                    model: p,
                    motions,
                })
            })
            .collect();
        out.sort_by(|a, b| a.name.cmp(&b.name));
        out.dedup_by(|a, b| a.name == b.name);
        out
    }

    /// The name the game gives model `name` in `language`, encoded: the
    /// party's from the kernel's `ply_save` records (c001..c008), a
    /// monster's (`m<n>`) from record `n` of the kernel's monster tables
    /// (`monster1`..`3`, the battle's names); `None` for the others (people,
    /// objects and weapons have no name of their own in the kernel).
    #[must_use]
    pub fn character_name(&self, language: &str, name: &str) -> Option<Vec<u8>> {
        if let Some(&(_, record)) = PARTY.iter().find(|(m, _)| *m == name) {
            let t = self.kernel_table(language, "ply_save")?;
            return t
                .string(record, 0)
                .map(<[u8]>::to_vec)
                .filter(|s| !s.is_empty());
        }
        let number: u16 = name.strip_prefix('m')?.parse().ok()?;
        for table in ["monster1", "monster2", "monster3"] {
            if let Some(t) = self.kernel_table(language, table)
                && let Some(s) = t.string(number, 0)
            {
                return Some(s.to_vec()).filter(|s| !s.is_empty());
            }
        }
        None
    }

    /// The attachment points of model `name`'s PS2 model ([`points_in`]);
    /// empty without its `.chr`. Names prefixed with `x2_` read from `FFX2_Data.vbf`.
    #[must_use]
    pub fn character_points(&self, name: &str) -> Vec<Point> {
        let lower = name.trim().to_ascii_lowercase();
        if let Some(x2_name) = lower.strip_prefix("x2_") {
            return self.x2_character_points(x2_name);
        }
        chr_path(name)
            .and_then(|p| self.read(&p).ok())
            .map(|b| points_in(&b))
            .unwrap_or_default()
    }

    /// Lane B252: model `name`'s battle idle motion number ([`battle_idle_in`]);
    /// `None` without its `.chr` or when it names none of its own.
    /// Names prefixed with `x2_` read from `FFX2_Data.vbf`.
    #[must_use]
    pub fn battle_idle(&self, name: &str) -> Option<u16> {
        let lower = name.trim().to_ascii_lowercase();
        if let Some(x2_name) = lower.strip_prefix("x2_") {
            let character = ffx_motion::character_id(x2_name)?;
            let chr = self.read_x2(&x2_chr_path(x2_name)?).ok()?;
            if let Some(idle) = battle_idle_in(&chr, character) {
                return Some(idle);
            }
            // Some FFX-2 dresspheres (e.g. c026 Rikku Thief) leave the .chr slot-1 table zero and put their
            // single standing/menu idle clip in resident3.mgrp (fallback: first clip in resident1.mgrp).
            let (dir, _) = kind_of(x2_name)?;
            for r in [3u8, 1] {
                let path = format!("ffx_ps2/ffx2/master/jppc/chr/{dir}/{x2_name}/mot/resident{r}.mgrp");
                let Ok(bytes) = self.read_x2(&path) else { continue };
                if bytes.len() <= 16 {
                    continue;
                }
                let Ok(group) = ffx_motion::MotionGroup::parse(&bytes) else { continue };
                for seq in group.sequences.iter().filter(|s| s.character == character) {
                    if let Some(m) = seq
                        .motions
                        .iter()
                        .find(|m| m.number >= 0x1000 && m.script.first() == Some(&1))
                    {
                        return Some(m.number);
                    }
                }
            }
            return None;
        }
        let character = ffx_motion::character_id(name)?;
        let chr = self.read(&chr_path(name)?).ok()?;
        battle_idle_in(&chr, character)
    }

    /// Lane B252: model `name`'s base element per model ([`model_bases_in`]);
    /// empty without its `.chr`. Names prefixed with `x2_` read from `FFX2_Data.vbf`.
    #[must_use]
    pub fn model_bases(&self, name: &str) -> Vec<u16> {
        let lower = name.trim().to_ascii_lowercase();
        if let Some(x2_name) = lower.strip_prefix("x2_") {
            return x2_chr_path(x2_name)
                .and_then(|p| self.read_x2(&p).ok())
                .map(|b| model_bases_in(&b))
                .unwrap_or_default();
        }
        chr_path(name)
            .and_then(|p| self.read(&p).ok())
            .map(|b| model_bases_in(&b))
            .unwrap_or_default()
    }

    /// Lane B208: the per-strand cloth parameters of model `name`'s PS2 model
    /// ([`cloth_params_in`]); empty without its `.chr` or when it has no cloth.
    /// Names prefixed with `x2_` read from `FFX2_Data.vbf`.
    #[must_use]
    pub fn character_cloth_params(&self, name: &str) -> Vec<ClothStrandParams> {
        let lower = name.trim().to_ascii_lowercase();
        if let Some(x2_name) = lower.strip_prefix("x2_") {
            return x2_chr_path(x2_name)
                .and_then(|p| self.read_x2(&p).ok())
                .map(|b| cloth_params_in(&b))
                .unwrap_or_default();
        }
        chr_path(name)
            .and_then(|p| self.read(&p).ok())
            .map(|b| cloth_params_in(&b))
            .unwrap_or_default()
    }

    pub(crate) fn x2_character_points(&self, x2_name: &str) -> Vec<Point> {
        x2_chr_path(x2_name)
            .and_then(|p| self.read_x2(&p).ok())
            .map(|b| points_in(&b))
            .unwrap_or_default()
    }

    pub(crate) fn x2_character_skeleton(&self, x2_name: &str) -> Option<Vec<Bone>> {
        let chr = self.read_x2(&x2_chr_path(x2_name)?).ok()?;
        let skel = ffx_motion::Skeleton::from_chr(&chr).ok()?;
        Some(
            skel.bones
                .iter()
                .enumerate()
                .map(|(i, b)| {
                    let deg = |v: i16| (f32::from(v) / 100.0).to_radians();
                    Bone {
                        parent: (usize::from(b.parent) != i).then_some(b.parent),
                        translation: b.translation.map(|v| f32::from(v) / 1000.0),
                        rotation: ffx_motion::euler_xyz(
                            deg(b.rotation[0]),
                            deg(b.rotation[1]),
                            deg(b.rotation[2]),
                        ),
                        scale: b.scale.map(|v| (f32::from(v) / 4096.0).trunc().max(1.0)),
                    }
                })
                .collect(),
        )
    }

    /// Model `name`'s PS2 skeleton (its `.chr` bind pose, which the game's
    /// motions animate: ffx-rust's docs/formats/motion.md, "Skeleton"): per
    /// element its parent (`None` for a root), translation, rotation
    /// (quaternion `[x, y, z, w]`, `T · Rz · Ry · Rx · S`) and scale (the
    /// integer part the game keeps). It has every element, also those the
    /// HD model has no node for (unskinned ends: the hands' weapon points).
    /// `None` without the `.chr` or when it does not read.
    #[must_use]
    pub fn character_skeleton(&self, name: &str) -> Option<Vec<Bone>> {
        let chr = self.read(&chr_path(name)?).ok()?;
        let skel = ffx_motion::Skeleton::from_chr(&chr).ok()?;
        Some(
            skel.bones
                .iter()
                .enumerate()
                .map(|(i, b)| {
                    let deg = |v: i16| (f32::from(v) / 100.0).to_radians();
                    Bone {
                        parent: (usize::from(b.parent) != i).then_some(b.parent),
                        translation: b.translation.map(|v| f32::from(v) / 1000.0),
                        rotation: ffx_motion::euler_xyz(
                            deg(b.rotation[0]),
                            deg(b.rotation[1]),
                            deg(b.rotation[2]),
                        ),
                        scale: b.scale.map(|v| (f32::from(v) / 4096.0).trunc().max(1.0)),
                    }
                })
                .collect(),
        )
    }

    /// Lane B145: the clip motion `number` of model `name` starts with, from
    /// its own resident groups (the first group holding the motion wins), as
    /// [`MotionClip`]: per frame, per PS2 bone, the local translation,
    /// rotation and scale ([`ffx_motion::trs`]). `None` when the model has no
    /// such motion, or its first op does not play a clip (`script[0] == 1`,
    /// the clip index after it).
    #[must_use]
    pub fn motion_clip(&self, name: &str, number: u16) -> Option<MotionClip> {
        let lower = name.trim().to_ascii_lowercase();
        let (is_x2, base) = match lower.strip_prefix("x2_") {
            Some(rest) => (true, rest),
            None => (false, name),
        };
        let (dir, _) = kind_of(base)?;
        let character = ffx_motion::character_id(base)?;
        let paths = if is_x2 {
            x2_resident(dir, base)
        } else {
            resident(dir, base)
        };
        for path in paths {
            let bytes = if is_x2 {
                let Ok(b) = self.read_x2(&path) else { continue };
                b
            } else {
                if !self.has(&path) {
                    continue;
                }
                let Ok(b) = self.read(&path) else { continue };
                b
            };
            if bytes.len() <= 16 {
                continue;
            }
            let Ok(group) = ffx_motion::MotionGroup::parse(&bytes) else { continue };
            for seq in group.sequences.iter().filter(|s| s.character == character) {
                let Some(m) = seq.motions.iter().find(|m| m.number == number) else { continue };
                if m.script.first() != Some(&1) {
                    continue;
                }
                let Some(k) = m.script.get(1..3).map(|b| usize::from(u16::from_le_bytes([b[0], b[1]]))) else {
                    continue;
                };
                let Some(entry) = seq.clips.get(k) else { continue };
                return MotionClip::from_clip(&entry.clip);
            }
        }
        None
    }

    /// The clip of `owner`'s motion `number` ([`Importer::motion_clip`]) for
    /// `model` to wear: one pose a bone of `model`, in its own bones' order. A
    /// model that borrows another's motions has its bones numbered as it likes
    /// and says in its `.chr` which channel moves which ([`channel_bones_in`]);
    /// a bone that none moves keeps the model's rest pose
    /// ([`Importer::character_skeleton`]). `None` without the motion, and when
    /// `model` does not name `owner` among those it borrows from: the game
    /// does not play it on that model either. A model's own motions are as
    /// [`Importer::motion_clip`] has them.
    #[must_use]
    pub fn motion_clip_for(&self, model: &str, owner: &str, number: u16) -> Option<MotionClip> {
        let (model, owner) = (model.trim().to_ascii_lowercase(), owner.trim().to_ascii_lowercase());
        if model == owner {
            return self.motion_clip(&owner, number);
        }
        let chr = self.read(&chr_path(&model)?).ok()?;
        let map = channel_bones_in(&chr, ffx_motion::character_id(&owner)?)?;
        let rest = self.character_skeleton(&model)?;
        Some(self.motion_clip(&owner, number)?.worn(&map, &rest))
    }

    /// The motions of model `name` as glTF animations: its own motion
    /// groups, or (a monster without its own that shares another's
    /// skeleton) those of the first character its `.chr` names
    /// ([`ffx_motion::referenced_characters`]).
    ///
    /// # Errors
    /// When a group does not parse.
    pub fn character_animations(&self, name: &str) -> Result<Vec<ffx_phyre::Animation>> {
        let (dir, _) = kind_of(name).ok_or_else(|| Error::Missing(name.to_string()))?;
        let character =
            ffx_motion::character_id(name).ok_or_else(|| Error::Missing(name.to_string()))?;
        let load = |groups: &[String],
                    character: u16,
                    out: &mut Vec<ffx_phyre::Animation>|
         -> Result<()> {
            for path in groups {
                if !self.has(path) {
                    continue;
                }
                let bytes = self.read(path)?;
                // 16-byte files are empty groups
                if bytes.len() <= 16 {
                    continue;
                }
                let group = ffx_motion::MotionGroup::parse(&bytes)
                    .map_err(|e| Error::Model(format!("{path}: {e}")))?;
                let stem = path
                    .rsplit('/')
                    .next()
                    .unwrap_or(path)
                    .trim_end_matches(".mgrp");
                out.extend(clip_animations(&group, stem, character));
            }
            Ok(())
        };
        let mut out = Vec::new();
        load(&resident(dir, name), character, &mut out)?;
        if out.is_empty()
            && let Some(chr) = chr_path(name).and_then(|p| self.read(&p).ok())
        {
            for other in ffx_motion::referenced_characters(&chr, character) {
                let Some(dir) = ffx_motion::character_dir(other) else {
                    continue;
                };
                let (kind, other_name) = dir.split_once('/').expect("kind/name");
                load(&resident(kind, other_name), other, &mut out)?;
                if !out.is_empty() {
                    break;
                }
            }
        }
        Ok(out)
    }

    /// Model `name` with its motions as glTF animations
    /// ([`Importer::character_animations`]), imported under `cache`
    /// (`<cache>/chr-motions/<name>.glb`): the editor's preview plays them.
    /// The game's own import ([`Importer::import_character`]) has none.
    ///
    /// # Errors
    /// As [`Importer::import_character`], and a group that does not parse.
    pub fn import_character_motions(
        &self,
        name: &str,
        cache: &std::path::Path,
    ) -> Result<std::path::PathBuf> {
        let path =
            crate::character_model_path(name).ok_or_else(|| Error::Missing(name.to_string()))?;
        let out = cache
            .join("chr-motions")
            .join(format!("{}.glb", crate::file_stem(&path)));
        if out.is_file() && crate::glb_format(&out) == Some(crate::FORMAT) {
            return Ok(out);
        }
        let animations = self.character_animations(name)?;
        let glb = crate::none_without_meshes(self.model_glb_with(&path, &animations), || {
            format!("{name} has no drawable meshes")
        })?;
        crate::write_glb(&out, &glb)?;
        Ok(out)
    }

    /// The characters as JSON for the editor's browser: `[{"name", "kind",
    /// "motions", "names": {lang: name}, "points": [{"id", "kind",
    /// "element", "offset"}]}]`, the names decoded with `decode` (the game's
    /// encoding) in each of `languages` where the game gives one.
    pub fn character_list(
        &self,
        languages: &[&str],
        decode: impl Fn(&str, &[u8]) -> Option<String>,
    ) -> Value {
        let list: Vec<Value> = self
            .characters()
            .into_iter()
            .map(|c| {
                let mut names = serde_json::Map::new();
                for lang in languages {
                    if let Some(n) = self
                        .character_name(lang, &c.name)
                        .and_then(|b| decode(lang, &b))
                        .filter(|s| !s.trim().is_empty())
                    {
                        names.insert((*lang).to_string(), json!(n));
                    }
                }
                let points: Vec<Value> = self
                    .character_points(&c.name)
                    .iter()
                    .map(|p| json!({"id": p.id, "kind": p.kind, "element": p.element, "offset": p.offset}))
                    .collect();
                json!({"name": c.name, "kind": c.kind, "motions": c.motions, "names": names, "points": points})
            })
            .collect();
        Value::Array(list)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reads_attachment_points() {
        let mut chr = vec![0u8; 0x60];
        chr[0x20..0x24].copy_from_slice(&0x30u32.to_le_bytes());
        chr[0x24..0x28].copy_from_slice(&2u32.to_le_bytes());
        // point 9 (kind 0) on element 61; point 1 (kind 1) on 61 with an offset
        chr[0x30..0x32].copy_from_slice(&9u16.to_le_bytes());
        chr[0x32..0x34].copy_from_slice(&61i16.to_le_bytes());
        chr[0x40..0x42].copy_from_slice(&(0x4000u16 | 1).to_le_bytes());
        chr[0x42..0x44].copy_from_slice(&61i16.to_le_bytes());
        chr[0x48..0x4c].copy_from_slice(&0.5f32.to_le_bytes());
        let p = points_in(&chr);
        assert_eq!(p.len(), 2);
        assert_eq!((p[0].id, p[0].kind, p[0].element), (9, 0, 61));
        assert_eq!((p[1].id, p[1].kind, p[1].element), (1, 1, 61));
        assert!((p[1].offset[1] - 0.5).abs() < 1e-6);
        // a count past the file reads what is there
        chr[0x24..0x28].copy_from_slice(&5u32.to_le_bytes());
        assert_eq!(points_in(&chr).len(), 3);
        assert_eq!(
            chr_path("c001").as_deref(),
            Some("ffx_ps2/ffx/master/jppc/chr/pc/c001/mdl/c001.chr")
        );
        assert_eq!(chr_path("x001"), None);
    }

    #[test]
    fn model_bases_read_the_first_word_of_each_model_entry() {
        // header at 0x20 (self pointer 0x100), version 0x1314, two models, table 0x40 bytes in
        let mut chr = vec![0u8; 0x100];
        chr[0..4].copy_from_slice(&0x100u32.to_le_bytes());
        chr[4..8].copy_from_slice(&1u32.to_le_bytes());
        chr[0x10..0x14].copy_from_slice(&0x120u32.to_le_bytes());
        chr[0x20..0x24].copy_from_slice(&0x500u32.to_le_bytes());
        chr[0x24..0x26].copy_from_slice(&0x1314u16.to_le_bytes());
        chr[0x26..0x28].copy_from_slice(&2u16.to_le_bytes());
        chr[0x30..0x34].copy_from_slice(&0x540u32.to_le_bytes());
        chr[0x60..0x62].copy_from_slice(&4u16.to_le_bytes());
        chr[0x88..0x8a].copy_from_slice(&2u16.to_le_bytes());
        assert_eq!(model_bases_in(&chr), vec![4, 2]);
        // an older model has 24-byte entries
        chr[0x24..0x26].copy_from_slice(&0x1300u16.to_le_bytes());
        chr[0x78..0x7a].copy_from_slice(&7u16.to_le_bytes());
        assert_eq!(model_bases_in(&chr), vec![4, 7]);
        // a table past the end, no models, a broken header: nothing
        chr[0x30..0x34].copy_from_slice(&0x5f8u32.to_le_bytes());
        assert_eq!(model_bases_in(&chr), Vec::<u16>::new());
        chr[0x30..0x34].copy_from_slice(&0x540u32.to_le_bytes());
        chr[0x26..0x28].copy_from_slice(&0u16.to_le_bytes());
        assert_eq!(model_bases_in(&chr), Vec::<u16>::new());
        assert_eq!(model_bases_in(&chr[..0x10]), Vec::<u16>::new());
        assert_eq!(model_bases_in(&[]), Vec::<u16>::new());
    }

    #[test]
    fn battle_idle_reads_slot_one_of_the_system_motion_table() {
        let mut chr = vec![0u8; 0x200];
        chr[0x40..0x44].copy_from_slice(&0x1b4u32.to_le_bytes());
        chr[0x1d4..0x1d8].copy_from_slice(&0x0001_109eu32.to_le_bytes());
        assert_eq!(battle_idle_in(&chr, 1), Some(0x109e));
        // another character's motion (a borrowed table) is not this model's idle
        assert_eq!(battle_idle_in(&chr, 2), None);
        // no table, a table pointing into the header, or one past the end
        chr[0x40..0x44].copy_from_slice(&0u32.to_le_bytes());
        assert_eq!(battle_idle_in(&chr, 1), None);
        chr[0x40..0x44].copy_from_slice(&0x30u32.to_le_bytes());
        assert_eq!(battle_idle_in(&chr, 1), None);
        chr[0x40..0x44].copy_from_slice(&0x1f0u32.to_le_bytes());
        assert_eq!(battle_idle_in(&chr, 1), None);
        chr[0x40..0x44].copy_from_slice(&u32::MAX.to_le_bytes());
        assert_eq!(battle_idle_in(&chr, 1), None);
        assert_eq!(battle_idle_in(&chr[..0x30], 1), None);
        // an aeon (s001 is character 0x3001): an empty entry is no idle
        let mut aeon = vec![0u8; 0x200];
        aeon[0x40..0x44].copy_from_slice(&0x110u32.to_le_bytes());
        assert_eq!(battle_idle_in(&aeon, 0x3002), None);
        aeon[0x130..0x134].copy_from_slice(&0x3002_1001u32.to_le_bytes());
        assert_eq!(battle_idle_in(&aeon, 0x3002), Some(0x1001));
    }

    #[test]
    fn motion_clip_bytes_round_trip() {
        let c = MotionClip {
            fps: 30.0,
            frames: 2,
            bones: 1,
            values: (0u16..20).map(f32::from).collect(),
        };
        let b = c.to_bytes();
        assert_eq!(b.len(), 12 + 20 * 4);
        assert_eq!(u32::from_le_bytes(b[0..4].try_into().unwrap()), 2);
        assert_eq!(u32::from_le_bytes(b[4..8].try_into().unwrap()), 1);
        assert!((f32::from_le_bytes(b[8..12].try_into().unwrap()) - 30.0).abs() < 1e-6);
        assert!((f32::from_le_bytes(b[12 + 19 * 4..].try_into().unwrap()) - 19.0).abs() < 1e-6);
    }

    /// A `.chr` whose header has `entries` (character id, channel map) for the
    /// motions its model borrows.
    fn borrowing_chr(entries: &[(u16, &[u16])]) -> Vec<u8> {
        let mut chr = vec![0u8; 0x140];
        chr[0x30..0x34].copy_from_slice(&0x140u32.to_le_bytes());
        chr[0x34..0x38].copy_from_slice(&u32::try_from(entries.len()).unwrap().to_le_bytes());
        let mut at = 0x140 + 4 * entries.len();
        for (_, map) in entries {
            chr.extend_from_slice(&u32::try_from(at).unwrap().to_le_bytes());
            at += 8 + 2 * map.len();
        }
        for (id, map) in entries {
            chr.extend_from_slice(&id.to_le_bytes());
            chr.extend_from_slice(&u16::try_from(map.len()).unwrap().to_le_bytes());
            chr.extend_from_slice(&[0xaa; 4]);
            for bone in *map {
                chr.extend_from_slice(&bone.to_le_bytes());
            }
        }
        chr
    }

    #[test]
    fn channel_bones_are_those_of_the_character_the_motion_is_of() {
        let chr = borrowing_chr(&[(0x6004, &[2, 0, 1]), (0x6006, &[0, 0xffff, 3, 1])]);
        assert_eq!(channel_bones_in(&chr, 0x6004), Some(vec![2, 0, 1]));
        assert_eq!(channel_bones_in(&chr, 0x6006), Some(vec![0, 0xffff, 3, 1]));
        assert_eq!(channel_bones_in(&chr, 0x6005), None, "one it borrows nothing from");
        assert_eq!(channel_bones_in(&borrowing_chr(&[]), 0x6004), None);
        // a file that ends in a map, in the list or in the header; an offset past the end
        assert_eq!(channel_bones_in(&chr[..chr.len() - 1], 0x6006), None);
        assert_eq!(channel_bones_in(&chr[..chr.len() - 1], 0x6004), Some(vec![2, 0, 1]));
        assert_eq!(channel_bones_in(&chr[..0x142], 0x6004), None);
        assert_eq!(channel_bones_in(&chr[..0x32], 0x6004), None);
        assert_eq!(channel_bones_in(&[], 0x6004), None);
        let mut wild = chr.clone();
        wild[0x30..0x34].copy_from_slice(&u32::MAX.to_le_bytes());
        wild[0x34..0x38].copy_from_slice(&u32::MAX.to_le_bytes());
        assert_eq!(channel_bones_in(&wild, 0x6004), None);
        let mut none = chr;
        none[0x30..0x34].copy_from_slice(&0u32.to_le_bytes());
        assert_eq!(channel_bones_in(&none, 0x6004), None);
    }

    /// A clip of `frames` and `bones` whose bone `b` in frame `f` is ten times `100 f + b + 1`.
    fn counted_clip(frames: u16, bones: u16) -> MotionClip {
        let pose = |f, b| [f32::from(100 * f + b + 1); MotionClip::STRIDE];
        MotionClip {
            fps: 30.0,
            frames: usize::from(frames),
            bones: usize::from(bones),
            values: (0..frames).flat_map(|f| (0..bones).flat_map(move |b| pose(f, b))).collect(),
        }
    }

    /// What each bone of each frame is, by the first of its ten values, which are all of one pose.
    fn poses(clip: &MotionClip) -> Vec<Vec<i32>> {
        assert_eq!(clip.values.len(), clip.frames * clip.bones * MotionClip::STRIDE);
        clip.values
            .chunks(clip.bones * MotionClip::STRIDE)
            .map(|frame| {
                let bones = frame.chunks(MotionClip::STRIDE);
                #[allow(clippy::cast_possible_truncation)] // small whole numbers
                bones.map(|p| if p[1..].iter().all(|v| v.to_bits() == p[0].to_bits()) { p[0] as i32 } else { 0 }).collect()
            })
            .collect()
    }

    #[test]
    fn a_worn_clip_moves_the_bones_the_model_names() {
        let rest = |n: u8| -> Vec<Bone> {
            let bone = |b| {
                let v = -f32::from(b) - 1.0;
                Bone { parent: None, translation: [v; 3], rotation: [v; 4], scale: [v; 3] }
            };
            (0..n).map(bone).collect()
        };
        let clip = counted_clip(2, 3);
        // in another order
        let worn = clip.worn(&[2, 0, 1], &rest(3));
        assert_eq!((worn.frames, worn.bones, worn.fps.to_bits()), (2, 3, 30f32.to_bits()));
        assert_eq!(poses(&worn), [[2, 3, 1], [102, 103, 101]]);
        // its own order: the clip itself
        assert_eq!(clip.worn(&[0, 1, 2], &rest(3)), clip);
        // a skipped channel, and a bone that none moves, which rests in every frame
        assert_eq!(poses(&clip.worn(&[0, 0xffff, 2], &rest(4))), [[1, -2, 3, -4], [101, -2, 103, -4]]);
        // more channels than the model has bones: the third is not played, and bone 5 is none of the model's
        assert_eq!(poses(&clip.worn(&[1, 5, 0], &rest(2))), [[-1, 1], [-1, 101]]);
        // a map longer than the clip, and one shorter
        assert_eq!(poses(&clip.worn(&[1, 0, 2, 3, 4], &rest(5))), [[2, 1, 3, -4, -5], [102, 101, 103, -4, -5]]);
        assert_eq!(poses(&clip.worn(&[1], &rest(2))), [[-1, 1], [-1, 101]]);
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): the story's people who can be walked as
    /// stand, walk and run in a shared skeleton's motions, on their own bones: in every frame each
    /// bone but the root hangs from its parent where it does at rest, the feet below the hips. By
    /// the channels' own numbers Cid's, Kinoc's and Botta's would be up to five units off.
    #[test]
    fn the_storys_people_wear_shared_motions_from_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::chars::the_storys_people_wear_shared_motions_from_the_players_archive",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        // how far the farthest bone of any frame is from where it hangs at rest
        let farthest = |clip: &MotionClip, rest: &[Bone]| -> f32 {
            let mut most = 0f32;
            for frame in clip.values.chunks(clip.bones * MotionClip::STRIDE) {
                for (bone, pose) in rest.iter().zip(frame.chunks(MotionClip::STRIDE)) {
                    if bone.parent.is_some() {
                        let d: f32 = (0..3).map(|k| (pose[k] - bone.translation[k]).powi(2)).sum();
                        most = most.max(d.sqrt());
                    }
                }
            }
            most
        };
        for (model, owner, moves, renumbered) in [
            ("n238", "k505", &[0x1004u16, 0x1005, 0x1006][..], false),
            ("n250", "k503", &[0x1002, 0x1003, 0x1004], false),
            ("n248", "k502", &[0x100c, 0x100d], false),
            ("n257", "k504", &[0x1008, 0x1009, 0x100a], true),
            ("n283", "k006", &[0x1002, 0x1001, 0x1000], true),
            ("n175", "k004", &[0x1001, 0x1002, 0x101c], true),
        ] {
            let rest = imp.character_skeleton(model).unwrap();
            for &number in moves {
                let what = format!("{model} in {owner} {number:#x}");
                let clip = imp.motion_clip_for(model, owner, number).unwrap_or_else(|| panic!("{what}"));
                assert_eq!(clip.bones, rest.len(), "{what}: a pose for each bone of the model");
                assert!(clip.frames > 4 && clip.values.iter().all(|v| v.is_finite()), "{what}");
                let (worn, raw) = (farthest(&clip, &rest), farthest(&imp.motion_clip(owner, number).unwrap(), &rest));
                println!("{what}: {} frames at {} fps, {worn:.3} from rest, {raw:.3} by number", clip.frames, clip.fps);
                assert!(worn < 1.0, "{what}: a bone is {worn} from where it hangs at rest");
                assert_eq!(raw > 3.0, renumbered, "{what}: {raw} by the channels' own numbers");
            }
        }
        // Yunalesca has no run; a skeleton a model does not borrow from; a model's own motion as it is
        assert!(imp.motion_clip_for("n248", "k502", 0).is_none());
        assert!(imp.motion_clip_for("n175", "k505", 0x1004).is_none());
        assert!(imp.motion_clip_for("n175", "k004", 0x0fff).is_none());
        assert!(imp.motion_clip_for("x001", "k004", 0x1001).is_none());
        assert!(imp.motion_clip_for("n175", "nobody", 0x1001).is_none());
        assert_eq!(imp.motion_clip_for("C001", "c001", 0x1040), imp.motion_clip("c001", 0x1040));
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): lane B145's battle idles. Every party
    /// member's battle-start motion is a looping clip of its own; a motion that is not there is
    /// `None`.
    #[test]
    fn party_battle_idles_from_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::chars::party_battle_idles_from_the_players_archive",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        for (name, motion) in [("c001", 0x109e), ("c002", 0x1047), ("c003", 0x1000), ("c004", 0x1006),
            ("c005", 0x1011), ("c006", 0x1003), ("c007", 0x1000), ("c008", 0x1000)]
        {
            let c = imp.motion_clip(name, motion).unwrap_or_else(|| panic!("{name} {motion:#x}"));
            assert!(c.frames > 4 && c.bones > 30, "{name}: {} frames, {} bones", c.frames, c.bones);
            assert_eq!(c.values.len(), c.frames * c.bones * MotionClip::STRIDE);
            assert!((c.fps - 30.0).abs() < 1.0, "{name} fps {}", c.fps);
            assert!(c.values.iter().all(|v| v.is_finite()));
        }
        assert!(imp.motion_clip("c001", 0x0fff).is_none());
        assert!(imp.motion_clip("x001", 0x1000).is_none());
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): Tidus's points
    /// (the head 9 and the jaw 13 on elements 61 and 63), his motions, the
    /// character list.
    #[test]
    fn characters_from_the_players_archive() {
        let Some(dir) =
            crate::test_support::game_dir("ffx_import::chars::characters_from_the_players_archive")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let points = imp.character_points("c001");
        let el = |id| points.iter().find(|p| p.id == id).map(|p| p.element);
        assert_eq!(el(9), Some(61), "{points:?}");
        assert_eq!(el(13), Some(63), "{points:?}");
        let chars = imp.characters();
        assert!(chars.len() > 500, "{} characters", chars.len());
        let c001 = chars.iter().find(|c| c.name == "c001").unwrap();
        assert_eq!(c001.kind, "party");
        assert!(c001.motions);
        // the PS2 skeleton: 136 elements, the hand's weapon point 24 under the hand 17
        let skel = imp.character_skeleton("c001").unwrap();
        assert_eq!(skel.len(), 136);
        assert_eq!(skel[0].parent, None);
        assert_eq!(skel[24].parent, Some(23));
        assert_eq!(skel[23].parent, Some(17));
        let anims = imp.character_animations("c001").unwrap();
        assert!(anims.len() > 10, "{} clips", anims.len());
        assert!(anims.iter().all(|a| a.fps > 0.0 && !a.tracks.is_empty()));
        let cs = imp.charset("us").unwrap();
        let name = |m| imp.character_name("us", m).map(|b| cs.decode(&b));
        assert_eq!(name("c001").as_deref(), Some("Tidus"));
        assert_eq!(name("c002").as_deref(), Some("Yuna"));
        assert_eq!(name("n001"), None);
    }

    #[test]
    fn reads_cloth_params_synthetically_and_rejects_old_versions() {
        // Build a minimal valid v0x1521 .chr with 1 model and 1 cloth strand (1 MaxPin run of 2, 1 Fix run of 1)
        let mut chr = vec![0u8; 0x200];
        let w16 = |b: &mut [u8], o: usize, v: u16| b[o..o + 2].copy_from_slice(&v.to_le_bytes());
        let w32 = |b: &mut [u8], o: usize, v: u32| b[o..o + 4].copy_from_slice(&v.to_le_bytes());
        let wf = |b: &mut [u8], o: usize, v: f32| b[o..o + 4].copy_from_slice(&v.to_le_bytes());
        w32(&mut chr, 0x00, 0x1000); // self_ptr
        w32(&mut chr, 0x04, 1); // count
        w32(&mut chr, 0x10, 0x1020); // hdr at 0x20
        let hdr = 0x20usize;
        w32(&mut chr, hdr, 0x2000); // h_self
        w16(&mut chr, hdr + 4, 0x1521); // ver
        w16(&mut chr, hdr + 6, 1); // m_count
        w32(&mut chr, hdr + 0x10, 0x2040); // mtbl at hdr + 0x40 = 0x60
        let m0 = hdr + 0x40;
        w16(&mut chr, m0 + 0x18, 1); // c_count
        w32(&mut chr, m0 + 0x1c, 0x2080); // ctbl at hdr + 0x80 = 0xa0
        let s0 = hdr + 0x80;
        w16(&mut chr, s0, 11); // fixed_pts
        wf(&mut chr, s0 + 4, 400.0); // gravity
        w32(&mut chr, s0 + 0xc, 0x20c0); // rods at hdr + 0xc0 = 0xe0
        chr[s0 + 0x12] = 7; // collisions
        chr[s0 + 0x13] = 3; // anchors
        wf(&mut chr, s0 + 0x18, 0.6); // damping
        w16(&mut chr, s0 + 0x1c, 40); // total_pts
        let r0 = hdr + 0xc0;
        w16(&mut chr, r0, 1); // MaxPin
        w16(&mut chr, r0 + 2, 2); // n = 2
        let r1 = r0 + 0xc + 24;
        w16(&mut chr, r1, 6); // Fix
        w16(&mut chr, r1 + 2, 1); // n = 1
        let r2 = r1 + 0xc + 12;
        w16(&mut chr, r2, 0); // terminator

        let got = cloth_params_in(&chr);
        assert_eq!(got.len(), 1);
        assert_eq!(got[0].model, 0);
        assert_eq!(got[0].strand, 0);
        assert!((got[0].gravity - 400.0).abs() < 1e-4);
        assert!((got[0].damping - 0.6).abs() < 1e-4);
        assert_eq!((got[0].fixed_pts, got[0].total_pts, got[0].anchors, got[0].collisions), (11, 40, 3, 7));
        assert_eq!((got[0].max_rods, got[0].min_rods, got[0].fix_rods), (2, 0, 1));

        // Version 0 or < 0x1314 returns empty safely
        w16(&mut chr, hdr + 4, 0);
        assert_eq!(cloth_params_in(&chr), Vec::new());
        w16(&mut chr, hdr + 4, 0x1017);
        assert_eq!(cloth_params_in(&chr), Vec::new());
    }

    #[test]
    fn party_cloth_params_from_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::chars::party_cloth_params_from_the_players_archive",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        for name in ["c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008", "c102", "c103", "c104", "c106", "c108"] {
            let p = imp.character_cloth_params(name);
            assert!(!p.is_empty(), "{name} should have cloth strands");
            for s in &p {
                assert!(s.gravity.is_finite() && (0.0..=5000.0).contains(&s.gravity), "{name}: {s:?}");
                assert!(s.damping.is_finite() && (0.0..=1.0).contains(&s.damping), "{name}: {s:?}");
                assert!(s.total_pts > 0, "{name}: {s:?}");
            }
        }
        // Yuna c002 sleeve (0, 0): grav 400, damp 0.6, pure Max rods (0 min, 0 fix)
        let yuna = imp.character_cloth_params("c002");
        let sleeve = yuna.iter().find(|s| s.model == 0 && s.strand == 0).unwrap();
        assert!((sleeve.gravity - 400.0).abs() < 1e-3);
        assert!((sleeve.damping - 0.6).abs() < 1e-3);
        assert!(sleeve.max_rods > 50 && sleeve.min_rods == 0 && sleeve.fix_rods == 0);
        // Yuna c002 skirt (2, 11): bone anchors present
        let skirt = yuna.iter().find(|s| s.model == 2 && s.strand == 11).unwrap();
        assert!(skirt.anchors >= 10);
    }
}
