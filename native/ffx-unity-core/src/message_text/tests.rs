use std::collections::BTreeMap;

// Count allocations on this test's thread only; unrelated tests run concurrently. The crate's unit tests
// may have only this one #[global_allocator].
struct CountingAllocator;
thread_local! {
    static ALLOCATIONS: std::cell::Cell<Option<usize>> = const { std::cell::Cell::new(None) };
}

fn count_allocation() {
    let _ = ALLOCATIONS.try_with(|count| {
        if let Some(n) = count.get() {
            count.set(Some(n + 1));
        }
    });
}

unsafe impl std::alloc::GlobalAlloc for CountingAllocator {
    unsafe fn alloc(&self, layout: std::alloc::Layout) -> *mut u8 {
        count_allocation();
        unsafe { std::alloc::System.alloc(layout) }
    }

    unsafe fn alloc_zeroed(&self, layout: std::alloc::Layout) -> *mut u8 {
        count_allocation();
        unsafe { std::alloc::System.alloc_zeroed(layout) }
    }

    unsafe fn dealloc(&self, ptr: *mut u8, layout: std::alloc::Layout) {
        unsafe { std::alloc::System.dealloc(ptr, layout) }
    }

    unsafe fn realloc(&self, ptr: *mut u8, layout: std::alloc::Layout, size: usize) -> *mut u8 {
        count_allocation();
        unsafe { std::alloc::System.realloc(ptr, layout, size) }
    }
}

#[global_allocator]
static ALLOCATOR: CountingAllocator = CountingAllocator;

#[test]
fn panicking_reader_does_not_unwind_or_replace_original_snapshot() {
    use std::sync::Arc;
    let original = Arc::new(ffx_state::Snapshot {
        messages: vec![ffx_state::Message {
            text: b"base".to_vec(),
            ..Default::default()
        }],
        ..Default::default()
    });
    let reader = |_, _: &mut [u8]| panic!("test read failure");
    let mut cache = super::TextCache::default();
    let result = super::capture(&reader, &original, &mut cache);
    let no_read =
        |_, _: &mut [u8]| unreachable!("the cache must disable expansion after the first panic");
    let reads = std::cell::Cell::new(0);
    let reader_after_panic = |at, out: &mut [u8]| {
        reads.set(reads.get() + 1);
        no_read(at, out)
    };
    super::capture(&reader_after_panic, &original, &mut cache);
    assert_eq!(reads.get(), 0);
    assert!(result.battle_help.is_none());
    assert!(result.windows.iter().all(Option::is_none));
    assert_eq!(original.messages[0].text, b"base");
}

#[test]
fn unmapped_replacement_is_not_a_valid_empty_string() {
    let reader = |at: u32, out: &mut [u8]| {
        let data: &[u8] = match (at, out.len()) {
            (0x7000, 1) => &[0x12],
            (0x7001, 1) => &[0x30],
            (0x7002, 1) | (0x7101, 1) => &[0],
            (super::MSG_VARS, 4) => &0x7100u32.to_le_bytes(),
            (0x7104, 4) => &0x7200u32.to_le_bytes(),
            _ => return false,
        };
        out.copy_from_slice(data);
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 32), &[0x12, 0x30]);
}

#[test]
fn dictionary_wrapped_argument_uses_the_full_byte_range() {
    let reader = |at: u32, out: &mut [u8]| {
        out.fill(0);
        match (at, out.len()) {
            (0x7000, 1) => out[0] = 0x19,
            (0x7001, 1) => out[0] = 0x2f,
            (0x0186_76f0, 4) => out.copy_from_slice(&0x7100u32.to_le_bytes()),
            (0x7120, 2) => out.copy_from_slice(&2i16.to_le_bytes()),
            (0x0186_9eb0, 4) => out.copy_from_slice(&0x7200u32.to_le_bytes()),
            (0x7218, 4) => out.copy_from_slice(&0x7300u32.to_le_bytes()),
            (0x7700, 2) => out.copy_from_slice(&0x410u16.to_le_bytes()),
            (0x7710, 1) => out[0] = b'Z',
            _ => (),
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 32), b"Z");
}

