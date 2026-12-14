# B335 cloister-doc: the reference for how every cloister skip works

The owner (2026-12-14): now that all six Cloisters of Trials can be skipped, write a comprehensive document (or a
folder of docs) that says exactly how the cloister skips should work: what they need to enable, the items to collect,
the rooms and scenes to warp to, and so on. Other teams will check their own cloister skips against it and raise any
differences: `exe-wasm-conversion-ffx-test` (the ffx-wasm port) and `ff33-chief` (who will turn it into a standalone
mod for the PC game, like the boss-bars mod). The owner has confirmed in a build that skipping every cloister with its
Destruction Sphere gets Anima at Baaj, and that the Zanarkand skip lands you in the Spectral Keeper fight.

ff33-chief asked specifically for, per cloister (all six):
- the completion entry and the writes that make the skip exact to the game's state;
- the Destruction Sphere chest writes;
- preconditions: story value and room range, and when skipping is unsafe;
- how each skip was verified (what was tested in the Unity build);
- FFX.exe virtual addresses (VAs) where we have them.

## Sources (read these; the code is the truth where they disagree)

- `native/ffx-unity-core/src/cloister.rs` (the skip itself: tables, steps, story values, chest bits, checks, tests) and
  `native/ffx-unity-core/src/abi/cloister.rs`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Cloister/` (`CloisterRules.cs`, `CloisterView.cs`, the self-tests): when the
  offer shows, the three choices, refusals.
- `docs/upstream/ffx-wasm-cloister-skip.md`: the differences already written up for ffx-wasm. Fold it in or link it;
  don't contradict it silently (if the code moved on since, say so).
- Lane briefs `docs/lanes/briefs/B33-cloister-skip.md`, `B38-cloister-all.md`, `B139-cloister-stuck.md`,
  `B268-macalania-cloister.md`, `B301-cloister-shiva.md`, `B306-cloister-followups.md`, `B321-zanarkand-cloister.md`,
  and their evidence in the main tree: `/data/projects/ffx-unity/.scratch/landed/{cloister-skip,cloister-all,
  cloister-stuck,macalania-cloister,cloister-shiva,cloister-followups,zanarkand-cloister,cloister-doors}/`
  (REPORT.md, REVIEW.md, RESEARCH.md, WASM-DIFFS.md). Read text files only.
- `docs/lanes/OWNER-CHECKS.md` (items 28, 35, 291 and any other cloister items) for what the owner saw.
- `docs/dev-tools.md` (`--selftest-cloister=...` and friends) for how to re-run the checks.

## Write

A folder `docs/cloisters/`:
- `README.md`: what a skip is and its three choices (skip, skip + Destruction Sphere, do it yourself); the shared
  mechanics (offer conditions, how a skip runs: the steps, waits and fades; what the game must not see; how FFXU drives
  the game's own scripts vs writing memory); the Baaj/Anima rule (the six `save+0xc5c` bits, `0x3f`) and the owner's
  confirmation; a summary table of all six; the known pitfalls for any port (write order, per-room opened flags,
  re-entry, story values that make the skip unsafe); and how to verify a port (state to compare after a skip).
- One file per cloister: `besaid.md`, `kilika.md`, `djose.md`, `macalania.md`, `bevelle.md`, `zanarkand.md`. In each:
  - map and script (`bsyt0100` etc.) and the rooms involved, with entrances;
  - preconditions: story range and room, and when the skip is refused or unsafe (e.g. Macalania after Seymour/Shiva,
    Zanarkand before the Spectral Keeper);
  - the completion entry (worker/entry), every write it makes and in what order;
  - the Destruction Sphere: chest worker/entry, prize (`takara` id and item), the Anima bit, the per-room opened flag;
  - where the skip leaves you (room, entrance, story value, battle) and what plays next;
  - how it was verified: self-test names and flags, devsaves, builds, the owner's results, with dates;
  - addresses: `g_SaveData` offsets and FFX.exe VAs where the code or notes have them. Mark plainly what is not
    known; never guess an address.
- Link the folder from `docs/upstream/README.md` and from `docs/dev-tools.md`'s cloister section (one line each).

Write for a reader who knows FFX modding but has never seen FFXU. Plain English, short sentences, tables where they
help; source lines ≤120 characters. Cite the code (`cloister.rs:NNN`) for each fact.

## Rules

- Read `docs/lanes/RULES.md` first. Docs only: change no code.
- Work only in `/data/projects/ffx-unity-wt/cloister-doc` (branch `lane/cloister-doc`). Never edit the main tree,
  never push, never run `tools/wt.sh land`.
- No game-derived text dumps, no saves, no pictures in git. Script names, offsets, flag bits, item ids and story values
  are fine; dialogue text is not.
- You must not read image files.
- Before each commit: `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Finish with `.scratch/cloister-doc/REPORT.md`: line 1 `ready <sha>`; then the files written, any place the sources
  disagreed and what you chose, and the open questions (unknown VAs etc.). Commit it last with `git add -f` and stop.
