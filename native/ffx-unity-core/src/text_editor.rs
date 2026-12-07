// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B138, kernel-text-editor): the text editor on the shared editor backend
// (`editor_mod`). Every message table of the game: each scene's (`event/obj_ps3/`) and battle's
// (`battle/btl/`) dialogue, the main menu's messages (`menu/menumain.bin`), the macro dictionary
// (`menu/macrodic.dcp`: the names and words text codes pull in) and the kernel's `*_txt` tables.
// Every installed language side by side; the player's language is the one edited. Text shows in
// the charset's readable form (`ffx_text`: control codes as `{tags}`), and a line nobody changed
// keeps its exact bytes: a save re-encodes only lines whose text differs, and a document whose
// writer would not give back the archive's bytes is read-only.
//
// When an edit applies: a scene's and a battle's messages are read when it loads
// (`TKMallocAndReadEventMessage`, 0x0088cac0), so the live overlay serves an edit at the next
// load of that scene or battle. The menu messages (`TOMenuFirstReadProc`), the macro dictionary
// (`MacroDic_Load`) and the kernel tables (`MsBattleInit`) are read once at the game's start.

//! The text editor: [`documents`], [`document`], [`search`], [`save`], [`revert`].

use std::collections::HashMap;
use std::path::Path;
use std::sync::{Arc, Mutex};

use ffx_kernel::{Schema, Table};
use ffx_text::Language;
use ffx_text::messages::MessageTable;
use serde_json::{Value, json};

use crate::editor_mod::{self, Ctx, GameData};

/// The `*_txt` kernel tables: battle and menu text.
const KERNEL_TEXT: [&str; 12] = [
    "btl_txt", "btlend_txt", "arms_txt", "item_txt", "menu_txt", "mmain_txt", "config_txt", "save_txt", "status_txt",
    "summon_txt", "build_txt", "name_txt",
];

/// What a document is, by its id (`scene:bsil0000`, `battle:bika00_10`, `menu:menumain`,
/// `macro:macrodic`, `kernel:btl_txt`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Kind {
    Scene,
    Battle,
    Menu,
    Macro,
    Kernel,
}

impl Kind {
    fn name(self) -> &'static str {
        match self {
            Self::Scene => "Scene",
            Self::Battle => "Battle",
            Self::Menu => "Menu",
            Self::Macro => "Macro dictionary",
            Self::Kernel => "Kernel text",
        }
    }

    fn applies(self) -> &'static str {
        match self {
            Self::Scene => "next time the scene loads",
            Self::Battle => "next time the battle loads",
            Self::Menu | Self::Macro | Self::Kernel => "after a restart (read once at the game's start)",
        }
    }

    fn live(self) -> bool {
        matches!(self, Self::Scene | Self::Battle)
    }
}

/// A parsed document id.
#[derive(Debug, Clone)]
struct DocId {
    kind: Kind,
    name: String,
}

impl DocId {
    fn parse(id: &str) -> Result<Self, String> {
        let (k, name) = id.split_once(':').ok_or_else(|| format!("not a text document id: {id}"))?;
        if name.is_empty() || name.len() > 32 || !name.bytes().all(|b| b.is_ascii_lowercase() || b.is_ascii_digit() || b == b'_') {
            return Err(format!("not a text document name: {name}"));
        }
        let kind = match k {
            "scene" => Kind::Scene,
            "battle" => Kind::Battle,
            "menu" if name == "menumain" => Kind::Menu,
            "macro" if name == "macrodic" => Kind::Macro,
            "kernel" if KERNEL_TEXT.contains(&name) => Kind::Kernel,
            _ => return Err(format!("unknown text document {id}")),
        };
        Ok(Self { kind, name: name.to_owned() })
    }

    fn id(&self) -> String {
        let k = match self.kind {
            Kind::Scene => "scene",
            Kind::Battle => "battle",
            Kind::Menu => "menu",
            Kind::Macro => "macro",
            Kind::Kernel => "kernel",
        };
        format!("{k}:{}", self.name)
    }

    fn path(&self, lang: Language) -> String {
        match self.kind {
            Kind::Scene => lang.event_messages_path(&self.name),
            Kind::Battle => lang.battle_messages_path(&self.name),
            Kind::Menu => format!("ffx_ps2/ffx/master/new_{}pc/menu/menumain.bin", lang.code()),
            Kind::Macro => format!("ffx_ps2/ffx/master/new_{}pc/menu/macrodic.dcp", lang.code()),
            Kind::Kernel => Schema::by_file(&self.name).map_or_else(String::new, |s| s.path(lang)),
        }
    }
}

