// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B19, room-animations).

//! A map's texture animations: `mdl/d3d11/textureanimation.ags.phyre`
//! beside its model, a Phyre cluster of `PSpriteAnimationInfo` objects
//! (`m_name`, `m_timeInterval`, `m_subTextureIDs`). 146 of the game's 196
//! map and battle-map files have an animation of more than one frame.
//!
//! - **A frame id** is a place in the level's asset list (`<map>.ahwin32`,
//!   its D3D11 `g_fileNames`): the game puts the first texture of every
//!   cluster before the animation file into the manager's texture list
//!   (`TextureAnimationManager_addAnimatedMaterials`, ffx-rust's
//!   `ffx-prender/src/h3b_glue6.rs`), and a frame's id picks one of them
//!   (`frame_texture`, `ffx-graphic/src/managers.rs`).
//! - **A material is animated** when its `PMaterial.m_texAnimID` is an
//!   animation's name (`TextureAnimation_FindByName`).
//! - **Which frame shows** is the game's to say (the field code sets each 2D
//!   layer's frame every update; other animations step on a timer), so the
//!   import writes no timing but `m_timeInterval`, for reference.
//!
//! The import writes them beside the model's GLB as `<map>.texanim.json`:
//! `{"format": 1, "animations": [{"name", "interval", "frames": [archive
//! path of each frame's texture], "materials": [glTF material indices]}]}`,
//! with only the animations of more than one frame that a material uses.

use std::path::{Path, PathBuf};

use ffx_phyre::cluster::Cluster;
use serde_json::{Value, json};

/// The map side file's format.
pub const FORMAT: u64 = 1;
/// The character side file's format (`<chr>.texanim.json`).
pub const CHAR_FORMAT: u64 = 2;

/// One `Mat_CTA` target of a character model (`PMeshInstance` index `mesh`,
/// material-set slot `mat`, glTF material index `material`).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CharTarget {
    pub mesh: u32,
    pub mat: u32,
    pub material: usize,
    pub anim_id: String,
}

/// One `PSpriteAnimationInfo`.
#[derive(Debug, Clone, PartialEq)]
pub struct Animation {
    pub name: String,
    /// `m_timeInterval`.
    pub interval: f32,
    /// `m_subTextureIDs`: places in the level's asset list.
    pub frames: Vec<u32>,
}

fn u32_at(bytes: &[u8], at: usize) -> Option<u32> {
    Some(u32::from_le_bytes(bytes.get(at..at + 4)?.try_into().ok()?))
}

/// Whether a fixup's member word names the field at `offset` of `class`
/// (a byte offset with bit 31, or a namespace member index), `inner` bytes
/// into it.
fn is_field(c: &Cluster, word: u32, class: &str, member: &str, inner: u32) -> bool {
    if word & 0x8000_0000 != 0 {
        return c
            .member_offset(class, member)
            .is_some_and(|o| o + inner == word & 0x7fff_ffff);
    }
    c.member_by_index(word).is_some_and(|(_, m)| m.name == member)
}

fn list_of(c: &Cluster, class: &str) -> Option<usize> {
    c.lists.iter().position(|l| c.classes[l.class].name == class)
}

