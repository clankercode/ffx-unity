land
reviewed head 1c82338e0

# B335 cloister-doc — Independent Review

Reviewed the writer's ready head `f2d778c63` (report `56aa378a3`) and fixed every factual error,
omission, and resolvable open question across `docs/cloisters/*.md` and
`docs/upstream/ffx-wasm-cloister-skip.md` in eight atomic commits (`c693b0cb4` through `1c82338e0`).

## What was checked

- **Code:** `native/ffx-unity-core/src/cloister.rs`, `native/ffx-unity-core/src/abi/cloister.rs`,
  `native/ffx-unity-core/src/game.rs`, `Runtime/UI/Cloister/{CloisterRules.cs,CloisterView.cs,
  CloisterManualSelfTest.cs}`, `Runtime/UI/CutsceneSkip.cs`, `Runtime/FfxuKeys.cs`,
  `Runtime/GameInput.cs`, `Runtime/Debug/TestHelper/CloisterSites.cs`,
  `Tests/EditMode/CloisterSkipTests.cs`. Verified all 162 `file:line` citations.
- **Addresses and opcodes:** verified every cited `FFX.exe` VA and symbol name against
  `upstream/ffx-rust/symbols/ffx.sym` and `upstream/ffx-rust/crates/ffx-script/src/opcode.rs`.
- **Shipped game data (read-only via `ffx` CLI and `small-fixes/asm/`):**
  - `eventid.bin` and VBF `/event/obj/` paths for every referenced map ID and `g_EventName`.
  - Kernel tables (`takara`, `buki_get`, `item`) for all 7 chests (`#15`, `#19`, `#102`, `#209`,
    `#217`, `#484`, `#485`).
  - Full event-script disassemblies for all six cloisters (`bsyt0100`, `klyt1000`, `djyt0600`,
    `mcyt0500`, `bvyt1100`, `dome0700`), Baaj Temple (`bjyt1000`), and adjacent rooms (`bsyt0500`,
    `klyt1100`, `djyt0700`, `mcyt0200`, `bvyt1200`, `dome0100`, `dome0200`, `dome0300`), plus
    all-script scan for entrances into all trial and adjacent rooms.
  - Raw `.ebp` bytecode offsets for `bsyt0100 w0 e53` (`0x975`, `0x9d5`, `0x9d8`),
    `djyt0600 w24 e2` (`0xbac7`, `0xbad6`, `0xbae5`), and `mcyt0500 w19 e2` (`0xd13b`, `0xd14a`,
    `0xd159`).
- **Lane briefs, landed notes, and owner checks:** `B33`, `B38`, `B139`, `B268`, `B301`, `B306`,
  `B321`, `docs/lanes/OWNER-CHECKS.md`, `docs/dev-tools.md`, `docs/upstream/README.md`, and
  `docs/upstream/ffx-wasm-cloister-skip.md`.
- **Checks run on `1c82338e0`:**
  - `awk 'length>120' docs/cloisters/*.md`: empty (0 violations).
  - Relative link check across `docs/cloisters/*.md`, `docs/upstream/ffx-wasm-cloister-skip.md`,
    `docs/upstream/README.md`, `docs/dev-tools.md`: 55/55 links resolve.
  - `file:line` citation check: 162/162 valid.
  - `python3 -I tools/check-privacy.py`: `privacy: clean`.
  - No live player run was needed; code, `ffx.sym`, `eventid.bin`, kernel tables, and bytecode
    settled every point definitively.

## Errors found and fixed (one commit per fix)

1. **`c693b0cb4` — Besaid (`docs/cloisters/besaid.md`):**
   - **Wrong map 103 script name:** `besaid.md` named map 103 `bsyt0300` (copied from an older
     lane note). `eventid.bin` and `bsyt0500.asm` confirm map 103 is `bsyt0500` (`bsyt0300` is map
     146).
   - **Unresolved stall cause (`0x9d8`) and missing VAs:** decoded `bsyt0100.ebp` `w0 e53` (`0x975`):
     `w30 e5` queues `w0 e53` at level 3 and waits on `op_77(0, 53)`, and `w0 e53` blocks at
     `0x9d8` on `Native_MoveWait` (`0x001a`, VA `0x008579a0`) after `Native_MoveStart` (`0x0018`
     at `0x9d5`). Filled `Native_0132_WorkerTriggerSetActive` (`0x0085fe30`), initial
     `Native_00be_CtrlSetBit7(0)`, `req0` (`0x00867230`), room 122 entrance 0 (`bsyt0000`/`bsyt0001`),
     `takara #15` (`buki_get #5`), and exact fallback write order (`TkSetEventJump` -> story -> fade).