/// The macro dictionary (`macrodic.dcp`): 16 `u32` section offsets (0 for none), each section a
/// list of entries of two `u16` offsets from the section's start (the text, then a second form:
/// the same offset when there is none; the European languages' section 11 has one for every
/// entry), then the strings, each ending in 00, in entry order.
#[derive(Debug, Clone, PartialEq, Eq)]
struct MacroDic {
    /// `(slot, entries)` in file order.
    sections: Vec<(usize, Vec<MacroEntry>)>,
}

/// A macro entry's text and its second form, without the 00s.
type MacroEntry = (Vec<u8>, Option<Vec<u8>>);

impl MacroDic {
    fn parse(bytes: &[u8]) -> Option<Self> {
        let header: Vec<usize> = (0..16)
            .map(|i| bytes.get(i * 4..i * 4 + 4).map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]) as usize))
            .collect::<Option<_>>()?;
        let mut order: Vec<(usize, usize)> = header.iter().copied().enumerate().filter(|(_, o)| *o > 0).map(|(s, o)| (o, s)).collect();
        order.sort_unstable();
        let mut sections = Vec::new();
        for (i, &(start, slot)) in order.iter().enumerate() {
            let end = order.get(i + 1).map_or(bytes.len(), |n| n.0);
            let sec = bytes.get(start..end)?;
            let u16_at = |o: usize| sec.get(o..o + 2).map(|b| usize::from(u16::from_le_bytes([b[0], b[1]])));
            let first = u16_at(0)?;
            if first == 0 || first % 4 != 0 || first > sec.len() {
                return None;
            }
            let n = first / 4;
            let entries: Vec<(usize, usize)> = (0..n).map(|k| Some((u16_at(k * 4)?, u16_at(k * 4 + 2)?))).collect::<Option<_>>()?;
            // every string, in file order: each entry's text, then its second form when it has one
            let starts: Vec<usize> = entries.iter().flat_map(|&(a, b)| std::iter::once(a).chain((b != a).then_some(b))).collect();
            if starts.windows(2).any(|w| w[0] >= w[1]) {
                return None;
            }
            let string = |at: usize| -> Option<Vec<u8>> {
                let e = starts.iter().copied().find(|&s| s > at).unwrap_or(sec.len());
                match sec.get(at..e) {
                    Some([text @ .., 0]) if !text.contains(&0) => Some(text.to_vec()),
                    _ => None,
                }
            };
            let strings = entries
                .iter()
                .map(|&(a, b)| Some((string(a)?, if b == a { None } else { Some(string(b)?) })))
                .collect::<Option<_>>()?;
            sections.push((slot, strings));
        }
        Some(Self { sections })
    }

    fn write(&self) -> Option<Vec<u8>> {
        let mut out = vec![0u8; 64];
        for (slot, strings) in &self.sections {
            let start = out.len();
            out[slot * 4..slot * 4 + 4].copy_from_slice(&u32::try_from(start).ok()?.to_le_bytes());
            let mut at = strings.len() * 4;
            let mut head = Vec::with_capacity(at);
            let mut body = Vec::new();
            for (text, second) in strings {
                let a = u16::try_from(at).ok()?;
                body.extend(text);
                body.push(0);
                at += text.len() + 1;
                let b = match second {
                    None => a,
                    Some(s) => {
                        let b = u16::try_from(at).ok()?;
                        body.extend(s);
                        body.push(0);
                        at += s.len() + 1;
                        b
                    }
                };
                head.extend(a.to_le_bytes());
                head.extend(b.to_le_bytes());
            }
            out.extend(head);
            out.extend(body);
        }
        Some(out)
    }

    /// A line key: `slot.i` for an entry's text, `slot.i.2` for its second form.
    fn slot_of(&self, key: &str) -> Option<(usize, usize, bool)> {
        let mut parts = key.split('.');
        let slot = parts.next()?.parse().ok()?;
        let i = parts.next()?.parse().ok()?;
        let second = match parts.next() {
            None => false,
            Some("2") => true,
            Some(_) => return None,
        };
        parts.next().is_none().then_some((slot, i, second))
    }
}

/// A parsed document: its lines by key, settable, writable.
enum Doc {
    Messages(MessageTable),
    Macro(MacroDic),
    Kernel(&'static Schema, Table),
}

impl Doc {
    fn parse(kind: Kind, name: &str, bytes: &[u8]) -> Result<Self, String> {
        Ok(match kind {
            Kind::Scene | Kind::Battle | Kind::Menu => Self::Messages(MessageTable::parse(bytes).map_err(|e| e.to_string())?),
            Kind::Macro => Self::Macro(MacroDic::parse(bytes).ok_or("macro dictionary: layout not understood")?),
            Kind::Kernel => {
                let s = Schema::by_file(name).ok_or_else(|| format!("unknown kernel table {name}"))?;
                Self::Kernel(s, Table::parse(bytes).map_err(|e| e.to_string())?)
            }
        })
    }

