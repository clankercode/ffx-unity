// SPDX-License-Identifier: MIT OR Apache-2.0
//! Canonical rig maps (`<model>.rig.json`) generated at import time from each
//! model's PS2 `.chr` skeleton and attachment points (animation layer spec
//! §4.1, §4.5, lane B156).
//!
//! No game element tables live in git except the short fallback override table
//! (`OVERRIDES`) approved by the owner (§10 Q2) for the handful of person
//! models whose `.chr` files lack points or carry broken hand points.

use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};

use serde_json::{Value, json};

use crate::chars::{Bone, Point, chr_path};
use crate::{Error, Importer, Result};

/// The version of `<model>.rig.json`: a cached rig map of another version is
/// regenerated on the next import without re-importing the `.glb`.
///
/// 2 (B156 review): chains carry `joints: [{element, rest_position,
/// rest_rotation}]` instead of parallel arrays of arrays (Unity's
/// `JsonUtility` reads no nested arrays), `alignment` states the space, and
/// maps made by the first labeller (swapped inherited legs, frozen toes,
/// eyes off the head) are rewritten.
///
/// 3 (B316): split-pelvis rigs (Softimage/FFX/FFX-2 skeletons whose upper
/// spine and lower pelvis branch separately from a common COG node) keep
/// `Hips` on the upper spine branch (fixing models like `x2_c202` where point
/// `0x06` sits on the lower branch) and emit `Pelvis` for the independent
/// lower-pelvis branch that parents the legs and waist skirts.
pub const FORMAT: u64 = 3;

/// How game character space becomes Unity's, written into every map so a
/// reader converts once: Unity = `K · S · v` for a position and
/// `K · S · R · S` for a rotation, where `S = diag(-1, 1, 1)` (the game's
/// right-handed space mirrored in X, as `StateView3D.RowMajor` does) and `K`
/// is [`ALIGNMENT_ROTATION`] (as `StateView3D.GameBone`).
pub const ALIGNMENT_SPACE: &str = "game: right-handed, y down, -z forward, +x the character's left; \
unity = K * S * game with S = diag(-1, 1, 1) (StateView3D.RowMajor) and K = rotation (StateView3D.GameBone); \
rest_rotation is [x, y, z, w] of the game-space global rotation, so a Unity rotation is K * S * R * S";

/// Half a turn about Z (`Quaternion.Euler(0, 0, 180)` = `[x, y, z, w]`),
/// matching `StateView3D.GameBone` to turn the game's y-down character space
/// into Unity's y-up space.
pub const ALIGNMENT_ROTATION: [f32; 4] = [0.0, 0.0, 1.0, 0.0];

/// Canonical rig kind (§4.1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum RigKind {
    Person,
    Creature,
    Prop,
}

impl RigKind {
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Person => "person",
            Self::Creature => "creature",
            Self::Prop => "prop",
        }
    }

    #[must_use]
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "person" => Some(Self::Person),
            "creature" => Some(Self::Creature),
            "prop" => Some(Self::Prop),
            _ => None,
        }
    }
}

/// How a rig map was produced.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum RigSource {
    Labelled,
    Inherited,
    Overridden,
}

impl RigSource {
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Labelled => "labelled",
            Self::Inherited => "inherited",
            Self::Overridden => "overridden",
        }
    }

    #[must_use]
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "labelled" => Some(Self::Labelled),
            "inherited" => Some(Self::Inherited),
            "overridden" => Some(Self::Overridden),
            _ => None,
        }
    }
}

/// Character-space alignment `K` and standing dimensions (§4.1, §8).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Alignment {
    /// Rotation quaternion `[x, y, z, w]` from game character space to y-up.
    pub rotation: [f32; 4],
    /// Whether the game's skeleton space is y-down (always `true` for FFX).
    pub y_down: bool,
    /// Standing height from the feet in game units.
    pub height: f32,
    /// Ground/feet Y coordinate in game character space (y-down: larger is lower).
    pub feet_y: f32,
    /// Hips height above the feet (leg length) in game units, for foot-planted scaling (§8).
    pub hips_height: f32,
}

/// One canonical bone mapped to a game element, with its global rest pose in
/// game character space so Lane 4 can compute `O = R(G_e,rest)^-1 * R(T_bone,rest)`.
#[derive(Debug, Clone, PartialEq)]
pub struct BoneEntry {
    pub name: String,
    pub element: u16,
    pub rest_position: [f32; 3],
    pub rest_rotation: [f32; 4],
}

/// One FFXU auxiliary chain (`Tail`, `Hair.*`, `Cloth.*`, `Eyelid.*`, `Wing.*`, `Chain.*`).
#[derive(Debug, Clone, PartialEq)]
pub struct ChainEntry {
    pub name: String,
    pub elements: Vec<u16>,
    pub rest_positions: Vec<[f32; 3]>,
    pub rest_rotations: Vec<[f32; 4]>,
}

/// One named socket derived from a `.chr` attachment point (§4.5).
#[derive(Debug, Clone, PartialEq)]
pub struct SocketEntry {
    pub name: String,
    pub point: u16,
    pub kind: u8,
    pub element: u16,
    pub offset: [f32; 3],
}

/// A single model's rig map, written as `<cache>/chr/<model>.rig.json`.
#[derive(Debug, Clone, PartialEq)]
pub struct RigMap {
    pub format: u64,
    pub model: String,
    pub kind: RigKind,
    pub source: RigSource,
    pub inherited_from: Option<String>,
    pub bone_count: usize,
    pub alignment: Alignment,
    pub bones: Vec<BoneEntry>,
    pub chains: Vec<ChainEntry>,
    pub sockets: Vec<SocketEntry>,
}

impl RigMap {
    /// Serialises to the `<model>.rig.json` document.
    #[must_use]
    pub fn to_json(&self) -> Value {
        let bones: Vec<Value> = self
            .bones
            .iter()
            .map(|b| {
                json!({
                    "name": b.name,
                    "element": b.element,
                    "rest_position": round3(b.rest_position),
                    "rest_rotation": round4(b.rest_rotation),
                })
            })
            .collect();
        let chains: Vec<Value> = self
            .chains
            .iter()
            .map(|c| {
                // One object per joint: JsonUtility (IL2CPP) reads arrays of
                // objects and flat arrays, never arrays of arrays.
                let joints: Vec<Value> = c
                    .elements
                    .iter()
                    .zip(c.rest_positions.iter().zip(&c.rest_rotations))
                    .map(|(e, (p, r))| {
                        json!({
                            "element": e,
                            "rest_position": round3(*p),
                            "rest_rotation": round4(*r),
                        })
                    })
                    .collect();
                json!({
                    "name": c.name,
                    "elements": c.elements,
                    "joints": joints,
                })
            })
            .collect();
        let sockets: Vec<Value> = self
            .sockets
            .iter()
            .map(|s| {
                json!({
                    "name": s.name,
                    "point": s.point,
                    "kind": s.kind,
                    "element": s.element,
                    "offset": round3(s.offset),
                })
            })
            .collect();
        json!({
            "format": self.format,
            "model": self.model,
            "kind": self.kind.as_str(),
            "source": self.source.as_str(),
            "inherited_from": self.inherited_from,
            "bone_count": self.bone_count,
            "alignment": {
                "rotation": round4(self.alignment.rotation),
                "y_down": self.alignment.y_down,
                "mirror_x": true,
                "space": ALIGNMENT_SPACE,
                "height": round1(self.alignment.height),
                "feet_y": round1(self.alignment.feet_y),
                "hips_height": round1(self.alignment.hips_height),
            },
            "bones": bones,
            "chains": chains,
            "sockets": sockets,
        })
    }

    /// Parses a `<model>.rig.json` document back into a [`RigMap`].
    #[must_use]
    pub fn from_json(v: &Value) -> Option<Self> {
        let format = v.get("format")?.as_u64()?;
        let model = v.get("model")?.as_str()?.to_string();
        let kind = RigKind::parse(v.get("kind")?.as_str()?)?;
        let source = RigSource::parse(v.get("source")?.as_str()?)?;
        let inherited_from = match v.get("inherited_from") {
            Some(Value::String(s)) => Some(s.clone()),
            Some(Value::Null) | None => None,
            _ => return None,
        };
        let bone_count = usize::try_from(v.get("bone_count")?.as_u64()?).ok()?;
        let align = v.get("alignment")?;
        let alignment = Alignment {
            rotation: parse_f32_4(align.get("rotation")?)?,
            y_down: align.get("y_down")?.as_bool()?,
            height: parse_f32(align.get("height")?)?,
            feet_y: parse_f32(align.get("feet_y")?)?,
            hips_height: parse_f32(align.get("hips_height")?)?,
        };
        let bones = v
            .get("bones")?
            .as_array()?
            .iter()
            .map(|b| {
                Some(BoneEntry {
                    name: b.get("name")?.as_str()?.to_string(),
                    element: u16::try_from(b.get("element")?.as_u64()?).ok()?,
                    rest_position: parse_f32_3(b.get("rest_position")?)?,
                    rest_rotation: parse_f32_4(b.get("rest_rotation")?)?,
                })
            })
            .collect::<Option<Vec<_>>>()?;
        let chains = v
            .get("chains")?
            .as_array()?
            .iter()
            .map(|c| {
                let elements = c
                    .get("elements")?
                    .as_array()?
                    .iter()
                    .map(|e| u16::try_from(e.as_u64()?).ok())
                    .collect::<Option<Vec<_>>>()?;
                let joints = c.get("joints")?.as_array()?;
                if joints.len() != elements.len() {
                    return None;
                }
                let rest_positions = joints
                    .iter()
                    .map(|j| parse_f32_3(j.get("rest_position")?))
                    .collect::<Option<Vec<_>>>()?;
                let rest_rotations = joints
                    .iter()
                    .map(|j| parse_f32_4(j.get("rest_rotation")?))
                    .collect::<Option<Vec<_>>>()?;
                Some(ChainEntry {
                    name: c.get("name")?.as_str()?.to_string(),
                    elements,
                    rest_positions,
                    rest_rotations,
                })
            })
            .collect::<Option<Vec<_>>>()?;
        let sockets = v
            .get("sockets")?
            .as_array()?
            .iter()
            .map(|s| {
                Some(SocketEntry {
                    name: s.get("name")?.as_str()?.to_string(),
                    point: u16::try_from(s.get("point")?.as_u64()?).ok()?,
                    kind: u8::try_from(s.get("kind")?.as_u64()?).ok()?,
                    element: u16::try_from(s.get("element")?.as_u64()?).ok()?,
                    offset: parse_f32_3(s.get("offset")?)?,
                })
            })
            .collect::<Option<Vec<_>>>()?;
        Some(Self {
            format,
            model,
            kind,
            source,
            inherited_from,
            bone_count,
            alignment,
            bones,
            chains,
            sockets,
        })
    }

    /// Looks up a canonical bone by name.
    #[must_use]
    pub fn bone(&self, name: &str) -> Option<&BoneEntry> {
        self.bones.iter().find(|b| b.name == name)
    }

    /// Looks up a chain by name.
    #[must_use]
    pub fn chain(&self, name: &str) -> Option<&ChainEntry> {
        self.chains.iter().find(|c| c.name == name)
    }

    /// Looks up a socket by name.
    #[must_use]
    pub fn socket(&self, name: &str) -> Option<&SocketEntry> {
        self.sockets.iter().find(|s| s.name == name)
    }
}

/// Counts for one canonical rig kind in [`RigReport`].
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct KindCounts {
    pub labelled: usize,
    pub inherited: usize,
    pub overridden: usize,
    pub failed: usize,
}

impl KindCounts {
    #[must_use]
    pub const fn total(self) -> usize {
        self.labelled + self.inherited + self.overridden + self.failed
    }

    fn record(&mut self, source: RigSource) {
        match source {
            RigSource::Labelled => self.labelled += 1,
            RigSource::Inherited => self.inherited += 1,
            RigSource::Overridden => self.overridden += 1,
        }
    }

    fn to_json(self) -> Value {
        json!({
            "labelled": self.labelled,
            "inherited": self.inherited,
            "overridden": self.overridden,
            "failed": self.failed,
            "total": self.total(),
        })
    }
}

/// One model that failed rig-map generation.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RigFailure {
    pub model: String,
    pub archive_kind: &'static str,
    pub reason: String,
}

/// Summary report produced by a batch rig-map import (§2.4, §7).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct RigReport {
    pub person: KindCounts,
    pub creature: KindCounts,
    pub prop: KindCounts,
    /// Party (`c*`) + NPC (`n*`) models labelled or inherited before overrides (§2.4 target: >= 250/259).
    pub people_before_overrides: usize,
    /// Party (`c*`) + NPC (`n*`) models with a skeleton (259 in FFX).
    pub people_total: usize,
    /// Party (`c*`) + NPC (`n*`) models covered after overrides.
    pub people_after_overrides: usize,
    /// Archive `.chr` models with 0 bones (e.g. boneless `skl` files).
    pub no_skeleton: Vec<String>,
    /// Models that failed to produce a rig map.
    pub failures: Vec<RigFailure>,
}

impl RigReport {
    #[must_use]
    pub fn to_json(&self) -> Value {
        let failures: Vec<Value> = self
            .failures
            .iter()
            .map(|f| {
                json!({
                    "model": f.model,
                    "archive_kind": f.archive_kind,
                    "reason": f.reason,
                })
            })
            .collect();
        json!({
            "format": FORMAT,
            "person": self.person.to_json(),
            "creature": self.creature.to_json(),
            "prop": self.prop.to_json(),
            "people_before_overrides": self.people_before_overrides,
            "people_after_overrides": self.people_after_overrides,
            "people_total": self.people_total,
            "no_skeleton": self.no_skeleton,
            "failures": failures,
        })
    }
}

/// Input for one model in [`build_catalog`].
#[derive(Debug, Clone)]
pub struct ModelInput {
    pub name: String,
    /// Archive kind: `"party"`, `"person"`, `"monster"`, `"aeon"`, `"skeleton"`, `"weapon"`, `"object"`.
    pub archive_kind: &'static str,
    pub bones: Vec<Bone>,
    pub points: Vec<Point>,
}

/// Checked-in fallback override for a model whose `.chr` lacks attachment
/// points (or carries broken hand points) and has a unique parent list (§10 Q2).
/// Element indices were read directly from each model's `.chr` skeleton.
pub struct RigOverride {
    pub model: &'static str,
    pub kind: RigKind,
    pub bones: &'static [(&'static str, u16)],
    pub chains: &'static [(&'static str, &'static [u16])],
    /// Optional fallback sockets `(name, point_id, element)` for models with no/broken points.
    pub sockets: &'static [(&'static str, u16, u16)],
}

/// Fallback override table (§10 Q2), consulted only after auto-labelling and
/// parent-list inheritance fail.
pub const OVERRIDES: &[RigOverride] = &[
    // c051: 118-bone party variant (1/10 scale, 0 attachment points, unique parent list).
    RigOverride {
        model: "c051",
        kind: RigKind::Person,
        bones: &[
            ("Hips", 3),
            ("Spine", 6),
            ("Chest", 7),
            ("Neck", 60),
            ("Head", 61),
            ("Jaw", 63),
            ("LeftShoulder", 9),
            ("LeftUpperArm", 12),
            ("LeftLowerArm", 13),
            ("LeftHand", 16),
            ("RightShoulder", 35),
            ("RightUpperArm", 38),
            ("RightLowerArm", 39),
            ("RightHand", 42),
            ("LeftUpperLeg", 91),
            ("LeftLowerLeg", 92),
            ("LeftFoot", 95),
            ("LeftToes", 96),
            ("RightUpperLeg", 78),
            ("RightLowerLeg", 79),
            ("RightFoot", 82),
            ("RightToes", 83),
        ],
        chains: &[],
        sockets: &[
            ("Root", 0x00, 0),
            ("Head", 0x01, 61),
            ("Neck", 0x09, 61),
            ("Jaw", 0x0d, 63),
            ("Chest", 0x03, 7),
            ("Hips", 0x06, 3),
            ("Hand.L", 0x04, 24),
            ("Hand.R", 0x05, 50),
            ("Weapon.R", 0x0e, 50),
            ("Item.L", 0x0f, 13),
            ("Foot.L", 0x07, 95),
            ("Foot.R", 0x08, 82),
            ("Shoulder.R", 0x13, 36),
            ("Shoulder.L", 0x14, 10),
        ],
    },
    // c999: 218-bone cutscene-detail party variant (1/10 scale, 0 attachment points, unique parent list).
    RigOverride {
        model: "c999",
        kind: RigKind::Person,
        bones: &[
            ("Hips", 3),
            ("Spine", 6),
            ("Chest", 7),
            ("Neck", 100),
            ("Head", 101),
            ("Jaw", 104),
            ("LeftEye", 143),
            ("RightEye", 139),
            ("LeftShoulder", 9),
            ("LeftUpperArm", 12),
            ("LeftLowerArm", 13),
            ("LeftHand", 16),
            ("RightShoulder", 55),
            ("RightUpperArm", 58),
            ("RightLowerArm", 59),
            ("RightHand", 62),
            ("LeftUpperLeg", 173),
            ("LeftLowerLeg", 174),
            ("LeftFoot", 177),
            ("LeftToes", 178),
            ("RightUpperLeg", 160),
            ("RightLowerLeg", 161),
            ("RightFoot", 164),
            ("RightToes", 165),
        ],
        chains: &[("Eyelid.L", &[131]), ("Eyelid.R", &[132])],
        sockets: &[
            ("Root", 0x00, 0),
            ("Head", 0x01, 101),
            ("Neck", 0x09, 101),
            ("Jaw", 0x0d, 104),
            ("Chest", 0x03, 7),
            ("Hips", 0x06, 3),
            ("Hand.L", 0x04, 19),
            ("Hand.R", 0x05, 65),
            ("Weapon.R", 0x0e, 65),
            ("Item.L", 0x0f, 13),
            ("Foot.L", 0x07, 177),
            ("Foot.R", 0x08, 164),
            ("Shoulder.R", 0x13, 56),
            ("Shoulder.L", 0x14, 10),
        ],
    },
    // n240: 68-bone NPC whose .chr points 0x04/0x05/0x0e/0x0f are set to element 0.
    RigOverride {
        model: "n240",
        kind: RigKind::Person,
        bones: &[
            ("Hips", 2),
            ("Spine", 3),
            ("Chest", 4),
            ("Neck", 34),
            ("Head", 37),
            ("Jaw", 40),
            ("LeftShoulder", 6),
            ("LeftUpperArm", 9),
            ("LeftLowerArm", 10),
            ("LeftHand", 14),
            ("RightShoulder", 20),
            ("RightUpperArm", 23),
            ("RightLowerArm", 24),
            ("RightHand", 28),
            ("LeftUpperLeg", 59),
            ("LeftLowerLeg", 60),
            ("LeftFoot", 63),
            ("LeftToes", 66),
            ("RightUpperLeg", 49),
            ("RightLowerLeg", 50),
            ("RightFoot", 53),
            ("RightToes", 56),
        ],
        chains: &[],
        sockets: &[
            ("Hand.L", 0x04, 15),
            ("Hand.R", 0x05, 29),
            ("Weapon.R", 0x0e, 29),
            ("Item.L", 0x0f, 15),
        ],
    },
];

