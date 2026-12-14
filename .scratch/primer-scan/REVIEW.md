land with follow-ups
reviewed head 0b1b5b69c

# B365 primer-scan: independent review (Opus, high)

Lane head reviewed: d378bfdfe, merged with ffxu-dev in a9c260078. OWNER-CHECKS conflict: 331 (B366) kept, then 332,
before `## Done`. Review fixes on top: 3b9f5ea42 and 0b1b5b69c.

## Findings

1. **The field is right; no blocker.** Checked read-only against three sources:
   - ffx-rust `crates/ffx-harness/src/saves.rs` (`b(0x3d10, 4, "unlocked_primers")`).
   - `tolib::collect_bit`, which sets a bit only for n ≤ 0x19.
   - `tk_ms_important_set`, which sets the key item and then calls `TOSetCollectBit` only when n − 0xa004 ≤ 0x19.

   The word is `g_SaveData + 0x3d10` = save `+0x3d50` = `0x011307a0`. Bit n is Primer n+1. Nothing can touch bits
   above 25:
   - `check_primer_request` refuses any bit outside `0x03ffffff`.
   - The game's own routine ignores n > 0x19.
   - The native test checks every bit of the save after a grant.
   - All 110 developer saves hold no bit above 25 (`developer_saves_keep_the_primer_bits_at_0x3d50`).

2. **Native safety: OK.**
   - **The write.** It goes only through the game's `TkMsImportantSet(0xa004 + bit)`, the same call a pickup makes:
     the key item plus the letter bit. It runs once per missing letter, at the frame boundary.
     `learning_a_primer_is_its_pickup_and_changes_nothing_else` diffs all of memory.
   - **The achievement call.** Inside the routine it checks that saving is on, then returns without writing anything
     when Steam is absent.
   - **Primers-found counter.** `AlBhedPrimersFound` (+0xc4c) is left alone. The game's own compilation-sphere merge
     doesn't update it either, so this matches the game.
   - **Refusals.** The native side refuses with no game loaded (checked before queuing and again at the gate), in
     battle, on the sphere grid, during save transfer, during a room change and with a bad mask. Cheats-off is refused
     on the C# side (`CheatGate`), before anything is queued.
   - **Reads and ABI.** Reads go through bounds-checked `Source`, the result text goes through `write_text(buf, cap)`,
     and the ABI sizes are asserted on both sides.
3. **Defect, fixed (3b9f5ea42): the scan trusted corrupt saves.**
   - **Problem.** `PrimerScanner` read the 4-byte primer word from any file of the right size and never checked the
     save's CRC. A torn write, disk error or hand edit leaves a full-size file whose word is noise. "Learn all
     primers from my saves" would then grant letters no loadable save holds. The lane's own test helper wrote saves
     with bad CRCs, which hid this.
   - **Fix.** Each save is now read once into a reused 0x6900-byte buffer and kept only when `SaveLibrary.IsGood`
     holds. The cost is about 26 KB per save off the main thread: 4 saves took 26 ms live, the same as the lane's
     4-byte read.
   - **Test.** `PrimerScanSkipsFullSizeSavesWhoseCheckWordIsWrong` failed on the lane's scanner, which listed 3 saves
     instead of 1. It passes after the fix. The test helper now stamps the CRC.
   - **Text.** `BytesRead`, docs/modding.md, main.lua and owner check 332 no longer say "4 bytes a save".
4. **The rest of the scan: OK.**
   - **Coverage.** Both books, whatever the slot number (200, 250, 472 and 1000 are tested), both autosaves and the
     quick saves.
   - **Threading.** `Task.Run` on `SaveLibrary._gate`, which the save UI shares. Never on the main thread.
   - **One scan at a time.** `ModRuntime` refuses a second scan while one runs, so the reused buffer is never shared.
     One `PrimerScanner` per scan, so no allocation per frame.
   - **Bad files.** Short, unreadable and now corrupt files are skipped, never thrown.
   - **Skipping `.bak` is right.** A `.bak` is the last good copy of a slot that still exists, and `Repair` restores
     from it. Scanning it would count the same save twice, or count a state the player has already overwritten.