    /// Every line: `(key, bytes)`; `None` for a message that falls back to the event's own table.
    fn lines(&self) -> Vec<(String, Option<&[u8]>)> {
        match self {
            Self::Messages(t) => t.messages.iter().enumerate().map(|(i, m)| (i.to_string(), m.text.as_deref())).collect(),
            Self::Macro(d) => d
                .sections
                .iter()
                .flat_map(|(slot, s)| {
                    s.iter().enumerate().flat_map(move |(i, (text, second))| {
                        std::iter::once((format!("{slot}.{i}"), Some(text.as_slice())))
                            .chain(second.as_ref().map(|b| (format!("{slot}.{i}.2"), Some(b.as_slice()))))
                    })
                })
                .collect(),
            Self::Kernel(s, t) => t
                .ids()
                .flat_map(|id| (0..s.strings.len()).map(move |f| (format!("{id}.{f}"), t.string(id, f))))
                .collect(),
        }
    }

    fn line(&self, key: &str) -> Option<Option<&[u8]>> {
        match self {
            Self::Messages(t) => t.messages.get(key.parse::<usize>().ok()?).map(|m| m.text.as_deref()),
            Self::Macro(d) => {
                let (slot, i, second) = d.slot_of(key)?;
                let (text, alt) = d.sections.iter().find(|(s, _)| *s == slot)?.1.get(i)?;
                if second { alt.as_deref().map(Some) } else { Some(Some(text.as_slice())) }
            }
            Self::Kernel(_, t) => {
                let (id, f) = key.split_once('.')?;
                Some(t.string(id.parse().ok()?, f.parse().ok()?))
            }
        }
    }

    fn set(&mut self, key: &str, bytes: Vec<u8>) -> Result<(), String> {
        let bad = || format!("no line {key}");
        match self {
            Self::Messages(t) => {
                let m = t.messages.get_mut(key.parse::<usize>().map_err(|_| bad())?).ok_or_else(bad)?;
                // an alternate with the same text (other flags) keeps following the text
                let old = m.text.replace(bytes);
                if let Some((alt, _)) = &mut m.alternate
                    && *alt == old
                {
                    alt.clone_from(&m.text);
                }
                if m.alternate.as_ref() == Some(&(m.text.clone(), m.flags)) {
                    m.alternate = None;
                }
            }
            Self::Macro(d) => {
                let (slot, i, second) = d.slot_of(key).ok_or_else(bad)?;
                if bytes.contains(&0) {
                    return Err("a macro text can't hold a 00 byte".into());
                }
                let (text, alt) = d
                    .sections
                    .iter_mut()
                    .find(|(s, _)| *s == slot)
                    .and_then(|(_, s)| s.get_mut(i))
                    .ok_or_else(bad)?;
                match (second, alt) {
                    (false, _) => *text = bytes,
                    (true, Some(alt)) => *alt = bytes,
                    (true, None) => return Err(bad()),
                }
            }
            Self::Kernel(_, t) => {
                let (id, f) = key.split_once('.').ok_or_else(bad)?;
                t.set_string(id.parse().map_err(|_| bad())?, f.parse().map_err(|_| bad())?, &bytes)
                    .map_err(|e| e.to_string())?;
            }
        }
        Ok(())
    }