// ---------------------------------------------------------------------------
// 3D math (global bind pose composition, orthonormalization, quaternions)
// ---------------------------------------------------------------------------

#[derive(Debug, Clone, Copy)]
struct GlobalPose {
    pos: [f32; 3],
    rot: [f32; 4],
}

#[derive(Debug, Clone, Copy)]
struct Mat3 {
    /// Column vectors `[c0, c1, c2]`.
    c: [[f32; 3]; 3],
}

impl Mat3 {
    const IDENTITY: Self = Self {
        c: [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
    };

    fn from_quat([x, y, z, w]: [f32; 4]) -> Self {
        let len = (x * x + y * y + z * z + w * w).sqrt();
        let (x, y, z, w) = if len > 1e-12 {
            (x / len, y / len, z / len, w / len)
        } else {
            (0.0, 0.0, 0.0, 1.0)
        };
        let (xx, yy, zz) = (x * x, y * y, z * z);
        let (xy, xz, yz) = (x * y, x * z, y * z);
        let (wx, wy, wz) = (w * x, w * y, w * z);
        Self {
            c: [
                [1.0 - 2.0 * (yy + zz), 2.0 * (xy + wz), 2.0 * (xz - wy)],
                [2.0 * (xy - wz), 1.0 - 2.0 * (xx + zz), 2.0 * (yz + wx)],
                [2.0 * (xz + wy), 2.0 * (yz - wx), 1.0 - 2.0 * (xx + yy)],
            ],
        }
    }

    fn mul_vec(self, v: [f32; 3]) -> [f32; 3] {
        [
            self.c[0][0] * v[0] + self.c[1][0] * v[1] + self.c[2][0] * v[2],
            self.c[0][1] * v[0] + self.c[1][1] * v[1] + self.c[2][1] * v[2],
            self.c[0][2] * v[0] + self.c[1][2] * v[1] + self.c[2][2] * v[2],
        ]
    }

    fn mul(self, o: Self) -> Self {
        Self {
            c: [
                self.mul_vec(o.c[0]),
                self.mul_vec(o.c[1]),
                self.mul_vec(o.c[2]),
            ],
        }
    }

    fn scale_cols(self, s: [f32; 3]) -> Self {
        Self {
            c: [
                scale3(self.c[0], s[0]),
                scale3(self.c[1], s[1]),
                scale3(self.c[2], s[2]),
            ],
        }
    }

    /// Orthonormalises the 3x3 linear part via Gram-Schmidt and returns its
    /// unit rotation quaternion `[x, y, z, w]`.
    #[allow(clippy::many_single_char_names)]
    fn to_rotation_quat(self) -> [f32; 4] {
        let sx = len3(self.c[0]);
        if sx < 1e-9 {
            return [0.0, 0.0, 0.0, 1.0];
        }
        let x = scale3(self.c[0], 1.0 / sx);
        let y0 = sub3(self.c[1], scale3(x, dot3(x, self.c[1])));
        let sy = len3(y0);
        if sy < 1e-9 {
            return [0.0, 0.0, 0.0, 1.0];
        }
        let y = scale3(y0, 1.0 / sy);
        let z = cross3(x, y);
        let m = Self { c: [x, y, z] };
        let (m00, m11, m22) = (m.c[0][0], m.c[1][1], m.c[2][2]);
        let tr = m00 + m11 + m22;
        let q = if tr > 0.0 {
            let s = (tr + 1.0).sqrt() * 2.0;
            [
                (m.c[1][2] - m.c[2][1]) / s,
                (m.c[2][0] - m.c[0][2]) / s,
                (m.c[0][1] - m.c[1][0]) / s,
                0.25 * s,
            ]
        } else if m00 > m11 && m00 > m22 {
            let s = (1.0 + m00 - m11 - m22).sqrt() * 2.0;
            [
                0.25 * s,
                (m.c[1][0] + m.c[0][1]) / s,
                (m.c[2][0] + m.c[0][2]) / s,
                (m.c[1][2] - m.c[2][1]) / s,
            ]
        } else if m11 > m22 {
            let s = (1.0 + m11 - m00 - m22).sqrt() * 2.0;
            [
                (m.c[1][0] + m.c[0][1]) / s,
                0.25 * s,
                (m.c[2][1] + m.c[1][2]) / s,
                (m.c[2][0] - m.c[0][2]) / s,
            ]
        } else {
            let s = (1.0 + m22 - m00 - m11).sqrt() * 2.0;
            [
                (m.c[2][0] + m.c[0][2]) / s,
                (m.c[2][1] + m.c[1][2]) / s,
                0.25 * s,
                (m.c[0][1] - m.c[1][0]) / s,
            ]
        };
        normalize_quat(q)
    }
}

#[derive(Debug, Clone, Copy)]
struct Affine {
    r: Mat3,
    t: [f32; 3],
}

impl Affine {
    const IDENTITY: Self = Self {
        r: Mat3::IDENTITY,
        t: [0.0, 0.0, 0.0],
    };

    fn mul(self, o: Self) -> Self {
        Self {
            r: self.r.mul(o.r),
            t: add3(self.r.mul_vec(o.t), self.t),
        }
    }
}

fn add3(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    [a[0] + b[0], a[1] + b[1], a[2] + b[2]]
}

fn sub3(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    [a[0] - b[0], a[1] - b[1], a[2] - b[2]]
}

fn scale3(a: [f32; 3], s: f32) -> [f32; 3] {
    [a[0] * s, a[1] * s, a[2] * s]
}

fn dot3(a: [f32; 3], b: [f32; 3]) -> f32 {
    a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
}

fn cross3(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    [
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    ]
}

fn len3(a: [f32; 3]) -> f32 {
    dot3(a, a).sqrt()
}

fn dist3(a: [f32; 3], b: [f32; 3]) -> f32 {
    len3(sub3(a, b))
}

fn normalize_quat(q: [f32; 4]) -> [f32; 4] {
    let l = (q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]).sqrt();
    if l < 1e-12 {
        return [0.0, 0.0, 0.0, 1.0];
    }
    let sign = if q[3] < 0.0 { -1.0 } else { 1.0 };
    [
        q[0] * sign / l,
        q[1] * sign / l,
        q[2] * sign / l,
        q[3] * sign / l,
    ]
}

fn round1(v: f32) -> f64 {
    (f64::from(v) * 1_000_000.0).round() / 1_000_000.0
}

fn round3(v: [f32; 3]) -> [f64; 3] {
    [round1(v[0]), round1(v[1]), round1(v[2])]
}

fn round4(v: [f32; 4]) -> [f64; 4] {
    [round1(v[0]), round1(v[1]), round1(v[2]), round1(v[3])]
}

fn parse_f32(v: &Value) -> Option<f32> {
    #[allow(clippy::cast_possible_truncation)]
    v.as_f64().map(|x| x as f32)
}

fn parse_f32_3(v: &Value) -> Option<[f32; 3]> {
    let a = v.as_array()?;
    if a.len() != 3 {
        return None;
    }
    Some([parse_f32(&a[0])?, parse_f32(&a[1])?, parse_f32(&a[2])?])
}

fn parse_f32_4(v: &Value) -> Option<[f32; 4]> {
    let a = v.as_array()?;
    if a.len() != 4 {
        return None;
    }
    Some([
        parse_f32(&a[0])?,
        parse_f32(&a[1])?,
        parse_f32(&a[2])?,
        parse_f32(&a[3])?,
    ])
}

/// Composes global bind poses for every bone (handles arbitrary parent order
/// and guards against parent cycles).
fn global_bind_poses(bones: &[Bone]) -> Vec<GlobalPose> {
    fn resolve(
        i: usize,
        bones: &[Bone],
        locals: &[Affine],
        resolved: &mut [Option<Affine>],
        visiting: &mut [bool],
    ) -> Affine {
        if let Some(g) = resolved[i] {
            return g;
        }
        if visiting[i] {
            return Affine::IDENTITY;
        }
        visiting[i] = true;
        let g = match bones[i].parent.map(usize::from) {
            Some(p) if p != i && p < bones.len() => {
                let pg = resolve(p, bones, locals, resolved, visiting);
                pg.mul(locals[i])
            }
            _ => locals[i],
        };
        visiting[i] = false;
        resolved[i] = Some(g);
        g
    }

    let n = bones.len();
    let locals: Vec<Affine> = bones
        .iter()
        .map(|b| Affine {
            r: Mat3::from_quat(b.rotation).scale_cols(b.scale),
            t: b.translation,
        })
        .collect();
    let mut resolved: Vec<Option<Affine>> = vec![None; n];
    let mut visiting = vec![false; n];

    (0..n)
        .map(|i| {
            let g = resolve(i, bones, &locals, &mut resolved, &mut visiting);
            GlobalPose {
                pos: g.t,
                rot: g.r.to_rotation_quat(),
            }
        })
        .collect()
}

fn children_of(bones: &[Bone]) -> Vec<Vec<usize>> {
    let mut ch = vec![Vec::new(); bones.len()];
    for (i, b) in bones.iter().enumerate() {
        if let Some(p) = b.parent.map(usize::from)
            && p != i
            && p < bones.len()
        {
            ch[p].push(i);
        }
    }
    ch
}

/// Ancestors of `start` up to its root (inclusive), with cycle guard.
fn ancestors(bones: &[Bone], start: usize) -> Vec<usize> {
    let mut out = Vec::new();
    let mut seen = HashSet::new();
    let mut cur = start;
    while cur < bones.len() && seen.insert(cur) {
        out.push(cur);
        match bones[cur].parent.map(usize::from) {
            Some(p) if p != cur && p < bones.len() => cur = p,
            _ => break,
        }
    }
    out
}

/// Lowest common ancestor of `a` and `b`, if any.
fn lca(bones: &[Bone], a: usize, b: usize) -> Option<usize> {
    let anc_a: HashSet<usize> = ancestors(bones, a).into_iter().collect();
    ancestors(bones, b).into_iter().find(|x| anc_a.contains(x))
}

/// Walks up from `start` until reaching any bone in `stop` (inclusive) or the root.
fn walk_up(bones: &[Bone], start: usize, stop: &HashSet<usize>) -> Vec<usize> {
    let mut out = Vec::new();
    let mut seen = HashSet::new();
    let mut cur = start;
    while cur < bones.len() && seen.insert(cur) {
        out.push(cur);
        if stop.contains(&cur) {
            break;
        }
        match bones[cur].parent.map(usize::from) {
            Some(p) if p != cur && p < bones.len() => cur = p,
            _ => break,
        }
    }
    out
}

/// Merges consecutive co-located bones (distance `<= eps`) along a root-to-tip
/// chain into distinct-position joints, keeping the **last** bone of each
/// co-located cluster (except for `pin_first`, where the root anchor is kept
/// separate). Keeping the last bone of a co-located helper run (`a -> b -> c`
/// before child `d` translates away) captures the full accumulated rotation
/// `G[c]` driving the outgoing segment.
fn merge_joints(
    globals: &[GlobalPose],
    chain: &[usize],
    eps: f32,
    pin_first: bool,
) -> Vec<usize> {
    if chain.is_empty() {
        return Vec::new();
    }
    let mut clusters: Vec<(usize, usize)> = Vec::new(); // (first, last) of each position cluster
    let start_idx = if pin_first {
        clusters.push((chain[0], chain[0]));
        1
    } else {
        0
    };
    for &b in &chain[start_idx..] {
        let only_pinned = pin_first && clusters.len() == 1;
        if let Some(last) = clusters.last_mut()
            && dist3(globals[b].pos, globals[last.0].pos) <= eps
        {
            if !only_pinned {
                last.1 = b;
            }
            continue;
        }
        clusters.push((b, b));
    }
    clusters.into_iter().map(|(_, last)| last).collect()
}

fn bone_entry(name: impl Into<String>, element: usize, globals: &[GlobalPose]) -> BoneEntry {
    #[allow(clippy::cast_possible_truncation)]
    let el = element as u16;
    BoneEntry {
        name: name.into(),
        element: el,
        rest_position: globals[element].pos,
        rest_rotation: globals[element].rot,
    }
}

fn chain_entry(name: impl Into<String>, elements: &[usize], globals: &[GlobalPose]) -> ChainEntry {
    #[allow(clippy::cast_possible_truncation)]
    let els: Vec<u16> = elements.iter().map(|&e| e as u16).collect();
    let rest_positions = elements.iter().map(|&e| globals[e].pos).collect();
    let rest_rotations = elements.iter().map(|&e| globals[e].rot).collect();
    ChainEntry {
        name: name.into(),
        elements: els,
        rest_positions,
        rest_rotations,
    }
}

// ---------------------------------------------------------------------------
// Sockets (§4.5)
// ---------------------------------------------------------------------------

/// Named sockets from `.chr` attachment points (§4.5).
/// Left/right strictly follow §4.5: `0x04 = Hand.L`, `0x05 = Hand.R`,
/// `0x07 = Foot.L`, `0x08 = Foot.R`, `0x13 = Shoulder.R`, `0x14 = Shoulder.L`.
const SOCKET_SPEC: &[(&str, &[u16])] = &[
    ("Root", &[0x00]),
    ("Head", &[0x01]),
    ("Neck", &[0x09]),
    ("Jaw", &[0x0d]),
    ("Chest", &[0x03, 0x10, 0x11]),
    ("Hips", &[0x06]),
    ("Hand.L", &[0x04]),
    ("Hand.R", &[0x05]),
    ("Weapon.R", &[0x0e]),
    ("Item.L", &[0x0f]),
    ("Foot.L", &[0x07]),
    ("Foot.R", &[0x08]),
    ("Shoulder.R", &[0x13]),
    ("Shoulder.L", &[0x14]),
];

fn valid_point_map(points: &[Point], bone_count: usize) -> HashMap<u16, Point> {
    let mut map = HashMap::new();
    for &p in points {
        if p.element >= 0 && usize::from(p.element.cast_unsigned()) < bone_count {
            map.entry(p.id).or_insert(p);
        }
    }
    map
}

fn sockets_from_points(points: &[Point], bone_count: usize) -> Vec<SocketEntry> {
    let map = valid_point_map(points, bone_count);
    let mut out = Vec::new();
    for &(name, ids) in SOCKET_SPEC {
        if let Some(p) = ids.iter().find_map(|id| map.get(id)) {
            let offset = if p.kind == 1 {
                p.offset
            } else {
                [0.0, 0.0, 0.0]
            };
            out.push(SocketEntry {
                name: name.to_string(),
                point: p.id,
                kind: p.kind,
                element: p.element.cast_unsigned(),
                offset,
            });
        }
    }
    out
}

fn merge_sockets(
    own: Vec<SocketEntry>,
    fallback: &[SocketEntry],
    bone_count: usize,
) -> Vec<SocketEntry> {
    let mut out = own;
    let present: HashSet<String> = out.iter().map(|s| s.name.clone()).collect();
    for s in fallback {
        if !present.contains(&s.name) && usize::from(s.element) < bone_count {
            out.push(s.clone());
        }
    }
    out
}

fn compute_alignment(
    globals: &[GlobalPose],
    hips: Option<usize>,
    head: Option<usize>,
    feet: &[usize],
) -> Alignment {
    if globals.is_empty() {
        return Alignment {
            rotation: ALIGNMENT_ROTATION,
            y_down: true,
            height: 0.0,
            feet_y: 0.0,
            hips_height: 0.0,
        };
    }
    let min_y = globals
        .iter()
        .map(|g| g.pos[1])
        .fold(f32::INFINITY, f32::min);
    let max_y = globals
        .iter()
        .map(|g| g.pos[1])
        .fold(f32::NEG_INFINITY, f32::max);
    // In y-down game space, larger Y is closer to the floor.
    let feet_y = if feet.is_empty() {
        max_y
    } else {
        feet.iter()
            .map(|&f| globals[f].pos[1])
            .fold(f32::NEG_INFINITY, f32::max)
    };
    let height = match head {
        Some(h) if feet_y > globals[h].pos[1] => feet_y - globals[h].pos[1],
        _ => (max_y - min_y).max(0.0),
    };
    let hips_height = match hips {
        Some(hp) if feet_y > globals[hp].pos[1] => feet_y - globals[hp].pos[1],
        _ => 0.0,
    };
    Alignment {
        rotation: ALIGNMENT_ROTATION,
        y_down: true,
        height,
        feet_y,
        hips_height,
    }
}

