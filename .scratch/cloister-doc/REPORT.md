ready f2d778c63

# B335 cloister-doc: report

Docs only. No code was changed, nothing was pushed, nothing was landed. Branch `lane/cloister-doc`
on base `325f00e73`, nine commits. HEAD is one commit further: this report. The worktree is clean
apart from this ignored folder.

## Files

| Commit | File | Lines |
| --- | --- | --- |
| `07343ea4f` | `docs/cloisters/README.md` | 366 |
| `49b6a3372` | `docs/cloisters/besaid.md` | 121 |
| `53539d826` | `docs/cloisters/kilika.md` | 104 |
| `9e19c033a` | `docs/cloisters/djose.md` | 111 |
| `2b133fac0` | `docs/cloisters/macalania.md` | 166 |
| `b71a32ce3` | `docs/cloisters/bevelle.md` | 103 |
| `551e94cbb` | `docs/cloisters/zanarkand.md` | 165 |
| `fc02f8cf2` | `docs/upstream/README.md` | +1 |
| `fc02f8cf2` | `docs/dev-tools.md` | +1 |
| `f2d778c63` | `docs/cloisters/macalania.md` | 167 |

What each holds:

- `README.md`: what a skip is, the offer, how a skip runs, the safe rules, stops, Anima at Baaj,
  the six at a glance, save offsets and FFX.exe addresses, 11 pitfalls, how to verify a port.
- `besaid.md`: room 122. The completion scene with its stall fallback, the chest.
- `kilika.md`: room 108. The step entry, the chest and its room flag.
- `djose.md`: room 214. Two steps, the chest and its room flag, branches that cannot run.
- `macalania.md`: room 239. The step entry, the entry override, the chest and its room flag.
- `bevelle.md`: room 306. The step entry, two chests, the next room's story write.
- `zanarkand.md`: room 320. Two steps, the stall fallback, what plays next, the chest.
- Every cloister page also has its verification (self-tests, developer saves, builds, the owner's
  results with dates), its addresses and its unknowns.
- The two link lines: one under "Other upstream notes" in the upstream index, one in the dev-tools
  cloister section after the self-test flags.
- `f2d778c63` added two lines to `macalania.md`: the bridge entry writes no story itself.

The entry point for the two readers is `docs/cloisters/README.md`.

## Checks

- Line length: every source line of the seven pages is at most 120 characters. A script fails on a
  longer line and ran before each page commit. The two added link lines are 109 and 115 characters.
  `docs/dev-tools.md` and `docs/upstream/README.md` have long lines from before. They were not
  changed beyond the one line each, and not measured.
- Privacy: `tools/check-privacy.py` printed `privacy: clean` before each of the nine commits.
- Citations and links (script, 2026-12-14): 154 `file:line` citations all point at tracked files
  that have at least that many lines. 31 relative links all resolve. A script cannot tell whether a
  cited line is the right one; each was read while the page was written.
- The eight cited source files are the same at the base and at `ffxu-dev` today, so the line
  numbers hold after landing unless another lane changes one of them first. 127 of the citations
  are in `cloister.rs`, 8 in `CloisterRules.cs`, 7 in `CloisterView.cs`, 5 in `CloisterSites.cs`,
  3 in `CutsceneSkip.cs`, 2 in `CloisterSkipTests.cs`, 1 in `game.rs`, 1 in `abi/cloister.rs`.
- No image file was opened. No dialogue text, save or picture is in git. The pages name scripts,
  workers, entries, offsets, bits, item numbers and story values.
- Script facts were read again for these pages from the event scripts' disassemblies in the main
  tree's `.scratch/landed/small-fixes/asm/`, with the scripts in this folder's `tools/` (not in
  git). Every completion entry and chest entry that the six skips use was read in full.

## Source disagreements, and what the pages follow

1. Macalania's steps. Lane B38's research, the first half of the ffx-wasm note, lane B268's report
   table and lane B33's brief give `w35 e4` then `w45 e4`, with done value 1550. The code has
   `w44 e4` only, and the window is 1542 to 1556 (done value 1557), from lanes B268 and B301. The
   pages follow the code. Lane B268's runs reported story 1550 because `w35 e4` still ran. With
   the current code the story stays at 1545 or 1550.
2. Zanarkand's second step. Lane B38 and lane B301's table give `w33 e2` and a fallback to map 318
   at story 2785. The code has `w42 e4` and a fallback to map 317 at 2775 (lane B321), so the boss
   fight is not skipped. The pages follow the code.
3. Opcode `0x79`. Lane B301's review calls it "disabling the chest trigger". `ffx.sym` names it
   `Script_Op79`, and it sets the worker's trigger-entry table. The chest then uses entry 6, its
   opened entry. The pages follow `ffx.sym`.
4. Besaid's entrance into room 122 is in no source. It is marked unknown.

The ffx-wasm note was left as it is. Its first half still describes the old Macalania steps. The
README says so in its section 12.

## Open questions

Addresses and values:

- The VAs of the natives marked "not looked up" on the pages: scene-only natives (camera, model,
  sound, message), the natives behind `req0`, and the opcode of Besaid's `WorkerTriggerSetActive`.
- Why Besaid's completion scene stops at code offset `0x9d8` when it is requested from the
  entrance.
- The entrance numbers of trial rooms 122 and 108, and of maps 106, 153 and 182.
- The script names of maps 44, 81 and 153.
- Bevelle's event name. The code's tests name the other five.
- What `g_SaveData+0x47a` means (Djose), and which save byte `bvyt1200 w22 e1` sets bit `0x02` in.
- The item and equipment ids behind the `takara` numbers. The pages give the numbers and the names
  FFXU showed.

Taken from lane notes, and not confirmed from the scripts for these pages:

- Djose's code offset `0xbad6` for the chest's floor test. The disassembly text has no code
  offsets. `djose.md` names lane B38 for it.

Read again on 2026-12-14, after the pages were first written, and now confirmed from the scripts:

- Story 1000. `djyt0700` stores it inside `w21 e3`, at that entry's label `l5`.
- Story 1550. `mcyt0500` stores it in worker 0 (three places) and once in worker 35. `w35 e4`
  itself stores no story. It requests three entries, of workers 0, 18 and 31. Which of the three
  requests leads to a store was not followed.

What a port author should know, and the pages say:

- Zanarkand's fallback is keyed to story 2767 only.
- Djose's chest entry holds two more branches, which cannot run from its start. One of them would
  set bit `0x08`.
- Zanarkand's fallback path has no save point before the boss, and its cut has no fade-out.
- Owner checks 28 (Besaid), 249 and 269 (Macalania) were open when the list was read on 2026-12-14.
  Items 35 and 291 are done.