/// The animations of a `textureanimation.ags.phyre` cluster, in object
/// order; empty when it is not one.
#[must_use]
pub fn parse(bytes: &[u8]) -> Vec<Animation> {
    const CLASS: &str = "PSpriteAnimationInfo";
    let Ok(c) = Cluster::parse(bytes) else {
        return Vec::new();
    };
    let (Some(li), Ok(arrays)) = (list_of(&c, CLASS), c.array_fixups(bytes)) else {
        return Vec::new();
    };
    let (Some(o_interval), Some(o_ids)) = (
        c.member_offset(CLASS, "m_timeInterval"),
        c.member_offset(CLASS, "m_subTextureIDs"),
    ) else {
        return Vec::new();
    };
    let list = &c.lists[li];
    let range = list.arrays();
    (0..list.count)
        .filter_map(|i| {
            let o = list.object(i);
            let array = |member: &str, inner: u32| {
                arrays[li]
                    .iter()
                    .find(|f| f.object() == i && is_field(&c, f.member(), CLASS, member, inner))
                    .and_then(|f| bytes.get(range.start + f.0[3] as usize..range.end))
            };
            let name = array("m_name", 0)?;
            let name = &name[..name.iter().position(|&b| b == 0).unwrap_or(name.len())];
            // a PArray: the count, then the elements' pointer
            let count = u32_at(bytes, o + o_ids as usize)? as usize;
            let ids = array("m_subTextureIDs", 4).or_else(|| array("m_subTextureIDs", 0));
            let frames = match ids {
                Some(ids) if count != 0 => (0..count)
                    .map(|k| u32_at(ids, 4 * k))
                    .collect::<Option<Vec<_>>>()?,
                _ => Vec::new(),
            };
            Some(Animation {
                name: String::from_utf8_lossy(name).into_owned(),
                interval: f32::from_bits(u32_at(bytes, o + o_interval as usize)?),
                frames,
            })
        })
        .collect()
}

/// The D3D11 file names of a level's asset list (`<map>.ahwin32`, a generated
/// C header: `g_fileNames[]` under `PHYRE_RENDERING_PLATFORM_D3D11`), in order.
#[must_use]
pub fn asset_list(header: &[u8]) -> Vec<String> {
    let text = String::from_utf8_lossy(header);
    let Some(section) = text.find("PHYRE_RENDERING_PLATFORM_D3D11") else {
        return Vec::new();
    };
    let Some(names) = text[section..].find("g_fileNames[") else {
        return Vec::new();
    };
    let body = &text[section + names..];
    let body = &body[..body.find("};").unwrap_or(body.len())];
    // the strings between quotes: every second piece
    body.split('"').skip(1).step_by(2).map(str::to_string).collect()
}

/// The archive paths a frame id picks from: the asset list's entries before
/// the animation file, each a texture's or `None`.
#[must_use]
pub fn frame_files(list: &[String]) -> Vec<Option<String>> {
    frame_files_before(list, "/textureanimation.ags.phyre")
}

/// The archive paths a character's `TextureAnimationManager` texture set holds:
/// the asset list's entries before `/textureanimationchar.ags.phyre`, each a
/// texture's archive path or `None`.
#[must_use]
pub fn char_frame_files(list: &[String]) -> Vec<Option<String>> {
    frame_files_before(list, "/textureanimationchar.ags.phyre")
}

fn frame_files_before(list: &[String], marker: &str) -> Vec<Option<String>> {
    let is = |f: &str, end: &str| f.to_ascii_lowercase().ends_with(end);
    let Some(end) = list.iter().position(|f| is(f, marker)) else {
        return Vec::new();
    };
    list[..end]
        .iter()
        .map(|f| is(f, ".dds.phyre").then(|| f.trim_start_matches('/').to_ascii_lowercase()))
        .collect()
}

