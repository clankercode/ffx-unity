use std::collections::BTreeMap;

// Count allocations on this test's thread only; unrelated tests run concurrently. The crate's unit tests
// may have only this one #[global_allocator].
pub(crate) struct CountingAllocator;
thread_local! {
    pub(crate) static ALLOCATIONS: std::cell::Cell<Option<usize>> =
        const { std::cell::Cell::new(None) };
}

/// Allocations this thread makes inside `f`, and `f`'s result (lane B219: other modules' tests
/// count with the same allocator). Only this thread is counted, and the count is dropped again
/// when `f` unwinds.
pub(crate) fn allocations_in<R>(f: impl FnOnce() -> R) -> (usize, R) {
    struct Disarm;
    impl Drop for Disarm {
        fn drop(&mut self) {
            ALLOCATIONS.with(|count| count.set(None));
        }
    }
    let _disarm = Disarm;
    ALLOCATIONS.with(|count| count.set(Some(0)));
    let result = f();
    let allocations = ALLOCATIONS.with(|count| count.get()).unwrap_or(usize::MAX);
    (allocations, result)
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
        albhed: false,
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
        albhed: false,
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
        albhed: false,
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
    let Some(game) = crate::test_support::game_dir(
        "message_text::besaid_dialogue_and_kernel_names_expand_from_the_installed_archive",
    ) else {
        return;
    };
    let archive = ffx_import::Importer::open(&game).unwrap();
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
        albhed: false,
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
    let Some(game) = crate::test_support::game_dir(
        "message_text::zanarkand_quote_opens_from_the_installed_archive",
    ) else {
        return;
    };
    let archive = ffx_import::Importer::open(&game).unwrap();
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
        albhed: false,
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
        albhed: false,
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

/// Lane B29: a window's TO record and message record, as the game lays them out (window.rs, yi.rs).
fn window_memory(kind: i16, state: u16, rect: [f32; 4], drawn: [f32; 4], albhed: bool) -> BTreeMap<u32, u8> {
    let mut bytes = BTreeMap::new();
    let mut put = |addr: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    // window 1's TO record at 0x9000, its message record at 0x9100
    put(super::TO_WINDOWS + 4, &0x9000u32.to_le_bytes());
    put(0x9000, &1u16.to_le_bytes());
    put(0x9004, &kind.to_le_bytes());
    put(0x9008, &state.to_le_bytes());
    for (k, v) in rect.iter().enumerate() {
        put(0x9028 + 4 * k as u32, &v.to_le_bytes());
    }
    for (k, v) in drawn.iter().enumerate() {
        put(0x9048 + 4 * k as u32, &v.to_le_bytes());
    }
    put(super::TO_MSG_WINDOWS + 4, &0x9100u32.to_le_bytes());
    put(0x9110, &(if albhed { 0x4000u16 } else { 0 }).to_le_bytes());
    bytes
}

fn frame_of(bytes: &BTreeMap<u32, u8>, window: u32) -> super::WindowFrame {
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    super::window_frame(&mem, window)
}

#[test]
fn a_growing_window_is_as_open_as_the_game_draws_it() {
    // kind 0 grows from the left edge: x1 drawn at a third of the width (two of its six frames)
    let rect = [100.0, 300.0, 400.0, 380.0];
    let f = frame_of(&window_memory(0, 1, rect, [100.0, 300.0, 200.0, 380.0], false), 1);
    assert!(f.known);
    assert_eq!((f.kind, f.state), (0, 1));
    assert!((f.openness - 1.0 / 3.0).abs() < 1e-6, "{}", f.openness);
    // closing, the same share
    let f = frame_of(&window_memory(0, 3, rect, [100.0, 300.0, 200.0, 380.0], false), 1);
    assert!((f.openness - 1.0 / 3.0).abs() < 1e-6);
    // open: whole whatever the drawn rectangle says; closed (4): none
    assert_eq!(frame_of(&window_memory(0, 2, rect, [0.0; 4], false), 1).openness, 1.0);
    assert_eq!(frame_of(&window_memory(0, 4, rect, rect, false), 1).openness, 0.0);
    // a slide (kind 3) drops in from y 0: half its height drawn
    let f = frame_of(&window_memory(3, 1, [0.0, 0.0, 512.0, 416.0], [0.0, 0.0, 512.0, 208.0], false), 1);
    assert!((f.openness - 0.5).abs() < 1e-6);
}

#[test]
fn a_window_without_a_record_or_a_rectangle_is_unknown() {
    // another window's slot: no record
    assert_eq!(frame_of(&window_memory(0, 1, [0.0, 0.0, 10.0, 10.0], [0.0; 4], false), 2), super::WindowFrame::default());
    // an empty rectangle gives no share
    let f = frame_of(&window_memory(0, 1, [5.0, 5.0, 5.0, 9.0], [5.0, 5.0, 5.0, 9.0], false), 1);
    assert!(!f.known);
    // NaN drawn edges
    let f = frame_of(&window_memory(0, 1, [0.0, 0.0, 10.0, 10.0], [0.0, 0.0, f32::NAN, 10.0], false), 1);
    assert!(!f.known);
}

#[test]
fn an_albhed_window_is_flagged_and_the_letters_follow_the_switch() {
    assert!(frame_of(&window_memory(0, 2, [0.0, 0.0, 10.0, 10.0], [0.0; 4], true), 1).albhed);
    assert!(!frame_of(&window_memory(0, 2, [0.0, 0.0, 10.0, 10.0], [0.0; 4], false), 1).albhed);
    assert_eq!(super::albhed_letters(0, 0b101), 0b101);
    assert_eq!(super::albhed_letters(0, 0xffff_ffff), 0x03ff_ffff);
    assert_eq!(super::albhed_letters(-1, 0x03ff_ffff), 0);
    assert_eq!(super::albhed_letters(1, 0), 0x03ff_ffff);
    // any other switch value leaves the collected bits
    assert_eq!(super::albhed_letters(2, 7), 7);
}

#[test]
fn the_window_frames_are_encoded_as_the_header_says() {
    let mut text = super::FrameText {
        albhed_letters: 0x0102_0304,
        albhed_forced: true,
        ..Default::default()
    };
    text.frames[3] = super::WindowFrame {
        known: true,
        kind: 2,
        state: 3,
        anchor: 4,
        openness: 0.25,
        albhed: true,
        pos_x: 256,
        pos_y: 448,
        rect: [80.0, 340.0, 432.0, 396.0],
    };
    let bytes = crate::abi::message_text::encode_windows(77, &text);
    assert_eq!(bytes.len(), 268);
    assert_eq!(&bytes[0..4], &77u32.to_le_bytes());
    assert_eq!(&bytes[4..8], &0x0102_0304u32.to_le_bytes());
    assert_eq!(bytes[8], 1);
    let w = &bytes[12 + 3 * 32..12 + 4 * 32];
    assert_eq!(&w[..8], &[1, 1, 2, 0, 3, 0, 4, 0]);
    assert_eq!(f32::from_le_bytes(w[8..12].try_into().unwrap()), 0.25);
    assert_eq!(i16::from_le_bytes(w[12..14].try_into().unwrap()), 256);
    assert_eq!(i16::from_le_bytes(w[14..16].try_into().unwrap()), 448);
    let rect: [f32; 4] = core::array::from_fn(|k| {
        f32::from_le_bytes(w[16 + 4 * k..20 + 4 * k].try_into().unwrap())
    });
    assert_eq!(rect, [80.0, 340.0, 432.0, 396.0]);
    assert!(bytes[12..12 + 3 * 32].iter().all(|&b| b == 0));
}

#[test]
fn window_frame_reads_to_rect_and_message_position() {
    let rect = [86.0, 344.0, 426.0, 396.0];
    let mut bytes = window_memory(1, 2, rect, rect, false);
    for (off, val) in [(0x14u32, 256i16.to_le_bytes()), (0x16, 448i16.to_le_bytes()), (0x18, 4u16.to_le_bytes())] {
        for (i, b) in val.iter().enumerate() {
            bytes.insert(0x9100 + off + i as u32, *b);
        }
    }
    let f = frame_of(&bytes, 1);
    assert!(f.known);
    assert_eq!((f.pos_x, f.pos_y, f.anchor), (256, 448, 4));
    assert_eq!(f.rect, rect);
}

/// Lane B29: an Al Bhed window's text through the game's `TOConvAlbhedWord` tables (made up here: the game fills them
/// from its dictionary). `known` is the collected letters, `switch` the force flag.
fn albhed_memory(language_table: u32, entries: &[(u8, u8, u8)], known: u32, switch: i32, text: &[u8]) -> BTreeMap<u32, u8> {
    let mut bytes = BTreeMap::new();
    let mut put = |addr: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    for &(code, translated, letter) in entries {
        put(language_table + u32::from(code) * 4 + 1, &[translated, letter]);
    }
    put(super::ALBHED_KNOWN, &known.to_le_bytes());
    put(super::ALBHED_SWITCH, &switch.to_le_bytes());
    put(0x7000, text);
    bytes
}

fn albhed_resolve(bytes: &BTreeMap<u32, u8>, language: u8) -> Vec<u8> {
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language,
        albhed: true,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    cache.resolve(&mut mem, 0, 0, 0x7000, 64).to_vec()
}

/// The Western table (`0x018762a8`): `A`..`Z` are codes 0x50..=0x69, `a`..`z` 0x70..=0x89; each letter's own bit.
fn western_albhed() -> Vec<(u8, u8, u8)> {
    // a made-up cipher: each letter becomes the next (A -> B, ..., Z -> A)
    (0..26u8)
        .flat_map(|k| [(0x50 + k, 0x50 + (k + 1) % 26, k), (0x70 + k, 0x70 + (k + 1) % 26, k)])
        .collect()
}

#[test]
fn an_albhed_line_in_english_translates_the_letters_not_known() {
    let table = 0x0187_62a8;
    // "Hi! {VAR}" : H i ! then a name macro, which the game draws untranslated in colour 0x56
    let text = [0x57, 0x78, 0x02, 0x12, 0x30, 0];
    // no letter known: every letter changes (all default colour), the macro gets colour 0x56 ({0a:97})
    let none = albhed_resolve(&albhed_memory(table, &western_albhed(), 0, 0, &text), 1);
    assert_eq!(none, vec![0x58, 0x79, 0x02, 0x0a, 0x97, 0x12, 0x30]);
    // H (bit 7) known: {0a:97}H{0a:a1}j! then macro {0a:97}{12:30}
    let some = albhed_resolve(&albhed_memory(table, &western_albhed(), 1 << 7, 0, &text), 1);
    assert_eq!(some, vec![0x0a, 0x97, 0x57, 0x0a, 0xa1, 0x79, 0x02, 0x0a, 0x97, 0x12, 0x30]);
    // all known: one {0a:97} run across the whole English line
    let all = albhed_resolve(&albhed_memory(table, &western_albhed(), 0x03ff_ffff, 0, &text), 1);
    assert_eq!(all, vec![0x0a, 0x97, 0x57, 0x78, 0x02, 0x12, 0x30]);
    // the switch forces all (1) or none (-1) whatever was collected
    let forced = albhed_resolve(&albhed_memory(table, &western_albhed(), 0, 1, &text), 1);
    assert_eq!(forced, vec![0x0a, 0x97, 0x57, 0x78, 0x02, 0x12, 0x30]);
    let forced = albhed_resolve(&albhed_memory(table, &western_albhed(), 0x03ff_ffff, -1, &text), 1);
    assert_eq!(forced, vec![0x58, 0x79, 0x02, 0x0a, 0x97, 0x12, 0x30]);
}

/// Review (lane B47): the game sets the pen at every letter of an Al Bhed window (0x60 or 0x56), so a colour code in
/// the text itself never colours the letters after it; the next letter states its own colour, and a line break or
/// a macro inside a known run neither leaves a run open nor drops one.
#[test]
fn albhed_letters_after_a_colour_code_of_the_text_state_their_own_colour() {
    let table = 0x0187_62a8;
    // "{0a:43}A{0a:41}b": the text's own colour codes around two letters
    let text = [0x0a, 0x43, 0x50, 0x0a, 0x41, 0x71, 0];
    let none = albhed_resolve(&albhed_memory(table, &western_albhed(), 0, 0, &text), 1);
    assert_eq!(none, vec![0x0a, 0x43, 0x0a, 0xa1, 0x51, 0x0a, 0x41, 0x0a, 0xa1, 0x72]);
    let all = albhed_resolve(&albhed_memory(table, &western_albhed(), 0x03ff_ffff, 0, &text), 1);
    assert_eq!(all, vec![0x0a, 0x43, 0x0a, 0x97, 0x50, 0x0a, 0x41, 0x0a, 0x97, 0x71]);
    // "A\nb {VAR} c" with A, b and c known: one run across the line break and the macro
    let text = [0x50, 0x03, 0x71, 0x3a, 0x12, 0x30, 0x3a, 0x72, 0];
    let known = (1 << 0) | (1 << 1) | (1 << 2);
    let some = albhed_resolve(&albhed_memory(table, &western_albhed(), known, 0, &text), 1);
    assert_eq!(some, vec![0x0a, 0x97, 0x50, 0x03, 0x71, 0x3a, 0x12, 0x30, 0x3a, 0x72]);
    // the same with c unknown: the run closes at c, after the macro
    let some = albhed_resolve(&albhed_memory(table, &western_albhed(), known & !(1 << 2), 0, &text), 1);
    assert_eq!(some, vec![0x0a, 0x97, 0x50, 0x03, 0x71, 0x3a, 0x12, 0x30, 0x3a, 0x0a, 0xa1, 0x73]);
}

#[test]
fn albhed_colour_runs_cover_none_some_and_all_known_letters() {
    let table = 0x0187_62a8;
    // "Ab cD" (A=0x50 bit 0, b=0x71 bit 1, space=0x3a, c=0x72 bit 2, D=0x53 bit 3)
    let text = [0x50, 0x71, 0x3a, 0x72, 0x53, 0];
    // none known: all untranslated, zero colour codes emitted
    let none = albhed_resolve(&albhed_memory(table, &western_albhed(), 0, 0, &text), 1);
    assert_eq!(none, vec![0x51, 0x72, 0x3a, 0x73, 0x54]);
    // some known (A and D: bits 0 and 3): known runs wrapped in {0a:97}..{0a:a1}
    let some = albhed_resolve(&albhed_memory(table, &western_albhed(), (1 << 0) | (1 << 3), 0, &text), 1);
    assert_eq!(some, vec![0x0a, 0x97, 0x50, 0x0a, 0xa1, 0x72, 0x3a, 0x73, 0x0a, 0x97, 0x53]);
    // adjacent known letters across a space (b and c: bits 1 and 2) stay one colour run
    let span = albhed_resolve(&albhed_memory(table, &western_albhed(), (1 << 1) | (1 << 2), 0, &text), 1);
    assert_eq!(span, vec![0x51, 0x0a, 0x97, 0x71, 0x3a, 0x72, 0x0a, 0xa1, 0x54]);
    // all known: single leading {0a:97}
    let all = albhed_resolve(&albhed_memory(table, &western_albhed(), 0x03ff_ffff, 0, &text), 1);
    assert_eq!(all, vec![0x0a, 0x97, 0x50, 0x71, 0x3a, 0x72, 0x53]);
}

#[test]
fn a_run_of_dashes_in_an_albhed_line_keeps_every_dash() {
    // 0x47 ("-") repeated is one code to TOSkipCode; the letters around it still change
    let table = 0x0187_62a8;
    let text = [0x57, 0x47, 0x47, 0x47, 0x78, 0];
    let none = albhed_resolve(&albhed_memory(table, &western_albhed(), 0, 0, &text), 1);
    assert_eq!(none, vec![0x58, 0x47, 0x47, 0x47, 0x79]);
}

#[test]
fn an_albhed_line_in_japanese_uses_the_kana_table() {
    // language 0 (not English): single-byte codes 0x5f..=0xae through 0x0187626c; 0xaf.. stay
    let table = 0x0187_626c;
    let entries = [(0x60u8, 0x61u8, 3u8), (0x70, 0x71, 4)];
    let text = [0x60, 0x70, 0xb0, 0];
    let none = albhed_resolve(&albhed_memory(table, &entries, 0, 0, &text), 0);
    assert_eq!(none, vec![0x61, 0x71, 0xb0]);
    let some = albhed_resolve(&albhed_memory(table, &entries, 1 << 4, 0, &text), 0);
    assert_eq!(some, vec![0x61, 0x0a, 0x97, 0x70, 0x0a, 0xa1, 0xb0]);
    let all = albhed_resolve(&albhed_memory(table, &entries, 0x03ff_ffff, 0, &text), 0);
    assert_eq!(all, vec![0x0a, 0x97, 0x60, 0x70, 0x0a, 0xa1, 0xb0]);
}

#[test]
fn an_albhed_line_in_korean_shifts_the_kana_ids() {
    // language 9: two-byte kana; id = byte - 0x30 (one byte from 0x30), letter (id - 0x5e) % 26; an unknown one is
    // shifted by 0x255 (0x1a0 back above 0x2b4) and re-encoded as page byte and low byte
    let id = 0x5e + 2; // letter 2
    let text = [(0x30 + id) as u8, 0];
    let none = albhed_resolve(&albhed_memory(0, &[], 0, 0, &text), 9);
    let shifted = id + 0x255;
    let page = shifted / 0xd0;
    assert!((1..=4).contains(&page), "page {page}");
    assert_eq!(none, vec![(page + 0x2b) as u8, ((page + 1) * 0x30 + shifted) as u8]);
    let known = albhed_resolve(&albhed_memory(0, &[], 1 << 2, 0, &text), 9);
    assert_eq!(known, vec![0x0a, 0x97, text[0]], "a known letter stays in the known colour");
    let all = albhed_resolve(&albhed_memory(0, &[], 0, 1, &text), 9);
    assert_eq!(all, vec![0x0a, 0x97, text[0]]);
}

#[test]
fn a_window_that_is_not_albhed_is_never_translated() {
    let table = 0x0187_62a8;
    let bytes = albhed_memory(table, &western_albhed(), 0, 0, &[0x57, 0x78, 0]);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), &[0x57, 0x78]);
    // the same text as an Al Bhed window is resolved again, not served from the cache
    mem.albhed = true;
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), &[0x58, 0x79]);
}

