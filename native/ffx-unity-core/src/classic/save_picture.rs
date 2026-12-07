//! Read only the named JPEG bitmaps in the installed save art container.
//! The SWF is never executed, and neither it nor its images are shipped.
use std::collections::HashMap;
use std::io::Read;

use ffx_system::save::bridge::{PLAYER_POSITION, fix_mappic};

pub(super) fn number(place: u32, position: [f32; 3]) -> u32 {
    struct Point([u8; 12]);
    impl ffx_bridge::Mem for Point {
        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            let offset = (addr - PLAYER_POSITION) as usize;
            out.copy_from_slice(&self.0[offset..offset + out.len()]);
        }
        fn write_bytes(&mut self, _: u32, _: &[u8]) {
            unreachable!()
        }
    }
    let mut point = Point([0; 12]);
    for (dst, n) in point.0.as_chunks_mut::<4>().0.iter_mut().zip(position) {
        *dst = n.to_le_bytes();
    }
    fix_mappic(&point, place)
}

pub(super) struct Pictures(HashMap<String, Vec<u8>>);

fn word(b: &[u8], at: usize) -> Option<u16> {
    Some(u16::from_le_bytes(b.get(at..at + 2)?.try_into().ok()?))
}

fn dword(b: &[u8], at: usize) -> Option<u32> {
    Some(u32::from_le_bytes(b.get(at..at + 4)?.try_into().ok()?))
}

fn tag<'a>(b: &'a [u8], cursor: &mut usize) -> Option<(u16, &'a [u8])> {
    let h = word(b, *cursor)?;
    *cursor += 2;
    let mut len = usize::from(h & 63);
    if len == 63 {
        len = dword(b, *cursor)? as usize;
        *cursor += 4;
    }
    let end = cursor.checked_add(len)?;
    let payload = b.get(*cursor..end)?;
    *cursor = end;
    Some((h >> 6, payload))
}

fn rect_len(b: &[u8]) -> Option<usize> {
    Some((5 + 4 * usize::from(*b.first()? >> 3)).div_ceil(8))
}

impl Pictures {
    pub(super) fn parse(swf: &[u8]) -> Option<Self> {
        const LIMIT: u32 = 16 * 1024 * 1024;
        let size = dword(swf, 4)?.checked_sub(8)?;
        if size > LIMIT || !swf.starts_with(b"CWS") {
            return None;
        }
        let mut data = Vec::new();
        flate2::read::ZlibDecoder::new(swf.get(8..)?)
            .take(u64::from(size) + 1)
            .read_to_end(&mut data)
            .ok()?;
        if data.len() != size as usize {
            return None;
        }
        let mut cursor = rect_len(&data)? + 4;
        let mut definitions = HashMap::new();
        let mut names = None;
        while let Some((kind, bytes)) = tag(&data, &mut cursor) {
            match kind {
                2 | 6 | 21 | 35 | 39 => {
                    definitions.insert(word(bytes, 0)?, (kind, bytes));
                }
                76 => names = Some(bytes),
                0 => break,
                _ => {}
            }
        }
        let mut map = HashMap::new();
        let names = names?;
        let mut at = 2;
        for _ in 0..word(names, 0)? {
            let sprite = word(names, at)?;
            at += 2;
            let len = names.get(at..)?.iter().position(|&b| b == 0)?;
            let name = &names[at..at + len];
            at += len + 1;
            let Some(rest) = name.strip_prefix(b"m") else {
                continue;
            };
            let digits = rest.strip_suffix(b"_1").unwrap_or(rest);
            if digits.is_empty() || !digits.iter().all(u8::is_ascii_digit) {
                continue;
            }
            let Some(&(39, definition)) = definitions.get(&sprite) else {
                continue;
            };
            let Some((26, place)) = tag(definition, &mut 4) else {
                continue;
            };
            if !place.first().is_some_and(|f| f & 2 != 0) {
                continue;
            }
            let Some(&(2, shape)) = word(place, 3).and_then(|id| definitions.get(&id)) else {
                continue;
            };
            let fill = 2 + rect_len(shape.get(2..)?)?;
            if !matches!(shape.get(fill..fill + 2), Some([1, 0x40..=0x43])) {
                continue;
            }
            let Some(&(kind, bitmap)) = word(shape, fill + 2).and_then(|id| definitions.get(&id))
            else {
                continue;
            };
            let jpeg = match kind {
                6 | 21 => bitmap.get(2..),
                35 => dword(bitmap, 2).and_then(|len| bitmap.get(6..6 + len as usize)),
                _ => None,
            };
            if let Some(jpeg) =
                jpeg.filter(|b| b.starts_with(&[0xff, 0xd8, 0xff]) && b.ends_with(&[0xff, 0xd9]))
            {
                map.insert(String::from_utf8_lossy(name).into_owned(), jpeg.to_vec());
            }
        }
        Some(Self(map))
    }

    pub(super) fn get(&self, number: u32) -> Option<&[u8]> {
        let name = if number > 1000 {
            format!("m{}_1", number - 1000)
        } else {
            format!("m{number}")
        };
        self.0.get(&name).map(Vec::as_slice)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn install_save_picture_is_a_standalone_jpeg() {
        let Ok(dir) = std::env::var("FFX_GAME_DIR") else {
            crate::test_support::skipped("classic::save_picture::install_save_picture_is_a_standalone_jpeg");
            return;
        };
        let importer = ffx_import::Importer::open(std::path::Path::new(&dir)).unwrap();
        let bytes = importer
            .read("ffx_data/gamedata/ps3data/flash/saveload_jp.swf")
            .unwrap();
        let pictures = Pictures::parse(&bytes).unwrap();
        let image = pictures.get(83).unwrap();
        assert!(image.starts_with(&[0xff, 0xd8, 0xff]));
        assert!(image.ends_with(&[0xff, 0xd9]));
        assert!(pictures.get(9999).is_none());
        assert_eq!(number(84, [0.0; 3]), 83);
    }
}