2. **`365654572` — Kilika (`docs/cloisters/kilika.md`):**
   - Filled map 44 script name (`klyt0900`) and room 108 entrance 0 (`klyt0900 w20 e6`).
   - Added omitted state writes/calls in `klyt1000 w37 e4` (`Native_FadeOut(60)`,
     `Native_01f8_MusicFadeOutTrack`, `Native_WaitFrames_0000(60)`, `Native_SetMapFadeFrames(0)` ->
     `+0x12=0`, `Native_SetMapFadeType(0)` -> `+0x11=0`), `req0`/`reqe0` VAs, `takara #19`
     (`buki_get #6`), and B139 `--selftest-cloister-manual` verification.
3. **`4034becfb` — Djose (`docs/cloisters/djose.md`):**
   - Filled map 81 script name (`djyt0300`) and room 214 entrance 0 (`djyt0300 w40 e4`).
   - Added omitted fade writes in `w66 e4` (`+0x12=15`, `+0x11=0`) and `w6 e6` VAs.
   - Confirmed `0xbad6` directly from `djyt0600.ebp` bytecode (entry at `0xbac7`, guard `0xbad6..0xbae4`,
     body `0xbae5`).
   - Resolved `g_SaveData + 0x47a` (`st0 +0x28e`, `v3`): used only in `djyt0600`, cleared to 0 on
     room entry (`w0 e0`), set to 1 by `w44 e5` when opening the first-room door, and read by
     `w22`/`w50`/`w51` to disable first-room triggers; safe for the skip to leave untouched.
   - Added `req0` VA and `takara #484` (`kind=2`, item `0x2059`).
4. **`8d501261c` — Macalania (`docs/cloisters/macalania.md`):**
   - **Wrong story-write claim:** commit `f2d778c63` stated "`w35 e4` itself writes no story".
     `mcyt0500.asm:30670-30675` inside `w35 e4` explicitly executes `if story < 1550: story = 1550`.
     Corrected the text (the three other `1550` writes in `w0 e0` are debug-jump entry branches).
   - Filled map 153 script name (`mcyt0000`) and all map 106 / 153 entrances.
   - Added omitted fade writes in `w44 e4` (`+0x12=15`, `+0x11=0`), `req0` VA, `takara #485`
     (`kind=2`, item `0x205e`), and noted the shared 3-branch template (`popb = 41 -> bit 0x08`).
5. **`08727fc76` — Bevelle (`docs/cloisters/bevelle.md`):**
   - **Wrong `bvyt1200 w22 e1` jump and save write:** `bevelle.md` claimed the `story < 2145`
     branch set bit `0x02` in an unknown save byte and called `Native_010c_MapChangeDefault(255, 0)`.
     `bvyt1200.asm:6951-7504` proves the `< 2145` branch writes `story = 2145`, fade `0, 0`, and
     jumps to map `227` (`bvyt1300`, entrance 0); the bit `0x02` write and map `255` (`hiku0801`)
     jump at `L8158-8172` belong to a separate endgame `story = 2970` revisit branch.
   - Filled event name `bv/bvyt1100`, map 182 entrances, omitted fade/wait calls in `w56 e4`,
     `req0` VA, `takara #217` (item `0x2055`), and `takara #102` (`buki_get #33`).
6. **`c13727ee2` — Zanarkand (`docs/cloisters/zanarkand.md`):**
   - Filled all scripts/entrances leading into map 320 (`dome0100` ent `0`/`3`, `dome0200` ent `1`,
     `dome0300` ent `1`).
   - Added omitted fade writes in `w42 e4` (`+0x12=15`, `+0x11=0`), `w32 e2` `MinimapSetForceDraw`
     calls and `takara #209` (`buki_get #60`), noted `w9 e11` enables the Save Sphere in `w39 e46`,
     and added `req0`/`reqe0`/`Native_MenuOpen_Result` VAs.