#[test]
fn learning_a_letter_changes_the_cached_line() {
    use std::cell::Cell;
    let table = 0x0187_62a8;
    let bytes = albhed_memory(table, &western_albhed(), 0, 0, &[0x57, 0x78, 0]);
    let known = Cell::new(0u32);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *b = if (super::ALBHED_KNOWN..super::ALBHED_KNOWN + 4).contains(&a) {
                known.get().to_le_bytes()[(a - super::ALBHED_KNOWN) as usize]
            } else {
                *bytes.get(&a).unwrap_or(&0)
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: true,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), &[0x58, 0x79]);
    // a primer found: H is known now (pink), i still untranslated (default white)
    known.set(1 << 7);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), &[0x0a, 0x97, 0x57, 0x0a, 0xa1, 0x79]);
}

/// The owner's stale line in the Klikk fight (lane B29, save 32): in battle the game reopens window 0 for a line of
/// its own ("Gimme a break!!!"), laid out by its TO message record (`+0x5c` the line's start), while the script's
/// window record still points at the field's last line ("I'll get more wood!"). The window shows the game's line.
#[test]
fn a_window_shows_the_line_the_game_lays_out_not_the_scripts_last_one() {
    use std::cell::Cell;
    use std::sync::Arc;
    let in_use = Cell::new(1u16);
    let mut bytes: BTreeMap<u32, u8> = BTreeMap::new();
    let mut put = |addr: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    // the script's window 0 (bank 0): its text at 0x7000, the field's line
    put(super::MSG_WINDOWS + 8, &0x7000u32.to_le_bytes());
    put(0x7000, &[0x36, 0x37, 0]);
    // the TO message record of window 0 at 0x9100: its line at 0x7400, the battle's
    put(super::TO_MSG_WINDOWS, &0x9100u32.to_le_bytes());
    put(0x915c, &0x7400u32.to_le_bytes());
    put(0x7400, &[0x56, 0x78, 0]);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *b = match a {
                0x9100 => in_use.get().to_le_bytes()[0],
                0x9101 => in_use.get().to_le_bytes()[1],
                _ => *bytes.get(&a).unwrap_or(&0),
            };
        }
        true
    };
    let snap = Arc::new(ffx_state::Snapshot {
        world: ffx_state::World {
            battle: true,
            ..Default::default()
        },
        messages: vec![ffx_state::Message {
            window: 0,
            state: 2,
            ..Default::default()
        }],
        ..Default::default()
    });
    let mut cache = super::TextCache::default();
    let shown = super::capture(&reader, &snap, &mut cache);
    assert_eq!(shown.windows[0].as_deref(), Some(&[0x56, 0x78][..]), "the game's battle line");
    // a TO record not in use: the script's line, as before
    in_use.set(0);
    let mut cache = super::TextCache::default();
    let shown = super::capture(&reader, &snap, &mut cache);
    assert_eq!(shown.windows[0].as_deref(), Some(&[0x36, 0x37][..]), "the script's line");
}

