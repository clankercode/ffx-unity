# Review, improve and fix B335 cloister-doc (agy Gemini 4 Neon)

You own the independent review of lane B335 `cloister-doc`: the worktree `/data/projects/ffx-unity-wt/cloister-doc`
(branch `lane/cloister-doc`). The writer reported `ready f2d778c63` (report 56aa378a3) in `.scratch/cloister-doc/REPORT.md`; the brief is
`docs/lanes/briefs/B335-cloister-doc.md`. The work is the folder `docs/cloisters/` (README plus one file per cloister).

Readers: other teams will check their own cloister skips against this doc and raise differences: an ffx-wasm port and
a standalone mod for the PC game. A wrong offset, bit, order or story value in this doc becomes a bug in their code.
Accuracy comes first, then completeness, then clarity.

## Do

1. **Every fact against the code.** For each cloister file and the README, check each claim against
   `native/ffx-unity-core/src/cloister.rs` (and `abi/cloister.rs`, `Runtime/UI/Cloister/*.cs`): map and script names,
   rooms and entrances, story values and ranges, worker/entry numbers, every write and its order, chest prizes
   (`takara` ids and items), Anima bits in `save+0xc5c`, per-room opened flags, where the skip leaves you, refusals.
   Cited line numbers must point at the right code. Fix anything wrong in place.
2. **Addresses.** Every `g_SaveData` offset and FFX.exe VA must come from the code or a lane note; remove or mark as
   unknown anything you can't trace. Nothing guessed.
3. **Completeness.** Against the brief's list and ff33-chief's asks (completion entry + writes, chest writes,
   preconditions and when unsafe, how verified, VAs): fill gaps from the sources the brief lists, including the
   landed lane notes in `/data/projects/ffx-unity/.scratch/landed/*cloister*/` (text files only).
   Make sure these are covered plainly:
   - the Baaj/Anima rule (the six bits, `0x3f`) and the owner's 2026-12-14 confirmation;
   - the Djose/Macalania write-order pitfall and the Macalania second quirk;
   - Macalania after Seymour/Shiva (B268/B301) and Zanarkand ending at the Spectral Keeper (B321);
   - the "do it manually" path and the stuck-input fix (B139);
   - consistency with `docs/upstream/ffx-wasm-cloister-skip.md` (fix whichever is stale, and say so).
4. **Clarity.** A modder who has never seen FFXU must be able to implement a skip from one cloister file alone:
   tables for writes in order, one "port checklist" in the README (the state to compare after a skip), short
   sentences, plain English. Source lines ≤120 characters.
5. **Spot-check live only if a claim is doubtful and code reading can't settle it:** the cloister self-tests
   (`--selftest-cloister=...`, see `docs/dev-tools.md`) on x-left, log lines only.

6. **The writer's open points** (REPORT.md "Source disagreements" and "Open questions"): settle each one you can
   from the code, `ffx.sym` and the disassembly tools the repo uses: Macalania `w44 e4` vs `w35 e4`/`w45 e4`,
   Zanarkand `w42 e4` + map 317 vs `w33 e2` + map 318, opcode `0x79`, Besaid's room-122 entrance, the missing VAs,
   Djose's `0xbad6` and `g_SaveData+0x47a`. Where an older lane note or `docs/upstream/ffx-wasm-cloister-skip.md`
   is stale, fix that page (or mark it) and say so. Anything still unknown stays plainly marked unknown.

Commit each fix as its own commit.

## Checks

- `awk 'length>120' docs/cloisters/*.md` prints nothing; every relative link resolves.
- `python3 -I tools/check-privacy.py` passes.

## Finish

Write `.scratch/cloister-doc/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then what you checked, each error found and fixed (with commit), what you added, what stays unknown, follow-ups.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Docs only: change no code. Work only in this worktree; never edit the main tree, never push, never run
  `tools/wt.sh land`.
- No dialogue text, saves, pictures or other game-derived dumps in git. Script names, offsets, bits, item ids and story
  values are fine.
- Players (only if step 5 is needed): only through `tools/xleft.sh --host x-left` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-doc-review`; developer saves only; never `.scratch/owner-*` saves
  or `~/.config/unity3d/`; windowed; clean both boxes after.
- Never `pgrep -f`, `pkill -f` or `killall`. Long jobs in the background; wait on their exact PID; never end your
  turn to wait.
- Before each commit: `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