/// Each `Mat_CTA` target of a character `.dae.phyre` model: `(mesh, mat)` as
/// `TextureAnimationManager::addAnimatedMaterials` indexes them (`PMeshInstance`
/// cursor index and `m_materialSet` slot index) paired with its glTF material
/// index (the export's material order: `PMesh.m_defaultMaterials` first, then
/// `PMeshInstance.m_materialSet`).
#[must_use]
pub fn char_cta_targets(model: &[u8]) -> Vec<CharTarget> {
    let Ok(c) = Cluster::parse(model) else {
        return Vec::new();
    };
    let (Ok(pointers), Ok(arrays)) = (c.pointer_fixups(model), c.array_fixups(model)) else {
        return Vec::new();
    };
    let (Some(meshes), Some(_), Some(o_default)) = (
        list_of(&c, "PMesh"),
        list_of(&c, "PMeshSegment"),
        c.member_offset("PMesh", "m_defaultMaterials"),
    ) else {
        return Vec::new();
    };
    let mut known: Vec<(usize, u32)> = Vec::new();
    let tex_anim_id = |list: usize, obj: u32| -> Option<String> {
        let range = c.lists.get(list)?.arrays();
        let f = arrays.get(list)?.iter().find(|f| {
            f.object() == obj && is_field(&c, f.member(), "PMaterial", "m_texAnimID", 0)
        })?;
        let text = model.get(range.start + f.0[3] as usize..range.end)?;
        let text = &text[..text.iter().position(|&b| b == 0).unwrap_or(text.len())];
        (!text.is_empty()).then(|| String::from_utf8_lossy(text).into_owned())
    };
    // First register PMesh.m_defaultMaterials in the exact order ffx_phyre::Model::parse uses.
    for m in 0..c.lists[meshes].count {
        if let Some(fixups) = pointers.get(meshes) {
            for f in fixups {
                if f.object() == m && f.member() == 0x8000_0000 | (o_default + 4) {
                    let key = (f.target_list() as usize, f.target());
                    if !known.contains(&key) {
                        known.push(key);
                    }
                }
            }
        }
    }
    let Some(instances) = list_of(&c, "PMeshInstance") else {
        return Vec::new();
    };
    let field = |i: u32, member: &str| {
        pointers[instances]
            .iter()
            .find(|f| f.object() == i && is_field(&c, f.member(), "PMeshInstance", member, 0))
    };
    let mut out = Vec::new();
    for i in 0..c.lists[instances].count {
        let Some(ms) = field(i, "m_materialSet") else {
            continue;
        };
        let has_mesh = field(i, "m_mesh").is_some();
        let set_list = ms.target_list() as usize;
        let set_obj = ms.target();
        let set_off = ms.target_offset();
        let Some(fixups) = pointers.get(set_list) else {
            continue;
        };
        for f in fixups {
            if f.object() != set_obj || f.member() != 0x8000_0000 | (set_off + 4) {
                continue;
            }
            let key = (f.target_list() as usize, f.target());
            let gltf_mat = if let Some(pos) = known.iter().position(|&k| k == key) {
                pos
            } else if has_mesh {
                known.push(key);
                known.len() - 1
            } else {
                continue;
            };
            if let Some(id) = tex_anim_id(key.0, key.1)
                && id.contains("Mat_CTA")
            {
                out.push(CharTarget {
                    mesh: i,
                    mat: f.count(),
                    material: gltf_mat,
                    anim_id: id,
                });
            }
        }
    }
    out
}

/// The character side file's JSON: the ordered texture archive paths (indexed
/// as `TextureAnimationManager`'s character texture set) and every `Mat_CTA`
/// target mapping `(mesh, mat)` to its glTF material index.
#[must_use]
pub fn char_side_file(files: &[Option<String>], targets: &[CharTarget]) -> Value {
    let textures: Vec<Value> = files
        .iter()
        .map(|f| match f {
            Some(p) => json!(p),
            None => Value::Null,
        })
        .collect();
    let rows: Vec<Value> = targets
        .iter()
        .map(|t| {
            json!({
                "mesh": t.mesh,
                "mat": t.mat,
                "material": t.material,
                "name": t.anim_id,
            })
        })
        .collect();
    json!({"format": CHAR_FORMAT, "kind": "char", "textures": textures, "targets": rows})
}