7. **`3c78d3f36` — Overview (`docs/cloisters/README.md`):**
   - **Missing B139 manual path & stuck-input fix:** added dedicated subsection under section 2
     (plus pitfall #10 and checklist item #3) documenting Choice 3 ("Play it myself"), input
     withholding (`WithholdUntilReleased` / `BlockHeldInput`), the B139 root causes (off-screen UI
     Toolkit focus steal + `OwnKey` in `BlockHeld`) and fixes (`FfxuKeys.ShouldRejectFocus`,
     `IsElementVisibleOnScreen`, `BlurHiddenFocus`, B306 field-menu audit, `--selftest-cloister-manual`).
   - **Misleading `AtelFetchStackInteger` (`0x2b`) description and missing `ffx.sym` names/VAs:**
     corrected `0x2b` to top-of-stack integer peek used for array-index reuse in `v[0] |= mask`,
     added exact `ffx.sym` names (`g_AtelMenuExecStatus`, `g_AtelMsgWindows`, `g_BtlStatus`,
     `g_FFEscMenu`, `Native_WaitFrames_0000`, `Script_OpReq`/`ReqSw`/`ReqEw`, `Native_MoveStart`/
     `MoveWait`, `Native_015e_MinimapSetForceDraw`, `Native_010c_MapChangeDefault`,
     `Native_MapSpriteWait`, `Native_4006_FadeInWhite`, `Native_ChrHide`, `Native_MenuOpen_Result`),
     plus exact Esc menu closed check (`*(+0x70)==0 && *(i32*)(+0xe4)<0`) and `player_control` bit.
   - Expanded section 11 into an explicit Port checklist with `takara` / item / `buki_get` IDs and
     updated section 12's superseded notes.
8. **`1c82338e0` — Upstream comparison note (`docs/upstream/ffx-wasm-cloister-skip.md`):**
   - Marked the B38 Macalania live bullet explicitly superseded by B268/B301 and added the current
     `w19 e2 -> w44 e4` (`room 239 -> 106`, story kept at `1545`/`1550`) live result.
   - Linked to `docs/cloisters/README.md` and recorded the owner's 2026-12-14 confirmations for
     Baaj/Anima (`OWNER-CHECKS.md` item 35) and Zanarkand/Spectral Keeper (item 291).

## Writer's open points — settled

- **Macalania `w44 e4` vs `w35 e4`/`w45 e4`:** settled in favor of `w44 e4` alone (`1542..1557`),
  and fixed `macalania.md`'s false statement that `w35 e4` wrote no story (`mcyt0500.asm:30670-30675`
  writes 1550 inside `w35 e4`).
- **Zanarkand `w42 e4` + map 317 vs `w33 e2` + map 318:** confirmed `w42 e4` + map 317 at story
  2775 (Spectral Keeper intact).
- **Opcode `0x79`:** confirmed `Script_Op79` (`0x00870d30`) sets the worker's trigger-entry table
  to entry 6.
- **Entrances and script names:** all resolved from `eventid.bin` and full `.asm` scan (Besaid 122
  ent 0, map 103 `bsyt0500`; Kilika map 44 `klyt0900`, 108 ent 0; Djose map 81 `djyt0300`, 214 ent
  0; Macalania map 153 `mcyt0000`, 106/153 entrances; Bevelle `bv/bvyt1100`, map 182 entrances;
  Zanarkand 320 entrances from 316/317/318).
- **Missing VAs, Besaid `0x9d8`, Djose `0xbad6` & `+0x47a`, Bevelle `w22 e1`, `takara` IDs:** all
  settled from `ffx.sym`, `.ebp` bytecode, and kernel tables.

## What stays unknown / intentionally omitted

- Presentation-only scene natives (camera, model, motion, sound, message formatting) are summarized
  rather than given per-call VA tables, as they perform no save or map-transition writes.

## Follow-ups

None blocking. Ready to land.