#[test]
fn host_writes_to_dispatcher_scratch_do_not_invalidate_cached_text() {
    use std::{cell::Cell, sync::Arc};
    let scratch = Cell::new(b'3');
    let reader = |at: u32, out: &mut [u8]| {
        for (i, byte) in out.iter_mut().enumerate() {
            *byte = match at + i as u32 {
                0x7000 => 0x12,
                0x7001 => 0x30,
                0x0186_9ab1 => 0x71,
                0x7101 => 1,
                0x7104 => 5,
                0x0186_9ee4 => scratch.get(),
                _ => 0,
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let first = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    scratch.set(b'9');
    let next = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert_eq!(&*next, b"5");
    assert!(Arc::ptr_eq(&first, &next));
}

#[test]
fn live_window_expands_nested_dictionary_and_uses_the_renamed_save_member() {
    let mut bytes = BTreeMap::new();
    let mut put = |addr, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    let win = 0x0132_6d70;
    put(win + 0x14, &[2, 0]);
    put(win + 8, &0x7000u32.to_le_bytes());
    put(0x7000, &[0x19, 0x31, 0x3a, 0x12, 0x30, 0]);
    put(0x0186_76f0, &0x7100u32.to_le_bytes());
    put(0x7120, &1i16.to_le_bytes());
    put(0x0186_9eb0, &0x7200u32.to_le_bytes());
    put(0x7218, &0x7300u32.to_le_bytes());
    put(0x7306, &32u16.to_le_bytes());
    put(0x7320, &[0x13, 0x30, 0]);
    put(0x0113_2ddc, b"abcdef\0");
    put(0x0186_9ab0, &0x7400u32.to_le_bytes());
    put(0x7400, &[0x2c, 0x2c, 0, 0, 42, 0, 0, 0]);
    let reader = |addr, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(addr + i as u32)).unwrap_or(&0);
        }
        true
    };
    let original = std::sync::Arc::new(ffx_state::read(&reader, 0, 0.0));
    let mut cache = super::TextCache::default();
    let captured = super::capture(&reader, &original, &mut cache);
    ALLOCATIONS.with(|count| count.set(Some(0)));
    let next = super::capture(&reader, &original, &mut cache);
    let allocations = ALLOCATIONS.with(|count| count.replace(None));
    assert_eq!(allocations, Some(0), "warm dictionary capture allocated");
    let text = captured.windows[0].as_ref().unwrap();
    assert_eq!(&**text, b"abcdef\x3a42");
    assert!(std::sync::Arc::ptr_eq(
        text,
        next.windows[0].as_ref().unwrap()
    ));
    assert_ne!(original.messages[0].text, **text);
}

#[test]
fn besaid_dialogue_and_kernel_names_expand_from_the_installed_archive() {
    use ffx_text::{Language::English, messages::MessageTable};
    use std::path::Path;
    let Some(game) = std::env::var_os("FFX_GAME_DIR") else {
        return;
    };
    let archive = ffx_import::Importer::open(Path::new(&game)).unwrap();
    let messages = MessageTable::parse(
        &archive
            .read(&English.event_messages_path("bsil0000"))
            .unwrap(),
    )
    .unwrap();
    let line = messages.messages[22].text.as_deref().unwrap();
    assert!(line.windows(2).any(|w| w == [0x19, 0x72]));
    let dic = archive
        .read("ffx_ps2/ffx/master/new_uspc/menu/macrodic.dcp")
        .unwrap();
    let item = archive
        .read(&format!("{}item.bin", English.kernel_dir()))
        .unwrap();
    let important = archive
        .read(&format!("{}important.bin", English.kernel_dir()))
        .unwrap();
    let charset = archive.charset("us").unwrap();
    let mut bytes = BTreeMap::new();
    let mut put = |addr, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    let win = 0x0132_6d70;
    put(win + 0x14, &[2, 0]);
    put(win + 8, &0x7000u32.to_le_bytes());
    put(0x7000, &[line, &[3, 0x16, 0x30, 3, 0x23, 0x30, 0]].concat());
    put(0x0113_2ddc + 4 * 0x14, &charset.encode("TestName").unwrap());
    put(0x0186_76f0, &0x7100u32.to_le_bytes());
    let base = 0x2000_0000u32;
    put(0x0186_9eb0, &base.to_le_bytes());
    put(base, &dic);
    for i in (0..64).step_by(4) {
        let rel = u32::from_le_bytes(dic[i..i + 4].try_into().unwrap());
        if rel != 0 {
            put(base + i as u32, &(base + rel).to_le_bytes());
        }
    }
    put(0x0112_a940, &0x2100_0000u32.to_le_bytes());
    put(0x2100_0000, &item);
    put(0x0113_34c0, &0x2200_0000u32.to_le_bytes());
    put(0x2200_0000, &important);
    let reader = |addr, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(addr + i as u32)).unwrap_or(&0);
        }
        true
    };
    let s = ffx_state::read(&reader, 0, 0.0);
    let frame = super::capture(&reader, &s, &mut super::TextCache::default());
    let text = charset.decode(frame.windows[0].as_deref().unwrap());
    assert!(text.contains("TestName, coach"), "{text}");
    assert!(text.contains("Besaid Aurochs"), "{text}");
    assert!(text.contains("\nPotion\n"), "{text}");
    let key = ffx_kernel::Table::parse(&important).unwrap();
    let key = charset.decode(key.string(0, 0).unwrap());
    assert!(!key.is_empty() && text.ends_with(&key), "{text}");
}