/// Each exported material's `m_texAnimID`, in the export's material order
/// (glTF material `i`): `ffx_phyre`'s scene takes the materials as its
/// meshes' default sets, then its instances' sets, first name them.
#[must_use]
pub fn material_animations(model: &[u8]) -> Vec<Option<String>> {
    let Ok(c) = Cluster::parse(model) else {
        return Vec::new();
    };
    let (Ok(pointers), Ok(arrays)) = (c.pointer_fixups(model), c.array_fixups(model)) else {
        return Vec::new();
    };
    let (Some(meshes), Some(_), Some(o_default)) = (
        list_of(&c, "PMesh"),
        list_of(&c, "PMeshSegment"),
        c.member_offset("PMesh", "m_defaultMaterials"),
    ) else {
        return Vec::new();
    };
    let mut known: Vec<(usize, u32)> = Vec::new();
    // a PMaterialSet at a byte offset of an object: its materials' pointers follow its count
    let mut set = |list: usize, obj: u32, offset: u32| {
        let Some(fixups) = pointers.get(list) else { return };
        for f in fixups {
            let key = (f.target_list() as usize, f.target());
            if f.object() == obj && f.member() == 0x8000_0000 | (offset + 4) && !known.contains(&key) {
                known.push(key);
            }
        }
    };
    for m in 0..c.lists[meshes].count {
        set(meshes, m, o_default);
    }
    if let Some(instances) = list_of(&c, "PMeshInstance") {
        let field = |i: u32, member: &str| {
            pointers[instances]
                .iter()
                .find(|f| f.object() == i && is_field(&c, f.member(), "PMeshInstance", member, 0))
        };
        for i in 0..c.lists[instances].count {
            if field(i, "m_mesh").is_none() {
                continue;
            }
            if let Some(f) = field(i, "m_materialSet") {
                set(f.target_list() as usize, f.target(), f.target_offset());
            }
        }
    }
    known
        .into_iter()
        .map(|(list, obj)| {
            let range = c.lists.get(list)?.arrays();
            let f = arrays.get(list)?.iter().find(|f| {
                f.object() == obj && is_field(&c, f.member(), "PMaterial", "m_texAnimID", 0)
            })?;
            let text = model.get(range.start + f.0[3] as usize..range.end)?;
            let text = &text[..text.iter().position(|&b| b == 0).unwrap_or(text.len())];
            (!text.is_empty()).then(|| String::from_utf8_lossy(text).into_owned())
        })
        .collect()
}

/// The side file's JSON: each animation of more than one frame whose frames
/// all name textures and which a material uses.
#[must_use]
pub fn side_file(
    animations: &[Animation],
    files: &[Option<String>],
    materials: &[Option<String>],
) -> Value {
    let rows: Vec<Value> = animations
        .iter()
        .filter(|a| a.frames.len() > 1)
        .filter_map(|a| {
            let frames = a
                .frames
                .iter()
                .map(|&id| files.get(id as usize).cloned().flatten())
                .collect::<Option<Vec<_>>>()?;
            let used: Vec<usize> = materials
                .iter()
                .enumerate()
                .filter(|(_, m)| m.as_deref() == Some(a.name.as_str()))
                .map(|(i, _)| i)
                .collect();
            (!used.is_empty()).then(|| {
                json!({"name": a.name, "interval": a.interval, "frames": frames, "materials": used})
            })
        })
        .collect();
    json!({"format": FORMAT, "animations": rows})
}

/// Where a model's side file goes: `<map>.texanim.json` beside its GLB.
#[must_use]
pub fn side_path(glb: &Path) -> PathBuf {
    glb.with_extension("texanim.json")
}

impl crate::Importer {
    /// The texture animations of the model at `path` (a map's 3D model or
    /// its 2D layers'), as [`side_file`]; `None` when its folder has no
    /// animation file or the model does not read.
    #[must_use]
    pub fn texture_animations(&self, path: &str) -> Option<Value> {
        let (folder, file) = path.rsplit_once("/mdl/d3d11/")?;
        let ags = format!("{folder}/mdl/d3d11/textureanimation.ags.phyre");
        if !self.has(&ags) {
            return None;
        }
        let stem = file.strip_suffix(".dae.phyre")?;
        let animations = parse(&self.read(&ags).ok()?);
        let list = asset_list(&self.read(&format!("{folder}/{stem}.ahwin32")).ok()?);
        let materials = material_animations(&self.read(path).ok()?);
        Some(side_file(&animations, &frame_files(&list), &materials))
    }