5. **API 18 and the Lua mod: OK.**
   - **The cheat gate.** `learn_primers` calls `CheatGate(m)` first: the manifest `cheats = true` flag, which Lua can't
     change, and then the owner's Allow cheat mods setting. A non-cheat mod is refused with a reason (tested in
     `ModdingApi18Tests`).
   - **The read-only calls** (`ffxu.primers.count/known/list/scan/last`) carry no gate and suit any mod. Tables are
     read-only and cached by mask.
   - **B62 limits.** Callbacks run on the main thread under `EventBudgetMs`. Pending grants are capped per mod.
   - **Per-frame work.** The window builds no strings per frame. `ModWindows.PlaceUnderFront` runs each frame while
     the sphere is open but returns early once placed.
   - **Lua first.** Only the scan, the gate and the native write sit in C#, where they belong. The panel and its logic
     are already in Lua (`primer-helper/main.lua`), so nothing more should move to Lua.
6. **Fix the class (0b1b5b69c, test only).** The other `ffxu.cheats` writes are `grant_ap`, `grant_items`,
   `unlock_airship` and the dev clear. They and `read_airship_destinations` share `gate_inner`, which refuses maps 0,
   23, 0x15c and 0x15d with "no game is loaded". Their tests pinned only map 23.
   `every_cheat_gate_refuses_every_no_game_map` now walks every gate and reader over all four maps. It passes; there
   was no code bug. The map list is still copied five times in cheats.rs (follow-up b).
7. **Looked at the pictures myself** (x-left, 1920x1080):
   - **Panel.** Top right, title "Al Bhed Primers (7/26)". It shows the missing numerals, rows "Save 250 (18)" and
     "Autosave (2)", the selected save's letters, the buttons and the cheat hint. Nothing clips.
   - **After the grants.** The title goes to 25/26, then 26/26 with "All 26 primers known."
   - **Nit (follow-up a).** The cheats-off refusal toast is cut to "Primer Helper: learn 25 primers from …", so the
     reason only shows in the panel's footer. It also says 25 while the button says 18: the toast counts the union,
     the button counts the missing letters.

## Fixes

- 3b9f5ea42 `lane(primer-scan): skip saves whose check word fails in the scan`: fix plus a fail-first test.
- 0b1b5b69c `lane(primer-scan): pin every cheat gate to every no-game map`: class test only.

## Checks (on 0b1b5b69c)

- `tools/native.sh clippy`: exit 0.
- `tools/native.sh test linux`: core 736 passed, 0 failed, 2 ignored on the merge. The new class test passes.
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Modding|Cheat|Primer|AlBhed|SaveLoad"`: 181 total, 180 passed, 0 failed, 1 skipped
  (the developer-save timing test; its folder is not loose on this box).
- Fail-first: the new scan test failed on the lane's scanner (3 saves listed, expected 1).
- Live run on x-left: `--selftest-primer-helper --devsave=32 --mods`, developer save 32 and test saves the run wrote
  only. PASS:
  - Scanned 4 saves in 26 ms (107,520 bytes).
  - Cheats-off was refused cleanly and the letters didn't change.
  - Learned 18 from the saves (25/26), then all 26.
  - Quick save Q-1 holds 0x3ffffff, and a reload keeps all 26.
  - log-scan found 0 exceptions.
- Sweep `7 15 27` on x-left: 3/3 PASS, 3 exact map/update matches, mean RGB difference 6.9 / 9.3 (median / worst).
- Both boxes cleaned (`--host x-left clean --all`, `--host x-boss clean --all`).

## Follow-ups

a. The refusal toast is cut before the reason. Shorten it ("Primer Helper: cheat mods are off") or let toasts wrap.
   Its count should also match the button.
b. Put the no-game map list (0, 23, 0x15c, 0x15d) behind one `no_game_map(map)` helper in cheats.rs. It is copied
   five times; the new test guards it for now.
c. The developer-save timing test is skipped unless `FFXU_PRIMER_SCAN_DIR` points at loose saves. The native test
   reads them from the archive. A C# path to the same archive would keep the timing in CI.

## Owner check

332 stays as written: try Primer Helper on the compilation sphere's own screen, and check an Al Bhed line after the
grant. Neither can be reached from a developer save. The text now says damaged saves are skipped.