/// Lane B248 (the owner, 2026-12-11: the Thunder Plains Agency's record ran together, every page on one screen). A
/// message's pages are split by its `01` codes and the game draws one at a time: its TO message record says which
/// (`+0x94` the page's start, `+0x98` its end). The window shows that page alone, with its break while another
/// page follows; a record that does not describe a page of the text leaves the whole message, as before.
#[test]
fn a_multi_page_message_shows_the_page_the_game_is_on() {
    use std::cell::{Cell, RefCell};
    use std::sync::Arc;
    let start = Cell::new(0u32);
    let end = Cell::new(0u32);
    let in_use = Cell::new(1u16);
    let bytes: RefCell<BTreeMap<u32, u8>> = RefCell::new(BTreeMap::new());
    fn put(bytes: &RefCell<BTreeMap<u32, u8>>, addr: u32, data: &[u8]) {
        for (i, b) in data.iter().enumerate() {
            bytes.borrow_mut().insert(addr + i as u32, *b);
        }
    }
    // "AB", break, "CD", break, "E", end: at 0x7000
    let message = [0x41, 0x42, 0x01, 0x43, 0x44, 0x01, 0x45, 0x00];
    put(&bytes, 0x7000, &message);
    put(&bytes, super::MSG_WINDOWS + 8, &0x7000u32.to_le_bytes());
    // the TO message record of window 0 at 0x9100, in use, its line and its page there
    put(&bytes, super::TO_MSG_WINDOWS, &0x9100u32.to_le_bytes());
    put(&bytes, 0x915c, &0x7000u32.to_le_bytes());
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *b = match a {
                0x9100 => in_use.get().to_le_bytes()[0],
                0x9101 => in_use.get().to_le_bytes()[1],
                0x9194..=0x9197 => start.get().to_le_bytes()[(a - 0x9194) as usize],
                0x9198..=0x919b => end.get().to_le_bytes()[(a - 0x9198) as usize],
                _ => *bytes.borrow().get(&a).unwrap_or(&0),
            };
        }
        true
    };
    let snap = Arc::new(ffx_state::Snapshot {
        messages: vec![ffx_state::Message {
            window: 0,
            state: 2,
            ..Default::default()
        }],
        ..Default::default()
    });
    let mut cache = super::TextCache::default();
    let page = |cache: &mut super::TextCache, from: u32, to: u32| {
        start.set(from);
        end.set(to);
        let shown = super::capture(&reader, &snap, cache);
        shown.windows[0].as_deref().map(<[u8]>::to_vec)
    };
    // page 1 ends at its break and keeps it: another page follows
    assert_eq!(page(&mut cache, 0x7000, 0x7002).as_deref(), Some(&[0x41, 0x42, 0x01][..]));
    // the same page again is the cached one; the next page is read from its own start
    assert_eq!(page(&mut cache, 0x7000, 0x7002).as_deref(), Some(&[0x41, 0x42, 0x01][..]));
    assert_eq!(page(&mut cache, 0x7003, 0x7005).as_deref(), Some(&[0x43, 0x44, 0x01][..]));
    // the last page ends at the `00`: the whole rest, no break
    assert_eq!(page(&mut cache, 0x7006, 0x7007).as_deref(), Some(&[0x45][..]));
    // a break that ends the message (`01` then `00`) is not "more"
    put(&bytes, 0x7000, &[0x41, 0x01, 0x00]);
    assert_eq!(page(&mut cache, 0x7000, 0x7001).as_deref(), Some(&[0x41][..]));
    put(&bytes, 0x7000, &message);

    // a message that starts with its break: an empty first page, as the game's record says, kept with its break
    put(&bytes, 0x7000, &[0x01, 0x43, 0x00]);
    assert_eq!(page(&mut cache, 0x7000, 0x7000).as_deref(), Some(&[0x01][..]));
    put(&bytes, 0x7000, &message);

    // no page pointers, a page before the line, an end before its start, an end past the line's reach, an end that
    // is not at a break or the end of the text, a page that runs over an end of the text: the whole message
    let whole = Some(vec![0x41, 0x42, 0x01, 0x43, 0x44, 0x01, 0x45]);
    for (from, to) in [(0, 0), (0x6f00, 0x7002), (0x7005, 0x7003), (0x7000, 0x7801), (0x7000, 0x7001)] {
        assert_eq!(page(&mut cache, from, to), whole, "page {from:#x}..{to:#x}");
    }
    put(&bytes, 0x7000, &[0x41, 0x00, 0x42, 0x01, 0x43, 0x00]);
    assert_eq!(
        page(&mut cache, 0x7000, 0x7004),
        Some(vec![0x41]),
        "a page that runs over an end of the text is not one"
    );
    put(&bytes, 0x7000, &message);
    // a record not in use: the whole message
    in_use.set(0);
    assert_eq!(page(&mut cache, 0x7000, 0x7002), whole);
}