// ---------------------------------------------------------------------------
// Person labeller (§4.1, §4.5, §8)
// ---------------------------------------------------------------------------

struct LimbResult {
    shoulder: Option<usize>,
    upper: usize,
    lower: usize,
    end: usize,
    toes: Option<usize>,
    long_segs: Vec<f32>,
    chain_bones: Vec<usize>,
}

fn label_arm(
    bones: &[Bone],
    globals: &[GlobalPose],
    hand_anchor: usize,
    spine_set: &HashSet<usize>,
    body_height: f32,
    eps: f32,
    side_label: &str,
) -> std::result::Result<LimbResult, String> {
    let mut raw = walk_up(bones, hand_anchor, spine_set);
    raw.reverse(); // root (spine) first, hand last
    if raw.len() < 3 || !spine_set.contains(&raw[0]) {
        return Err(format!("arm.{side_label} not connected to spine"));
    }
    let js = merge_joints(globals, &raw, eps, true);
    if js.len() < 4 {
        return Err(format!("arm.{side_label} too few joints ({})", js.len()));
    }
    let segs: Vec<f32> = js
        .windows(2)
        .map(|w| dist3(globals[w[0]].pos, globals[w[1]].pos))
        .collect();
    let long_thresh = 0.08 * body_height;
    // Exclude the spine-to-clavicle stub (index 0) when counting long limb segments.
    let long_segs: Vec<f32> = segs
        .iter()
        .skip(1)
        .copied()
        .filter(|&s| s > long_thresh)
        .collect();
    if long_segs.len() < 2 {
        return Err(format!("arm.{side_label} {} long", long_segs.len()));
    }
    // Find the best consecutive pair (u, u+1) with u >= 1 where both segments are long:
    // j[u] = UpperArm, j[u+1] = LowerArm, j[u+2] = Hand.
    let best_u = (1..segs.len().saturating_sub(1))
        .filter(|&u| segs[u] > long_thresh && segs[u + 1] > long_thresh)
        .max_by(|&a, &b| {
            (segs[a] + segs[a + 1])
                .partial_cmp(&(segs[b] + segs[b + 1]))
                .unwrap_or(std::cmp::Ordering::Equal)
        });
    let Some(u) = best_u else {
        return Err(format!("arm.{side_label} no consecutive upper+lower segments"));
    };
    // Shoulder/clavicle: if there is a joint between the spine (j[0]) and UpperArm (j[u]),
    // pick the one starting the longest clavicle segment leading into UpperArm.
    let shoulder = if u >= 2 {
        (1..u)
            .max_by(|&a, &b| {
                segs[a]
                    .partial_cmp(&segs[b])
                    .unwrap_or(std::cmp::Ordering::Equal)
            })
            .map(|k| js[k])
    } else {
        None
    };
    Ok(LimbResult {
        shoulder,
        upper: js[u],
        lower: js[u + 1],
        end: js[u + 2],
        toes: None,
        long_segs,
        chain_bones: raw,
    })
}

#[allow(clippy::too_many_arguments)]
fn label_leg(
    bones: &[Bone],
    children: &[Vec<usize>],
    globals: &[GlobalPose],
    foot_anchor: usize,
    leg_stop: &HashSet<usize>,
    body_height: f32,
    eps: f32,
    side_label: &str,
) -> std::result::Result<LimbResult, String> {
    let mut raw = walk_up(bones, foot_anchor, leg_stop);
    raw.reverse(); // pelvis_split first, foot last
    if raw.len() < 3 || !leg_stop.contains(&raw[0]) {
        return Err(format!("leg.{side_label} not connected to pelvis"));
    }
    let js = merge_joints(globals, &raw, eps, true);
    if js.len() < 3 {
        return Err(format!("leg.{side_label} too few joints ({})", js.len()));
    }
    let segs: Vec<f32> = js
        .windows(2)
        .map(|w| dist3(globals[w[0]].pos, globals[w[1]].pos))
        .collect();
    let long_thresh = 0.08 * body_height;
    let long_segs: Vec<f32> = segs
        .iter()
        .copied()
        .filter(|&s| s > long_thresh)
        .collect();
    if long_segs.len() < 2 || long_segs.len() > 3 {
        return Err(format!("leg.{side_label} {} long", long_segs.len()));
    }
    // Prefer starting after the pelvis-to-hip-socket lateral offset (u >= 1) when possible.
    let best_u = (1..segs.len().saturating_sub(1))
        .filter(|&u| segs[u] > long_thresh && segs[u + 1] > long_thresh)
        .max_by(|&a, &b| {
            (segs[a] + segs[a + 1])
                .partial_cmp(&(segs[b] + segs[b + 1]))
                .unwrap_or(std::cmp::Ordering::Equal)
        })
        .or_else(|| {
            (0..segs.len().saturating_sub(1))
                .filter(|&u| segs[u] > long_thresh && segs[u + 1] > long_thresh)
                .max_by(|&a, &b| {
                    (segs[a] + segs[a + 1])
                        .partial_cmp(&(segs[b] + segs[b + 1]))
                        .unwrap_or(std::cmp::Ordering::Equal)
                })
        });
    let Some(u) = best_u else {
        return Err(format!("leg.{side_label} no consecutive thigh+shin segments"));
    };
    let foot = js[u + 2];
    // Toes: either already on the chain past Foot (like Wakka c003 where point 0x7 is at the toe),
    // or a forward (-Z) child extending beyond Foot (like Tidus c001 bone 96). A joint on the
    // chain that is not in front of the foot is a heel helper (the n076 family's point 0x7 sits
    // behind the ankle), so the toe is then searched below it like any other.
    let toes = if u + 3 < js.len() && is_forward_of(globals, foot, js[u + 3], eps) {
        Some(js[u + 3])
    } else {
        find_toe_child(children, globals, foot, eps)
    }
    // Keep the last bone of the toe's co-located cluster, as merge_joints does for every
    // other joint: its global rotation carries the helpers' (most clips animate the last one).
    .map(|t| last_colocated(children, globals, t, eps));
    Ok(LimbResult {
        shoulder: None,
        upper: js[u],
        lower: js[u + 1],
        end: foot,
        toes,
        long_segs,
        chain_bones: raw,
    })
}

fn find_toe_child(
    children: &[Vec<usize>],
    globals: &[GlobalPose],
    foot: usize,
    eps: f32,
) -> Option<usize> {
    let foot_pos = globals[foot].pos;
    // Walk through co-located helper bones under `foot`, and short heel helpers behind it
    // (within 3 eps), to find the first child moving forward (-Z).
    let mut stack = vec![(foot, 0usize)];
    let mut visited = HashSet::new();
    let mut best: Option<(usize, f32)> = None;
    while let Some((cur, depth)) = stack.pop() {
        if !visited.insert(cur) {
            continue;
        }
        for &c in &children[cur] {
            let d = dist3(globals[c].pos, foot_pos);
            if is_forward_of(globals, foot, c, eps) {
                let dz = foot_pos[2] - globals[c].pos[2];
                if best.is_none_or(|(_, bd)| dz > bd) {
                    best = Some((c, dz));
                }
            } else if d <= 3.0 * eps && depth < 4 {
                stack.push((c, depth + 1));
            }
        }
    }
    best.map(|(b, _)| b)
}

/// Whether `bone` lies in front of `foot` (forward is -Z in game space).
fn is_forward_of(globals: &[GlobalPose], foot: usize, bone: usize, eps: f32) -> bool {
    let d = dist3(globals[bone].pos, globals[foot].pos);
    let dz = globals[foot].pos[2] - globals[bone].pos[2];
    d > eps && dz > 0.25 * d
}

/// The last bone of `start`'s co-located run of single children.
fn last_colocated(children: &[Vec<usize>], globals: &[GlobalPose], start: usize, eps: f32) -> usize {
    let mut cur = start;
    let mut seen = HashSet::new();
    while seen.insert(cur) {
        let near: Vec<usize> = children[cur]
            .iter()
            .copied()
            .filter(|&c| dist3(globals[c].pos, globals[start].pos) <= eps)
            .collect();
        match near.as_slice() {
            [only] => cur = *only,
            _ => break,
        }
    }
    cur
}

/// Checks whether two limb segment-length slices match within `tol` (used for
/// bilaterally symmetric skeletons held in an asymmetric bind pose like Wakka).
fn segments_symmetric(a: &[f32], b: &[f32], tol: f32) -> bool {
    a.len() == b.len()
        && !a.is_empty()
        && a.iter().zip(b).all(|(&x, &y)| (x - y).abs() <= tol)
}

/// For a split-pelvis skeleton (where the leg split `lca(foot_l, foot_r)` is not
/// a descendant of `hips`), returns the rotating lower-pelvis bone on the path
/// `COG -> pelvis_split`: the last bone strictly below `COG` co-located with
/// `COG` within `eps` (carrying lower-pelvis rotation and skin weights on FFX
/// and FFX-2 rigs), falling back to `pelvis_split` itself. Returns `None` for
/// standard unified-pelvis humanoids where legs hang directly under `hips`.
fn split_pelvis_bone(
    bones: &[Bone],
    globals: &[GlobalPose],
    hips: usize,
    foot_l: usize,
    foot_r: usize,
    eps: f32,
) -> Option<usize> {
    let ps = lca(bones, foot_l, foot_r)?;
    let ps_anc = ancestors(bones, ps);
    if ps_anc.contains(&hips) {
        return None;
    }
    let cog = lca(bones, hips, ps)?;
    let cog_idx = ps_anc.iter().position(|&b| b == cog)?;
    let mut chosen = None;
    for &b in ps_anc[..cog_idx].iter().rev() {
        if dist3(globals[b].pos, globals[cog].pos) <= eps {
            chosen = Some(b);
        } else {
            break;
        }
    }
    Some(chosen.unwrap_or(ps))
}

/// Labels a humanoid ("person") skeleton from its bind pose and `.chr`
/// attachment points (§4.1, §4.5, §8).
///
/// # Errors
/// Returns a human-readable failure reason if the skeleton does not satisfy
/// the humanoid anchor, limb-segment, vertical-order, or symmetry checks.
#[allow(clippy::too_many_lines)]
pub fn label_person(
    model: &str,
    bones: &[Bone],
    points: &[Point],
) -> std::result::Result<RigMap, String> {
    let n = bones.len();
    if n < 10 {
        return Err(format!("too few bones ({n})"));
    }
    let globals = global_bind_poses(bones);
    let children = children_of(bones);
    let pt_map = valid_point_map(points, n);

    let req = |id: u16, label: &str| -> std::result::Result<usize, String> {
        pt_map
            .get(&id)
            .map(|p| usize::from(p.element.cast_unsigned()))
            .ok_or_else(|| format!("missing point 0x{id:02x} ({label})"))
    };
    let head = req(0x09, "head")?;
    let hips = req(0x06, "hips")?;
    // §4.5 socket table: 0x04 = Hand.L, 0x05 = Hand.R, 0x07 = Foot.L, 0x08 = Foot.R.
    let hand_l = req(0x04, "Hand.L")?;
    let hand_r = req(0x05, "Hand.R")?;
    let foot_l = req(0x07, "Foot.L")?;
    let foot_r = req(0x08, "Foot.R")?;

    // Head must be above hips (y-down: smaller y is higher).
    if globals[head].pos[1] >= globals[hips].pos[1] || !globals[head].pos[1].is_finite() {
        return Err("head not above hips".to_string());
    }
    let feet_y = globals[foot_l].pos[1].max(globals[foot_r].pos[1]);
    let body_height = feet_y - globals[head].pos[1];
    if body_height <= 1e-3 || globals[hips].pos[1] >= feet_y {
        return Err("invalid standing height (hips/feet/head order)".to_string());
    }
    let eps = 0.01 * body_height;

    // Spine from hips (or LCA of head and hips) up to head.
    // On split-pelvis rigs where point 0x06 landed on the lower leg-pelvis branch
    // (e.g. x2_c202), keep Hips on the upper spine branch (the last bone co-located
    // with COG along spine_raw) so Hips is always an ancestor of Spine/Chest/Head
    // while Pelvis owns the lower-pelvis branch.
    let head_anc = ancestors(bones, head);
    let hips_anc: HashSet<usize> = ancestors(bones, hips).into_iter().collect();
    let Some(common_idx) = head_anc.iter().position(|b| hips_anc.contains(b)) else {
        return Err("head and hips unrelated".to_string());
    };
    let mut spine_raw: Vec<usize> = head_anc[..=common_idx].iter().rev().copied().collect();
    let mut hips = hips;
    if !head_anc.contains(&hips) {
        let cog = spine_raw[0];
        let mut upper = cog;
        for &b in &spine_raw[1..] {
            if dist3(globals[b].pos, globals[cog].pos) <= eps {
                upper = b;
            } else {
                break;
            }
        }
        hips = upper;
        if let Some(hi) = spine_raw.iter().position(|&b| b == hips) {
            spine_raw = spine_raw[hi..].to_vec();
        }
    } else if spine_raw[0] != hips {
        let hi = head_anc.iter().position(|&b| b == hips).expect("contains");
        spine_raw = head_anc[..=hi].iter().rev().copied().collect();
    }
    let hips_anc: HashSet<usize> = ancestors(bones, hips).into_iter().collect();
    let spine_set: HashSet<usize> = spine_raw.iter().copied().chain(hips_anc.iter().copied()).collect();

    // Chest branch: where left and right arms meet on the spine.
    let chest_branch = lca(bones, hand_l, hand_r)
        .filter(|b| spine_raw.contains(b))
        .or_else(|| {
            pt_map
                .get(&0x03)
                .map(|p| usize::from(p.element.cast_unsigned()))
                .filter(|b| spine_raw.contains(b))
        });

    // Pelvis split: where left and right legs diverge (excludes the shared pelvis stub from leg segments).
    let mut leg_stop = spine_set.clone();
    if let Some(pelvis_split) = lca(bones, foot_l, foot_r) {
        for b in ancestors(bones, pelvis_split) {
            leg_stop.insert(b);
        }
    }

    let arm_l = label_arm(bones, &globals, hand_l, &spine_set, body_height, eps, "L")?;
    let arm_r = label_arm(bones, &globals, hand_r, &spine_set, body_height, eps, "R")?;
    let leg_l = label_leg(
        bones,
        &children,
        &globals,
        foot_l,
        &leg_stop,
        body_height,
        eps,
        "L",
    )?;
    let leg_r = label_leg(
        bones,
        &children,
        &globals,
        foot_r,
        &leg_stop,
        body_height,
        eps,
        "R",
    )?;

    // Symmetry check (§8 first risk — Wakka c003/c045):
    // 1. Standard mirrored bind pose: hands mirror about hips X within 5% of body height.
    // 2. Skeleton-shape symmetry (for models like Wakka whose bind pose bends one arm across the body):
    //    feet mirror about hips X and Y within 5% of body height, head is centered over hips within 10%,
    //    and left/right arm and leg long-segment lengths match within 3% of body height.
    let hips_x = globals[hips].pos[0];
    let hands_dx = ((globals[hand_l].pos[0] - hips_x) + (globals[hand_r].pos[0] - hips_x)).abs();
    let hands_mirrored = hands_dx <= 0.05 * body_height
        && globals[hand_l].pos[0] > globals[hand_r].pos[0];
    let feet_dx = ((globals[foot_l].pos[0] - hips_x) + (globals[foot_r].pos[0] - hips_x)).abs();
    let feet_height_diff = (globals[foot_l].pos[1] - globals[foot_r].pos[1]).abs();
    let feet_mirrored = feet_dx <= 0.05 * body_height
        && feet_height_diff <= 0.05 * body_height
        && globals[foot_l].pos[0] > globals[foot_r].pos[0];
    let head_centered = (globals[head].pos[0] - hips_x).abs() <= 0.10 * body_height;
    let shape_symmetric = feet_mirrored
        && head_centered
        && segments_symmetric(&arm_l.long_segs, &arm_r.long_segs, 0.03 * body_height)
        && segments_symmetric(&leg_l.long_segs, &leg_r.long_segs, 0.03 * body_height);
    if !hands_mirrored && !shape_symmetric {
        return Err("hands not mirrored and skeleton shape asymmetric".to_string());
    }

    // Name the spine joints from Hips to Head without collapsing across chest_branch.
    let mut mapped_bones: Vec<BoneEntry> = Vec::new();
    mapped_bones.push(bone_entry("Hips", hips, &globals));
    if let Some(pelvis) = split_pelvis_bone(bones, &globals, hips, foot_l, foot_r, eps) {
        mapped_bones.push(bone_entry("Pelvis", pelvis, &globals));
    }

    let chest_pos = chest_branch
        .and_then(|cb| spine_raw.iter().position(|&b| b == cb))
        .unwrap_or_else(|| spine_raw.len().saturating_sub(2).max(1));

    // Bones strictly between spine_raw[0] (hips) and spine_raw[chest_pos] (chest).
    let mid_spine = if chest_pos > 1 {
        let mut mid = merge_joints(&globals, &spine_raw[1..chest_pos], eps, false);
        mid.retain(|&b| {
            dist3(globals[b].pos, globals[hips].pos) > eps
                && dist3(globals[b].pos, globals[spine_raw[chest_pos]].pos) > eps
        });
        mid
    } else {
        Vec::new()
    };

    let chest_elem = spine_raw[chest_pos];
    match mid_spine.len() {
        0 => {
            if chest_elem != hips && chest_elem != head {
                mapped_bones.push(bone_entry("Spine", chest_elem, &globals));
                mapped_bones.push(bone_entry("Chest", chest_elem, &globals));
            }
        }
        1 => {
            mapped_bones.push(bone_entry("Spine", mid_spine[0], &globals));
            if chest_elem != head {
                mapped_bones.push(bone_entry("Chest", chest_elem, &globals));
            }
        }
        _ => {
            mapped_bones.push(bone_entry("Spine", mid_spine[0], &globals));
            mapped_bones.push(bone_entry("Chest", mid_spine[mid_spine.len() / 2], &globals));
            if chest_elem != head {
                mapped_bones.push(bone_entry("UpperChest", chest_elem, &globals));
            }
        }
    }

    // Neck: bones strictly between chest_elem and head.
    if chest_pos + 1 < spine_raw.len() - 1 {
        let between = &spine_raw[chest_pos + 1..spine_raw.len() - 1];
        // The last bone before Head accumulates all co-located neck-base rotations (e.g. c001 bone 60).
        let neck_elem = *between.last().expect("non-empty");
        mapped_bones.push(bone_entry("Neck", neck_elem, &globals));
    }
    mapped_bones.push(bone_entry("Head", head, &globals));

    if let Some(p) = pt_map.get(&0x0d) {
        mapped_bones.push(bone_entry(
            "Jaw",
            usize::from(p.element.cast_unsigned()),
            &globals,
        ));
    }
    // Points 0x0c/0x0b are eyes only where they hang under the head: Lulu's (c005) 0x0b is
    // element 0, the root at her feet, and Rikku's (c007, c041) 0x0c is a bone at her hand.
    let neck_elem = mapped_bones.iter().find(|b| b.name == "Neck").map(|b| usize::from(b.element));
    let under_head = |el: usize| {
        let anc = ancestors(bones, el);
        anc.contains(&head) || neck_elem.is_some_and(|nk| anc.contains(&nk))
    };
    for (id, name) in [(0x0c_u16, "LeftEye"), (0x0b, "RightEye")] {
        if let Some(p) = pt_map.get(&id) {
            let el = usize::from(p.element.cast_unsigned());
            if under_head(el) {
                mapped_bones.push(bone_entry(name, el, &globals));
            }
        }
    }

    // Limbs (Unity HumanBodyBones names).
    for (prefix, arm) in [("Left", &arm_l), ("Right", &arm_r)] {
        if let Some(sh) = arm.shoulder {
            mapped_bones.push(bone_entry(format!("{prefix}Shoulder"), sh, &globals));
        }
        mapped_bones.push(bone_entry(format!("{prefix}UpperArm"), arm.upper, &globals));
        mapped_bones.push(bone_entry(format!("{prefix}LowerArm"), arm.lower, &globals));
        mapped_bones.push(bone_entry(format!("{prefix}Hand"), arm.end, &globals));
    }
    for (prefix, leg) in [("Left", &leg_l), ("Right", &leg_r)] {
        mapped_bones.push(bone_entry(format!("{prefix}UpperLeg"), leg.upper, &globals));
        mapped_bones.push(bone_entry(format!("{prefix}LowerLeg"), leg.lower, &globals));
        mapped_bones.push(bone_entry(format!("{prefix}Foot"), leg.end, &globals));
        if let Some(toes) = leg.toes {
            mapped_bones.push(bone_entry(format!("{prefix}Toes"), toes, &globals));
        }
    }

    // FFXU chains: Eyelid.L/R (from points 0x16/0x15), Tail, Hair.*, Cloth.*.
    let mut core_used: HashSet<usize> = HashSet::new();
    for b in &mapped_bones {
        core_used.insert(usize::from(b.element));
    }
    for &b in spine_raw
        .iter()
        .chain(&arm_l.chain_bones)
        .chain(&arm_r.chain_bones)
        .chain(&leg_l.chain_bones)
        .chain(&leg_r.chain_bones)
    {
        core_used.insert(b);
    }
    // Exclude hand/foot subtrees (fingers, weapon mounts, toes), jaw ancestry/subtree,
    // and world root point 0x00 from hair/cloth chains.
    for &sub_root in &[arm_l.end, arm_r.end, leg_l.end, leg_r.end] {
        mark_subtree(&children, sub_root, &mut core_used);
    }
    if let Some(p) = pt_map.get(&0x0d) {
        let jaw = usize::from(p.element.cast_unsigned());
        mark_subtree(&children, jaw, &mut core_used);
        for a in walk_up(bones, jaw, &spine_set) {
            core_used.insert(a);
        }
    }
    if let Some(p) = pt_map.get(&0x00) {
        core_used.insert(usize::from(p.element.cast_unsigned()));
    }

    let mut chains = Vec::new();
    if let Some(p) = pt_map.get(&0x16) {
        let el = usize::from(p.element.cast_unsigned());
        core_used.insert(el);
        chains.push(chain_entry("Eyelid.L", &[el], &globals));
    }
    if let Some(p) = pt_map.get(&0x15) {
        let el = usize::from(p.element.cast_unsigned());
        core_used.insert(el);
        chains.push(chain_entry("Eyelid.R", &[el], &globals));
    }

    let pelvis_split = lca(bones, foot_l, foot_r);
    let mut head_anchors: HashSet<usize> = HashSet::new();
    head_anchors.insert(head);
    if let Some(neck) = mapped_bones.iter().find(|b| b.name == "Neck") {
        head_anchors.insert(usize::from(neck.element));
    }
    // Only anchor body chains on the real torso (Hips..Chest/UpperChest) and
    // pelvis_split, not world root 0 (which holds Softimage IK effector subtrees).
    let mut body_anchors: HashSet<usize> = spine_raw.iter().copied().collect();
    if let Some(ps) = pelvis_split {
        body_anchors.insert(ps);
    }
    body_anchors.remove(&head);
    if let Some(neck) = mapped_bones.iter().find(|b| b.name == "Neck") {
        body_anchors.remove(&usize::from(neck.element));
    }

    detect_person_chains(
        bones,
        &children,
        &globals,
        &core_used,
        &head_anchors,
        &body_anchors,
        hips,
        body_height,
        eps,
        &mut chains,
    );

    let mut feet_for_align = vec![leg_l.end, leg_r.end, foot_l, foot_r];
    if let Some(t) = leg_l.toes {
        feet_for_align.push(t);
    }
    if let Some(t) = leg_r.toes {
        feet_for_align.push(t);
    }
    let alignment = compute_alignment(&globals, Some(hips), Some(head), &feet_for_align);
    let sockets = sockets_from_points(points, n);

    Ok(RigMap {
        format: FORMAT,
        model: model.to_string(),
        kind: RigKind::Person,
        source: RigSource::Labelled,
        inherited_from: None,
        bone_count: n,
        alignment,
        bones: mapped_bones,
        chains,
        sockets,
    })
}