    fn write(&self) -> Result<Vec<u8>, String> {
        match self {
            Self::Messages(t) => t.write().map_err(|e| e.to_string()),
            Self::Macro(d) => d.write().ok_or_else(|| "macro dictionary outgrew its 16-bit offsets".into()),
            Self::Kernel(_, t) => t.to_bytes().map_err(|e| e.to_string()),
        }
    }
}

/// Parses `bytes` and checks the writer gives them back: a document that would not survive an
/// unchanged save byte for byte is read-only.
fn parse_exact(kind: Kind, name: &str, bytes: &[u8]) -> Result<(Doc, bool), String> {
    let doc = Doc::parse(kind, name, bytes)?;
    let exact = doc.write().is_ok_and(|w| w == bytes);
    Ok((doc, exact))
}

/// Text without `{…}` control codes, one line, for previews and search.
fn plain(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let mut depth = 0;
    for c in text.chars() {
        match c {
            '{' => depth += 1,
            '}' if depth > 0 => depth -= 1,
            '\n' if depth == 0 => out.push(' '),
            _ if depth == 0 => out.push(c),
            _ => {}
        }
    }
    out
}

/// The installed languages (archive charset present), in `Language::ALL` order.
fn languages(game: &GameData) -> Vec<Language> {
    Language::ALL.into_iter().filter(|l| game.charset(*l).is_some()).collect()
}

/// Every document of a language: `(id, path)`.
fn ids(game: &GameData, lang: Language) -> Vec<DocId> {
    let prefix = format!("ffx_ps2/ffx/master/new_{}pc/", lang.code());
    let mut out = Vec::new();
    for e in game.archive.entries() {
        let Some(rest) = e.path.strip_prefix(&prefix) else { continue };
        let (kind, rest) = if let Some(r) = rest.strip_prefix("event/obj_ps3/") {
            (Kind::Scene, r)
        } else if let Some(r) = rest.strip_prefix("battle/btl/") {
            (Kind::Battle, r)
        } else {
            continue;
        };
        let mut parts = rest.rsplit('/');
        let (Some(file), Some(dir)) = (parts.next(), parts.next()) else { continue };
        if file.strip_suffix(".bin") != Some(dir) {
            continue;
        }
        if let Ok(id) = DocId::parse(&format!("{}:{dir}", if kind == Kind::Scene { "scene" } else { "battle" })) {
            out.push(id);
        }
    }
    out.sort_by(|a, b| (a.kind as u8, &a.name).cmp(&(b.kind as u8, &b.name)));
    for (kind, name) in [(Kind::Menu, "menumain"), (Kind::Macro, "macrodic")] {
        out.push(DocId { kind, name: name.into() });
    }
    out.extend(KERNEL_TEXT.iter().map(|n| DocId { kind: Kind::Kernel, name: (*n).into() }));
    out.retain(|d| game.has(&d.path(lang)));
    out
}

/// One language's document list with previews and its search index, from the archive, built once.
struct Catalogue {
    rows: Vec<Value>,
    /// `(document id, line key, plain lowercase text)` for search.
    index: Vec<(Arc<str>, String, String)>,
}

fn catalogue(ctx: &Ctx) -> Arc<Catalogue> {
    let all = ctx
        .game
        .extra::<Mutex<HashMap<&'static str, Arc<Catalogue>>>>("text_editor.catalogue", |_| Mutex::new(HashMap::new()));
    let code = editor_mod::language_code(ctx.language);
    let mut map = all.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    Arc::clone(map.entry(code).or_insert_with(|| Arc::new(build_catalogue(ctx))))
}

fn build_catalogue(ctx: &Ctx) -> Catalogue {
    let mut rows = Vec::new();
    let mut index = Vec::new();
    for d in ids(ctx.game, ctx.language) {
        let path = d.path(ctx.language);
        let Ok(bytes) = ctx.game.original(&path) else { continue };
        let Ok((doc, exact)) = parse_exact(d.kind, &d.name, &bytes) else { continue };
        let id: Arc<str> = d.id().into();
        let mut count = 0;
        let mut preview = String::new();
        for (key, b) in doc.lines() {
            let Some(b) = b else { continue };
            let text = plain(&ctx.charset.decode(b));
            if text.trim().is_empty() {
                continue;
            }
            count += 1;
            if preview.is_empty() {
                preview = text.split_whitespace().collect::<Vec<_>>().join(" ").chars().take(60).collect();
            }
            index.push((Arc::clone(&id), key, text.to_lowercase()));
        }
        if count == 0 {
            continue;
        }
        rows.push(json!({
            "id": &*id, "kind": d.kind.name(), "label": d.name, "path": path, "lines": count,
            "preview": preview, "applies": d.kind.applies(), "live": d.kind.live(), "read_only": !exact,
        }));
    }
    Catalogue { rows, index }
}

/// The text window's document list for the player's language: every scene, battle, the menu, the
/// macro dictionary and the kernel text, with a preview, line count, when an edit applies, and
/// whether the editor mod changed it.
///
/// # Errors
/// Fails when the game folder or the language's charset can't be read.
pub fn documents(game_dir: &Path, mods_dir: &Path, language: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let cat = catalogue(ctx);
        let rows: Vec<Value> = cat
            .rows
            .iter()
            .map(|r| {
                let mut r = r.clone();
                let modified = r["path"].as_str().is_some_and(|p| editor_mod::is_modified(mods_dir, p));
                r["modified"] = json!(modified);
                r
            })
            .collect();
        let langs: Vec<&str> = languages(ctx.game).into_iter().map(editor_mod::language_code).collect();
        Ok(json!({
            "mod_id": editor_mod::EDITOR_MOD_ID,
            "mod_files": editor_mod::mod_files(mods_dir).len(),
            "language": editor_mod::language_code(ctx.language),
            "languages": langs,
            "documents": rows,
        }))
    })
}