#[test]
fn number_entry_marks_the_selected_digit_and_updates_when_the_cursor_moves() {
    use std::cell::Cell;
    let mut bytes: BTreeMap<u32, u8> = BTreeMap::new();
    let mut put = |addr: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            bytes.insert(addr + i as u32, *b);
        }
    };
    // Message text: 7-digit number entry macro {10:56}
    put(0x7000, &[0x10, 0x56, 0]);
    // Power table at 0x00c5_a044 + 7*4 for TOIntToMes (10^7)
    put(0x00c5_a044 + 7 * 4, &10_000_000i32.to_le_bytes());
    // g_MsgWindows[0] = 0x7100 with cursor kind 2 (number entry) at +0x1c
    put(super::TO_MSG_WINDOWS, &0x7100u32.to_le_bytes());
    let kind = Cell::new(2u16);
    // g_MsgTable[0] = 0x7200 with armed (+1), cursor column (+2), digits (+5 = 7), value (+0xc = 1500)
    put(super::MSG_TABLE, &0x7200u32.to_le_bytes());
    put(0x7205, &[7]);
    put(0x720c, &1500u32.to_le_bytes());
    let armed = Cell::new(1u8);
    let col = Cell::new(3i8);

    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *b = match a {
                0x711c => kind.get().to_le_bytes()[0],
                0x711d => kind.get().to_le_bytes()[1],
                0x7201 => armed.get(),
                0x7202 => col.get() as u8,
                _ => *bytes.get(&a).unwrap_or(&0),
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();

    // Cursor on digit 3 ('1' in "0001500")
    assert_eq!(
        &*cache.resolve(&mut mem, 0, 0, 0x7000, 64),
        b"000\x10\x5e1\x10\x5f500"
    );
    // Cursor moves right to digit 4 ('5'): cache invalidates and marks '5'
    col.set(4);
    assert_eq!(
        &*cache.resolve(&mut mem, 0, 0, 0x7000, 64),
        b"0001\x10\x5e5\x10\x5f00"
    );
    // A column out of the digits (negative i8, or past the last digit): no mark, nothing else marked
    col.set(-1);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), b"0001500");
    col.set(7);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), b"0001500");
    col.set(0);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), b"\x10\x5e0\x10\x5f001500");
    // Confirmed (armed = 2): marker disappears
    armed.set(2);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), b"0001500");
    // Normal choice window (kind = 1): never marked
    armed.set(1);
    kind.set(1);
    assert_eq!(&*cache.resolve(&mut mem, 0, 0, 0x7000, 64), b"0001500");
}

