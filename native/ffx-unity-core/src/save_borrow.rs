//! Lane B601 (mp-save-borrow): a guest's own save during a shared battle.
//!
//! In a shared battle a guest's live save block (`g_SaveData`, 0x68c0 bytes) is the host's. Whatever wrote a
//! save then would put the host's progress over the guest's own game, so while the block is borrowed one native
//! flag refuses every save writer (this file's hooks, and `abi::saves` for FFXU's own saves). Only a finished
//! restore clears the flag: nothing in C# or Lua can. `docs/multiplayer-save-borrow.md` has the whole list.
//!
//! The game packs a save and writes its file at two different moments (`TkInitScene` packs the autosave, the
//! player's placement writes it; the save menu packs when it opens and writes when a row is chosen). A pack taken
//! while the block was borrowed must not reach a file after the restore either: [`Guard::tainted`] says that the
//! game's save buffer holds such a pack, and the writers stay refused until the game packs its own block again.

use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use serde_json::json;

/// `gNeedAutoSave`: a map entry packed an autosave that waits to be written.
const NEED_AUTO_SAVE: u32 = 0x023c_bebc;
/// `AutoSave_DebugSave(x)`: writes the waiting autosave; 0 written (the prompt shows), -1 not.
const AUTO_SAVE: u32 = 0x0064_7e10;
/// `SaveDataPreDebugSave(pack)`: copies the map entry's pack to the autosave's buffer.
const PRE_DEBUG_SAVE: u32 = 0x0064_84d0;
/// `debugSave(slot, buf, size)`: writes `NN.SAV`; 0 written, -1 not.
const DEBUG_SAVE: u32 = 0x0064_6df0;
/// `SaveDataManager_debugSave_Internal(size, buf)`: the autosave's file; its caller reads 0 as written.
const AUTOSAVE_WRITER: u32 = 0x006f_0510;
/// `SaveDataMachine_WriteFile(row)`: the save menu's slot, called every frame in the save machine's state 4.
const MENU_WRITER: u32 = 0x006f_0860;
/// `MenuSave_PackSave(out, save, slot)`.
const PACK_SAVE: u32 = 0x008b_3e60;
/// `g_SaveFileBuffer`: where the game packs what its own writers write.
const SAVE_FILE_BUFFER: u32 = 0x0159_7f70;
/// `g_SaveMachineState`; 6 is where Cancel in the save list goes (the menu closes).
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_MACHINE_CLOSE: u32 = 6;

/// What a refused save says to the player.
pub(crate) const REFUSED: &str = "Saving is off during a shared battle.";

/// Everything that can write a save, or that leads to one.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Writer {
    /// FFXU's own packs: Save anywhere, quick save, the save screen, the export, the autosave copies.
    Pack,
    NeedAutoSave,
    AutoSave,
    PreDebugSave,
    AutosaveFile,
    MenuSlot,
    DebugSave,
}

impl Writer {
    #[cfg(test)]
    const ALL: [Self; 7] = [
        Self::Pack,
        Self::NeedAutoSave,
        Self::AutoSave,
        Self::PreDebugSave,
        Self::AutosaveFile,
        Self::MenuSlot,
        Self::DebugSave,
    ];

    fn name(self) -> &'static str {
        match self {
            Self::Pack => "save pack (FFXU)",
            Self::NeedAutoSave => "gNeedAutoSave",
            Self::AutoSave => "AutoSave_DebugSave",
            Self::PreDebugSave => "SaveDataPreDebugSave",
            Self::AutosaveFile => "autosave file",
            Self::MenuSlot => "save menu slot",
            Self::DebugSave => "debugSave",
        }
    }

    fn bit(self) -> u8 {
        1 << self as u8
    }
}

/// The writer guard (apart from the game, so it can be tested).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Guard {
    /// The live block is not the player's.
    borrowed: bool,
    /// The game's save buffer holds a pack of a borrowed block.
    tainted: bool,
    /// The writers refused in this shared battle ([`Writer::bit`]); each is logged once.
    refused: u8,
}

impl Guard {
    const CLEAR: Self = Self { borrowed: false, tainted: false, refused: 0 };

    /// A new shared battle: its refusals are logged again.
    fn borrow(&mut self) {
        self.borrowed = true;
        self.refused = 0;
    }

