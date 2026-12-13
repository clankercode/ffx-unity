land with follow-ups
reviewed head ac39fda5d
Review fixes cead2dc74, ae1877d53, 234738871; ffxu-dev merged at c337e14ad (5efa84b95) and 04c3fccb9 (5718a7a40).
Checks ran on the merged heads. Reviewer: Opus, high effort.

## Findings and fixes (one commit each, each with a test)

1. **Leak, fixed: cead2dc74.** `HelpDiagramCache` kept every uploaded diagram texture until the game quit. Closing
   the page or changing room did not free them. `ArenaPage.Show(false)` now clears the article image and calls
   `_diagrams.Clear()` (`ArenaPage.cs:352`). `Clear()` drops the pending load and destroys each texture
   (`HelpDiagramCache.cs:207`), and `Dispose` uses it (`:223`). A reopen loads the diagram again (first-open cost
   below). Test `TutorialMachinesTests.ClosingThePageFreesDiagramTexturesAndTheCacheStaysUsable` (`:536`).
2. **Sticky state, fixed: ae1877d53.** The "opened from a Sphere Monitor" stamp (`ArenaPage.LastSphereMonitorAt`)
   was never reset, and none of the lane's tests covered its rule. The skip rule is now one pure function,
   `SkipTutorialButton.AutoSkipWanted` (`SkipTutorialButton.cs:126`):
   - a forced value wins;
   - inside the 3 s grace after a monitor pick, the tutorial plays;
   - otherwise the owner's "Story tutorials" setting decides.
   `MonitorStampResets` (`:138`) clears the stamp on title (no valid save), battle, room change, map or scene load.
   `LateUpdate` applies it every frame (`:152`). F7 changes neither the stamp nor the rule. Tests:
   `SkipTutorialSettingWinsOutsideTheMonitorGraceAndForcedWinsAlways` (`:498`) and
   `SphereMonitorStampResetsOnRoomChangeLoadBattleAndTitle` (`:514`).
3. **Test race, fixed: 234738871.** B289's `--selftest-arena=help` failed once on the merged head:
   `Help open sbin=5 page=3/155 kind=AreaSelect`, "expected Generic kind for Help". The cause is in the self-test,
   not the product:
   - It sent Confirm every 0.4 s until the sa_menu mask bit appeared. A slow open took a second Confirm.
   - That Confirm picked Help's focused first row, Basic Terms (page 3).
   - B304 now draws that page as the two-column grid (kind AreaSelect).
   - Before B304, page 3 was still Generic, which hid the double Confirm.
   The self-test now waits 2.5 s between Confirms (`ArenaSelfTest.cs:527`). Proof: 3/3 PASS on page 0 afterwards
   (`kind=Generic title='Information on basic terms.' rows=2`).

Checked and left as they are:
- **Game data.** Read only. The native TextureFetcher workers read the player's archive. The main thread crops,
  flips and uploads in memory; nothing goes to disk. A missing archive or picture gives a null texture and an
  article without a diagram (no NRE). No game pictures are tracked (`git ls-files .scratch/tutorial-machines` shows
  only Markdown).
- **Native observer (`arena.rs`).**
  - The new sbin 5/11 gates sit beside B289's 8.
  - `read_state` returns at once when `MainMask & 0x800` is clear (`:304`).
  - The occlusion filter (`:445-473`, `:553-556`) drops a record only when all of these hold: the record is
    kind 0 and not focusable, and it comes before a visible full-screen (>=500x400 at <=4,4) kind-1 background
    whose condition passes. Screens without such a background, including the Arena's, are untouched.
  - `MAX_TEXT_BYTES` 4096 limits the variable-length "FXAR" wire (u16 `text_len`). It changes no struct in
    `ffx_unity_arena.h`. The C# decoder bounds-checks every item (`ArenaState.cs:124-147`).
  - Guest memory is only read; scratch writes go to the copy-on-write overlay.
- **B289 Arena.** The new kinds (TwoColumnGrid, DiagramOnly, Article, callouts) only apply under sbin 5/11
  (`state.IsHelp`/`IsSphereMonitor`), or to grids the Arena never shows. Arena tests pass. Live, the unlocked
  Arena runs end to end, including a battle, and the pre-unlock capture list passes.
- **Input.** The driver is unchanged from B289: the B85 click rules, and B29 owned taps cleared on close, block,
  focus loss and player input. Back vs Exit comes from flags 0x40/0x80: the calm root shows Exit and sub-pages
  show Back. `OnWheel` is ignored on HelpArticle. I read the code for Esc and F7 and found no new path that keeps
  a tap. Live, the self-tests close the page cleanly and switch looks while it is open. No run sent a real Esc or F7
  key press.
- **Minor, not changed:**
  - `#[allow(dead_code)]` on `SBIN_HELP` (`arena.rs:66`) is stale; the constant is used now.
  - The kind 3 branch reads `getters_table` again (`:636`), which is redundant.
  - Test fixtures and SURVEY.md quote short menu labels ("Basic Terms", "Fiend Jump", "Directional Button SE").
    These follow the ArenaTests precedent. They are technical references, not game text the build ships.