#[test]
fn albhed_test_override_handles_non_utf8_os_args() {
    use std::ffi::OsString;
    #[cfg(unix)]
    let bad = <OsString as std::os::unix::ffi::OsStringExt>::from_vec(vec![b'x', 0xff, b'y']);
    #[cfg(windows)]
    let bad = <OsString as std::os::windows::ffi::OsStringExt>::from_wide(&[0xd800]);
    assert_eq!(
        super::parse_albhed_test_override([OsString::from("ffxu"), bad.clone()]),
        None
    );
    assert_eq!(
        super::parse_albhed_test_override([
            OsString::from("ffxu"),
            bad.clone(),
            OsString::from("--albhed-test-mask=0x3"),
        ]),
        None
    );
    assert_eq!(
        super::parse_albhed_test_override([
            OsString::from("ffxu"),
            bad,
            OsString::from("--selftest-albhed"),
            OsString::from("--albhed-test-mask=0x3"),
            OsString::from("--albhed-test-switch=1"),
        ]),
        Some((Some(0x3), Some(1)))
    );
}

// Lane B274: who speaks a subtitle. Synthetic bytes only (game-encoded: 0x50 'A', 0x70 'a', 0x3a space, 0x03 line
// break); a fake name dictionary at 0xa000 whose code-19 section (file section 6) is at 0xa100 (entry 0 "Ari") and
// code-1a section (file section 7) at 0xa200 (entry 0 "Bo"), placed where `MacroDic_Section` reads them
// (`table - 0x4c + code * 4`), and party name 0 "Tee".
fn speaker_memory() -> BTreeMap<u32, u8> {
    let mut m = BTreeMap::new();
    let mut put = |at: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            m.insert(at + i as u32, *b);
        }
    };
    put(super::MACRO_DIC, &0xa000u32.to_le_bytes());
    put(0xa000 - 0x4c + 0x19 * 4, &0xa100u32.to_le_bytes());
    put(0xa000 - 0x4c + 0x1a * 4, &0xa200u32.to_le_bytes());
    put(0xa100, &[4, 0, 0, 0]); // one entry, its text at +4
    put(0xa104, &[0x50, 0x81, 0x78, 0]); // "Ari"
    put(0xa200, &[4, 0, 0, 0]);
    put(0xa204, &[0x51, 0x7e, 0]); // "Bo"
    put(super::SAVE_CHR_NAMES, &[0x63, 0x74, 0x74, 0]); // "Tee"
    m
}