fn mark_subtree(children: &[Vec<usize>], root: usize, out: &mut HashSet<usize>) {
    let mut stack = vec![root];
    while let Some(cur) = stack.pop() {
        if out.insert(cur) {
            stack.extend_from_slice(&children[cur]);
        }
    }
}

/// Extracts linear unmapped branches starting from children of `anchors` that are
/// not in `used`, returning `(anchor, distinct_joint_elements, total_length)`.
fn extract_unmapped_chains(
    children: &[Vec<usize>],
    globals: &[GlobalPose],
    anchors: &HashSet<usize>,
    used: &HashSet<usize>,
    eps: f32,
) -> Vec<(usize, Vec<usize>, f32)> {
    let mut starts: Vec<(usize, usize)> = Vec::new();
    for &a in anchors {
        for &c in &children[a] {
            if !used.contains(&c) {
                starts.push((a, c));
            }
        }
    }
    starts.sort_unstable();
    let mut claimed: HashSet<usize> = used.clone();
    let mut found = Vec::new();
    for (anchor, start) in starts {
        if claimed.contains(&start) {
            continue;
        }
        // Walk down the primary (longest) unmapped path from `start`.
        let mut path = Vec::new();
        let mut cur = start;
        while !claimed.contains(&cur) {
            claimed.insert(cur);
            path.push(cur);
            let next = children[cur]
                .iter()
                .copied()
                .filter(|c| !claimed.contains(c))
                .max_by_key(|&c| subtree_depth(children, c, &claimed, 0));
            match next {
                Some(nx) => cur = nx,
                None => break,
            }
        }
        let merged = merge_joints(globals, &path, eps, false);
        let length: f32 = merged
            .windows(2)
            .map(|w| dist3(globals[w[0]].pos, globals[w[1]].pos))
            .sum();
        found.push((anchor, merged, length));
    }
    found
}

fn subtree_depth(
    children: &[Vec<usize>],
    node: usize,
    used: &HashSet<usize>,
    depth: usize,
) -> usize {
    if depth > 32 || used.contains(&node) {
        return depth;
    }
    children[node]
        .iter()
        .copied()
        .filter(|c| !used.contains(c))
        .map(|c| subtree_depth(children, c, used, depth + 1))
        .max()
        .unwrap_or(depth)
}

#[allow(clippy::too_many_arguments)]
fn detect_person_chains(
    bones: &[Bone],
    children: &[Vec<usize>],
    globals: &[GlobalPose],
    core_used: &HashSet<usize>,
    head_anchors: &HashSet<usize>,
    body_anchors: &HashSet<usize>,
    hips: usize,
    body_height: f32,
    eps: f32,
    chains: &mut Vec<ChainEntry>,
) {
    let hips_x = globals[hips].pos[0];
    let hips_y = globals[hips].pos[1];

    // Hair.* chains under Head/Neck.
    let mut hair_idx = 0usize;
    for (_, elems, len) in extract_unmapped_chains(children, globals, head_anchors, core_used, eps) {
        if elems.len() >= 2 && len > 0.05 * body_height {
            chains.push(chain_entry(format!("Hair.{hair_idx}"), &elems, globals));
            hair_idx += 1;
        }
    }

    // Tail and Cloth.* chains under Hips / Pelvis / Spine / Chest.
    let mut tail_taken = false;
    let mut cloth_idx = 0usize;
    let body_chains = extract_unmapped_chains(children, globals, body_anchors, core_used, eps);
    // Check for Tail first: >= 3 distinct joints, rooted near or below hips, midline, extending backward (+Z).
    let mut tail_candidates: Vec<(usize, Vec<usize>, f32)> = Vec::new();
    let mut cloth_candidates: Vec<(usize, Vec<usize>, f32)> = Vec::new();
    for (anchor, elems, len) in body_chains {
        if elems.len() < 2 {
            continue;
        }
        let root_pos = globals[elems[0]].pos;
        let tip_pos = globals[*elems.last().expect("non-empty")].pos;
        let dy = (tip_pos[1] - root_pos[1]).abs();
        let dz_back = tip_pos[2] - root_pos[2];
        let near_midline = (tip_pos[0] - hips_x).abs() <= 0.15 * body_height
            && (root_pos[0] - hips_x).abs() <= 0.15 * body_height;
        let at_pelvis = globals[anchor].pos[1] >= hips_y - 0.15 * body_height;
        // A real tail extends predominantly backward (+Z > |dY|), whereas trailing
        // dress/skirt trains hang predominantly downward (+Y > +Z).
        if elems.len() >= 3
            && at_pelvis
            && near_midline
            && dz_back > 0.15 * body_height
            && dz_back > dy
            && len > 0.20 * body_height
            && bones.len() > 10
        {
            tail_candidates.push((anchor, elems, len));
        } else if len > 0.08 * body_height {
            cloth_candidates.push((anchor, elems, len));
        }
    }
    // Longest backward midline pelvis chain becomes Tail; any others become Cloth.
    tail_candidates.sort_by(|a, b| b.2.partial_cmp(&a.2).unwrap_or(std::cmp::Ordering::Equal));
    for (_, elems, _) in tail_candidates {
        if tail_taken {
            chains.push(chain_entry(format!("Cloth.{cloth_idx}"), &elems, globals));
            cloth_idx += 1;
        } else {
            chains.push(chain_entry("Tail", &elems, globals));
            tail_taken = true;
        }
    }
    for (_, elems, _) in cloth_candidates {
        chains.push(chain_entry(format!("Cloth.{cloth_idx}"), &elems, globals));
        cloth_idx += 1;
    }
}

// ---------------------------------------------------------------------------
// Creature labeller (monsters, aeons, non-humanoid skeleton families) (§4.1)
// ---------------------------------------------------------------------------

/// Labels a non-humanoid creature skeleton from its `.chr` attachment points
/// and branching geometry (§4.1: `Root`, `Hips`, `Body`, `Head`, `Jaw`,
/// `Limb.<side><n>.<segment>`, `Tail`, `Wing.<side>`, `Chain.<n>`).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn label_creature(model: &str, bones: &[Bone], points: &[Point]) -> RigMap {
    let n = bones.len();
    let globals = global_bind_poses(bones);
    let children = children_of(bones);
    let pt_map = valid_point_map(points, n);

    let root = pt_map
        .get(&0x00)
        .map(|p| usize::from(p.element.cast_unsigned()))
        .or_else(|| bones.iter().position(|b| b.parent.is_none()))
        .unwrap_or(0);
    let hips = pt_map
        .get(&0x06)
        .map(|p| usize::from(p.element.cast_unsigned()));
    let head = pt_map
        .get(&0x01)
        .or_else(|| pt_map.get(&0x09))
        .map(|p| usize::from(p.element.cast_unsigned()));
    let body = [0x03u16, 0x10, 0x11, 0x02]
        .iter()
        .find_map(|id| pt_map.get(id))
        .map(|p| usize::from(p.element.cast_unsigned()))
        .filter(|&b| Some(b) != head);
    let jaw = pt_map
        .get(&0x0d)
        .map(|p| usize::from(p.element.cast_unsigned()));

    let mut mapped_bones = Vec::new();
    let mut core_set = HashSet::new();
    let mut push_core = |name: &str, el: usize| {
        core_set.insert(el);
        mapped_bones.push(bone_entry(name, el, &globals));
    };
    push_core("Root", root);
    if let Some(el) = hips {
        push_core("Hips", el);
    }
    if let Some(el) = body {
        push_core("Body", el);
    }
    if let Some(el) = head {
        push_core("Head", el);
    }
    if let Some(el) = jaw {
        push_core("Jaw", el);
    }

    // Core spine ancestors connecting Root/Hips/Body/Head plus paired-limb branch splits
    // so symmetric limbs do not duplicate a shared pelvis/shoulder root bone.
    let mut stop_set: HashSet<usize> = core_set.clone();
    for &c in &core_set {
        for a in ancestors(bones, c) {
            stop_set.insert(a);
        }
    }
    for &(a_id, b_id) in &[(0x07u16, 0x08u16), (0x04, 0x05)] {
        if let (Some(pa), Some(pb)) = (pt_map.get(&a_id), pt_map.get(&b_id))
            && let Some(split) = lca(
                bones,
                usize::from(pa.element.cast_unsigned()),
                usize::from(pb.element.cast_unsigned()),
            )
        {
            for a in ancestors(bones, split) {
                stop_set.insert(a);
            }
        }
    }

    let min_y = globals
        .iter()
        .map(|g| g.pos[1])
        .fold(f32::INFINITY, f32::min);
    let max_y = globals
        .iter()
        .map(|g| g.pos[1])
        .fold(f32::NEG_INFINITY, f32::max);
    let min_x = globals
        .iter()
        .map(|g| g.pos[0])
        .fold(f32::INFINITY, f32::min);
    let max_x = globals
        .iter()
        .map(|g| g.pos[0])
        .fold(f32::NEG_INFINITY, f32::max);
    let scale = (max_y - min_y).max(max_x - min_x).max(1.0);
    let eps = 0.01 * scale;

    // Anchored limbs from foot (0x07/0x08) and hand (0x04/0x05) points.
    let mut used = stop_set.clone();
    let mut limb_counts: HashMap<char, usize> = HashMap::new();
    let mut feet_for_align = Vec::new();
    for (pid, default_side) in [(0x07u16, 'L'), (0x08, 'R'), (0x04, 'L'), (0x05, 'R')] {
        let Some(p) = pt_map.get(&pid) else {
            continue;
        };
        let end = usize::from(p.element.cast_unsigned());
        if pid == 0x07 || pid == 0x08 {
            feet_for_align.push(end);
        }
        if stop_set.contains(&end) {
            continue;
        }
        let mut raw = walk_up(bones, end, &stop_set);
        raw.reverse();
        if raw.len() < 2 {
            continue;
        }
        for &b in &raw {
            used.insert(b);
        }
        let js = merge_joints(&globals, &raw[1..], eps, false);
        if js.is_empty() {
            continue;
        }
        let side = default_side;
        let idx = limb_counts.entry(side).or_insert(0);
        let limb_n = *idx;
        *idx += 1;
        for (seg, &el) in js.iter().enumerate() {
            mapped_bones.push(bone_entry(format!("Limb.{side}{limb_n}.{seg}"), el, &globals));
        }
    }

    // Classify remaining major branches into Tail, Wing.L/R, Chain.<n>.
    let mut chains = Vec::new();
    let center_x = hips.or(body).map_or(globals[root].pos[0], |b| globals[b].pos[0]);
    let torso_y = hips
        .or(body)
        .map_or(f32::midpoint(min_y, max_y), |b| globals[b].pos[1]);
    let mut tail_taken = false;
    let mut left_wing_taken = false;
    let mut right_wing_taken = false;
    let mut chain_idx = 0usize;

    let branches = extract_unmapped_chains(&children, &globals, &stop_set, &used, eps);
    for (_, elems, len) in branches {
        if elems.len() < 2 || len <= 0.08 * scale {
            continue;
        }
        let r_pos = globals[elems[0]].pos;
        let t_pos = globals[*elems.last().expect("non-empty")].pos;
        let dx = t_pos[0] - r_pos[0];
        let dz_back = t_pos[2] - r_pos[2];
        let near_mid = (t_pos[0] - center_x).abs() <= 0.15 * scale
            && (r_pos[0] - center_x).abs() <= 0.15 * scale;
        if !tail_taken && elems.len() >= 3 && near_mid && dz_back > 0.15 * scale {
            chains.push(chain_entry("Tail", &elems, &globals));
            tail_taken = true;
        } else if r_pos[1] <= torso_y && dx > 0.25 * scale && !left_wing_taken {
            chains.push(chain_entry("Wing.L", &elems, &globals));
            left_wing_taken = true;
        } else if r_pos[1] <= torso_y && dx < -0.25 * scale && !right_wing_taken {
            chains.push(chain_entry("Wing.R", &elems, &globals));
            right_wing_taken = true;
        } else {
            chains.push(chain_entry(format!("Chain.{chain_idx}"), &elems, &globals));
            chain_idx += 1;
        }
    }

    let alignment = compute_alignment(&globals, hips, head, &feet_for_align);
    let sockets = sockets_from_points(points, n);

    RigMap {
        format: FORMAT,
        model: model.to_string(),
        kind: RigKind::Creature,
        source: RigSource::Labelled,
        inherited_from: None,
        bone_count: n,
        alignment,
        bones: mapped_bones,
        chains,
        sockets,
    }
}

