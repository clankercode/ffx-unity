# B324 cid-tears: Cid's crying in the airship bridge scene with Yuna

Owner bug report 2026-12-14 13:15 (build 171): "in the cutscene with yuna and cid, i think in the base game he was
crying, but he didn't look like he was here".
- Place: map 194 `hiku08` (Airship · Bridge), event `hi/hiku0800`, story 2875, event frame 4923, previous map 315.
  Remastered look, speed 1.5×.
- The report, without its save, is in the main tree at
  `.scratch/owner-2026-12-14-c/reports/2026-12-14_1315_hiku08/` (`report.md`, `screenshot.png`, `snapshot.txt`,
  `player-log-tail.txt`).

## The owner's save (permission given 2026-12-14)

- The owner's save 470 is from just before the Cid/Yuna cutscene. The lead copied it read-only to
  `/data/projects/ffx-unity/.scratch/owner-2026-12-14-c/save470-hiku08-cid-yuna.bin`.
- Use it with `--loadpack=PATH` through a copy in your run folder.
- Never commit it, never copy it elsewhere in the repository, and delete your copies on both boxes when you
  finish.
- Never open `~/.config/unity3d/`.

## Do

1. **Find what the game draws.** Play the scene from the save, both looks. Find how the original shows Cid's
   tears, for example:
   - a tear effect (a particle or effect program);
   - a face texture or UV swap (an eye/face material change);
   - a separate mesh part that is shown;
   - a texture animation on the face.
   Check the game's own data and scripts (read-only, with our tools and `upstream/ffx-rust`) and the Classic look
   at the same frame.
2. **Find why FFXU loses it.** Candidates from earlier lanes:
   - B158 hd-faces and B302/B305 hair, which replace or re-skin faces;
   - B169 anim-drawn-moment;
   - effect capture (B76);
   - hidden mesh parts (B22);
   - texture animations at speed (B59).
   Say which one, with evidence.
3. **Fix the class, not the instance.** Any character's face effect, face texture swap or shown/hidden face part in
   any cutscene must survive the same path, not only Cid's. Run a census over the scenes our tooling can reach to
   check that the same kind of face change is drawn in both looks, and list what you checked.
4. Remastered and Classic both right; game speed ×1 to ×4 must not drop it.

## Tests

- An EditMode test for the rule you fix (fails before, passes after).
- A live self-test or a `--shot` sequence from the save, at the moment Cid cries:
  - pictures in both looks, before and after;
  - a Classic reference at the same frame.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode` with the filters for what you touch (e.g.
  `"HdFace|ModelDetail|Effect|Anim|TextureAnim"`). Native checks too if you touch native code
  (`tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`).
- Live on x-left from your own build: the scene from the save in both looks; stills in `.scratch/cid-tears/`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cid-tears tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/cid-tears/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what the game draws for the tears, and why FFXU lost it;
- the fix and the census;
- pictures (paths), tests, sweep and follow-ups;
- an owner-check line ("try in build NNN: load save 470, …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/cid-tears`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cid-tears`.
  - Developer saves plus the one owner save named above, used read-only through `--loadpack`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`), including your save copies.
- Nothing derived from the game goes into git: no screenshots, saves, dumps or clips.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