fn read_doc(ctx_game: &GameData, mods: Option<&Path>, d: &DocId, lang: Language) -> Result<(Doc, bool), String> {
    let path = d.path(lang);
    parse_exact(d.kind, &d.name, &ctx_game.read(mods, &path)?)
}

fn read_doc_only(ctx_game: &GameData, mods: Option<&Path>, d: &DocId, lang: Language) -> Result<Doc, String> {
    let path = d.path(lang);
    Doc::parse(d.kind, &d.name, &ctx_game.read(mods, &path)?)
}

fn document_in(ctx: &Ctx, mods_dir: &Path, d: &DocId) -> Result<Value, String> {
    let overlay = editor_mod::overlay(mods_dir);
    let path = d.path(ctx.language);
    let is_mod = overlay.is_some() && editor_mod::is_modified(mods_dir, &path);
    let (orig, exact) = read_doc(ctx.game, None, d, ctx.language)?;
    let cur_owned = if is_mod { Some(read_doc_only(ctx.game, overlay, d, ctx.language)?) } else { None };
    let cur = cur_owned.as_ref().unwrap_or(&orig);
    let mut others: Vec<(Language, Arc<ffx_text::Charset>, Doc)> = Vec::new();
    for l in languages(ctx.game) {
        if l == ctx.language {
            continue;
        }
        let (Some(cs), Ok(doc)) = (ctx.game.charset(l), read_doc_only(ctx.game, overlay, d, l)) else { continue };
        others.push((l, cs, doc));
    }
    let lines: Vec<Value> = cur
        .lines()
        .into_iter()
        .map(|(key, b)| {
            let text = b.map(|b| ctx.charset.decode(b));
            let original = if is_mod {
                orig.line(&key).flatten().map(|b| ctx.charset.decode(b))
            } else {
                text.clone()
            };
            let mut texts = serde_json::Map::new();
            for (l, cs, doc) in &others {
                if let Some(Some(b)) = doc.line(&key) {
                    texts.insert(editor_mod::language_code(*l).into(), json!(cs.decode(b)));
                }
            }
            // a line whose readable form does not encode back to its bytes changes when edited
            let lossy = match (b, &text) {
                (Some(raw), Some(decoded)) => ctx.charset.encode(decoded).ok().as_deref() != Some(raw),
                _ => false,
            };
            json!({
                "key": key, "text": text, "original": original, "modified": text != original,
                "others": texts, "fallback": b.is_none(), "lossy": lossy,
            })
        })
        .collect();
    let langs: Vec<&str> = std::iter::once(ctx.language).chain(others.iter().map(|o| o.0)).map(editor_mod::language_code).collect();
    Ok(json!({
        "id": d.id(), "kind": d.kind.name(), "label": d.name, "path": path,
        "language": editor_mod::language_code(ctx.language), "languages": langs,
        "applies": d.kind.applies(), "live": d.kind.live(), "read_only": !exact,
        "modified": is_mod, "lines": lines,
    }))
}

/// One document: each line in the player's language (editable) with the archive's text beside an
/// edited one, and the other installed languages' text of the same line (read-only).
///
/// # Errors
/// Fails for an unknown document or one the language lacks.
pub fn document(game_dir: &Path, mods_dir: &Path, language: &str, id: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| document_in(ctx, mods_dir, &DocId::parse(id)?))
}