## Checks

Merged head 04c3fccb9 (ffxu-dev 5718a7a40). The merge brought no native changes:
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Tutorial|Arena|FieldMenuPages|HelpPage|FlashScreens|NativeExports|SkipTutorial"`:
  72/72 passed.

Merged head c337e14ad:
- `tools/native.sh clippy`: OK.
- `tools/native.sh test`: 709 passed, 0 failed, 4 ignored.
- `build linux` + `install-unity linux`: OK.
- Compile ok; EditMode filter 72/72.
- The first EditMode run there gave 71/72: NativeExportsTests lacked `ffxu_grant_ap*`. `install-unity` had copied
  a library built before the merge. After a rebuild and reinstall it gave 72/72.

Mutations (each made its test fail, then was restored):
- C#: removing the grace check, the stamp reset and `Clear()` failed all 3 new tests (3/10 TutorialMachines).
- Native: `if false && sx <= 4 ...` in the occlusion filter failed
  `reads_sphere_monitor_pictures_occluded_sfx_and_offscreen_dummy_back` (`arena.rs:1159`).

Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tutorial-machines-review`, headless, devsave 82). Every run
logged 0 exception or error lines:

| Self-test | Players | Result |
|---|---|---|
| `--selftest-tutorial-machines=calm` | 6d5d76619, c337e14ad | PASS; 16 pictures, both looks |
| `--selftest-tutorial-machines=help` | 6d5d76619, c337e14ad, 234738871 | PASS |
| `--selftest-arena=unlocked` | 6d5d76619, c337e14ad | PASS: gil 276130 -> 276106, battle launched; pictures both looks |
| `--selftest-arena=preunlock` | 6d5d76619 | PASS, rows=7 |
| `--selftest-arena=help` | 6d5d76619 | PASS |
| `--selftest-arena=help` | c337e14ad | 1 FAIL (finding 3) |
| `--selftest-arena=help` | 234738871 | PASS 3/3 |

Notes on the players:
- The c337e14ad player carried a temporary timing log line for the cost measurement. It was never committed.
- The 234738871 player is the fix commit before the second merge.

Sweep 7 15 27: 3/3 PASS with exact map/update matches on both players. 6d5d76619: median/worst 6.886/9.179.
c337e14ad: 6.895/9.181.

Pictures I looked at: `.scratch/tutorial-machines/review/calm/` (01-08, both looks) and `review/arena/` (04-09).
They are not in git. Arena screens look as they did in B289. The Sphere Monitor list, the Basic Terms grid, the
diagram pages and the articles render in both looks.

## Cost

- **Closed.** Native: one mask read, then return (`arena.rs:304`). C#: `IsMaskUp` field checks only.
- **Open and idle.** 0 B/frame (the lane's 50-frame AllocCounter test; it passed in the filter above).
- **First diagram open (measured on x-left).** Each first show costs one main-thread crop, flip and upload with
  mips:

  | Picture | Source | Cropped | Main thread |
  |---|---|---|---|
  | 6 | 1024x1024 | 931x768 | 5.11 ms |
  | 7 | 512x1024 | 183x592 | 1.03 ms |
  | 9 | 1024x512 | 566x450 | 2.52 ms (5.44 ms on a second run) |

  The archive read and the decode run on native workers. After finding 1, this cost repeats on each page open.

## Follow-ups (not done here)

1. Move the crop and flip to a worker, or skip the mips, to remove the 1-5 ms first-show hitch.
2. Remove the stale `#[allow(dead_code)]` on `SBIN_HELP` and the second `getters_table` read in `arena.rs`.
3. Nothing checks live that a tutorial picked from a Sphere Monitor with "Story tutorials: Skip" on still plays.
   The unit tests cover the rule; the owner check below covers the play.
4. B289-style self-tests that send Confirm on a timer should wait for the screen's own state, not a fixed interval.
   `ArenaSelfTest` was the one case found here.

## Owner-check text

**Tutorial machines (Sphere Monitors) and Triangle › Help (B304).**
1. Walk up to a Sphere Monitor (Calm Lands entrance, Thunder Plains agency or Kilika Inn), in Remastered, then
   Classic (F7). The menu opens in FFXU's field-menu style with Tutorials, Fiend Info (where practice fiends exist)
   and Basic Terms.
2. Open these pages and try mouse, keyboard and pad on each:
   - Basic Terms: a two-column grid.
   - Battle Mode: a diagram with callout cards.
   - The CTB Window: a tall diagram beside the full text.
   - Overdrives: a diagram above the text.
   - Elements: all three paragraphs.
3. The top-level menu shows Exit; pages below it show Back.
4. With "Story tutorials: Skip" on, pick a tutorial from the monitor's Tutorials list: it plays, with the manual
   Skip button.
5. Leave the room, then reach a story tutorial: it is skipped as before.
6. Open Triangle › Help › Basic Terms › Overdrives: same diagram and article layout.
7. Close and reopen a diagram page a few times: no slowdown builds up.