// ---------------------------------------------------------------------------
// Prop labeller (weapons & objects) (§4.1)
// ---------------------------------------------------------------------------

/// Labels a prop (weapon or object): `Root` plus named sockets (§4.1).
#[must_use]
pub fn label_prop(model: &str, bones: &[Bone], points: &[Point]) -> RigMap {
    let n = bones.len();
    let globals = global_bind_poses(bones);
    let pt_map = valid_point_map(points, n);
    let root = pt_map
        .get(&0x00)
        .map(|p| usize::from(p.element.cast_unsigned()))
        .or_else(|| bones.iter().position(|b| b.parent.is_none()))
        .unwrap_or(0);
    let bones_out = if n > 0 {
        vec![bone_entry("Root", root, &globals)]
    } else {
        Vec::new()
    };
    let alignment = compute_alignment(&globals, None, None, &[]);
    let sockets = sockets_from_points(points, n);
    RigMap {
        format: FORMAT,
        model: model.to_string(),
        kind: RigKind::Prop,
        source: RigSource::Labelled,
        inherited_from: None,
        bone_count: n,
        alignment,
        bones: bones_out,
        chains: Vec::new(),
        sockets,
    }
}

// ---------------------------------------------------------------------------
// Inheritance & overrides
// ---------------------------------------------------------------------------

fn parent_signature(bones: &[Bone]) -> Vec<Option<u16>> {
    bones.iter().map(|b| b.parent).collect()
}

/// The person limb groups whose sides are checked when a map is inherited:
/// arms and legs (`Left`/`Right` + part).
const LIMB_GROUPS: [&[&str]; 2] = [
    &["Shoulder", "UpperArm", "LowerArm", "Hand"],
    &["UpperLeg", "LowerLeg", "Foot", "Toes"],
];

/// Which limb groups of `donor`'s person map lie on the other side in the
/// target's own bind pose. Models can share a parent list and still number
/// their legs the other way round (`n199`/`n200`/`k213` against `n066`,
/// `k016` against `n042`, `k204` against `n072`: their own foot points and
/// their clips put element 9 on the right, where `n066` has it on the left),
/// so an inherited map is checked against the child's skeleton, not copied.
fn mirrored_limb_groups(donor: &RigMap, globals: &[GlobalPose]) -> [bool; 2] {
    let mut out = [false; 2];
    if donor.kind != RigKind::Person {
        return out;
    }
    let Some(hips) = donor.bone("Hips").filter(|h| usize::from(h.element) < globals.len()) else {
        return out;
    };
    let mean_x = |prefix: &str, parts: &[&str], target: bool| -> Option<f32> {
        let xs: Vec<f32> = parts
            .iter()
            .filter_map(|p| donor.bone(&format!("{prefix}{p}")))
            .filter(|b| usize::from(b.element) < globals.len())
            .map(|b| {
                if target {
                    globals[usize::from(b.element)].pos[0] - globals[usize::from(hips.element)].pos[0]
                } else {
                    b.rest_position[0] - hips.rest_position[0]
                }
            })
            .collect();
        #[allow(clippy::cast_precision_loss)]
        (!xs.is_empty()).then(|| xs.iter().sum::<f32>() / xs.len() as f32)
    };
    for (g, parts) in LIMB_GROUPS.iter().enumerate() {
        if let (Some(dl), Some(dr), Some(tl), Some(tr)) = (
            mean_x("Left", parts, false),
            mean_x("Right", parts, false),
            mean_x("Left", parts, true),
            mean_x("Right", parts, true),
        ) {
            out[g] = (dl - dr) * (tl - tr) < 0.0;
        }
    }
    out
}

/// `name` with `Left`/`Right` exchanged when its limb group is in `swap`.
fn swapped_side_name(name: &str, swap: [bool; 2]) -> Option<String> {
    let (part, other) = match name.strip_prefix("Left") {
        Some(p) => (p, "Right"),
        None => (name.strip_prefix("Right")?, "Left"),
    };
    LIMB_GROUPS
        .iter()
        .zip(swap)
        .any(|(parts, s)| s && parts.contains(&part))
        .then(|| format!("{other}{part}"))
}

/// Applies a donor rig map's element indices onto a model with an identical
/// parent list, recomputing rest poses and alignment from the target's own
/// bind pose and preferring the target's own attachment points for sockets.
fn inherit_from(model: &str, bones: &[Bone], points: &[Point], donor: &RigMap) -> RigMap {
    let n = bones.len();
    let globals = global_bind_poses(bones);
    let swap = mirrored_limb_groups(donor, &globals);
    let mapped_bones: Vec<BoneEntry> = donor
        .bones
        .iter()
        .filter(|b| usize::from(b.element) < n)
        .map(|b| {
            let name = swapped_side_name(&b.name, swap).unwrap_or_else(|| b.name.clone());
            bone_entry(name, usize::from(b.element), &globals)
        })
        .collect();
    let chains: Vec<ChainEntry> = donor
        .chains
        .iter()
        .filter(|c| c.elements.iter().all(|&e| usize::from(e) < n))
        .map(|c| {
            let els: Vec<usize> = c.elements.iter().map(|&e| usize::from(e)).collect();
            chain_entry(c.name.clone(), &els, &globals)
        })
        .collect();
    let own_sockets = sockets_from_points(points, n);
    // The donor's sockets fill gaps only; a hand or foot socket of a mirrored
    // limb group belongs to the other side on this skeleton.
    let donor_sockets: Vec<SocketEntry> = donor
        .sockets
        .iter()
        .map(|s| {
            let mut s = s.clone();
            let flip = |a: &str, b: &str| -> Option<String> {
                if s.name == a { Some(b.to_string()) } else if s.name == b { Some(a.to_string()) } else { None }
            };
            let renamed = if swap[0] { flip("Hand.L", "Hand.R") } else { None }
                .or_else(|| if swap[1] { flip("Foot.L", "Foot.R") } else { None });
            if let Some(name) = renamed {
                s.name = name;
            }
            s
        })
        .collect();
    let sockets = merge_sockets(own_sockets, &donor_sockets, n);
    let hips = mapped_bones
        .iter()
        .find(|b| b.name == "Hips")
        .map(|b| usize::from(b.element));
    let head = mapped_bones
        .iter()
        .find(|b| b.name == "Head")
        .map(|b| usize::from(b.element));
    let feet: Vec<usize> = mapped_bones
        .iter()
        .filter(|b| matches!(b.name.as_str(), "LeftFoot" | "RightFoot" | "LeftToes" | "RightToes"))
        .map(|b| usize::from(b.element))
        .collect();
    let alignment = compute_alignment(&globals, hips, head, &feet);
    RigMap {
        format: FORMAT,
        model: model.to_string(),
        kind: donor.kind,
        source: RigSource::Inherited,
        inherited_from: Some(donor.model.clone()),
        bone_count: n,
        alignment,
        bones: mapped_bones,
        chains,
        sockets,
    }
}

/// Applies a checked-in [`RigOverride`] to `model`, computing rest poses and
/// alignment from the model's own `.chr` bind pose.
fn apply_override(
    model: &str,
    bones: &[Bone],
    points: &[Point],
    ov: &RigOverride,
) -> std::result::Result<RigMap, String> {
    let n = bones.len();
    let globals = global_bind_poses(bones);
    let mut mapped_bones = Vec::with_capacity(ov.bones.len());
    for &(name, el) in ov.bones {
        if usize::from(el) >= n {
            return Err(format!("override bone {name} element {el} out of range ({n})"));
        }
        mapped_bones.push(bone_entry(name, usize::from(el), &globals));
    }
    let mut chains = Vec::with_capacity(ov.chains.len());
    for &(name, els) in ov.chains {
        let mut us = Vec::with_capacity(els.len());
        for &el in els {
            if usize::from(el) >= n {
                return Err(format!("override chain {name} element {el} out of range ({n})"));
            }
            us.push(usize::from(el));
        }
        chains.push(chain_entry(name, &us, &globals));
    }
    // Start with the override's socket entries (for missing/broken points), then
    // fill in any remaining valid points from the model's own `.chr`.
    let mut override_sockets: Vec<SocketEntry> = Vec::new();
    for &(name, pid, el) in ov.sockets {
        if usize::from(el) < n {
            override_sockets.push(SocketEntry {
                name: name.to_string(),
                point: pid,
                kind: 0,
                element: el,
                offset: [0.0, 0.0, 0.0],
            });
        }
    }
    let own_sockets = sockets_from_points(points, n);
    let sockets = merge_sockets(override_sockets, &own_sockets, n);
    let hips = mapped_bones
        .iter()
        .find(|b| b.name == "Hips")
        .map(|b| usize::from(b.element));
    let head = mapped_bones
        .iter()
        .find(|b| b.name == "Head")
        .map(|b| usize::from(b.element));
    if ov.kind == RigKind::Person
        && !mapped_bones.iter().any(|b| b.name == "Pelvis")
        && let (Some(h), Some(fl), Some(fr)) = (
            hips,
            mapped_bones.iter().find(|b| b.name == "LeftFoot").map(|b| usize::from(b.element)),
            mapped_bones.iter().find(|b| b.name == "RightFoot").map(|b| usize::from(b.element)),
        )
    {
        let feet_y = globals[fl].pos[1].max(globals[fr].pos[1]);
        let body_h = head.map_or(10.0, |hd| (feet_y - globals[hd].pos[1]).abs().max(1e-3));
        if let Some(pelvis) = split_pelvis_bone(bones, &globals, h, fl, fr, 0.01 * body_h) {
            mapped_bones.push(bone_entry("Pelvis", pelvis, &globals));
        }
    }
    let feet: Vec<usize> = mapped_bones
        .iter()
        .filter(|b| matches!(b.name.as_str(), "LeftFoot" | "RightFoot" | "LeftToes" | "RightToes"))
        .map(|b| usize::from(b.element))
        .collect();
    let alignment = compute_alignment(&globals, hips, head, &feet);
    Ok(RigMap {
        format: FORMAT,
        model: model.to_string(),
        kind: ov.kind,
        source: RigSource::Overridden,
        inherited_from: None,
        bone_count: n,
        alignment,
        bones: mapped_bones,
        chains,
        sockets,
    })
}

fn donor_priority(archive_kind: &str) -> u8 {
    match archive_kind {
        "party" => 0,
        "person" => 1,
        "skeleton" => 2,
        "monster" => 3,
        "aeon" => 4,
        _ => 5,
    }
}

/// Builds rig maps for a collection of models using the four-pass pipeline:
/// 1. Direct labelling (people & props; monsters/aeons/families tried as people first).
/// 2. Parent-list inheritance from directly-labelled people (e.g. `c90x` from `c10x`,
///    `n199`/`n200` from `n066`, `m112` from `c004`).
/// 3. Checked-in overrides (`OVERRIDES`) plus parent-list inheritance from them.
/// 4. Creature rigs for remaining monsters, aeons, and skeleton families (with
///    parent-list inheritance for pointless creatures).
#[must_use]
pub fn build_catalog(models: &[ModelInput]) -> (Vec<RigMap>, RigReport) {
    build_catalog_with_overrides(models, OVERRIDES)
}

/// Same as [`build_catalog`] with an explicit override slice (used by tests).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn build_catalog_with_overrides(
    models: &[ModelInput],
    overrides: &[RigOverride],
) -> (Vec<RigMap>, RigReport) {
    let mut report = RigReport::default();
    let mut maps: Vec<Option<RigMap>> = vec![None; models.len()];
    let mut reasons: Vec<Option<String>> = vec![None; models.len()];

    // Pass 1: direct labelling.
    for (i, m) in models.iter().enumerate() {
        if m.bones.is_empty() {
            report.no_skeleton.push(m.name.clone());
            continue;
        }
        let is_human_archive = matches!(m.archive_kind, "party" | "person");
        if is_human_archive {
            report.people_total += 1;
        }
        if matches!(m.archive_kind, "weapon" | "object") {
            maps[i] = Some(label_prop(&m.name, &m.bones, &m.points));
        } else {
            match label_person(&m.name, &m.bones, &m.points) {
                Ok(rig) => maps[i] = Some(rig),
                Err(why) => reasons[i] = Some(why),
            }
        }
    }

    // Index directly-labelled Person maps by parent list (best donor priority, then name).
    let mut person_donors: HashMap<Vec<Option<u16>>, usize> = HashMap::new();
    for (i, m) in models.iter().enumerate() {
        if let Some(rig) = &maps[i]
            && rig.kind == RigKind::Person
        {
            let sig = parent_signature(&m.bones);
            let replace = match person_donors.get(&sig) {
                None => true,
                Some(&prev) => {
                    (donor_priority(m.archive_kind), m.name.as_str())
                        < (donor_priority(models[prev].archive_kind), models[prev].name.as_str())
                }
            };
            if replace {
                person_donors.insert(sig, i);
            }
        }
    }

    // Pass 2: parent-list inheritance from directly-labelled people.
    for (i, m) in models.iter().enumerate() {
        if maps[i].is_some() || m.bones.is_empty() {
            continue;
        }
        let sig = parent_signature(&m.bones);
        if let Some(&donor_idx) = person_donors.get(&sig) {
            let donor = maps[donor_idx].as_ref().expect("donor present");
            maps[i] = Some(inherit_from(&m.name, &m.bones, &m.points, donor));
            reasons[i] = None;
        }
    }

    report.people_before_overrides = models
        .iter()
        .enumerate()
        .filter(|(i, m)| matches!(m.archive_kind, "party" | "person") && maps[*i].is_some())
        .count();

    // Pass 3: overrides + inheritance from overridden models.
    let ov_map: HashMap<&str, &RigOverride> = overrides.iter().map(|o| (o.model, o)).collect();
    let mut ov_donors: HashMap<Vec<Option<u16>>, usize> = HashMap::new();
    for (i, m) in models.iter().enumerate() {
        if maps[i].is_some() || m.bones.is_empty() {
            continue;
        }
        if let Some(ov) = ov_map.get(m.name.as_str()) {
            match apply_override(&m.name, &m.bones, &m.points, ov) {
                Ok(rig) => {
                    maps[i] = Some(rig);
                    reasons[i] = None;
                    ov_donors.entry(parent_signature(&m.bones)).or_insert(i);
                }
                Err(why) => reasons[i] = Some(why),
            }
        }
    }
    for (i, m) in models.iter().enumerate() {
        if maps[i].is_some() || m.bones.is_empty() {
            continue;
        }
        let sig = parent_signature(&m.bones);
        if let Some(&donor_idx) = ov_donors.get(&sig) {
            let donor = maps[donor_idx].as_ref().expect("override donor present");
            maps[i] = Some(inherit_from(&m.name, &m.bones, &m.points, donor));
            reasons[i] = None;
        }
    }

    report.people_after_overrides = models
        .iter()
        .enumerate()
        .filter(|(i, m)| matches!(m.archive_kind, "party" | "person") && maps[*i].is_some())
        .count();

    // Pass 4: creatures (monsters, aeons, non-humanoid skeleton families).
    // First label creatures that have attachment points, then let pointless
    // creatures inherit by parent list, then label any remaining creatures directly.
    let mut creature_donors: HashMap<Vec<Option<u16>>, usize> = HashMap::new();
    for (i, m) in models.iter().enumerate() {
        if maps[i].is_some()
            || m.bones.is_empty()
            || matches!(m.archive_kind, "party" | "person" | "weapon" | "object")
        {
            continue;
        }
        if !m.points.is_empty() {
            maps[i] = Some(label_creature(&m.name, &m.bones, &m.points));
            reasons[i] = None;
            let sig = parent_signature(&m.bones);
            creature_donors.entry(sig).or_insert(i);
        }
    }
    for (i, m) in models.iter().enumerate() {
        if maps[i].is_some()
            || m.bones.is_empty()
            || matches!(m.archive_kind, "party" | "person" | "weapon" | "object")
        {
            continue;
        }
        let sig = parent_signature(&m.bones);
        if let Some(&donor_idx) = creature_donors.get(&sig) {
            let donor = maps[donor_idx].as_ref().expect("creature donor");
            maps[i] = Some(inherit_from(&m.name, &m.bones, &m.points, donor));
        } else {
            maps[i] = Some(label_creature(&m.name, &m.bones, &m.points));
        }
        reasons[i] = None;
    }

    // Tally report counts and collect failures.
    let mut out = Vec::new();
    for (i, m) in models.iter().enumerate() {
        if m.bones.is_empty() {
            continue;
        }
        if let Some(rig) = maps[i].take() {
            match rig.kind {
                RigKind::Person => report.person.record(rig.source),
                RigKind::Creature => report.creature.record(rig.source),
                RigKind::Prop => report.prop.record(rig.source),
            }
            out.push(rig);
        } else {
            let counts = match m.archive_kind {
                "party" | "person" => &mut report.person,
                "weapon" | "object" => &mut report.prop,
                _ => &mut report.creature,
            };
            counts.failed += 1;
            report.failures.push(RigFailure {
                model: m.name.clone(),
                archive_kind: m.archive_kind,
                reason: reasons[i]
                    .clone()
                    .unwrap_or_else(|| "unknown failure".to_string()),
            });
        }
    }

    (out, report)
}

