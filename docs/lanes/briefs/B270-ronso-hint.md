# B270 ronso-hint: show which enemies can still teach Kimahri a Ronso Rage

The owner's idea, 2026-12-13:

> when we face an enemy in battle that kimahri can learn an overdrive from (which he hasn't yet learnt), there should
> be like an indicator icon. maybe like a little image of a ronso/kimahri above the monster, or something like that.
> a lua plugin is probably suitable for this.

Kimahri learns a Ronso Rage by using Lancet on certain enemies. In battle, put a small icon over each enemy that
can teach him a Rage he hasn't learnt yet. Build it as a bundled Lua mod, and grow the Lua API to give the mod what
it needs ("Lua first, grow the API" in `docs/lanes/RULES.md`).

## Background

- The Lua mod API: `docs/modding.md` (API 1-9). Windows can follow a battler's drawn head (`follow = <index>`,
  `area = "full"`), and windows can show a PNG from the mod's folder (`{"image", ...}`). `ffxu.state.battlers` and
  `ffxu.state.enemies` list the battle. `ffxu.data.monster(id)` reads monster data.
- The bundled mods are `unity/FFXUnity/Assets/StreamingAssets/mods/encounters` (API 2) and `lightning-dodges` (API 9,
  a cheap event-driven mod; follow its cost pattern).
- Lancet's learn transfer is in `upstream/ffx-rust/docs/formats/battle.md`: search "Lancet". Check the monster
  record for the command an enemy teaches (`ffx-rust`/`gd-ffx` readers, `docs/formats/`).
- Learnt Ronso Rages are already read for Triangle › Overdrive (`Runtime/UI/FieldMenu/OverdrivePage.cs`, Kimahri's
  list). Use the same source; don't write a second reader.

## Do

1. **API 10** (`api = 10` in `mod.toml`; everything in API 1-9 stays), read-only:
   - On each enemy in `ffxu.state.battlers`/`enemies`: `ronso_rage`, the command id it teaches through Lancet, or nil.
   - `ffxu.state.kimahri`: `{ joined, in_battle, rages }`. `joined` is true once he is a party member (active or
     reserve). `rages` is a table of the Ronso Rage command ids he has learnt.
   - An event that fires when a Rage is learnt in battle (e.g. `rage_learnt`, with the command id), so the mod updates
     without an `update` handler.
   - Document it in `docs/modding.md` ("API version 10") with a short example, as the earlier versions are.
   Read these where the game itself keeps them. The values must match the game, including after a Lancet that
   teaches and after a load.
2. **The bundled mod** `StreamingAssets/mods/ronso-hint` (on by default, can be turned off in Settings › Mods):
   - In battle, while Kimahri has joined, put a small icon window over each enemy whose `ronso_rage` is not in
     `rages` (`follow` the enemy, `area = "full"`, no title, small, just above the head).
   - The icon goes away when the Rage is learnt (from that enemy or another of its kind), when the enemy dies or
     leaves, and at battle end. Never put one on an enemy whose Rage is already learnt, or on one that teaches none.
   - Event-driven like `lightning-dodges`: no per-update work and 0 B of GC a frame while it shows icons.
3. **The icon**: original art made for FFXU, never game art. A small Ronso horn or head silhouette in FFXU's UI
   palette, as a PNG of at most 64 px, made by a script kept in the mod's folder or `tools/`. It must read clearly over
   bright and dark battle backgrounds (an outline or a soft dark backing), at 16:9 and 4:3, at UI scale 1.0-1.5.
4. **Tests**:
   - EditMode tests for the API 10 fields and the mod's rule: which enemies get an icon for a given set of learnt
     rages. Each test must fail without its change.
   - Extend the Lua mod self-test or add one, and use it for the live checks below.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test` if native code changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|LuaMod|RonsoHint"` (adjust to the real class names).
- Live, developer saves only (`docs/dev-tools.md` lists them; use a `--battle=` start if one gives a teaching enemy
  with Kimahri joined):
  - one battle with a teaching enemy, icon shown (a picture, cropped and zoomed);
  - after Lancet teaches the Rage, the icon is gone (a picture and the log line);
  - one battle with no teaching enemy, no icon;
  - a save before Kimahri joins, no icon.
  If no developer save reaches a teaching enemy with Kimahri, say so and test with a state-level self-test.
- Cost: main-thread work and GC per frame with the mod on vs off in one battle (`docs/lanes/RULES.md`, "frame time
  is work").
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ronso-hint tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/ronso-hint/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the API 10 fields and where each one is read from;
- the table of teaching enemies you checked against the data (enemy, Rage);
- the tests, each failing without its change;
- the pictures, the cost and the sweep.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first, grow
  the API", "frame time is work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ronso-hint`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs
  run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git: no game art, names or tables in the mod (read them at
  run time). Pictures and logs stay in `.scratch/ronso-hint/`. `upstream/`, ffx-rust and the game folder are
  read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
