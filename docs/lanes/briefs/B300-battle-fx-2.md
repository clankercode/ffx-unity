# B300 battle-fx-2: YKT-63's Thrust Kick removal, Rikku's flame weapon in Remastered

Owner bug reports (in-game report tool, builds 155-156). Read-only copies are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_2000_bvyt00_a` (Bevelle, battle): "thrust kick from YKT-63 doesn't animate the removal of the
   character, they just seem to take it then afterwards they're gone."
2. `2026-12-13_2358_mtgz01_a` (Mt. Gagazet, battle, Remastered): "for rikku's flame weapon here, the flame is a lot
   more centered around the weapon in the classic look. the remastered fire here kinda consumes [her] and doesn't
   even cover the hand when the fire is always up."

## Do

1. **Thrust Kick (1).** The game knocks the target off the field (a fly-off motion, then removed). Find why FFXU
   shows the hit and then the character gone: the removal motion not played (a motion/clip override, B172/B176
   layers, a ragdoll taking the body, B5 ragdolls), the body hidden too early (a hidden-part/KO flag, the B92
   part rule, the B292 not-a-target flag), or the effect drawn but the model not moved (a pose read stopping).
   Fix the class: every "blown away / ejected" action (enemy Thrust Kick, Banish-type, Bribe exit, Yojimbo
   leaving, party members ejected) plays its motion. List which you checked live.
2. **Rikku's flame weapon (2).** B253 put flames on weapons and B276 fixed Auron's flame sticking to his blade. In
   Remastered Rikku's flame weapon fire is too big, swallows her and misses the hand. Compare with Classic (the
   game's own placement): size, anchor (the weapon's bone vs the model root), and which part is "the blade". Fix
   where every flame weapon (each character's elemental weapons, enemy burning weapons) takes size and anchor from
   the weapon itself; give a picture sheet of every party member's flame weapon, both looks.
3. Earlier lanes to read: B92 multipart-battle, B191 battle-models, B172/B176 clip overrides, B253 weapon-flames,
   B276 flame-stick, B292 battle-bars (in review: not-a-target flag). Briefs in `docs/lanes/briefs/`, evidence in
   `/data/projects/ffx-unity/.scratch/landed/<lane>/`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|Fire|Flame|Anim|Ragdoll"` (the classes you touch).
  Tests for each fix, each failing without its change; one mutation you run yourself. Native: after any native
  change `tools/native.sh clippy`, `test`, `install-unity`.
- Live, pictures and a 60 fps clip you look at yourself: a Thrust Kick (Bevelle YKT-63, devsave or `--battle`) in
  both looks; Rikku's flame weapon idle and attacking, both looks. Cost of the flame change (GPU + main, mean + p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2 tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/battle-fx-2/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; per report the cause, the change, the
class it covers, before/after pictures; the flame sheet; tests, cost, sweep; follow-ups; an owner-check text per
item. If one item needs much longer than the other, report the done one as ready and the long one as a follow-up
with its cause. Commit it with `git add -f`, last, and stop. Don't start your own independent review: the lead
starts it.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "all 3D animation smooth") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves, `--battle` or warps.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2`. Developer
  saves only; never `~/.config/unity3d/`. `--exclusive` at most 300 s, windowed. Never touch windows on this
  machine's desktop. Build the player from your head (`xleft.sh sync`); after any native change
  `tools/native.sh install-unity` first. Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git; pictures and clips stay in `.scratch/battle-fx-2/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