// ---------------------------------------------------------------------------
// Importer integration & sidecar I/O
// ---------------------------------------------------------------------------

/// Where a character model's rig map goes: `<cache>/chr/<model>.rig.json`,
/// beside `<cache>/chr/<model>.glb`.
#[must_use]
pub fn side_path(glb: &Path) -> PathBuf {
    glb.with_extension("rig.json")
}

/// Rig map path inside `cache` for model `name` (`<cache>/chr/<name>.rig.json`).
#[must_use]
pub fn rig_path(cache: &Path, name: &str) -> PathBuf {
    cache
        .join("chr")
        .join(format!("{}.rig.json", name.trim().to_ascii_lowercase()))
}

fn archive_kind_of(name: &str) -> Option<&'static str> {
    match name.as_bytes().first()? {
        b'c' => Some("party"),
        b'm' => Some("monster"),
        b'n' => Some("person"),
        b's' => Some("aeon"),
        b'w' => Some("weapon"),
        b'f' => Some("object"),
        b'k' => Some("skeleton"),
        _ => None,
    }
}

/// Cached archive-wide rig catalog built once per [`Importer`].
pub(crate) struct RigCatalog {
    pub maps: HashMap<String, RigMap>,
    pub report: RigReport,
}

fn is_current_rig_file(path: &Path) -> bool {
    std::fs::read(path)
        .ok()
        .and_then(|b| serde_json::from_slice::<Value>(&b).ok())
        .is_some_and(|v| v.get("format").and_then(Value::as_u64) == Some(FORMAT))
}

/// What the cache holds of the rig maps (lane B166, the B156 follow-up: doctor
/// and first run notice missing or stale maps). Read from the cache's files;
/// the archive is opened only to tell which models without a map the catalog
/// could map ([`rig_cache_status_for_game`]).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct RigCacheStatus {
    /// Classic character models in the cache (`chr/<model>.glb`).
    pub models: usize,
    /// Rig maps in [`FORMAT`].
    pub current: usize,
    /// Rig maps of another format, or unreadable: rewritten by the next import.
    pub stale: usize,
    /// Classic models without a rig map beside them that the catalog can map.
    pub missing: usize,
    /// Classic models the catalog can never map (no skeleton in the archive:
    /// `k201`, the `c8xx` models without a PS2 `.chr`): never "missing".
    pub unmappable: usize,
    /// A few stale or missing model names, for the message.
    pub examples: Vec<String>,
}

impl RigCacheStatus {
    /// True when every map is current and none is missing (an empty cache too).
    #[must_use]
    pub const fn ok(&self) -> bool {
        self.stale == 0 && self.missing == 0
    }

    /// One line for doctor and the first-run log, with how to rebuild.
    #[must_use]
    pub fn describe(&self) -> String {
        if self.ok() {
            return format!(
                "rig maps: {} current for {} cached character model(s)",
                self.current, self.models
            );
        }
        let names = if self.examples.is_empty() {
            String::new()
        } else {
            format!(" (e.g. {})", self.examples.join(", "))
        };
        format!(
            "rig maps: {} stale and {} missing of {} cached character model(s){names}; \
rebuild them all with `ffx-import --game-dir DIR --out CACHE rig-maps` (no model is \
re-imported); FFX Unity also rewrites each one when its model next loads",
            self.stale, self.missing, self.models
        )
    }
}

/// Checks the rig maps in `cache` (`<cache>/chr/*.rig.json`) against the
/// classic models there (`<cache>/chr/*.glb`). A map without a model is
/// counted as current or stale like the others (the `rig-maps` step writes
/// maps for models not imported yet). Reads only the `format` field. Every
/// model without a map counts as missing; [`rig_cache_status_for_game`] leaves
/// out the ones the catalog can never map.
#[must_use]
pub fn rig_cache_status(cache: &Path) -> RigCacheStatus {
    rig_cache_status_with(cache, |_| true)
}

/// As [`rig_cache_status`], but a model without a map counts as missing only
/// when the archive in `game` has a skeleton for it (what the catalog maps,
/// [`build_catalog`]); the others are `unmappable` and never warn. The archive
/// is opened only when some model has no map; without `game`, or when it does
/// not open, every such model counts as missing.
#[must_use]
pub fn rig_cache_status_for_game(cache: &Path, game: Option<&Path>) -> RigCacheStatus {
    let mut importer: Option<Option<Importer>> = None;
    rig_cache_status_with(cache, |model| {
        let Some(game) = game else { return true };
        importer
            .get_or_insert_with(|| Importer::open(game).ok())
            .as_ref()
            .is_none_or(|imp| imp.character_skeleton(model).is_some_and(|b| !b.is_empty()))
    })
}

/// As [`rig_cache_status`], asking `mappable` about each model without a map.
pub fn rig_cache_status_with(cache: &Path, mut mappable: impl FnMut(&str) -> bool) -> RigCacheStatus {
    const EXAMPLES: usize = 5;
    let mut status = RigCacheStatus::default();
    let Ok(entries) = std::fs::read_dir(cache.join("chr")) else {
        return status;
    };
    let mut models = Vec::new();
    let mut maps = HashSet::new();
    for entry in entries.flatten() {
        let name = entry.file_name().to_string_lossy().into_owned();
        if let Some(model) = name.strip_suffix(".rig.json") {
            maps.insert(model.to_ascii_lowercase());
            if is_current_rig_file(&entry.path()) {
                status.current += 1;
            } else {
                status.stale += 1;
                if status.examples.len() < EXAMPLES {
                    status.examples.push(model.to_string());
                }
            }
        } else if let Some(model) = name.strip_suffix(".glb") {
            models.push(model.to_ascii_lowercase());
        }
    }
    models.sort_unstable();
    status.models = models.len();
    for model in models {
        if !maps.contains(&model) {
            if !mappable(&model) {
                status.unmappable += 1;
                continue;
            }
            status.missing += 1;
            if status.examples.len() < EXAMPLES {
                status.examples.push(model);
            }
        }
    }
    status
}

fn write_rig_file(out: &Path, rig: &RigMap) -> std::io::Result<()> {
    if is_current_rig_file(out) {
        return Ok(());
    }
    let bytes = serde_json::to_vec_pretty(&rig.to_json())
        .map_err(std::io::Error::other)?;
    crate::write_atomic(out, &bytes, || is_current_rig_file(out))
}

impl Importer {
    /// Lists every `.chr` model in the archive (sorted, deduplicated).
    #[must_use]
    pub fn chr_models(&self) -> Vec<(String, &'static str)> {
        let mut out: Vec<(String, &'static str)> = self
            .list(".chr")
            .into_iter()
            .filter_map(|p| {
                if !Path::new(&p)
                    .extension()
                    .is_some_and(|ext| ext.eq_ignore_ascii_case("chr"))
                    || !p.contains("/chr/")
                {
                    return None;
                }
                let file = p.rsplit('/').next()?;
                let name = file.strip_suffix(".chr")?.to_string();
                let kind = archive_kind_of(&name)?;
                let expected = chr_path(&name)?;
                (p == expected).then_some((name, kind))
            })
            .collect();
        out.sort_by(|a, b| a.0.cmp(&b.0));
        out.dedup_by(|a, b| a.0 == b.0);
        out
    }

    pub(crate) fn rig_catalog(&self) -> &RigCatalog {
        self.rigs.get_or_init(|| {
            let inputs: Vec<ModelInput> = self
                .chr_models()
                .into_iter()
                .filter_map(|(name, archive_kind)| {
                    let bones = self.character_skeleton(&name)?;
                    let points = self.character_points(&name);
                    Some(ModelInput {
                        name,
                        archive_kind,
                        bones,
                        points,
                    })
                })
                .collect();
            let (list, report) = build_catalog(&inputs);
            let maps = list.into_iter().map(|r| (r.model.clone(), r)).collect();
            RigCatalog { maps, report }
        })
    }

    /// Computes (cached once per [`Importer`]) the rig map for model `name`.
    #[must_use]
    pub fn rig_map(&self, name: &str) -> Option<&RigMap> {
        let key = name.trim().to_ascii_lowercase();
        self.rig_catalog().maps.get(&key)
    }

    /// The archive-wide rig-map generation report.
    #[must_use]
    pub fn rig_report(&self) -> &RigReport {
        &self.rig_catalog().report
    }

    /// Writes `<model>.rig.json` beside `glb` when `model` has a rig map and
    /// the file is not already present in [`FORMAT`].
    pub(crate) fn write_rig_map(&self, model: &str, glb: &Path) {
        let out = side_path(glb);
        if is_current_rig_file(&out) {
            return;
        }
        if let Some(rig) = self.rig_map(model) {
            let _ = write_rig_file(&out, rig);
        }
    }

    /// Writes `<full_name>.rig.json` beside `glb` for an FFX-2 character model
    /// (`x2_name`, e.g. `c001`, `c026`, `c201`, `c202`).
    pub(crate) fn write_x2_rig_map(&self, full_name: &str, x2_name: &str, glb: &Path) {
        let out = side_path(glb);
        if is_current_rig_file(&out) {
            return;
        }
        let Some(bones) = self.x2_character_skeleton(x2_name) else {
            return;
        };
        let points = self.x2_character_points(x2_name);
        if let Ok(rig) = label_person(full_name, &bones, &points) {
            let _ = write_rig_file(&out, &rig);
        }
    }

    /// Writes `<cache>/chr/<model>.rig.json` for every model in the archive
    /// that has a skeleton, without re-importing any `.glb` files, and returns
    /// the [`RigReport`].
    ///
    /// # Errors
    /// Returns [`Error::Io`] if writing a rig map file fails.
    pub fn import_rig_maps(&self, cache: &Path) -> Result<RigReport> {
        let catalog = self.rig_catalog();
        let mut names: Vec<&str> = catalog.maps.keys().map(String::as_str).collect();
        names.sort_unstable();
        for name in names {
            let rig = &catalog.maps[name];
            let out = rig_path(cache, name);
            write_rig_file(&out, rig).map_err(Error::Io)?;
        }
        Ok(catalog.report.clone())
    }
}


#[cfg(test)]
mod tests {
    use super::*;

    fn bone(parent: Option<u16>, t: [f32; 3]) -> Bone {
        Bone {
            parent,
            translation: t,
            rotation: [0.0, 0.0, 0.0, 1.0],
            scale: [1.0, 1.0, 1.0],
        }
    }

    fn bone_rot(parent: Option<u16>, t: [f32; 3], rot: [f32; 4]) -> Bone {
        Bone {
            parent,
            translation: t,
            rotation: rot,
            scale: [1.0, 1.0, 1.0],
        }
    }

    fn pt(id: u16, element: i16) -> Point {
        Point {
            id,
            kind: 0,
            element,
            offset: [0.0, 0.0, 0.0],
        }
    }

    fn pt_off(id: u16, element: i16, offset: [f32; 3]) -> Point {
        Point {
            id,
            kind: 1,
            element,
            offset,
        }
    }

    /// Builds a synthetic FFX-convention (y-down, +X left, -X right, -Z forward)
    /// humanoid skeleton with optional Wakka-style bent right arm, tail, hair, cloth,
    /// and eyelids.
    fn synthetic_person(wakka_right_arm: bool, with_tail: bool) -> (Vec<Bone>, Vec<Point>) {
        // 0: Root (0, 0, 0)
        // 1: Hips (0, -10, 0)
        // 2: Spine (0, -12, 0)
        // 3: Chest (0, -14.5, 0)
        // 4: Neck helper (0, -14.5, 0) [co-located with Chest]
        // 5: Head (0, -16, 0)
        // 6: Jaw (0, -15.7, -0.4)
        // 7: LeftShoulder (+0.5, -14.3, 0)
        // 8: LeftUpperArm (+1.8, -14.3, 0)  (+ helper 9 co-located at 8)
        // 10: LeftLowerArm (+4.5, -12.5, 0)
        // 11: LeftHand (+6.8, -11.0, 0)
        // 12: LeftPalm (+7.4, -10.6, 0)   [point 0x04 Hand.L]
        // 13: RightShoulder (-0.5, -14.3, 0)
        // 14: RightUpperArm (-1.8, -14.3, 0) (+ helper 15 co-located at 14)
        // 16: RightLowerArm (-4.5, -12.5, 0) [or rotated inward for Wakka]
        // 17: RightHand (-6.8, -11.0, 0)
        // 18: RightPalm (-7.4, -10.6, 0)  [point 0x05 Hand.R]
        // 19: PelvisSplit (0, -9.0, 0)
        // 20: LeftUpperLeg (+1.0, -9.0, 0)
        // 21: LeftLowerLeg (+1.0, -4.8, 0)
        // 22: LeftFoot (+1.0, -0.5, 0)    [point 0x07 Foot.L]
        // 23: LeftToes (+1.0, -0.2, -1.2)
        // 24: RightUpperLeg (-1.0, -9.0, 0)
        // 25: RightLowerLeg (-1.0, -4.8, 0)
        // 26: RightFoot (-1.0, -0.5, 0)   [point 0x08 Foot.R]
        // 27: RightToes (-1.0, -0.2, -1.2)
        // 28: Eyelid.L (+0.3, -16.2, -0.7) [point 0x16]
        // 29: Eyelid.R (-0.3, -16.2, -0.7) [point 0x15]
        let mut bones = vec![
            bone(None, [0.0, 0.0, 0.0]),         // 0 Root
            bone(Some(0), [0.0, -10.0, 0.0]),    // 1 Hips
            bone(Some(1), [0.0, -2.0, 0.0]),     // 2 Spine
            bone(Some(2), [0.0, -2.5, 0.0]),     // 3 Chest
            bone(Some(3), [0.0, 0.0, 0.0]),      // 4 Neck (co-located at Chest)
            bone(Some(4), [0.0, -1.5, 0.0]),     // 5 Head
            bone(Some(5), [0.0, 0.3, -0.4]),     // 6 Jaw
            bone(Some(3), [0.5, 0.2, 0.0]),      // 7 LeftShoulder
            bone(Some(7), [1.3, 0.0, 0.0]),      // 8 LeftUpperArm base
            bone(Some(8), [0.0, 0.0, 0.0]),      // 9 LeftUpperArm rot helper (last in cluster)
            bone(Some(9), [2.7, 1.8, 0.0]),      // 10 LeftLowerArm
            bone(Some(10), [2.3, 1.5, 0.0]),     // 11 LeftHand
            bone(Some(11), [0.6, 0.4, 0.0]),     // 12 LeftPalm (0x04)
            bone(Some(3), [-0.5, 0.2, 0.0]),     // 13 RightShoulder
            bone(Some(13), [-1.3, 0.0, 0.0]),    // 14 RightUpperArm base
            if wakka_right_arm {
                // Rotate right upper arm inward by ~75° about Z so right hand sits across body (+X)
                // while preserving identical segment lengths!
                bone_rot(
                    Some(14),
                    [0.0, 0.0, 0.0],
                    ffx_motion::euler_xyz(0.0, 0.0, -75_f32.to_radians()),
                )
            } else {
                bone(Some(14), [0.0, 0.0, 0.0])  // 15 RightUpperArm rot helper
            },
            bone(Some(15), [-2.7, 1.8, 0.0]),    // 16 RightLowerArm
            bone(Some(16), [-2.3, 1.5, 0.0]),    // 17 RightHand
            bone(Some(17), [-0.6, 0.4, 0.0]),    // 18 RightPalm (0x05)
            bone(Some(1), [0.0, 1.0, 0.0]),      // 19 PelvisSplit
            bone(Some(19), [1.0, 0.0, 0.0]),     // 20 LeftUpperLeg
            bone(Some(20), [0.0, 4.2, 0.0]),     // 21 LeftLowerLeg
            bone(Some(21), [0.0, 4.3, 0.0]),     // 22 LeftFoot (0x07)
            bone(Some(22), [0.0, 0.3, -1.2]),    // 23 LeftToes
            bone(Some(19), [-1.0, 0.0, 0.0]),    // 24 RightUpperLeg
            bone(Some(24), [0.0, 4.2, 0.0]),     // 25 RightLowerLeg
            bone(Some(25), [0.0, 4.3, 0.0]),     // 26 RightFoot (0x08)
            bone(Some(26), [0.0, 0.3, -1.2]),    // 27 RightToes
            bone(Some(5), [0.3, -0.2, -0.7]),    // 28 Eyelid.L (0x16)
            bone(Some(5), [-0.3, -0.2, -0.7]),   // 29 Eyelid.R (0x15)
        ];
        if with_tail {
            // 30..33: horizontal backward (+Z) tail rooted at PelvisSplit (19)
            bones.push(bone(Some(19), [0.0, 0.0, 1.5])); // 30
            bones.push(bone(Some(30), [0.0, 0.0, 2.5])); // 31
            bones.push(bone(Some(31), [0.0, 0.0, 2.5])); // 32
            bones.push(bone(Some(32), [0.0, 0.0, 2.5])); // 33
        }
        let points = vec![
            pt(0x00, 0),
            pt_off(0x01, 5, [0.0, 0.02, 0.0]),
            pt(0x03, 3),
            pt(0x04, 12), // Hand.L (+X)
            pt(0x05, 18), // Hand.R (-X)
            pt(0x06, 1),
            pt(0x07, 22), // Foot.L (+X)
            pt(0x08, 26), // Foot.R (-X)
            pt(0x09, 5),
            pt(0x0d, 6),
            pt(0x0e, 18), // Weapon.R
            pt_off(0x0f, 10, [0.02, 0.0, 0.01]), // Item.L
            pt(0x13, 14), // Shoulder.R
            pt(0x14, 8),  // Shoulder.L
            pt(0x15, 29), // Eyelid.R
            pt(0x16, 28), // Eyelid.L
        ];
        (bones, points)
    }