    /// Whether `writer` is refused now, and whether that is its first refusal in this battle.
    fn refuse(&mut self, writer: Writer) -> (bool, bool) {
        // FFXU packs the live block itself, so an old pack in the game's buffer is nothing to it.
        let refused = self.borrowed || (self.tainted && writer != Writer::Pack);
        let first = refused && self.refused & writer.bit() == 0;
        if refused {
            self.refused |= writer.bit();
        }
        (refused, first)
    }

    /// The game packed the live block; `buffer`: into the buffer its writers write. Only a pack of the player's
    /// own block there takes the mark away.
    fn packed(&mut self, buffer: bool) {
        if self.borrowed {
            self.tainted = true;
        } else if buffer {
            self.tainted = false;
        }
    }
}

static GUARD: Mutex<Guard> = Mutex::new(Guard::CLEAR);

fn guard() -> MutexGuard<'static, Guard> {
    GUARD.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Whether the live block is borrowed.
pub(crate) fn borrowed() -> bool {
    guard().borrowed
}

/// What the frontend has not been told yet, oldest first.
static EVENTS: Mutex<Vec<serde_json::Value>> = Mutex::new(Vec::new());

fn events() -> MutexGuard<'static, Vec<serde_json::Value>> {
    EVENTS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// The events since the last call as a JSON array; `take` gets the text and says whether it could keep it (the
/// events stay otherwise). `None` when there are none.
pub(crate) fn take_events<R>(take: impl FnOnce(&str) -> (bool, R)) -> Option<R> {
    let mut held = events();
    if held.is_empty() {
        return None;
    }
    let (kept, r) = take(&serde_json::Value::Array(held.clone()).to_string());
    if kept {
        held.clear();
    }
    Some(r)
}

/// Whether `writer` must not write now; its first refusal in a battle is logged and told to the frontend.
pub(crate) fn refuses(writer: Writer) -> bool {
    let (refused, first) = guard().refuse(writer);
    if first {
        ffx_host::log::note(&format!("ffx save-borrow: refused {}", writer.name()));
        events().push(json!({"kind": "refused", "writer": writer.name(), "text": REFUSED}));
    }
    refused
}

/// Hooks every writer. After `guard::register`, so that a refusal comes before its backup of the slot.
pub(crate) fn register(table: &mut Table) {
    assert!(table.chain(AUTO_SAVE, Link::Rust(auto_save)));
    assert!(table.chain(PRE_DEBUG_SAVE, Link::Rust(pre_debug_save)));
    assert!(table.chain(DEBUG_SAVE, Link::Rust(debug_save)));
    assert!(table.chain(AUTOSAVE_WRITER, Link::Rust(autosave_file)));
    assert!(table.chain(MENU_WRITER, Link::Rust(menu_slot)));
    assert!(table.chain(PACK_SAVE, Link::Rust(pack_save)));
}

fn auto_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::AutoSave) {
        return Ret::eax(u32::MAX);
    }
    next.call(exec, args)
}

fn pre_debug_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::PreDebugSave) {
        return Ret::eax(0);
    }
    next.call(exec, args)
}

fn debug_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::DebugSave) {
        return Ret::eax(u32::MAX);
    }
    next.call(exec, args)
}

fn autosave_file(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::AutosaveFile) {
        return Ret::eax(1);
    }
    next.call(exec, args)
}

fn menu_slot(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::MenuSlot) {
        // The machine would call again every frame: it closes the menu instead, as Cancel does.
        exec.mem().write(SAVE_MACHINE_STATE, SAVE_MACHINE_CLOSE);
        return Ret::eax(0);
    }
    next.call(exec, args)
}

fn pack_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    // FFXU's own packs go to scratch memory and say nothing about the game's buffer.
    guard().packed(args.arg(Conv::Cdecl, 0) == SAVE_FILE_BUFFER);
    next.call(exec, args)
}

/// Every update, on the game's thread: no autosave waits while the block is borrowed.
pub(crate) fn observe(exec: &mut Exec) {
    if borrowed() && exec.mem().read::<u32>(NEED_AUTO_SAVE) != 0 {
        refuses(Writer::NeedAutoSave);
        exec.mem().write(NEED_AUTO_SAVE, 0u32);
    }
}

