# B316 x2-low-hp: FFX-2 Yuna and Rikku's battle poses break at low HP

Owner bug report (in-game report tool, build 168, Remastered, battle at Mt. Gagazet, game speed ×2). Read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-b/reports/2026-12-14_0920_mtgz01_a/`.

> "the poses for ffx2 yuna and riku get all messed up at low health. they look okay otherwise."

B302 x2-models (landed db3211e56) swaps Yuna and Rikku for their FFX-2 models in battle. At low HP the game plays
its own "weak" (low-HP) idle/motion set for a party member. The FFX-2 models look right in every other motion, so
the likely cause is how the low-HP motions are retargeted onto the FFX-2 skeleton (a missing or different bone map,
a clip the B172/B176 clip-override layer doesn't cover, a different motion bank, or a pose read that falls back to a
rest pose).

## Do

1. **Reproduce** on a developer save in battle with Yuna and Rikku in the FFX-2 look at low HP (lower their HP with
   the F12 dev panel, an enemy editor, `--battle`, or a Lua mod; read `docs/dev-tools.md`). Compare with a member at
   full HP and with the FFX look (swap off) at low HP. A `--battle=34,0,0 --devsave=105` battle is the B302 route.
2. **Find the cause.** Which motions the game plays at low HP (motion ids / banks), and what the FFX-2 path does
   with them. Name it in the report.
3. **Fix the class:** every motion the game can play on a swapped FFX-2 model (low HP, status poses such as
   sleep/poison/stone if shared, victory, KO, entry, escape) is retargeted as well as the normal idle. Do a census of
   the motion banks a party member can play in battle and list which ones the FFX-2 path handles before and after.
4. Every animated mesh stays smooth (blended between updates, never 30 Hz steps; RULES "all 3D animation smooth").

Earlier lanes to read: B302 x2-models, B172 anim-clip-overrides, B176 anim-b90-onto-layer, B191 battle-models,
B145 reserve-pose. Briefs in `docs/lanes/briefs/`; evidence in `/data/projects/ffx-unity/.scratch/landed/<lane>/`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "X2|ModelDetail|Anim|BattleModel|Retarget"` (what you touch).
  A test for the fix that fails without it; one mutation you run yourself. After any native change:
  `tools/native.sh clippy`, `test linux`, `install-unity`.
- Live on x-left: pictures and a 60 fps clip you look at yourself of Yuna and Rikku (FFX-2 look) at low HP before
  and after, plus full HP and the FFX look at low HP as controls; a contact sheet. The census result.
- Cost: main-thread work and render thread, mean + p95, swap on, before vs after (it should not change).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/x2-low-hp/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, the change, the census, the
before/after pictures and clip paths, tests and mutation, cost, sweep, follow-ups, and an owner-check line ("try in
build NNN: …"). Commit it with `git add -f`, last, and stop. Don't start your own independent review: the lead
starts it.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "all 3D animation smooth") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/x2-low-hp`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **The owner's report** is read-only: read `report.md`, `screenshot.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy the owner's saves; reproduce on developer saves, `--battle` or warps.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp`. Developer
  saves only; never `~/.config/unity3d/`. `--exclusive` at most 300 s, windowed. Never touch windows on this
  machine's desktop. Build the player from your head (`xleft.sh sync`). Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git; pictures and clips stay in `.scratch/x2-low-hp/`. The game folder,
  `upstream/`, ffx-rust and Steam are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait. A progress build may hold the
  build lock: queue behind it, never break it.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
