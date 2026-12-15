ready 96167aa3f

# B370 primer-nits: report

Branch `lane/primer-nits`, three commits on `ede1774f1` (this report is the fourth).

| commit | what |
| --- | --- |
| 52c2b28ff | the two tests and the seam that measures a toast (PickupFeed.TextMaxWidth, RowTextWidth) |
| 93da24bcb | (a) cheat refusals toast the reason first; counts match |
| 96167aa3f | (b) one list of the no-game maps in cheats.rs |

Paths under `runs/` and `live/` are in `.scratch/primer-nits/`.

## (a) The refusal toast: 93da24bcb

**Where the text lives.** Not in Lua. `primer-helper/main.lua` calls
`ffxu.cheats.learn_primers` and the host (C#, `ModHost.Api18.cs`) wrote the toast:
`{mod}: {what} refused: {reason}`. AP, items and airship cheats had the same line.

**What was wrong, measured.** A pickup feed row shows 380 px of 19 px text. On the old host
(93da24bcb reverted without a commit, tests as committed; `runs/fail-first-a.log`, `.xml`):

- `Primer Helper: learn 25 primers from my saves refused: cheat mods are off (Settings › Mods › Allow cheat mods)`
  is 1076 px bold: cut to `Primer Helper: learn 25 primers from …`, and 25 is the union of the saves where the
  button says `Learn all primers from my saves (23)`. Same from the window's button and Esc › Mods.
- `Primer Helper: learn all 26 primers refused: …` 960 px; `… learn primers from my saves refused: no saves were
  scanned yet` 764 px.
- The other cheats with cheats off: AP 977 px, items 938 px, airship 1010 px, primers 929 px.

**What changed.**

- One helper, `ModHost.CheatRefusalToast(modName, reason)` and `RefuseCheat`: every refused cheat (AP, items,
  airship, primers; before the grant is queued and when the game thread answers no) toasts the mod's name, then
  the reason. The log line and the answer to the mod keep the whole reason (`cheat learn 18 primers from my saves:
  refused: cheat mods are off (Settings › Mods › Allow cheat mods)`).
- A reason too long for the line is said short in the toast only: cheat mods off `cheats are off`; the Primer
  Helper's own three (`no saves were scanned yet`, `your saves hold no primers`, `your saves hold no primer you do
  not know yet`) become `no saves scanned yet`, `no primers in saves`, `nothing new in saves`. The strings a mod
  gets back are unchanged (now named consts: `ModHost.NoScanReason` …).
- The "scanned" ask counts the primers the saves hold and the player does not know yet, as its button does.
- `PrimerHelperSelfTest` step 4 wants the new toast and measures it on the live feed.
- `docs/modding.md`: toasts are one line (about 37 characters in bold), refusals' toast form, the tests.

**Why "cheats are off" and not the brief's wording.** Widths as the test's feed row draws them, bold (row: 380 px).
First row: `runs/fail-first-a.xml`. The other rows were measured by a scratch revision of the test that tried the
candidates (`runs/candidates.xml`; the committed test measures only the last row):

| toast | Primer Helper | Grant AP & Spheres | Airship Helper |
| --- | --- | --- | --- |
| turn on Allow cheat mods | 392 px (cut) | 449 px (cut) | 396 px (cut) |
| cheat mods are off | 326 px | 382 px (cut) | 330 px |
| allow cheat mods | 312 px | 369 px | 316 px |
| cheats are off | 279 px | 335 px | 283 px |

The three bundled cheat mods leave the cheat refusal to the host, so the longest name decides.

**Tests that failed first** (`runs/fail-first-a.xml`: 0 passed, 2 failed):
`ModdingTests.Api18PrimerHelperToastsLeadWithTheReasonAndCountAsTheirButtonsDo` (the cheats-off toasts above, and
"cheat learn 25 primers from my saves: refused: …" where the button says 23) and
`ModdingTests.EveryCheatRefusalToastLeadsWithTheReasonAndFitsThePickupFeed` (the four cheats' old toasts).
Green after: `runs/fix-run-3.xml` (2 of 2), `runs/full.xml`. After the fix, with cheats off: 279 / 335 / 283 px;
`no saves scanned yet` 349 px (`no saves were scanned yet` was 403 px), `nothing new in saves` 347 px,
`no primers in saves` 331 px.

Reasons that still end in an ellipsis, on purpose (reason first; the test only checks their text):
`not while a save is written or loaded` 496 px, `8 grants are already waiting for the game` 490 px, the mod.toml
reason 718 px (`runs/candidates.xml`).

**Lua.** Nothing was exposed to Lua: the text lived in the host, and the mod's own toast (a refused scan) already
led with the reason (331 px). `main.lua` is unchanged.

## (b) One no-game map list: 96167aa3f

`cheats.rs` had `map == 0 || map == 23 || map == 0x15c || map == 0x15d` five times (two readers, two gates and the
tests' twin). Now `NO_GAME_MAPS` (from `map_jump`'s TITLE/OPENING/ATTRACT names) and `no_game_map(map)`; the test
loops share one literal, and a new test pins the list to `[0, 23, 0x15c, 0x15d]`. No behaviour change: the same
four numbers. The pin test cannot fail first (it names the new list); what says the gates still refuse these maps
is 0b1b5b69c's `every_cheat_gate_refuses_every_no_game_map`, unchanged and green after the change.

Other native lists that share some of these maps are not this gate and are left alone: `map_jump.rs:379` (the jump
gate: title, opening, attract, already by name), `abi/saves/load.rs:14` (`OPENING`: a save's own stored room),
`abi/saves.rs` eligibility (title only), `cutscene_skip.rs:82` (`NEVER_PRESS_MAPS`: title, 0x15c, Blitzball).
`calc_element.rs`'s 0x15c is a struct offset.

## Checks (all on 96167aa3f)

- `tools/native.sh clippy`: clean (`runs/native-clippy.log`).
- `tools/native.sh test linux`: `NATIVE TEST OK`, 838 passed, 0 failed (`runs/native-test.log`).
- `tools/unity.sh check`: `FFXU compile ok` (`runs/check-final.log`).
- `tools/unity.sh test EditMode "Modding|Cheat|Primer"`: 182 tests, 181 passed, 0 failed, 1 skipped
  (`PrimerScanTimeOnTheDeveloperSaves`, wants FFXU_PRIMER_SCAN_DIR) (`runs/full.xml`).
- Live, one x-boss run on developer save 32: `tools/unity.sh build linux64` (0 errors), `tools/xleft.sh --host x-boss
  sync` (96167aa3f), `run --headless --timeout 240 -- --selftest-primer-helper --devsave=32 --mods --assume-focus`:
  exit 0, `ffx selftest primer-helper: PASS`. Buttons `Learn all primers from my saves (18)` and `Learn all 26 (19
  left)`; log `cheat learn 18 primers from my saves: refused: …`; toast `Primer Helper: cheats are off` (274 px of
  380 on screen). Picture: `live/primer-helper-02-refused.png` (1280×720; I looked at it: the toast shows whole).
  Box cleaned after (`clean --all`).

## Slips on the way

The first two Unity runs failed on my own code (the seam's `MeasureMode` is nested in `VisualElement`; a missing
`using` for `FontAsset`), fixed by amending the test commit, so 52c2b28ff compiles. The first fail-first run of the
Primer Helper test stopped in my helper (it wanted `(digits)`; the button says `(24 left)`); after the fix I took
the fail-first evidence again on the old host (above). Not touched: (c), the scan or grant logic.

## Leftovers in .scratch/primer-nits

7.8 MB, ignored by git except this report: `PROMPT.md`, `runs/` (logs and results XML named above), `live/` (three
pictures and the run log). The worktree's `.build/` is removed; the box is clean.