/// The game stopped: nothing is borrowed any more.
pub(crate) fn reset() {
    *guard() = Guard::CLEAR;
    events().clear();
}

/// Self-checks only: the guard as a borrow sets it, until the game stops.
pub(crate) fn hold_for_self_check() {
    guard().borrow();
}

/// Self-checks only: calls each of the game's own writers once, as the game does, with a pack of the live block
/// in its buffers. The save machine's words are put back. What each returned, for the request results.
pub(crate) fn call_writers_for_self_check(exec: &mut Exec) -> Result<String, String> {
    /// `[0x00ce81f0]` the autosave's buffer; the save machine's buffer, size, timer and "list is full".
    const AUTOSAVE_BUFFER: u32 = 0x00ce_81f0;
    const MACHINE_BUFFER: u32 = 0x00ce_7308;
    const MACHINE_SIZE: u32 = 0x00ce_7304;
    const MACHINE_TIMER: u32 = 0x00ce_72e4;
    /// `TkMenuPreSave()`: packs the live block into `g_SaveFileBuffer`.
    const PRE_SAVE: u32 = 0x008b_50b0;
    const SIZE: u32 = 0x6900;
    let call = |exec: &mut Exec, name: &str, target: u32, args: &[u32]| {
        exec.call_cdecl(target, args).map_err(|e| format!("{name}: {e}"))
    };
    call(exec, "TkMenuPreSave", PRE_SAVE, &[])?;
    call(exec, "SaveDataPreDebugSave", PRE_DEBUG_SAVE, &[SAVE_FILE_BUFFER])?;
    let auto = call(exec, "AutoSave_DebugSave", AUTO_SAVE, &[0])?;
    let buffer = exec.mem().read::<u32>(AUTOSAVE_BUFFER);
    let file = call(exec, "autosave file", AUTOSAVE_WRITER, &[SIZE, buffer])?;
    let debug = call(exec, "debugSave", DEBUG_SAVE, &[1, SAVE_FILE_BUFFER, SIZE])?;
    let words = [SAVE_MACHINE_STATE, MACHINE_BUFFER, MACHINE_SIZE, MACHINE_TIMER];
    let before = words.map(|a| exec.mem().read::<u32>(a));
    for (a, v) in words.into_iter().zip([4, SAVE_FILE_BUFFER, SIZE, 0]) {
        exec.mem().write(a, v);
    }
    let menu = call(exec, "save menu slot", MENU_WRITER, &[0]);
    let state = exec.mem().read::<u32>(SAVE_MACHINE_STATE);
    for (a, v) in words.into_iter().zip(before) {
        exec.mem().write(a, v);
    }
    menu?;
    Ok(format!(
        "save writers: auto {} file {} debug {} menu state {state}",
        auto.cast_signed(),
        file.cast_signed(),
        debug.cast_signed()
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_borrowed_block_refuses_every_writer_and_a_clear_guard_none() {
        let mut g = Guard::CLEAR;
        for w in Writer::ALL {
            assert_eq!(g.refuse(w), (false, false), "{w:?}");
        }
        assert_eq!(g, Guard::CLEAR);
        g.borrow();
        for w in Writer::ALL {
            assert_eq!(g.refuse(w), (true, true), "{w:?}: the first refusal is logged");
            assert_eq!(g.refuse(w), (true, false), "{w:?}: once per battle");
        }
        g.borrow();
        assert_eq!(g.refuse(Writer::MenuSlot), (true, true), "a new battle");
    }

    #[test]
    fn a_pack_of_the_borrowed_block_is_never_written_later() {
        let mut g = Guard::CLEAR;
        g.borrow();
        g.packed(false);
        g.borrowed = false;
        assert!(g.refuse(Writer::AutoSave).0);
        assert!(g.refuse(Writer::AutosaveFile).0);
        assert!(g.refuse(Writer::MenuSlot).0);
        assert!(!g.refuse(Writer::Pack).0, "FFXU packs the live block, which is the player's again");
        g.packed(false);
        assert!(g.refuse(Writer::AutoSave).0, "a pack somewhere else leaves the buffer as it is");
        g.packed(true);
        for w in Writer::ALL {
            assert!(!g.refuse(w).0, "{w:?}: the game packed the player's own block");
        }
    }
}