/// Lines of the player's language whose text (without control codes) holds `query`, across every
/// document, at most `limit`; edited documents are searched as edited.
///
/// # Errors
/// Fails when the game folder or the language's charset can't be read.
pub fn search(game_dir: &Path, mods_dir: &Path, language: &str, query: &str, limit: usize) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let q = query.trim().to_lowercase();
        if q.is_empty() {
            return Ok(json!({"query": query, "hits": [], "more": false}));
        }
        let cat = catalogue(ctx);
        // documents the editor mod holds are searched in their edited form
        let mut edited: HashMap<String, Vec<(String, String)>> = HashMap::new();
        let files = editor_mod::mod_files(mods_dir);
        for r in &cat.rows {
            let (Some(id), Some(path)) = (r["id"].as_str(), r["path"].as_str()) else { continue };
            if !files.iter().any(|f| f == path) {
                continue;
            }
            let Ok(d) = DocId::parse(id) else { continue };
            if let Ok((doc, _)) = read_doc(ctx.game, Some(mods_dir), &d, ctx.language) {
                let lines = doc
                    .lines()
                    .into_iter()
                    .filter_map(|(k, b)| Some((k, plain(&ctx.charset.decode(b?)).to_lowercase())))
                    .collect();
                edited.insert(id.to_owned(), lines);
            }
        }
        let mut hits = Vec::new();
        let mut more = false;
        let mut push = |doc: &str, key: &str| {
            if hits.len() >= limit {
                more = true;
                return;
            }
            hits.push((doc.to_owned(), key.to_owned()));
        };
        for (doc, key, text) in &cat.index {
            if !edited.contains_key(&**doc) && text.contains(&q) {
                push(doc, key);
            }
        }
        for (doc, lines) in &edited {
            for (key, text) in lines {
                if text.contains(&q) {
                    push(doc, key);
                }
            }
        }
        let hits: Vec<Value> = hits
            .into_iter()
            .map(|(doc, key)| {
                let text = DocId::parse(&doc)
                    .ok()
                    .and_then(|d| read_doc(ctx.game, editor_mod::overlay(mods_dir), &d, ctx.language).ok())
                    .and_then(|(d, _)| d.line(&key).flatten().map(|b| plain(&ctx.charset.decode(b))))
                    .unwrap_or_default();
                json!({"document": doc, "key": key, "text": text})
            })
            .collect();
        Ok(json!({"query": query, "hits": hits, "more": more}))
    })
}

/// Applies `changes` (`[{key, text}]`, the player's language) to a document and saves it into the
/// editor mod (or drops the mod's copy when it matches the archive again). A line whose text is
/// unchanged keeps its bytes.
fn apply(ctx: &Ctx, mods_dir: &Path, d: &DocId, changes: &[(String, Option<Vec<u8>>)]) -> Result<editor_mod::Saved, String> {
    let (mut doc, _) = read_doc(ctx.game, editor_mod::overlay(mods_dir), d, ctx.language)?;
    let (_, exact) = read_doc(ctx.game, None, d, ctx.language)?;
    if !exact {
        return Err(format!("{} can't be saved byte-exact, so it is read-only", d.id()));
    }
    for (key, bytes) in changes {
        let Some(bytes) = bytes else { continue };
        if doc.line(key).flatten() == Some(bytes.as_slice()) {
            continue;
        }
        doc.set(key, bytes.clone())?;
    }
    editor_mod::save_file(ctx.game, mods_dir, &d.path(ctx.language), &doc.write()?)
}

/// Saves edited lines (`[{key, text}]`) of a document in the player's language; answers the
/// document as saved.
///
/// # Errors
/// Fails for an unknown document or line, text the charset can't encode, a read-only document,
/// or a failed write.
pub fn save(game_dir: &Path, mods_dir: &Path, language: &str, id: &str, changes: &Value) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let d = DocId::parse(id)?;
        let (cur, _) = read_doc(ctx.game, editor_mod::overlay(mods_dir), &d, ctx.language)?;
        let mut list = Vec::new();
        for c in changes.as_array().ok_or("changes must be a list of {key, text}")? {
            let key = c["key"].as_str().ok_or("each change needs a key")?;
            let text = c["text"].as_str().ok_or("each change needs a text")?;
            let now = cur.line(key).ok_or_else(|| format!("{id} has no line {key}"))?;
            // the same readable text keeps the line's bytes (byte-exact when unchanged)
            if now.is_some_and(|b| ctx.charset.decode(b) == text) {
                continue;
            }
            let bytes = editor_mod::encode_text(&ctx.charset, text).map_err(|e| format!("line {key}: {e}"))?;
            list.push((key.to_owned(), Some(bytes)));
        }
        let saved = apply(ctx, mods_dir, &d, &list)?;
        Ok(json!({
            "saved": d.path(ctx.language), "written": saved.written(), "applies": d.kind.applies(),
            "document": document_in(ctx, mods_dir, &d)?,
        }))
    })
}

/// Reverts one line (`key`) of a document to the archive's text, or the whole document when `key`
/// is empty.
///
/// # Errors
/// Fails for an unknown document or line, or a failed write.
pub fn revert(game_dir: &Path, mods_dir: &Path, language: &str, id: &str, key: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let d = DocId::parse(id)?;
        if key.is_empty() {
            editor_mod::revert_file(ctx.game, mods_dir, &d.path(ctx.language))?;
        } else {
            let (orig, _) = read_doc(ctx.game, None, &d, ctx.language)?;
            let bytes = orig.line(key).ok_or_else(|| format!("{id} has no line {key}"))?.map(<[u8]>::to_vec);
            apply(ctx, mods_dir, &d, &[(key.to_owned(), bytes)])?;
        }
        Ok(json!({"reverted": id, "key": key, "document": document_in(ctx, mods_dir, &d)?}))
    })
}