    #[test]
    fn labels_synthetic_person_with_spec_left_right_and_chains() {
        let (bones, points) = synthetic_person(false, true);
        let rig = label_person("c900", &bones, &points).expect("should label");
        assert_eq!(rig.kind, RigKind::Person);
        assert_eq!(rig.source, RigSource::Labelled);
        assert_eq!(rig.bone_count, bones.len());
        // Core spine + head + jaw
        assert_eq!(rig.bone("Hips").unwrap().element, 1);
        assert_eq!(rig.bone("Spine").unwrap().element, 2);
        assert_eq!(rig.bone("Chest").unwrap().element, 3);
        assert_eq!(rig.bone("Neck").unwrap().element, 4);
        assert_eq!(rig.bone("Head").unwrap().element, 5);
        assert_eq!(rig.bone("Jaw").unwrap().element, 6);
        // §4.5 left/right: 0x04 = Hand.L (+X), 0x05 = Hand.R (-X), co-located cluster picks last bone (9, 15)
        assert_eq!(rig.bone("LeftShoulder").unwrap().element, 7);
        assert_eq!(rig.bone("LeftUpperArm").unwrap().element, 9);
        assert_eq!(rig.bone("LeftLowerArm").unwrap().element, 10);
        assert_eq!(rig.bone("LeftHand").unwrap().element, 11);
        assert_eq!(rig.bone("RightShoulder").unwrap().element, 13);
        assert_eq!(rig.bone("RightUpperArm").unwrap().element, 15);
        assert_eq!(rig.bone("RightLowerArm").unwrap().element, 16);
        assert_eq!(rig.bone("RightHand").unwrap().element, 17);
        // Legs + toes
        assert_eq!(rig.bone("LeftUpperLeg").unwrap().element, 20);
        assert_eq!(rig.bone("LeftLowerLeg").unwrap().element, 21);
        assert_eq!(rig.bone("LeftFoot").unwrap().element, 22);
        assert_eq!(rig.bone("LeftToes").unwrap().element, 23);
        assert_eq!(rig.bone("RightUpperLeg").unwrap().element, 24);
        assert_eq!(rig.bone("RightLowerLeg").unwrap().element, 25);
        assert_eq!(rig.bone("RightFoot").unwrap().element, 26);
        assert_eq!(rig.bone("RightToes").unwrap().element, 27);
        // Chains: Eyelid.L/R + Tail
        assert_eq!(rig.chain("Eyelid.L").unwrap().elements, vec![28]);
        assert_eq!(rig.chain("Eyelid.R").unwrap().elements, vec![29]);
        assert_eq!(rig.chain("Tail").unwrap().elements, vec![30, 31, 32, 33]);
        // Sockets (§4.5)
        assert_eq!(rig.socket("Hand.L").unwrap().element, 12);
        assert_eq!(rig.socket("Hand.R").unwrap().element, 18);
        assert_eq!(rig.socket("Foot.L").unwrap().element, 22);
        assert_eq!(rig.socket("Foot.R").unwrap().element, 26);
        assert_eq!(rig.socket("Weapon.R").unwrap().element, 18);
        assert_eq!(rig.socket("Item.L").unwrap().element, 10);
        assert_eq!(rig.socket("Shoulder.R").unwrap().element, 14);
        assert_eq!(rig.socket("Shoulder.L").unwrap().element, 8);
        assert!((rig.socket("Head").unwrap().offset[1] - 0.02).abs() < 1e-5);
        // Alignment K
        assert_eq!(rig.alignment.rotation, ALIGNMENT_ROTATION);
        assert!(rig.alignment.y_down);
        assert!((rig.alignment.height - 15.8).abs() < 1e-3);
        assert!((rig.alignment.hips_height - 9.8).abs() < 1e-3);
        // Unified-pelvis humanoid has legs under Hips, so no separate Pelvis bone is emitted.
        assert!(rig.bone("Pelvis").is_none());
    }

    #[test]
    fn labels_split_pelvis_person_with_hips_on_spine_and_pelvis_on_legs() {
        // Softimage/FFX/FFX-2 split-pelvis topology:
        //   0 Root -> 1 COG (0, -10, 0)
        //     -> 2 upper_helper -> 3 upper_hips -> 4 Spine -> 5 Chest -> 6 Neck -> 7 Head -> 8 Jaw
        //     -> 21 lower_helper -> 22 lower_pelvis -> 23 pelvis_split (0, +1.5, 0) -> legs
        // Test BOTH point 0x06 on upper_hips (c002/c007/x2_c001/x2_c026) AND point 0x06 on
        // lower_pelvis (x2_c202): Hips must always own Spine and Pelvis must always own the legs.
        for (label, hips_pt) in [("upper_0x06", 3_i16), ("lower_0x06_x2_c202", 22_i16)] {
            let bones = vec![
                bone(None, [0.0, 0.0, 0.0]),          // 0 Root
                bone(Some(0), [0.0, -10.0, 0.0]),     // 1 COG
                bone(Some(1), [0.0, 0.0, 0.0]),       // 2 upper helper (co-located with COG)
                bone(Some(2), [0.0, 0.0, 0.0]),       // 3 upper Hips (co-located with COG)
                bone(Some(3), [0.0, -2.0, 0.0]),      // 4 Spine
                bone(Some(4), [0.0, -2.5, 0.0]),      // 5 Chest
                bone(Some(5), [0.0, 0.0, 0.0]),       // 6 Neck
                bone(Some(6), [0.0, -1.5, 0.0]),      // 7 Head
                bone(Some(7), [0.0, 0.3, -0.4]),      // 8 Jaw
                bone(Some(5), [0.5, 0.2, 0.0]),       // 9 LeftShoulder
                bone(Some(9), [1.3, 0.0, 0.0]),       // 10 LeftUpperArm
                bone(Some(10), [2.7, 1.8, 0.0]),      // 11 LeftLowerArm
                bone(Some(11), [2.3, 1.5, 0.0]),      // 12 LeftHand
                bone(Some(12), [0.6, 0.4, 0.0]),      // 13 LeftPalm (0x04)
                bone(Some(5), [-0.5, 0.2, 0.0]),      // 14 RightShoulder
                bone(Some(14), [-1.3, 0.0, 0.0]),     // 15 RightUpperArm
                bone(Some(15), [-2.7, 1.8, 0.0]),     // 16 RightLowerArm
                bone(Some(16), [-2.3, 1.5, 0.0]),     // 17 RightHand
                bone(Some(17), [-0.6, 0.4, 0.0]),     // 18 RightPalm (0x05)
                bone(Some(7), [0.3, -0.2, -0.7]),     // 19 Eyelid.L
                bone(Some(7), [-0.3, -0.2, -0.7]),    // 20 Eyelid.R
                bone(Some(1), [0.0, 0.0, 0.0]),       // 21 lower pelvis helper (co-located with COG)
                bone(Some(21), [0.0, 0.0, 0.0]),      // 22 lower Pelvis (co-located with COG)
                bone(Some(22), [0.0, 1.5, 0.0]),      // 23 pelvis_split
                bone(Some(23), [0.8, 0.0, 0.0]),      // 24 LeftUpperLeg
                bone(Some(24), [0.0, 4.0, 0.0]),      // 25 LeftLowerLeg
                bone(Some(25), [0.0, 4.0, 0.0]),      // 26 LeftFoot (0x07)
                bone(Some(26), [0.0, 0.3, -1.2]),     // 27 LeftToes
                bone(Some(23), [-0.8, 0.0, 0.0]),     // 28 RightUpperLeg
                bone(Some(28), [0.0, 4.0, 0.0]),      // 29 RightLowerLeg
                bone(Some(29), [0.0, 4.0, 0.0]),      // 30 RightFoot (0x08)
                bone(Some(30), [0.0, 0.3, -1.2]),     // 31 RightToes
            ];
            let points = vec![
                pt(0x00, 0),
                pt(0x01, 7),
                pt(0x03, 5),
                pt(0x04, 13),
                pt(0x05, 18),
                pt(0x06, hips_pt),
                pt(0x07, 26),
                pt(0x08, 30),
                pt(0x09, 7),
                pt(0x0d, 8),
                pt(0x0e, 18),
                pt(0x0f, 11),
                pt(0x15, 20),
                pt(0x16, 19),
            ];
            let rig = label_person(label, &bones, &points).expect("split-pelvis should label");
            assert_eq!(rig.bone("Hips").unwrap().element, 3, "{label}: Hips must sit on upper spine branch");
            assert_eq!(rig.bone("Pelvis").unwrap().element, 22, "{label}: Pelvis must sit on lower leg branch");
            assert_eq!(rig.bone("Spine").unwrap().element, 4, "{label}: Spine");
            assert!(ancestors(&bones, usize::from(rig.bone("Spine").unwrap().element)).contains(&3));
            assert!(ancestors(&bones, usize::from(rig.bone("LeftUpperLeg").unwrap().element)).contains(&22));
            assert!(ancestors(&bones, usize::from(rig.bone("RightUpperLeg").unwrap().element)).contains(&22));
        }
    }

    #[test]
    fn rejects_swapped_left_right_and_asymmetric_limbs() {
        let (bones, mut points) = synthetic_person(false, false);
        // Swap 0x04 and 0x05 -> Hand.L is now on -X and Hand.R on +X, failing mirror & shape checks
        for p in &mut points {
            if p.id == 0x04 {
                p.element = 18;
            } else if p.id == 0x05 {
                p.element = 12;
            }
        }
        // Foot.L/Foot.R also swapped so shape fallback also sees wrong side
        for p in &mut points {
            if p.id == 0x07 {
                p.element = 26;
            } else if p.id == 0x08 {
                p.element = 22;
            }
        }
        assert!(label_person("bad_lr", &bones, &points).is_err());

        // Asymmetric arm lengths with an unmirrored pose must fail
        let (mut asym_bones, asym_pts) = synthetic_person(true, false);
        asym_bones[16].translation = [-0.5, 0.3, 0.0]; // shorten right upper arm drastically
        assert!(label_person("asym", &asym_bones, &asym_pts).is_err());
    }

    #[test]
    fn accepts_wakka_asymmetric_bind_pose_via_skeleton_shape() {
        let (bones, points) = synthetic_person(true, false);
        let globals = global_bind_poses(&bones);
        // Confirm hands are NOT mirrored in bind pose (dx >> 5% of height).
        let dx = (globals[12].pos[0] + globals[18].pos[0]).abs();
        assert!(dx > 2.0, "expected unmirrored hands, got dx={dx}");
        let rig = label_person("wakka_synth", &bones, &points).expect("Wakka shape should pass");
        assert_eq!(rig.bone("LeftUpperArm").unwrap().element, 9);
        assert_eq!(rig.bone("RightUpperArm").unwrap().element, 15);
        assert_eq!(rig.bone("RightHand").unwrap().element, 17);
        assert_eq!(rig.socket("Weapon.R").unwrap().element, 18);
    }

    #[test]
    fn labels_synthetic_creature_and_prop() {
        // Quadruped/winged creature: Root 0 -> Hips 1 -> Body 2 -> Head 3 -> Jaw 4
        // Pelvis split 5 -> Limb.L0 (6->7->8, pt 0x07), Limb.R0 (9->10->11, pt 0x08)
        // Tail (12->13->14) under 5; Wing.L (15->16) and Wing.R (17->18) under Body 2.
        let bones = vec![
            bone(None, [0.0, 0.0, 0.0]),         // 0 Root
            bone(Some(0), [0.0, -5.0, 0.0]),     // 1 Hips
            bone(Some(1), [0.0, -2.0, -3.0]),    // 2 Body
            bone(Some(2), [0.0, -2.0, -2.0]),    // 3 Head
            bone(Some(3), [0.0, 0.5, -1.0]),     // 4 Jaw
            bone(Some(1), [0.0, 0.5, 0.5]),      // 5 Pelvis split
            bone(Some(5), [1.5, 1.5, 0.0]),      // 6 L leg 0
            bone(Some(6), [0.0, 2.0, 0.0]),      // 7 L leg 1
            bone(Some(7), [0.0, 1.5, 0.0]),      // 8 L foot (0x07)
            bone(Some(5), [-1.5, 1.5, 0.0]),     // 9 R leg 0
            bone(Some(9), [0.0, 2.0, 0.0]),      // 10 R leg 1
            bone(Some(10), [0.0, 1.5, 0.0]),     // 11 R foot (0x08)
            bone(Some(5), [0.0, 0.0, 2.0]),      // 12 Tail 0
            bone(Some(12), [0.0, 0.0, 2.5]),     // 13 Tail 1
            bone(Some(13), [0.0, 0.0, 2.5]),     // 14 Tail 2
            bone(Some(2), [2.5, -0.5, 0.0]),     // 15 Wing.L 0
            bone(Some(15), [4.5, -0.5, 0.0]),    // 16 Wing.L 1
            bone(Some(2), [-2.5, -0.5, 0.0]),    // 17 Wing.R 0
            bone(Some(17), [-4.5, -0.5, 0.0]),   // 18 Wing.R 1
        ];
        let points = vec![
            pt(0x00, 0),
            pt(0x01, 3),
            pt(0x03, 2),
            pt(0x06, 1),
            pt(0x07, 8),
            pt(0x08, 11),
            pt(0x0d, 4),
        ];
        let rig = label_creature("m999", &bones, &points);
        assert_eq!(rig.kind, RigKind::Creature);
        assert_eq!(rig.bone("Root").unwrap().element, 0);
        assert_eq!(rig.bone("Hips").unwrap().element, 1);
        assert_eq!(rig.bone("Body").unwrap().element, 2);
        assert_eq!(rig.bone("Head").unwrap().element, 3);
        assert_eq!(rig.bone("Jaw").unwrap().element, 4);
        assert_eq!(rig.bone("Limb.L0.0").unwrap().element, 6);
        assert_eq!(rig.bone("Limb.L0.2").unwrap().element, 8);
        assert_eq!(rig.bone("Limb.R0.0").unwrap().element, 9);
        assert_eq!(rig.bone("Limb.R0.2").unwrap().element, 11);
        assert_eq!(rig.chain("Tail").unwrap().elements, vec![12, 13, 14]);
        assert_eq!(rig.chain("Wing.L").unwrap().elements, vec![15, 16]);
        assert_eq!(rig.chain("Wing.R").unwrap().elements, vec![17, 18]);

        let prop_bones = vec![bone(None, [0.0, 0.0, 0.0]), bone(Some(0), [0.0, -3.0, 0.0])];
        let prop_pts = vec![pt(0x00, 0), pt_off(0x0e, 1, [0.0, 0.1, 0.0])];
        let prop = label_prop("w999", &prop_bones, &prop_pts);
        assert_eq!(prop.kind, RigKind::Prop);
        assert_eq!(prop.bone("Root").unwrap().element, 0);
        assert_eq!(prop.socket("Weapon.R").unwrap().element, 1);
    }

    #[test]
    fn catalog_inherits_by_parent_list_applies_override_and_reports_failures() {
        let (donor_bones, donor_pts) = synthetic_person(false, true);
        // Clone has identical parent list, scaled 2x, and NO attachment points -> inherits!
        let mut clone_bones = donor_bones.clone();
        for b in &mut clone_bones {
            b.translation = scale3(b.translation, 2.0);
        }
        // Unique-parent-list model with no points -> hits override!
        let mut ov_bones = donor_bones.clone();
        ov_bones.push(bone(Some(0), [0.0, 0.0, 0.0]));
        // Another model with no points and unique parent list not in overrides -> fails!
        let mut fail_bones = ov_bones.clone();
        fail_bones.push(bone(Some(0), [0.0, 0.0, 0.0]));

        let custom_overrides = [RigOverride {
            model: "c_ov",
            kind: RigKind::Person,
            bones: &[("Hips", 1), ("Head", 5), ("LeftFoot", 22), ("RightFoot", 26)],
            chains: &[("Eyelid.L", &[28])],
            sockets: &[("Head", 0x01, 5)],
        }];
        let inputs = vec![
            ModelInput {
                name: "c_donor".into(),
                archive_kind: "party",
                bones: donor_bones,
                points: donor_pts,
            },
            ModelInput {
                name: "c_clone".into(),
                archive_kind: "party",
                bones: clone_bones,
                points: Vec::new(),
            },
            ModelInput {
                name: "c_ov".into(),
                archive_kind: "party",
                bones: ov_bones,
                points: Vec::new(),
            },
            ModelInput {
                name: "n_fail".into(),
                archive_kind: "person",
                bones: fail_bones,
                points: Vec::new(),
            },
            ModelInput {
                name: "k_empty".into(),
                archive_kind: "skeleton",
                bones: Vec::new(),
                points: Vec::new(),
            },
        ];

        let (maps, report) = build_catalog_with_overrides(&inputs, &custom_overrides);
        assert_eq!(report.people_total, 4);
        assert_eq!(report.people_before_overrides, 2);
        assert_eq!(report.people_after_overrides, 3);
        assert_eq!(report.person.labelled, 1);
        assert_eq!(report.person.inherited, 1);
        assert_eq!(report.person.overridden, 1);
        assert_eq!(report.person.failed, 1);
        assert_eq!(report.no_skeleton, vec!["k_empty".to_string()]);
        assert_eq!(report.failures.len(), 1);
        assert_eq!(report.failures[0].model, "n_fail");

        let clone = maps.iter().find(|m| m.model == "c_clone").unwrap();
        assert_eq!(clone.source, RigSource::Inherited);
        assert_eq!(clone.inherited_from.as_deref(), Some("c_donor"));
        // Height recomputed from clone's own 2x bind pose!
        let donor = maps.iter().find(|m| m.model == "c_donor").unwrap();
        assert!((clone.alignment.height - 2.0 * donor.alignment.height).abs() < 1e-2);
        // Inherited sockets from donor when clone has none
        assert_eq!(clone.socket("Weapon.R").unwrap().element, 18);

        let ov = maps.iter().find(|m| m.model == "c_ov").unwrap();
        assert_eq!(ov.source, RigSource::Overridden);
        assert_eq!(ov.bone("Hips").unwrap().element, 1);
        assert_eq!(ov.chain("Eyelid.L").unwrap().elements, vec![28]);
        assert_eq!(ov.socket("Head").unwrap().element, 5);
    }

