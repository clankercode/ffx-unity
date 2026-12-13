# B275 sphere-playback: recorded-sphere scenes drawn right, every one

Owner bug reports (build 150, Remastered). Read-only copies in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/<name>/` (report.md, screenshot.png, snapshot.txt,
player-log-tail.txt, map.png, last-save/):

- `2026-12-13_1520_maca00`: "this cutscene has flickering animations over the camera (some kind of watery effect).
  The cutscene is part of sphere playback, and the earlier parts were fine but this one has issues"
- `2026-12-13_1552_kami03`: "jyscal's sphere has the same graphical issues as the jecht sphere before"

The lead found no earlier fix for a Jecht sphere in git or `docs/lanes/BACKLOG.md`. The owner may mean that the
Jecht sphere scenes had the same fault, not that it was fixed. Treat every recorded-sphere scene as affected.

## Do

1. **Find how the game draws a sphere recording.** The game plays a recorded sphere as a cutscene with a screen
   effect over it (a filter, overlay, distortion or a screen-copy pass; `upstream/ffx-rust/docs/formats/`, the
   effect and screen-pass readers: B23 `screen-passes` (dream filter, shatter), R8/B93 underwater overlays, B186
   `fx-reflections` (FrameBuffer UV distortion), B67 live-look). Find which pass draws it in FFXU, and what goes
   wrong: flicker, a watery overlay where the game has none, or the right effect drawn wrongly (timing, blend,
   the overlay classed as underwater, a stale screen copy).
2. **Fix the class:** every recorded-sphere scene in the game (Jecht's spheres, Jyscal's, Auron's, the Macalania
   ones, and any other), both looks, at ×1 and ×2. Make a census of the rooms or events that play one (from the
   game's event scripts or effect tables, not a hand list) and check each by its effect state.
3. **Compare with Classic**, which draws the game's own effect: the Remastered look must show the same effect (it
   may be sharper), never extra flicker or a watery layer.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the touched classes>"`; native checks if native changes.
- Live: one sphere scene on a developer save if one reaches it (`docs/dev-tools.md`: room warp, `--event`, the
  self-test walkers). If none does, you may use the owner's read-only save
  `2026-12-13_1552_kami03/last-save/ffx_278` (copy it only to the test box run folder, never into git; delete the
  copies from both boxes when done). 60 fps clips of the scene in Remastered and Classic, before and after, plus
  stills; look at them yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-playback tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/sphere-playback/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the cause, the game's effect, the change;
- the census (each sphere scene, checked how);
- the tests (each failing without its change), the clips, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-playback`.
  - Developer saves, plus the one owner save named above (read-only source; copies only on the test boxes, deleted
    after). Never open `~/.config/unity3d/` or any other `.scratch/owner-*` save.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; clips, pictures and census output stay in
  `.scratch/sphere-playback/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
