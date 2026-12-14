# B345 ragdoll-float: underwater ragdolls float, and low-HP ragdolls don't stay curled up

Owner bug reports (copies in `.scratch/ragdoll-float/reports/`, read-only; never load a `last-save/`):
- 1052 mtgz07_a (build 168, a battle in Gagazet's Submerged Passage): "underwater ragdolls should like float around
  kinda like they're in space".
- 1213 dome00_a (build 171, a battle in the Dome): "rikku's ragdoll when she's on low health stays curled up which
  seems wrong. like she has rigor mortis".

## What we have

- Ragdolls: `Runtime/Battle/Ragdolls/` (R5, B192 ko-ragdoll, B278 ragdoll-crash; `RagdollDirector.cs`). Read their
  BACKLOG entries and `RagdollTests.cs` first.
- Underwater battles: the game's own underwater flag for the battle (the same one the underwater look R8/B93 uses for
  battles); find the battle-side source, not a room list.

## Do

1. **Underwater:** in an underwater battle a ragdoll has (near) zero gravity, water drag (linear and angular), a
   slow drift and tumble, and buoyancy close to neutral; it doesn't fall to the floor and stack. Still bounded: it
   stays in the camera's view of the battlefield and settles before the battle ends; the KO pose hand-back to the game
   is unchanged. One rule for every underwater battle.
2. **Low HP:** find why Rikku's low-HP ragdoll stays curled (low-HP "weak" pose fed in as the ragdoll's target or rest
   pose? joint limits from that pose? motors left on?). Fix the cause for every character and pose, not Rikku only;
   census all party members' low-HP and KO ragdolls before/after.
3. No per-frame allocations; cost flat (cite main-thread ms mean/p95 before and after in one battle).

## Tests

- EditMode: the underwater physics settings chosen from the battle flag; the low-HP pose rule (fail before).
- Live on x-left (developer saves only): an underwater battle (`--battle=` a Gagazet underwater formation or another
  underwater one) with a KO, pictures over ~2 s; a battle with a low-HP Rikku and a KO. Pictures in `.scratch/`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|Battle"`;
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/ragdoll-float/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; causes, the rules, census, tests,
pictures, cost, an owner-check line ("try in build NNN: …"). Commit it with `git add -f`, last.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in `/data/projects/ffx-unity-wt/ragdoll-float`; never edit the main
  tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float`;
  developer saves only; never `~/.config/unity3d/`; windowed or headless; clean the box afterwards.
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