fn is_speaker(raw: &[u8]) -> bool {
    let bytes = speaker_memory();
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    super::speaker_line(&mem, raw)
}

#[test]
fn a_party_name_macro_line_is_a_speaker() {
    assert!(is_speaker(&[0x13, 0x30, 0x03, 0x50, 0x70]));
}

#[test]
fn a_dictionary_name_macro_line_is_a_speaker_whoever_it_names() {
    // `19` (the story's speakers) and `1a` (blitzball players), with a colour code around them
    assert!(is_speaker(&[0x19, 0x36, 0x03, 0x50, 0x70]));
    assert!(is_speaker(&[0x0a, 0x43, 0x1a, 0x32, 0x0a, 0x41, 0x03, 0x50]));
}

#[test]
fn two_names_joined_by_a_separator_are_one_speaker_line() {
    // "{13:34} & {13:30}"
    assert!(is_speaker(&[0x13, 0x34, 0x3a, 0x36, 0x3a, 0x13, 0x30, 0x03, 0x50]));
}

#[test]
fn a_plain_name_of_the_game_dictionaries_or_the_party_is_a_speaker() {
    assert!(is_speaker(&[0x50, 0x81, 0x78, 0x03, 0x50, 0x70])); // "Ari" (section 6)
    assert!(is_speaker(&[0x51, 0x7e, 0x03, 0x50])); // "Bo" (section 7)
    assert!(is_speaker(&[0x63, 0x74, 0x74, 0x03, 0x50])); // "Tee" (party)
}

#[test]
fn a_line_of_words_is_never_a_speaker() {
    assert!(!is_speaker(&[0x52, 0x70, 0x84, 0x03, 0x50])); // "Cat": a short line, not a name
    assert!(!is_speaker(&[0x50, 0x81, 0x03, 0x50])); // "Ar": a name's prefix
    assert!(!is_speaker(&[0x50, 0x81, 0x78, 0x70, 0x03, 0x50])); // "Aria": longer than a name
    // a name inside words ("{13:30} wins") and a name with words after it ("{13:30}!")
    assert!(!is_speaker(&[0x13, 0x30, 0x3a, 0x86, 0x78, 0x7d, 0x82, 0x03, 0x50]));
    assert!(!is_speaker(&[0x13, 0x30, 0x31, 0x03, 0x50]));
    assert!(!is_speaker(&[0x50, 0x70, 0x3a, 0x13, 0x30, 0x03, 0x50])); // "Aa {13:30}"
}

#[test]
fn choices_numbers_and_one_line_messages_are_never_speakers() {
    assert!(!is_speaker(&[0x10, 0x30, 0x50, 0x81, 0x78, 0x03, 0x10, 0x31, 0x51])); // a choice row first
    assert!(!is_speaker(&[0x12, 0x30, 0x03, 0x50])); // a variable (a number, an item), not a name
    assert!(!is_speaker(&[0x07, 0x40, 0x13, 0x30, 0x03, 0x50])); // a pen move: a table, not a speaker
    assert!(!is_speaker(&[0x13, 0x30])); // the name alone, nothing said
    assert!(!is_speaker(&[0x13, 0x30, 0x03, 0x09, 0x30])); // nothing drawn after the name
    assert!(!is_speaker(&[0x03, 0x50, 0x70])); // an empty first line (the movie lines' layout)
}

#[test]
fn the_mark_goes_at_the_end_of_the_first_line_only() {
    let mut out = vec![0x50, 0x81, 0x78, 0x03, 0x50, 0x03, 0x51];
    super::mark_speaker(&mut out);
    assert_eq!(out, [0x50, 0x81, 0x78, 0x08, 0x53, 0x03, 0x50, 0x03, 0x51]);
}

#[test]
fn a_marked_window_text_carries_the_mark_after_the_expanded_name() {
    // the window's own bytes: "{19:30}\nAa"; the dictionary entry 0x30 of section 6 expands to "Ari"
    let mut bytes = speaker_memory();
    for (i, b) in [0x19u8, 0x30, 0x03, 0x50, 0x70, 0].iter().enumerate() {
        bytes.insert(0x7000 + i as u32, *b);
    }
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let text = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    let first_break = text.iter().position(|&b| b == 3).expect("a line break");
    assert_eq!(&text[first_break - 2..first_break], &super::SPEAKER_MARK, "{text:02x?}");
    // review of lane B274: the game's own expansion of `{19:30}` reads the section the plain-name lookup reads
    assert_eq!(&text[..first_break - 2], &[0x50, 0x81, 0x78], "{text:02x?}");
    // battle help and the status line are not subtitles
    let mut cache = super::TextCache::default();
    let help = cache.resolve(&mut mem, 16, 0, 0x7000, 32);
    assert!(!help.windows(2).any(|w| w == super::SPEAKER_MARK), "{help:02x?}");
}

#[test]
fn a_plain_name_line_keeps_no_dictionary_reads_as_cache_dependencies() {
    // review of lane B274: the dictionaries' ~200 entries were dependencies of every short plain first line, all
    // compared again on every frame; only the table pointer (a reload) and the party's names (a rename) count
    let mut bytes = speaker_memory();
    for (i, b) in [0x50u8, 0x81, 0x78, 0x03, 0x50, 0x70, 0].iter().enumerate() {
        bytes.insert(0x7000 + i as u32, *b);
    }
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let text = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert!(text.windows(2).any(|w| w == super::SPEAKER_MARK), "{text:02x?}");
    let reads = &cache.windows[0].as_ref().expect("cached").reads;
    assert!(reads.iter().any(|d| d.addr == super::MACRO_DIC), "the table pointer is a dependency");
    assert!(!reads.iter().any(|d| (0xa000 - 0x4c..0xa300).contains(&d.addr)), "dictionary reads were kept");
}