#[test]
fn cached_line_is_reused_but_reexpanded_after_live_variable_changes() {
    use std::cell::Cell;
    use std::sync::Arc;
    let digit = Cell::new(5u8);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, byte) in out.iter_mut().enumerate() {
            *byte = match at + i as u32 {
                0x7000 => 0x12,
                0x7001 => 0x30,
                0x0186_9ab1 => 0x71,
                0x7101 => 1,
                0x7104 => digit.get(),
                _ => 0,
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let first = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert_eq!(&*first, b"5");
    let next = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert!(Arc::ptr_eq(&first, &next));
    digit.set(9);
    let next = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert_eq!(&*next, b"9");
}

/// The Western charset table's first 0x66 characters as the game ships them: the straight double quote's slot
/// (0x0c) holds U+201D and the apostrophe's (0x11) U+2019; 0x64 and 0x65 are the explicit curly double quotes.
fn western_table() -> Vec<char> {
    let mut table: Vec<char> =
        "0123456789 !\u{201d}#$%&\u{2019}()*+,-./:;<=>?ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_\u{2018}\
                                abcdefghijklmnopqrstuvwxyz{|}~"
            .chars()
            .collect();
    table.resize(0x64, ' ');
    table.extend(['\u{201c}', '\u{201d}']);
    table
}

/// Game code bytes for `text` in [`western_table`]: one byte per character (index + 0x30), `"` for slot 0x0c,
/// `'` for slot 0x11 and `\n` for code 3.
fn western_bytes(text: &str) -> Vec<u8> {
    let table = western_table();
    text.chars()
        .map(|c| match c {
            '\n' => 3,
            '"' => 0x30 + 0x0c,
            '\'' => 0x30 + 0x11,
            c => 0x30 + table.iter().position(|&t| t == c).unwrap() as u8,
        })
        .collect()
}

fn western(bytes: &[u8]) -> String {
    super::display(bytes, ffx_text::Language::English, &western_table())
}

#[test]
fn straight_double_quotes_open_and_close_by_context() {
    // Auron, Zanarkand (`znkd0801` message 1), and Tidus's answer (message 2).
    assert_eq!(
        western(&western_bytes("We called it \"Sin.\"")),
        "We called it \u{201c}Sin.\u{201d}"
    );
    assert_eq!(western(&western_bytes("\"Sin\"?")), "\u{201c}Sin\u{201d}?");
    // After a line break, an opening bracket and a pen code that draws nothing; a name variable is text.
    let mut bytes = western_bytes("A:\n\"x\" (\"y\") ");
    bytes.extend([0x0a, 0x41, 0x30 + 0x0c, 0x13, 0x30, 0x30 + 0x0c]);
    assert_eq!(
        western(&bytes),
        "A:\n\u{201c}x\u{201d} (\u{201c}y\u{201d}) {0a:41}\u{201c}{13:30}\u{201d}"
    );
    // The table's own curly slots are left as they are.
    assert_eq!(
        western(&[0x30 + 0x65, 0x30 + 0x0a, 0x30 + 0x64]),
        "\u{201d} \u{201c}"
    );
}

#[test]
fn apostrophes_stay_closing_single_quotes() {
    // Word-initial single quotes in the game's English text are elisions ('em, 'cause, 'Tis), not openers.
    assert_eq!(
        western(&western_bytes("don't run 'em\n'Tis")),
        "don\u{2019}t run \u{2019}em\n\u{2019}Tis"
    );
}

#[test]
fn zanarkand_quote_opens_from_the_installed_archive() {
    use ffx_text::{Language::English, messages::MessageTable};
    use std::path::Path;
    let Some(game) = std::env::var_os("FFX_GAME_DIR") else {
        eprintln!("skipping archive test: FFX_GAME_DIR is unset");
        return;
    };
    let archive = ffx_import::Importer::open(Path::new(&game)).unwrap();
    let messages = MessageTable::parse(
        &archive
            .read(&English.event_messages_path("znkd0801"))
            .unwrap(),
    )
    .unwrap();
    let table: Vec<char> = std::str::from_utf8(&archive.read(&English.charset_path()).unwrap())
        .unwrap()
        .chars()
        .collect();
    let line = |i: usize| {
        super::display(
            messages.messages[i].text.as_deref().unwrap(),
            English,
            &table,
        )
    };
    let auron = line(1);
    assert!(
        auron.ends_with("We called it \u{201c}{19:70}.\u{201d}"),
        "{auron}"
    );
    let tidus = line(2);
    assert!(tidus.ends_with("\u{201c}{19:70}\u{201d}?"), "{tidus}");
}

#[test]
fn a_panicking_line_is_skipped_until_it_changes_and_the_others_still_expand() {
    use std::cell::Cell;
    let bad_reads = Cell::new(0);
    let expanding = Cell::new(false);
    let reader = |at: u32, out: &mut [u8]| {
        if (0x7000..0x7100).contains(&at) {
            bad_reads.set(bad_reads.get() + 1);
            // Only the first read panics (the expansion); the raw re-read that recognises the line works.
            if expanding.replace(false) {
                panic!("test expansion failure");
            }
        }
        for (i, byte) in out.iter_mut().enumerate() {
            *byte = match at + i as u32 {
                0x7200 => 0x35,
                _ => 0,
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    expanding.set(true);
    assert!(cache.resolve_guarded(&mut mem, 0, 0, 0x7000, 32).is_none());
    expanding.set(false);
    let reads_after_panic = bad_reads.get();
    // Another window expands as before.
    assert_eq!(
        cache.resolve_guarded(&mut mem, 1, 1, 0x7200, 32).as_deref(),
        Some(&b"\x35"[..])
    );
    // The bad line is not expanded again while it stays: only its raw text is read, to recognise it.
    assert!(cache.resolve_guarded(&mut mem, 0, 0, 0x7000, 32).is_none());
    assert!(bad_reads.get() > reads_after_panic);
    assert!(cache.failed[0].is_some());
    // Other text in the same window expands.
    assert_eq!(
        cache.resolve_guarded(&mut mem, 0, 0, 0x7200, 32).as_deref(),
        Some(&b"\x35"[..])
    );
    assert!(!cache.disabled);
}

#[test]
fn battle_help_expands_again_when_its_text_changes_at_the_same_address() {
    use std::cell::Cell;
    // Battle help always reads one address: a line that panicked must not hide the next one there.
    let first = Cell::new(0x36u8);
    let bad = Cell::new(true);
    let expanding = Cell::new(false);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, byte) in out.iter_mut().enumerate() {
            *byte = match at + i as u32 {
                0x7300 => first.get(),
                _ => 0,
            };
        }
        // Panic once, inside the expansion of the bad line; the raw re-read after it works.
        if bad.get() && expanding.replace(false) {
            panic!("test expansion failure");
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    expanding.set(true);
    assert!(cache.resolve_guarded(&mut mem, 16, 0, 0x7300, 32).is_none());
    expanding.set(false);
    // The same line stays skipped.
    assert!(cache.resolve_guarded(&mut mem, 16, 0, 0x7300, 32).is_none());
    // New text at the same address expands.
    bad.set(false);
    first.set(0x37);
    assert_eq!(
        cache
            .resolve_guarded(&mut mem, 16, 0, 0x7300, 32)
            .as_deref(),
        Some(&b"\x37"[..])
    );
}

#[test]
fn a_panic_while_recognising_a_failed_line_turns_expansion_off() {
    use std::sync::Arc;
    // Window 0 of bank 0 points at 0x7000, where every read panics (expansion and the raw re-read alike).
    let reader = |at: u32, out: &mut [u8]| {
        if (0x7000..0x7100).contains(&at) {
            panic!("test read failure");
        }
        for (i, byte) in out.iter_mut().enumerate() {
            *byte = match at + i as u32 {
                0x0132_6d78 => 0x00,
                0x0132_6d79 => 0x70,
                _ => 0,
            };
        }
        true
    };
    let snapshot = Arc::new(ffx_state::Snapshot {
        messages: vec![ffx_state::Message {
            text: b"raw".to_vec(),
            ..Default::default()
        }],
        ..Default::default()
    });
    let mut cache = super::TextCache::default();
    let frame = super::capture(&reader, &snapshot, &mut cache);
    assert!(frame.windows.iter().all(Option::is_none));
    assert!(cache.disabled);
}

#[test]
fn the_battle_status_line_shows_while_the_game_shows_it() {
    use std::cell::Cell;
    use std::sync::Arc;
    // Line 0 of g_BtlSimpleHelpMes: shown, macro table 7, its text at 0x7400 (plain bytes, no macros).
    let shown = Cell::new(1u32);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, byte) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *byte = match a {
                0x0133_f510..=0x0133_f513 => shown.get().to_le_bytes()[(a - 0x0133_f510) as usize],
                0x0133_f514 => 7,
                0x0133_f518..=0x0133_f51b => 0x7400u32.to_le_bytes()[(a - 0x0133_f518) as usize],
                0x7400 => 0x36,
                0x7401 => 0x37,
                _ => 0,
            };
        }
        true
    };
    let battle = Arc::new(ffx_state::Snapshot {
        world: ffx_state::World {
            battle: true,
            ..Default::default()
        },
        ..Default::default()
    });
    let mut cache = super::TextCache::default();
    let frame = super::capture(&reader, &battle, &mut cache);
    assert_eq!(frame.battle_status.as_deref(), Some(&b"\x36\x37"[..]));
    // the game's sequence closes it when its time is up
    shown.set(0);
    assert!(super::capture(&reader, &battle, &mut cache).battle_status.is_none());
    // and there is none outside a battle
    shown.set(1);
    let field = Arc::new(ffx_state::Snapshot::default());
    assert!(super::capture(&reader, &field, &mut cache).battle_status.is_none());
}

#[test]
fn the_sign_window_shows_the_command_in_use_when_no_cue_line_is_up() {
    use std::cell::Cell;
    use std::sync::Arc;
    // Line 1 of g_BtlSimpleHelpMes (TOBtlOpenSignWindow): the command's name at 0x7500; line 0 at 0x7400.
    let cue = Cell::new(0u32);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, byte) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *byte = match a {
                0x0133_f510..=0x0133_f513 => cue.get().to_le_bytes()[(a - 0x0133_f510) as usize],
                0x0133_f514 | 0x0133_f524 => 7,
                0x0133_f518..=0x0133_f51b => 0x7400u32.to_le_bytes()[(a - 0x0133_f518) as usize],
                0x0133_f520 => 1,
                0x0133_f528..=0x0133_f52b => 0x7500u32.to_le_bytes()[(a - 0x0133_f528) as usize],
                0x7400 => 0x36,
                0x7500 => 0x38,
                _ => 0,
            };
        }
        true
    };
    let battle = Arc::new(ffx_state::Snapshot {
        world: ffx_state::World {
            battle: true,
            ..Default::default()
        },
        ..Default::default()
    });
    let mut cache = super::TextCache::default();
    assert_eq!(super::capture(&reader, &battle, &mut cache).battle_status.as_deref(), Some(&b"\x38"[..]));
    cue.set(1);
    assert_eq!(super::capture(&reader, &battle, &mut cache).battle_status.as_deref(), Some(&b"\x36"[..]));
    let field = Arc::new(ffx_state::Snapshot::default());
    assert!(super::capture(&reader, &field, &mut cache).battle_status.is_none());
}