    /// Writes the side file beside `glb` when the model at `path` has an
    /// animation file and the side file is not there in this format. A
    /// failure leaves the model as it was: its textures then stand still.
    pub(crate) fn write_texture_animations(&self, path: &str, glb: &Path) {
        let out = side_path(glb);
        let current = || {
            std::fs::read(&out)
                .ok()
                .and_then(|b| serde_json::from_slice::<Value>(&b).ok())
                .is_some_and(|v| v["format"].as_u64() == Some(FORMAT))
        };
        if current() {
            return;
        }
        if let Some(doc) = self.texture_animations(path) {
            let _ = crate::write_atomic(&out, doc.to_string().as_bytes(), current);
        }
    }

    /// The character texture animations (`textureanimationchar.ags.phyre`) of
    /// the character model at `path`, as [`char_side_file`]; `None` when its
    /// folder has no character animation file, no textures or no `Mat_CTA`
    /// targets.
    #[must_use]
    pub fn char_texture_animations(&self, path: &str) -> Option<Value> {
        let (folder, file) = path.rsplit_once("/mdl/d3d11/")?;
        let ags = format!("{folder}/mdl/d3d11/textureanimationchar.ags.phyre");
        if !self.has(&ags) {
            return None;
        }
        let stem = file.strip_suffix(".dae.phyre")?;
        let list = asset_list(&self.read(&format!("{folder}/{stem}.ahwin32")).ok()?);
        let files = char_frame_files(&list);
        if !files.iter().any(Option::is_some) {
            return None;
        }
        let targets = char_cta_targets(&self.read(path).ok()?);
        if targets.is_empty() {
            return None;
        }
        Some(char_side_file(&files, &targets))
    }