/// One line's text as the game sees it with the editor mod (for the Lua API), or `None` when the
/// document has no such line.
///
/// # Errors
/// Fails for an unknown document or language.
pub fn line(game: &GameData, mods_dir: Option<&Path>, language: &str, id: &str, key: &str) -> Result<Option<String>, String> {
    let lang = editor_mod::language(language);
    let cs = game.charset(lang).ok_or_else(|| format!("no charset for {}", editor_mod::language_code(lang)))?;
    let d = DocId::parse(id)?;
    let (doc, _) = read_doc(game, mods_dir.and_then(editor_mod::overlay), &d, lang)?;
    Ok(doc.line(key).flatten().map(|b| cs.decode(b)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn document_ids_refuse_paths_and_unknown_kinds() {
        assert!(DocId::parse("scene:bsil0000").is_ok());
        assert!(DocId::parse("battle:bika00_10").is_ok());
        assert!(DocId::parse("kernel:btl_txt").is_ok());
        assert!(DocId::parse("kernel:item").is_err());
        assert!(DocId::parse("scene:../x").is_err());
        assert!(DocId::parse("scene:A").is_err());
        assert!(DocId::parse("menu:other").is_err());
        assert!(DocId::parse("bsil0000").is_err());
        assert_eq!(DocId::parse("battle:x_1").unwrap().path(Language::French), "ffx_ps2/ffx/master/new_frpc/battle/btl/x_1/x_1.bin");
    }

    #[test]
    fn macro_dictionary_round_trips_and_edits() {
        // two sections (slots 6 and 11), strings "AB", "C" and "DE"
        let mut b = vec![0u8; 64];
        b[24..28].copy_from_slice(&64u32.to_le_bytes());
        let s6 = [8u16, 8, 11, 11];
        let mut sec6: Vec<u8> = s6.iter().flat_map(|v| v.to_le_bytes()).collect();
        sec6.extend(b"AB\0C\0");
        let at = u32::try_from(64 + sec6.len()).unwrap();
        b[44..48].copy_from_slice(&at.to_le_bytes());
        b.extend(&sec6);
        b.extend([4, 0, 4, 0]);
        b.extend(b"DE\0");
        let mut d = MacroDic::parse(&b).unwrap();
        assert_eq!(d.write().unwrap(), b);
        let mut doc = Doc::Macro(d.clone());
        assert_eq!(doc.line("6.1"), Some(Some(&b"C"[..])));
        doc.set("6.1", b"XYZ".to_vec()).unwrap();
        let w = doc.write().unwrap();
        d = MacroDic::parse(&w).unwrap();
        assert_eq!(d.sections[0].1[1].0, b"XYZ");
        assert_eq!(d.sections[1].1[0].0, b"DE");
        assert!(doc.set("6.1", b"a\0b".to_vec()).is_err());
        assert!(MacroDic::parse(&b[..70]).is_none());
    }

    #[test]
    fn macro_entries_with_a_second_form_round_trip_and_edit_both() {
        // one section (slot 11): entry 0 "AB" with second form "ABS", entry 1 "C" alone
        let mut b = vec![0u8; 64];
        b[44..48].copy_from_slice(&64u32.to_le_bytes());
        for v in [8u16, 11, 15, 15] {
            b.extend(v.to_le_bytes());
        }
        b.extend(b"AB\0ABS\0C\0");
        let d = MacroDic::parse(&b).unwrap();
        assert_eq!(d.write().unwrap(), b);
        let mut doc = Doc::Macro(d);
        let keys: Vec<String> = doc.lines().into_iter().map(|(k, _)| k).collect();
        assert_eq!(keys, ["11.0", "11.0.2", "11.1"]);
        assert_eq!(doc.line("11.0.2"), Some(Some(&b"ABS"[..])));
        assert!(doc.set("11.1.2", b"X".to_vec()).is_err());
        doc.set("11.0.2", b"ABSES".to_vec()).unwrap();
        let back = MacroDic::parse(&doc.write().unwrap()).unwrap();
        assert_eq!(back.sections[0].1[0], (b"AB".to_vec(), Some(b"ABSES".to_vec())));
        assert_eq!(back.sections[0].1[1], (b"C".to_vec(), None));
    }

    #[test]
    fn plain_drops_codes_and_newlines() {
        assert_eq!(plain("{0a:41}Hi\nthere{01}"), "Hi there");
    }

    /// Every document of every installed language writes back byte-exact unchanged; one English
    /// scene line saves, shows beside its original and the other languages, and reverts; a no-op
    /// save leaves no file. Needs the game.
    #[test]
    fn every_document_round_trips_and_a_line_edit_saves_and_reverts() {
        let Some(game_dir) = crate::test_support::game_dir("text_editor::every_document_round_trips_and_a_line_edit_saves_and_reverts") else {
            return;
        };
        let game = editor_mod::game(&game_dir).unwrap();
        let mut docs = 0;
        let mut read_only = Vec::new();
        for lang in languages(&game) {
            for d in ids(&game, lang) {
                let path = d.path(lang);
                let bytes = game.original(&path).unwrap();
                match parse_exact(d.kind, &d.name, &bytes) {
                    Ok((_, true)) => docs += 1,
                    Ok((_, false)) => read_only.push(path),
                    Err(e) => panic!("{path}: {e}"),
                }
            }
        }
        assert!(read_only.is_empty(), "documents that don't round-trip: {read_only:?}");
        assert!(docs > 8 * 400, "only {docs} documents");

        let root = std::env::temp_dir().join(format!("ffxu-text-editor-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods = root.join("mods");
        let list = documents(&game_dir, &mods, "en").unwrap();
        assert!(list["documents"].as_array().unwrap().iter().any(|d| d["id"] == "scene:bsil0000"));
        assert!(list["languages"].as_array().unwrap().len() >= 2);
        let doc = document(&game_dir, &mods, "en", "scene:bsil0000").unwrap();
        let line = doc["lines"].as_array().unwrap().iter().find(|l| l["text"].as_str().is_some_and(|t| t.len() > 8)).unwrap().clone();
        let key = line["key"].as_str().unwrap();
        assert!(line["others"].as_object().unwrap().contains_key("jp"));
        // unchanged text: no file
        let same = save(&game_dir, &mods, "en", "scene:bsil0000", &json!([{"key": key, "text": line["text"]}])).unwrap();
        assert_eq!(same["written"], false);
        assert!(editor_mod::mod_files(&mods).is_empty());
        let edited = format!("{} (FFXU)", line["text"].as_str().unwrap());
        let saved = save(&game_dir, &mods, "en", "scene:bsil0000", &json!([{"key": key, "text": edited}])).unwrap();
        assert_eq!(saved["written"], true);
        let l2 = saved["document"]["lines"].as_array().unwrap().iter().find(|l| l["key"] == key).unwrap();
        assert_eq!(l2["text"], edited.as_str());
        assert_eq!(l2["original"], line["text"]);
        assert_eq!(l2["modified"], true);
        assert_eq!(line_text(&game, &mods, key), Some(edited.clone()));
        // only that line's bytes changed
        let orig = MessageTable::parse(&game.original(&Language::English.event_messages_path("bsil0000")).unwrap()).unwrap();
        let now = MessageTable::parse(&game.read(Some(&mods), &Language::English.event_messages_path("bsil0000")).unwrap()).unwrap();
        let k: usize = key.parse().unwrap();
        for (i, (a, b)) in orig.messages.iter().zip(&now.messages).enumerate() {
            assert_eq!(a == b, i != k, "message {i}");
        }
        let hits = search(&game_dir, &mods, "en", "(FFXU)", 10).unwrap();
        assert_eq!(hits["hits"][0]["document"], "scene:bsil0000");
        revert(&game_dir, &mods, "en", "scene:bsil0000", key).unwrap();
        assert!(editor_mod::mod_files(&mods).is_empty(), "a line revert to the archive's text left a file");

        // Malformed control-code tags (unknown, unclosed brace, lone brace, NUL) are refused and write nothing
        for bad in ["{nope}", "{01", "{0a:41", "hi }", "{01{02}}", "{raw:00}"] {
            let err = save(&game_dir, &mods, "en", "scene:bsil0000", &json!([{"key": key, "text": bad}])).unwrap_err();
            assert!(!err.is_empty(), "expected error message for {bad:?}");
            assert!(editor_mod::mod_files(&mods).is_empty(), "refused tag {bad:?} must not write a file");
        }
        let _ = std::fs::remove_dir_all(&root);
    }

    fn line_text(game: &GameData, mods: &Path, key: &str) -> Option<String> {
        line(game, Some(mods), "en", "scene:bsil0000", key).unwrap()
    }
}