    /// Review (B156): a model sharing the donor's parent list can number its
    /// legs the other way round (`n199`/`n200` against `n066`). The inherited
    /// map must follow the child's own bind pose, not copy the donor's sides.
    /// Review (B156): the toe keeps the last bone of its co-located cluster (the
    /// one most clips animate, `k001`-`k003`: first two constant, third 34-58°),
    /// and a heel helper behind the ankle (the `n076` family's point 0x7) is
    /// never the toe.
    #[test]
    fn toes_keep_the_last_colocated_bone_and_skip_heel_helpers() {
        let (mut bones, mut points) = synthetic_person(false, false);
        // Left toe 23 gets two co-located helpers 30 -> 31 under it.
        let helper = bones.len();
        bones.push(bone(Some(23), [0.0, 0.0, 0.0])); // 30
        bones.push(bone(Some(30), [0.0, 0.0, 0.0])); // 31
        // Right foot: point 0x08 moves to a heel helper 32 behind the ankle,
        // with the real toe 33 in front below it (26 -> 32 -> 33).
        bones[27].parent = Some(0); // retire the old right toe from the leg
        bones[27].translation = [5.0, 0.0, 5.0];
        bones.push(bone(Some(26), [0.0, 0.0, 0.2])); // 32 heel helper (+Z = behind)
        bones.push(bone(Some(32), [0.0, 0.3, -1.4])); // 33 toe
        for p in &mut points {
            if p.id == 0x08 {
                p.element = 32;
            }
        }
        let rig = label_person("n_toes", &bones, &points).expect("should label");
        assert_eq!(rig.bone("LeftFoot").unwrap().element, 22);
        assert_eq!(
            rig.bone("LeftToes").unwrap().element,
            u16::try_from(helper).unwrap() + 1
        );
        assert_eq!(rig.bone("RightFoot").unwrap().element, 26);
        assert_eq!(rig.bone("RightToes").unwrap().element, 33);
        for side in ["Left", "Right"] {
            let foot = rig.bone(&format!("{side}Foot")).unwrap().rest_position;
            let toes = rig.bone(&format!("{side}Toes")).unwrap().rest_position;
            assert!(toes[2] < foot[2], "{side}Toes must be in front of the foot");
        }
    }

    /// Review (B156): eye points that do not hang under the head are not eyes
    /// (`c005`'s 0x0b is the root at her feet, `c007`'s 0x0c a bone at her hand).
    #[test]
    fn eye_points_outside_the_head_are_not_mapped() {
        let (mut bones, mut points) = synthetic_person(false, false);
        let eye = bones.len();
        bones.push(bone(Some(5), [0.3, -0.3, -0.6])); // a real left eye under Head (5)
        points.push(pt(0x0c, i16::try_from(eye).unwrap()));
        points.push(pt(0x0b, 0)); // "right eye" on the root
        let rig = label_person("c_eyes", &bones, &points).expect("should label");
        assert_eq!(
            rig.bone("LeftEye").unwrap().element,
            u16::try_from(eye).unwrap()
        );
        assert!(rig.bone("RightEye").is_none(), "root is not an eye");
        // A hand bone is not an eye either.
        points.retain(|p| p.id != 0x0c);
        points.push(pt(0x0c, 11));
        let rig = label_person("c_eyes2", &bones, &points).expect("should label");
        assert!(rig.bone("LeftEye").is_none(), "hand is not an eye");
    }

    #[test]
    fn inherited_map_swaps_sides_mirrored_in_the_childs_own_skeleton() {
        let (donor_bones, donor_pts) = synthetic_person(false, false);
        let mut child = donor_bones.clone();
        // Elements 20.. are the donor's left leg (+X), 24.. its right leg (-X): mirror them.
        child[20].translation[0] = -1.0;
        child[24].translation[0] = 1.0;
        let inputs = vec![
            ModelInput {
                name: "n_donor".into(),
                archive_kind: "person",
                bones: donor_bones,
                points: donor_pts,
            },
            ModelInput {
                name: "n_child".into(),
                archive_kind: "person",
                bones: child,
                points: Vec::new(),
            },
        ];
        let (maps, report) = build_catalog_with_overrides(&inputs, &[]);
        assert!(report.failures.is_empty(), "{report:?}");
        let donor = maps.iter().find(|m| m.model == "n_donor").unwrap();
        assert_eq!(donor.bone("LeftUpperLeg").unwrap().element, 20);
        assert_eq!(donor.bone("LeftFoot").unwrap().element, 22);
        let c = maps.iter().find(|m| m.model == "n_child").unwrap();
        assert_eq!(c.source, RigSource::Inherited);
        assert_eq!(c.bone("LeftUpperLeg").unwrap().element, 24);
        assert_eq!(c.bone("LeftLowerLeg").unwrap().element, 25);
        assert_eq!(c.bone("LeftFoot").unwrap().element, 26);
        assert_eq!(c.bone("LeftToes").unwrap().element, 27);
        assert_eq!(c.bone("RightFoot").unwrap().element, 22);
        // Arms were not mirrored and keep the donor's sides.
        assert_eq!(c.bone("LeftHand").unwrap().element, 11);
        assert_eq!(c.bone("RightHand").unwrap().element, 17);
        for side in ["Left", "Right"] {
            let x = c.bone(&format!("{side}Foot")).unwrap().rest_position[0];
            assert_eq!(x > 0.0, side == "Left", "{side}Foot at x={x}");
        }
        // Without points of its own, the child takes the donor's foot sockets on its own sides.
        assert_eq!(c.socket("Foot.L").unwrap().element, 26);
        assert_eq!(c.socket("Foot.R").unwrap().element, 22);
        assert_eq!(c.socket("Hand.L").unwrap().element, 12);
    }

    #[test]
    fn json_round_trip_and_sidecar_version_check() {
        let (bones, points) = synthetic_person(false, true);
        let rig = label_person("c_rt", &bones, &points).unwrap();
        let json = rig.to_json();
        let parsed = RigMap::from_json(&json).expect("round trip parse");
        assert_eq!(parsed.format, FORMAT);
        assert_eq!(parsed.model, rig.model);
        assert_eq!(parsed.kind, rig.kind);
        assert_eq!(parsed.source, rig.source);
        assert_eq!(parsed.bone_count, rig.bone_count);
        assert_eq!(parsed.bones.len(), rig.bones.len());
        assert_eq!(parsed.chains.len(), rig.chains.len());
        assert_eq!(parsed.sockets.len(), rig.sockets.len());
        for (a, b) in parsed.bones.iter().zip(&rig.bones) {
            assert_eq!(a.name, b.name);
            assert_eq!(a.element, b.element);
            assert!(dist3(a.rest_position, b.rest_position) < 1e-4);
        }
        for (a, b) in parsed.chains.iter().zip(&rig.chains) {
            assert_eq!(a.elements, b.elements);
            assert_eq!(a.rest_positions.len(), b.rest_positions.len());
            assert_eq!(a.rest_rotations.len(), b.rest_rotations.len());
        }

        let dir = std::env::temp_dir().join(format!(
            "ffxu-rig-test-{}-{}",
            std::process::id(),
            bones.len()
        ));
        let glb = dir.join("chr").join("c_rt.glb");
        let side = side_path(&glb);
        assert_eq!(side, rig_path(&dir, "c_rt"));
        write_rig_file(&side, &rig).unwrap();
        assert!(is_current_rig_file(&side));
        // Overwrite with an older format version -> must be replaced on next write.
        std::fs::write(&side, b"{\"format\":0}").unwrap();
        assert!(!is_current_rig_file(&side));
        write_rig_file(&side, &rig).unwrap();
        assert!(is_current_rig_file(&side));
        let _ = std::fs::remove_dir_all(&dir);
    }

    /// Unity's `JsonUtility` reads no dictionaries keyed by data and no arrays
    /// of arrays: every array in a rig map holds only numbers, strings or
    /// objects, and the alignment states the mirror so lane 3 converts once.
    #[test]
    fn rig_json_has_no_nested_arrays_and_states_its_space() {
        fn walk(v: &Value, path: &str) {
            match v {
                Value::Array(items) => {
                    for (i, item) in items.iter().enumerate() {
                        assert!(!item.is_array(), "array of arrays at {path}[{i}]");
                        walk(item, &format!("{path}[{i}]"));
                    }
                }
                Value::Object(map) => {
                    for (k, item) in map {
                        walk(item, &format!("{path}.{k}"));
                    }
                }
                _ => {}
            }
        }
        let (bones, points) = synthetic_person(false, true);
        let mut rig = label_person("c_js", &bones, &points).unwrap();
        rig.chains.push(ChainEntry {
            name: "Tail".into(),
            elements: vec![1, 2],
            rest_positions: vec![[0.0, 1.0, 2.0], [0.0, 1.5, 2.5]],
            rest_rotations: vec![[0.0, 0.0, 0.0, 1.0]; 2],
        });
        let json = rig.to_json();
        walk(&json, "$");
        assert_eq!(json["format"], FORMAT);
        assert_eq!(json["alignment"]["mirror_x"], true);
        assert!(json["alignment"]["space"].as_str().unwrap().contains("diag(-1, 1, 1)"));
        let chain = json["chains"].as_array().unwrap().last().unwrap();
        assert_eq!(chain["joints"][1]["element"], 2);
        assert_eq!(chain["joints"][1]["rest_position"][2], 2.5);
        let parsed = RigMap::from_json(&json).unwrap();
        assert_eq!(parsed.chains.last().unwrap().rest_positions[1], [0.0, 1.5, 2.5]);
    }

    /// Game-gated census test on the player's archive (skips cleanly without `FFX_GAME_DIR`):
    /// verifies §2.4 targets, Wakka, Kimahri+m112, c101 eyelids, NPCs, monsters, and zero failures.
    #[test]
    fn real_archive_rig_census_meets_spec_targets() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::rig::real_archive_rig_census_meets_spec_targets",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let report = imp.rig_report();
        assert_eq!(report.people_total, 259, "{report:?}");
        assert!(
            report.people_before_overrides >= 250,
            "expected >= 250/259 before overrides, got {}",
            report.people_before_overrides
        );
        assert_eq!(report.people_after_overrides, 259, "{report:?}");
        assert!(report.failures.is_empty(), "failures: {:?}", report.failures);
        assert!(report.creature.total() >= 300, "{report:?}");

        // Tidus (c001)
        let c001 = imp.rig_map("c001").unwrap();
        assert_eq!(c001.kind, RigKind::Person);
        assert_eq!(c001.source, RigSource::Labelled);
        assert_eq!(c001.socket("Hand.L").unwrap().element, 24);
        assert_eq!(c001.socket("Hand.R").unwrap().element, 50);
        assert_eq!(c001.socket("Weapon.R").unwrap().element, 50);
        assert_eq!(c001.socket("Item.L").unwrap().element, 13);

        // Kimahri (c004) + Ronso (m112 inherits from c004)
        let c004 = imp.rig_map("c004").unwrap();
        assert!(c004.chain("Tail").is_some(), "c004 should have Tail chain");
        let m112 = imp.rig_map("m112").unwrap();
        assert_eq!(m112.kind, RigKind::Person);
        assert_eq!(m112.source, RigSource::Inherited);
        assert_eq!(m112.inherited_from.as_deref(), Some("c004"));
        assert!(m112.chain("Tail").is_some());

        // Wakka (c003, c045)
        for wakka in ["c003", "c045"] {
            let r = imp.rig_map(wakka).unwrap();
            assert_eq!(r.kind, RigKind::Person);
            assert_eq!(r.source, RigSource::Labelled);
        }

        // High-detail eyelids (c101)
        let c101 = imp.rig_map("c101").unwrap();
        assert_eq!(c101.chain("Eyelid.L").unwrap().elements, vec![131]);
        assert_eq!(c101.chain("Eyelid.R").unwrap().elements, vec![132]);

        // Overrides (c051, c999, n240)
        for ov in ["c051", "c999", "n240"] {
            let r = imp.rig_map(ov).unwrap();
            assert_eq!(r.kind, RigKind::Person);
            assert_eq!(r.source, RigSource::Overridden);
        }

        // NPC (n066) and parent-list inheritance (n199)
        let n066 = imp.rig_map("n066").unwrap();
        assert_eq!(n066.source, RigSource::Labelled);
        let n199 = imp.rig_map("n199").unwrap();
        assert_eq!(n199.source, RigSource::Inherited);
        assert_eq!(n199.inherited_from.as_deref(), Some("n066"));

        // Monsters (m001, m009)
        let m001 = imp.rig_map("m001").unwrap();
        assert_eq!(m001.kind, RigKind::Creature);
        assert!(m001.bone("Root").is_some() && m001.bone("Head").is_some());
    }

    /// Lane B166: doctor and first run tell current, stale and missing maps
    /// apart from the cache's files alone.
    #[test]
    fn rig_cache_status_counts_current_stale_and_missing() {
        let dir = std::env::temp_dir().join(format!("ffxu-rig-status-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        // no cache folder yet: nothing to say, and nothing wrong
        let empty = rig_cache_status(&dir);
        assert_eq!(empty, RigCacheStatus::default());
        assert!(empty.ok());

        let chr = dir.join("chr");
        std::fs::create_dir_all(&chr).unwrap();
        let (bones, points) = synthetic_person(false, false);
        let rig = label_person("c_ok", &bones, &points).unwrap();
        // c_ok: model and current map; c_old: model and a format-1 map; c_none: model only;
        // c_map: a current map without its model (the rig-maps step writes those)
        for model in ["c_ok", "c_old", "c_none"] {
            std::fs::write(chr.join(format!("{model}.glb")), b"glb").unwrap();
        }
        write_rig_file(&rig_path(&dir, "c_ok"), &rig).unwrap();
        write_rig_file(&rig_path(&dir, "c_map"), &rig).unwrap();
        std::fs::write(rig_path(&dir, "c_old"), b"{\"format\":1}").unwrap();
        std::fs::write(chr.join("c_ok.anim.json"), b"{}").unwrap();

        let s = rig_cache_status(&dir);
        assert_eq!((s.models, s.current, s.stale, s.missing), (3, 2, 1, 1));
        assert!(!s.ok());
        assert!(s.examples.contains(&"c_old".to_string()));
        assert!(s.examples.contains(&"c_none".to_string()));
        let line = s.describe();
        assert!(line.contains("1 stale and 1 missing of 3"), "{line}");
        assert!(line.contains("rig-maps"), "{line}");

        // rewriting brings it back to ok
        write_rig_file(&rig_path(&dir, "c_old"), &rig).unwrap();
        write_rig_file(&rig_path(&dir, "c_none"), &rig).unwrap();
        let s = rig_cache_status(&dir);
        assert!(s.ok(), "{}", s.describe());
        assert_eq!((s.current, s.stale, s.missing), (4, 0, 0));
        assert!(s.describe().starts_with("rig maps: 4 current for 3"));
        let _ = std::fs::remove_dir_all(&dir);
    }

    /// Review of B166: a cached model the catalog can never map (no skeleton:
    /// `k201`, the `c8xx` models without a PS2 `.chr`) is not "missing", so
    /// first run does not warn about it on every start.
    #[test]
    fn rig_cache_status_leaves_out_models_the_catalog_cannot_map() {
        let dir = std::env::temp_dir().join(format!("ffxu-rig-unmappable-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let chr = dir.join("chr");
        std::fs::create_dir_all(&chr).unwrap();
        let (bones, points) = synthetic_person(false, false);
        let rig = label_person("c_ok", &bones, &points).unwrap();
        for model in ["c_ok", "c_none", "k201", "c801"] {
            std::fs::write(chr.join(format!("{model}.glb")), b"glb").unwrap();
        }
        write_rig_file(&rig_path(&dir, "c_ok"), &rig).unwrap();

        // without the archive every model without a map counts
        let all = rig_cache_status(&dir);
        assert_eq!((all.models, all.missing, all.unmappable), (4, 3, 0));
        // the catalog skips k201 and c801: only c_none warns
        let s = rig_cache_status_with(&dir, |m| !matches!(m, "k201" | "c801"));
        assert_eq!((s.models, s.current, s.missing, s.unmappable), (4, 1, 1, 2));
        assert_eq!(s.examples, vec!["c_none".to_string()]);
        // and with nothing mappable left out, the cache is fine
        std::fs::remove_file(chr.join("c_none.glb")).unwrap();
        let s = rig_cache_status_with(&dir, |m| !matches!(m, "k201" | "c801"));
        assert!(s.ok(), "{}", s.describe());

        // on the player's archive: the real skip list (game-gated)
        if let Some(game) = crate::test_support::game_dir(
            "ffx_import::rig::rig_cache_status_leaves_out_models_the_catalog_cannot_map",
        ) {
            let s = rig_cache_status_for_game(&dir, Some(&game));
            assert_eq!((s.missing, s.unmappable), (0, 2), "{}", s.describe());
        }
        let _ = std::fs::remove_dir_all(&dir);
    }
}