    /// Writes `<chr>.texanim.json` beside `glb` for characters with
    /// `textureanimationchar.ags.phyre` and `Mat_CTA` targets.
    pub(crate) fn write_char_texture_animations(&self, path: &str, glb: &Path) {
        let out = side_path(glb);
        let current = || {
            std::fs::read(&out)
                .ok()
                .and_then(|b| serde_json::from_slice::<Value>(&b).ok())
                .is_some_and(|v| v["format"].as_u64() == Some(CHAR_FORMAT))
        };
        if current() {
            return;
        }
        if let Some(doc) = self.char_texture_animations(path) {
            let _ = crate::write_atomic(&out, doc.to_string().as_bytes(), current);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const LIST: &str = "#ifdef PHYRE_RENDERING_PLATFORM_GL\r\nconst Phyre::PChar *g_fileNames[] = {\r\n\
        \"/FFX_Data/x/tex/GL/a_0.dds.phyre\"\r\n};\r\n#endif\r\n\
        #ifdef PHYRE_RENDERING_PLATFORM_D3D11 // 32 Bit\r\nconst Phyre::PUInt32 g_fileNamesCount = 5;\r\n\
        const Phyre::PChar *g_fileNamesPrefix = \"/FFX_Data/\";\r\nconst Phyre::PChar *g_fileNames[] = {\r\n\
        \"/FFX_Data/x/tex/D3D11/a_0.dds.phyre\"\r\n,\"/FFX_Data/x/tex/D3D11/a_1.dds.phyre\"\r\n\
        ,\"/FFX_Data/x/mdl/D3D11/other.phyre\"\r\n,\"/FFX_Data/x/mdl/D3D11/textureAnimation.ags.phyre\"\r\n\
        ,\"/FFX_Data/x/tex/D3D11/late.dds.phyre\"\r\n};\r\n#endif\r\n";

    #[test]
    fn the_d3d11_list_and_the_files_before_the_animation_file() {
        let list = asset_list(LIST.as_bytes());
        assert_eq!(list.len(), 5, "{list:?}");
        assert_eq!(list[0], "/FFX_Data/x/tex/D3D11/a_0.dds.phyre");
        let files = frame_files(&list);
        assert_eq!(
            files,
            [
                Some("ffx_data/x/tex/d3d11/a_0.dds.phyre".to_string()),
                Some("ffx_data/x/tex/d3d11/a_1.dds.phyre".to_string()),
                None
            ]
        );
        assert_eq!(frame_files(&list[..2]).len(), 0, "no animation file, no frames");
        assert_eq!(asset_list(b"no list here").len(), 0);
    }

    #[test]
    fn the_side_file_keeps_only_animations_that_can_play() {
        let a = |name: &str, frames: &[u32]| Animation {
            name: name.to_string(),
            interval: 0.5,
            frames: frames.to_vec(),
        };
        let files = [Some("f0".to_string()), Some("f1".to_string()), None];
        let materials = [None, Some("two".to_string()), Some("still".to_string()), Some("two".to_string())];
        let doc = side_file(
            &[
                a("still", &[0]),      // one frame
                a("two", &[1, 0]),     // plays, on materials 1 and 3
                a("unused", &[0, 1]),  // no material names it
                a("gap", &[0, 2]),     // a frame that is no texture
                a("past", &[0, 9]),    // a frame past the list
            ],
            &files,
            &materials,
        );
        assert_eq!(doc["format"], FORMAT);
        let rows = doc["animations"].as_array().unwrap();
        assert_eq!(rows.len(), 1, "{doc}");
        assert_eq!(rows[0]["name"], "two");
        assert_eq!(rows[0]["frames"], json!(["f1", "f0"]));
        assert_eq!(rows[0]["materials"], json!([1, 3]));
        assert_eq!(parse(b"not a cluster").len(), 0);
        assert_eq!(material_animations(b"not a cluster").len(), 0);
        assert_eq!(side_path(Path::new("c/map2d/kami01.glb")), Path::new("c/map2d/kami01.texanim.json"));
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): a 2D room and a
    /// 3D room, and every map's frame ids against its asset list.
    #[test]
    fn texture_animations_of_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::texanim::texture_animations_of_the_players_archive",
        ) else {
            return;
        };
        let imp = crate::Importer::open(&dir).unwrap();
        let stem = |p: &str| p.rsplit('/').next().unwrap().trim_end_matches(".dds").to_string();
        let index = |v: &Value| usize::try_from(v.as_u64().unwrap()).unwrap();

        // kami01's layers: six animations of 16 frames; every material is named after its layer
        let path = imp.map_layers_model("/map/kami/kami01/").unwrap();
        let bytes = imp.read(&path).unwrap();
        let model = ffx_phyre::Model::parse(&bytes).unwrap();
        let materials = material_animations(&bytes);
        assert_eq!(materials.len(), model.materials.len(), "the export's material order");
        for (m, name) in model.materials.iter().zip(&materials) {
            let texture = stem(&m.base_color().unwrap().path);
            let name = name.as_deref().unwrap();
            assert!(texture.starts_with(name), "{texture} is not a frame of {name}");
        }
        let doc = imp.texture_animations(&path).unwrap();
        let rows = doc["animations"].as_array().unwrap();
        assert_eq!(rows.len(), 6, "{doc}");
        let row = rows.iter().find(|r| r["name"] == "0_8_184_140").unwrap();
        let frames = row["frames"].as_array().unwrap();
        assert_eq!(frames.len(), 16);
        assert!(frames[0].as_str().unwrap().ends_with("/2d/tex/d3d11/0_8_184_140_0.dds.phyre"), "{row}");
        assert!(frames[15].as_str().unwrap().ends_with("/2d/tex/d3d11/0_8_184_140_15.dds.phyre"), "{row}");
        assert!(imp.has(frames[15].as_str().unwrap()));
        let used = index(&row["materials"][0]);
        assert_eq!(stem(&model.materials[used].base_color().unwrap().path), "0_8_184_140_0");

        // Besaid's beach: one animation of 32 swapped textures
        let path = imp.map_model("/map/bsil/bsil00/").unwrap();
        let bytes = imp.read(&path).unwrap();
        let model = ffx_phyre::Model::parse(&bytes).unwrap();
        assert_eq!(material_animations(&bytes).len(), model.materials.len());
        let doc = imp.texture_animations(&path).unwrap();
        let rows = doc["animations"].as_array().unwrap();
        assert_eq!(rows.len(), 1, "{doc}");
        assert_eq!(rows[0]["name"], "12032_20_000_000");
        assert_eq!(rows[0]["frames"].as_array().unwrap().len(), 32);
        assert!(rows[0]["frames"][0].as_str().unwrap().contains("/tex/texswap/d3d11/12032_20_000_000"), "{doc}");
        for i in rows[0]["materials"].as_array().unwrap() {
            let texture = stem(&model.materials[index(i)].base_color().unwrap().path);
            assert!(texture.starts_with("12032_20_000_000"), "{texture}");
        }

        // every map: a frame id names a texture before the animation file, and a material an animation
        // drives has one of that animation's frames as its own texture (the export's material order)
        let (mut files, mut animations, mut frames, mut bad) = (0, 0, 0, Vec::new());
        let (mut driven, mut models, mut renamed) = (0, 0, 0);
        for ags in imp.list("/mdl/d3d11/textureanimation.ags.phyre") {
            if !ags.contains("/map/") && !ags.contains("/btlmap/") {
                continue;
            }
            let folder = ags.rsplit_once("/mdl/d3d11/").unwrap().0;
            // the list is named after the level, as its model is (a folder may hold others: lchb05's `1.ahwin32`)
            let level = folder.trim_end_matches("/2d").rsplit('/').next().unwrap();
            let header = format!("{folder}/{level}.ahwin32");
            if !imp.has(&header) {
                bad.push(format!("{folder}: no asset list"));
                continue;
            }
            let list = frame_files(&asset_list(&imp.read(&header).unwrap()));
            files += 1;
            for a in parse(&imp.read(&ags).unwrap()).iter().filter(|a| a.frames.len() > 1) {
                animations += 1;
                frames += a.frames.len();
                if a.frames.iter().any(|&id| list.get(id as usize).cloned().flatten().is_none()) {
                    bad.push(format!("{folder}: {} {:?} of {}", a.name, a.frames, list.len()));
                }
            }
            let path = format!("{folder}/mdl/d3d11/{level}.dae.phyre");
            let (Ok(bytes), Some(doc)) = (imp.read(&path), imp.texture_animations(&path)) else {
                continue;
            };
            let Ok(model) = ffx_phyre::Model::parse(&bytes) else {
                continue;
            };
            models += 1;
            for row in doc["animations"].as_array().unwrap() {
                // a layer's own texture is its frame 0; a 3D material's is named as its swapped frames
                // are (`tex/<name>_...` beside `tex/texswap/<name>_..._000`)
                let name = row["name"].as_str().unwrap();
                for i in row["materials"].as_array().unwrap() {
                    driven += 1;
                    let own = model.materials.get(index(i)).and_then(|m| m.base_color()).map(|t| stem(&t.path));
                    // Zanarkand dome's two screens: the remaster gave both materials one new texture of
                    // its own and left their animations' names (not seen in the game by this lane)
                    if own.as_deref() == Some("Znkd08_Monster_01") && name.starts_with("12160_19_") {
                        renamed += 1;
                    } else if !own.as_deref().is_some_and(|o| o.starts_with(name)) {
                        bad.push(format!("{path}: material {i} of {name} has {own:?}, not a texture of that name"));
                    }
                }
            }
        }
        eprintln!("{files} animation files, {animations} animations of more than one frame, {frames} frames; {models} models, {driven} materials driven; {} wrong", bad.len());
        assert!(files > 150 && animations > 300, "{files} files, {animations} animations");
        assert!(models > 100 && driven > 300, "{models} models, {driven} materials driven");
        assert_eq!(renamed, 4, "znkd08's and znkd09's two screens");
        assert!(bad.is_empty(), "{bad:#?}");
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): Cid (`n257`) and
    /// every character model with `textureanimationchar.ags.phyre` in the archive.
    #[test]
    fn char_texture_animations_of_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::texanim::char_texture_animations_of_the_players_archive",
        ) else {
            return;
        };
        let imp = crate::Importer::open(&dir).unwrap();

        // Cid (n257): 11 animation textures (n0..n10) and 1 Mat_CTA face target on material 3.
        let n257_path = "ffx_data/gamedata/ps3data/chr/npc/n257/mdl/d3d11/n257.dae.phyre";
        let n257_doc = imp.char_texture_animations(n257_path).unwrap();
        assert_eq!(n257_doc["format"], CHAR_FORMAT);
        assert_eq!(n257_doc["kind"], "char");
        let n257_tex = n257_doc["textures"].as_array().unwrap();
        assert_eq!(n257_tex.len(), 11, "{n257_doc}");
        let n257_targets = n257_doc["targets"].as_array().unwrap();
        assert_eq!(n257_targets.len(), 1, "{n257_doc}");
        assert_eq!(n257_targets[0]["mesh"], 0);
        assert_eq!(n257_targets[0]["material"], 3);

        let (mut total, mut with_targets, mut without_targets, mut total_textures, mut total_targets) =
            (0usize, 0usize, 0usize, 0usize, 0usize);
        let (mut uv_mode_targets, mut missing_tex, mut out_of_range) = (0usize, 0usize, 0usize);
        let mut samples_no_targets = Vec::new();
        for ags in imp.list("/mdl/d3d11/textureanimationchar.ags.phyre") {
            total += 1;
            let folder = ags.rsplit_once("/mdl/d3d11/").unwrap().0;
            let stem = folder.rsplit('/').next().unwrap();
            let path = format!("{folder}/mdl/d3d11/{stem}.dae.phyre");
            if !imp.has(&path) {
                continue;
            }
            let Some(doc) = imp.char_texture_animations(&path) else {
                without_targets += 1;
                if samples_no_targets.len() < 10 {
                    samples_no_targets.push(stem.to_string());
                }
                continue;
            };
            let bytes = imp.read(&path).unwrap();
            let Ok(model) = ffx_phyre::Model::parse(&bytes) else {
                continue;
            };
            with_targets += 1;
            let texs = doc["textures"].as_array().unwrap();
            for t in texs {
                if let Some(p) = t.as_str() {
                    total_textures += 1;
                    if !imp.has(p) {
                        missing_tex += 1;
                    }
                }
            }
            for tgt in doc["targets"].as_array().unwrap() {
                total_targets += 1;
                let mi = usize::try_from(tgt["material"].as_u64().unwrap()).unwrap();
                if mi >= model.materials.len() {
                    out_of_range += 1;
                } else if let Some(eff) = model.materials[mi].effect.as_deref()
                    && let Some(fx) = imp.effect_extras(eff)
                    && fx["ffx_switches"].get("CHR_TEXTURE_ANIMATION_UV").is_some()
                {
                    uv_mode_targets += 1;
                }
            }
        }
        eprintln!(
            "char texanim census: {total} files, {with_targets} with Mat_CTA targets ({without_targets} without: {samples_no_targets:?}), {total_textures} textures, {total_targets} targets ({uv_mode_targets} UV-mode), {missing_tex} missing tex, {out_of_range} out-of-range mats"
        );
        assert!(total > 400, "{total}");
        assert!(with_targets > 350, "{with_targets}");
        assert_eq!(missing_tex, 0);
        assert_eq!(out_of_range, 0);
    }
}