// Lane B337: the game's own speaker-name signal (`g_MsgWindows[window] + 8` in 2..=3, i.e.
// `TOSetMessageType` -> `TODrawMessageWaitNamesp` / `TODrawMovieMessageWaitNamesp`). Synthetic
// bytes only (`0x50` 'A', `0x70` 'a', `0x3a` space, `0x03` line break).
fn window_kind_memory(window: u32, active: bool, msg_kind: u32) -> BTreeMap<u32, u8> {
    let mut m = speaker_memory();
    let rec = 0x9200u32 + window * 0x130;
    let mut put = |at: u32, data: &[u8]| {
        for (i, b) in data.iter().enumerate() {
            m.insert(at + i as u32, *b);
        }
    };
    put(super::TO_MSG_WINDOWS + window * 4, &rec.to_le_bytes());
    put(rec, &u16::from(active).to_le_bytes());
    put(rec + 8, &msg_kind.to_le_bytes());
    m
}

fn is_speaker_with_kind(window: u32, active: bool, msg_kind: u32, raw: &[u8]) -> bool {
    let bytes = window_kind_memory(window, active, msg_kind);
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    super::speaker_line_for_window(&mem, window, raw)
}

#[test]
fn namesp_kind_2_and_3_mark_any_non_empty_first_line_as_speaker() {
    // Plain non-dictionary speaker (not in macrodic or party)
    assert!(is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]));
    assert!(is_speaker_with_kind(0, true, 3, &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]));
    // Non-zero windows (e.g. Window 1 & Window 2 cutscenes)
    assert!(is_speaker_with_kind(1, true, 2, &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]));
    assert!(is_speaker_with_kind(2, true, 2, &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]));
    // Variable macro `{12:30}` as speaker (e.g. dynamic speaker slots)
    assert!(is_speaker_with_kind(0, true, 2, &[0x12, 0x30, 0x03, 0x50, 0x70]));
    // Leading spaces before a name macro (`"   {13:30}\nAa"`)
    assert!(is_speaker_with_kind(0, true, 2, &[0x3a, 0x3a, 0x3a, 0x13, 0x30, 0x03, 0x50, 0x70]));
    // Word + name macro (`"Aa {19:30}\nAa"` and `"{19:30} Aa\nAa"`)
    assert!(is_speaker_with_kind(0, true, 2, &[0x50, 0x70, 0x3a, 0x19, 0x30, 0x03, 0x50, 0x70]));
    assert!(is_speaker_with_kind(0, true, 2, &[0x19, 0x30, 0x3a, 0x50, 0x70, 0x03, 0x50, 0x70]));
    // Colour code around speaker
    assert!(is_speaker_with_kind(0, true, 2, &[0x0a, 0x43, 0x55, 0x70, 0x0a, 0x41, 0x03, 0x50]));
}

#[test]
fn plain_kind_0_and_1_never_mark_even_dictionary_or_macro_first_lines() {
    for kind in [0u32, 1] {
        // Plain dictionary entry "Ari" on line 0 of a kind 0/1 box (e.g. choice/tutorial heading)
        assert!(!is_speaker_with_kind(0, true, kind, &[0x50, 0x81, 0x78, 0x03, 0x50, 0x70]));
        // Party name "Tee" on line 0
        assert!(!is_speaker_with_kind(0, true, kind, &[0x63, 0x74, 0x74, 0x03, 0x50, 0x70]));
        // Name macros `{13:30}` and `{19:30}` on line 0
        assert!(!is_speaker_with_kind(0, true, kind, &[0x13, 0x30, 0x03, 0x50, 0x70]));
        assert!(!is_speaker_with_kind(0, true, kind, &[0x19, 0x30, 0x03, 0x50, 0x70]));
    }
    // Inactive TO record (`+0 == 0`) falls back to B274's text-only rule
    assert!(is_speaker_with_kind(0, false, 0, &[0x50, 0x81, 0x78, 0x03, 0x50, 0x70]));
    assert!(!is_speaker_with_kind(0, false, 2, &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]));
}

#[test]
fn namesp_refuses_empty_first_line_single_line_spaces_choices_and_pen_moves() {
    // Empty first line (narration, speakerless movie subtitle, map label)
    assert!(!is_speaker_with_kind(0, true, 2, &[0x03, 0x50, 0x70]));
    assert!(!is_speaker_with_kind(0, true, 2, &[0x09, 0x3f, 0x03, 0x50, 0x70]));
    // Spaces only on line 0
    assert!(!is_speaker_with_kind(0, true, 2, &[0x3a, 0x3a, 0x03, 0x50, 0x70]));
    // Single-line message (no newline) or page break before newline
    assert!(!is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x88]));
    assert!(!is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x01, 0x50, 0x03, 0x51]));
    // Nothing drawn after the line break (only control codes or spaces)
    assert!(!is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x03, 0x09, 0x30]));
    assert!(!is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x03, 0x3a, 0x3a]));
    // Choice row or pen move on line 0
    assert!(!is_speaker_with_kind(0, true, 2, &[0x10, 0x30, 0x55, 0x70, 0x03, 0x50]));
    assert!(!is_speaker_with_kind(0, true, 2, &[0x07, 0x40, 0x55, 0x70, 0x03, 0x50]));
}

#[test]
fn changing_window_msg_kind_invalidates_text_cache() {
    use std::cell::Cell;
    let kind = Cell::new(0u32);
    let raw = [0x55u8, 0x70, 0x88, 0x03, 0x50, 0x70, 0];
    let reader = |at: u32, out: &mut [u8]| {
        let mut rec = [0u8; 12];
        rec[0..2].copy_from_slice(&1u16.to_le_bytes());
        rec[8..12].copy_from_slice(&kind.get().to_le_bytes());
        for (i, b) in out.iter_mut().enumerate() {
            let a = at + i as u32;
            *b = if (0x7000..0x7000 + raw.len() as u32).contains(&a) {
                raw[(a - 0x7000) as usize]
            } else if (super::TO_MSG_WINDOWS..super::TO_MSG_WINDOWS + 4).contains(&a) {
                0x9200u32.to_le_bytes()[(a - super::TO_MSG_WINDOWS) as usize]
            } else if (0x9200..0x920c).contains(&a) {
                rec[(a - 0x9200) as usize]
            } else {
                0
            };
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let plain = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert!(!plain.windows(2).any(|w| w == super::SPEAKER_MARK), "{plain:02x?}");
    kind.set(2);
    let marked = cache.resolve(&mut mem, 0, 0, 0x7000, 32);
    assert!(marked.windows(2).any(|w| w == super::SPEAKER_MARK), "{marked:02x?}");
    // Warm hit with active Namesp record allocates nothing and never reads MACRO_DIC.
    let reads = &cache.windows[0].as_ref().expect("cached").reads;
    assert!(!reads.iter().any(|d| d.addr == super::MACRO_DIC));
    let (allocs, warm) = allocations_in(|| cache.resolve(&mut mem, 0, 0, 0x7000, 32));
    assert_eq!(allocs, 0);
    assert!(std::sync::Arc::ptr_eq(&marked, &warm));
}

#[test]
fn namesp_albhed_window_leaves_speaker_line_untranslated() {
    // Line 0 "Hi" (0x57, 0x78) is the speaker in a kind-2 Al Bhed window; line 1 "Hi" is body.
    // With Western table + known=0, H->I (0x58) and i->j (0x79) on line 1, while line 0 stays "Hi".
    let mut bytes = albhed_memory(0x0187_62a8, &western_albhed(), 0, 0, &[0x57, 0x78, 0x03, 0x57, 0x78, 0]);
    for (k, v) in window_kind_memory(0, true, 2) {
        bytes.insert(k, v);
    }
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: true,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let text = cache.resolve(&mut mem, 0, 0, 0x7000, 64);
    // Line 0 stays untranslated (0x57, 0x78) with SPEAKER_MARK before 0x03; line 1 translates to 0x58, 0x79.
    assert_eq!(&*text, &[0x57, 0x78, 0x08, 0x53, 0x03, 0x58, 0x79]);
}

#[test]
fn msg_window_kind_handles_unmapped_kind_field_and_pointer_overflow() {
    // Active TO record at 0x9200 whose +8 kind field is unmapped must return None (fallback),
    // not silently Some(0).
    let reader_unmapped = |at: u32, out: &mut [u8]| {
        if at == super::TO_MSG_WINDOWS && out.len() == 4 {
            out.copy_from_slice(&0x9200u32.to_le_bytes());
            true
        } else if at == 0x9200 && out.len() == 2 {
            out.copy_from_slice(&1u16.to_le_bytes());
            true
        } else {
            false
        }
    };
    let mem_unmapped = super::Overlay {
        reader: &reader_unmapped,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    assert_eq!(super::msg_window_kind(&mem_unmapped, 0), None);

    // High pointer that would overflow `to + 8` must return None without panicking.
    let reader_overflow = |at: u32, out: &mut [u8]| {
        if at == super::TO_MSG_WINDOWS && out.len() == 4 {
            out.copy_from_slice(&0xffff_fffcu32.to_le_bytes());
            true
        } else {
            out.fill(1);
            true
        }
    };
    let mem_overflow = super::Overlay {
        reader: &reader_overflow,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    assert_eq!(super::msg_window_kind(&mem_overflow, 0), None);
}

#[test]
fn movie_window_mode_uses_namesp_even_for_kind_zero() {
    // TODrawMessage / TOInitMessageCallBack dispatch to TODrawMovieMessageWaitNamesp whenever
    // g_MessageWindowMode (`0x0186_59bc`) == 1, even if g_MsgWindows[i] + 8 is 0.
    let mut bytes = window_kind_memory(0, true, 0);
    for (i, b) in 1u32.to_le_bytes().iter().enumerate() {
        bytes.insert(0x0186_59bc + i as u32, *b);
    }
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: false,
        reads: Default::default(),
        tracking: false,
    };
    // Non-dictionary plain speaker on line 0 splits in movie mode even with kind=0.
    assert!(super::speaker_line_for_window(
        &mem,
        0,
        &[0x55, 0x70, 0x88, 0x03, 0x50, 0x70]
    ));
}

#[test]
fn namesp_albhed_speaker_color_resets_before_untranslated_body() {
    // Line 0 carries a colour code `{0a:43}` on the skipped speaker name; line 1 starts with
    // untranslated Al Bhed glyphs and must emit ALBHED_COLOR_UNTRANSLATED (`{0a:a1}`) so line 1
    // does not inherit line 0's colour.
    let mut bytes = albhed_memory(
        0x0187_62a8,
        &western_albhed(),
        0,
        0,
        &[0x0a, 0x43, 0x57, 0x78, 0x03, 0x57, 0x78, 0],
    );
    for (k, v) in window_kind_memory(0, true, 2) {
        bytes.insert(k, v);
    }
    let reader = |at: u32, out: &mut [u8]| {
        for (i, b) in out.iter_mut().enumerate() {
            *b = *bytes.get(&(at + i as u32)).unwrap_or(&0);
        }
        true
    };
    let mut mem = super::Overlay {
        reader: &reader,
        writes: Default::default(),
        language: 1,
        albhed: true,
        reads: Default::default(),
        tracking: false,
    };
    let mut cache = super::TextCache::default();
    let text = cache.resolve(&mut mem, 0, 0, 0x7000, 64);
    assert_eq!(
        &*text,
        &[0x0a, 0x43, 0x57, 0x78, 0x08, 0x53, 0x03, 0x0a, 0xa1, 0x58, 0x79]
    );
}

#[test]
fn namesp_ignores_non_drawing_icon_packet_codes() {
    // Codes 0x14, 0x15, 0x18 draw no text in MessageView/expand; alone on line 0 or after `\n`
    // they must not count as a speaker or spoken body.
    for code in [0x14u8, 0x15, 0x18] {
        assert!(!is_speaker_with_kind(0, true, 2, &[code, 0x30, 0x03, 0x50, 0x70]));
        assert!(!is_speaker_with_kind(0, true, 2, &[0x55, 0x70, 0x03, code, 0x30]));
    }
}
