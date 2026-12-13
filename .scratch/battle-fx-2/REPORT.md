ready 87ab3c06b

# B300 battle-fx-2 report

Item 2 (Rikku's flame weapon) is fixed and ready. Item 1 (Thrust Kick) has a found cause and no FFXU code change:
FFXU draws what the game's state says, and the game's state never moves or animates the kicked member. It goes in
as a follow-up with that cause (the brief: report the long one as a follow-up).

Pictures and clips are in `.scratch/battle-fx-2/pics/` (not in git).

## Item 2: `2026-12-13_2358_mtgz01_a`: Rikku's flame weapon in Remastered

**Cause.** WeaponFireTracker sorts a burning gear by its drawn shape. Rikku's claw (w062) is short and wide, so it
is `Kind.Compact`; Compact plumes took their size from the spread of the game's fire sprites around the gear
(r 2.20, h 5.20 for the claw), and their base at the claw's centre, so the plume rose over her hip and chest and
the hand stayed outside it. Classic draws the game's own sprites, which burn on the claw.
Before: `pics/flame-before/rikku-zoom-00.png`, `pics/flame-before/pair-0[0-3].png` (Classic | Remastered).

**Change.**
- 7e5c75b89 `GearFlameSize`: a Compact plume is sized from the gear's own shown box (a share of its middle side,
  with floors and the existing caps), not from the sprites' spread.
- 41403c2ea: the Compact plume's middle sits where the game's own fire burns on the gear: the capture's fire
  centroid in the gear's part space, settled over captures, used only when it falls inside the gear's shown box
  (else the box's centre). This also fixed a regression the first change showed: Wakka's ball (w045, ~6 across)
  hid a plume centred inside it; the game burns it on its surface.

**Class covered.** Every Compact flame gear, whoever holds it: each party member's elemental-strike weapons and
enemy burning gear go through the same Compact path. Blade-kind gear (swords, Auron's blade, B276) is unchanged.

**After / flame sheet.** `pics/flame-sheet.png`: all 7 party members with Firestrike gear, Classic above,
Remastered below, looked at: each Remastered plume sits on its gear at gear size (Rikku's on the claw hand,
Wakka's on the ball's surface, Auron's along the blade as before). Per-member shots: `pics/flame-after/`,
`pics/flame-sheet-b/`, `pics/flame-sheet-c/`, bands in `pics/sheet/`.

**Clips (60 fps, looked at).**
- Classic idle + attack: `pics/rikku-clip-classic.mp4`, `pics/rikku-crop-classic.mp4`,
  `pics/rikku-cla-attack-tiles.png`.
- Remastered idle: `pics/rikku-clip-remastered.mp4`, `pics/rikku-crop-remastered.mp4`, `pics/rikku-rem15-tiles.png`.
- Remastered attack (clip-rem4, frames 758-877 are her attack): `pics/rikku-clip-remastered-attack.mp4`,
  `pics/rikku-crop-remastered-attack.mp4`, `pics/rikku-rem-attack-zoom.png`: the flame stays small and on the
  claw hand through the run-in, the strike and the jump back.

**Tests.**
- New in `FireScreenTests`: `ACompactFlameIsSizedByItsGearNotBySpritesSpread`,
  `ACompactFlameBurnsOnItsGearNotOverTheBodyAboveIt`, `AGearBurnsWhereTheGamesFireBurnsOnItNotInsideIt`,
  `GearFlameSizeFollowsTheGearsMiddleSideWithinItsBounds`.
- Each fails without its change (fix 1 reverted: logs/test-mut.log, exit 8 / mutation-flame.xml; fix 2 reverted:
  logs/test-anchor-mut.log, 2 failed).
- Mutation run by hand: the "centroid inside the shown box" guard removed → `AGearBurnsWhere...` fails
  (logs/test-anchor-mut2.log, 1 failed).
- Gates on the lane head 66fedac65 and again on the merged head 87ab3c06b (logs/check-merged.log, logs/test-merged.log): `tools/unity.sh check` "FFXU compile ok" (logs/check-final.log);
  `tools/unity.sh test EditMode "Battle|Fire|Flame|Anim|Ragdoll"` 393/393 passed (logs/test-final.log).
  No native change.

**Cost** (x-left `--exclusive`, Rikku + Auron + Tidus burning, Gagazet `--battle=64,0,1`, 20 s windows
off/on/off/on, work not the gap; logs/run-cost-a.log):

| | mean | p95 |
|---|---|---|
| main thread | 4.58 → 4.68 ms (+0.10) | 7.07 → 7.67 ms (+0.60) |
| GPU | 3.41 → 3.47 ms (+0.06) | 3.94 → 4.12 ms (+0.18) |
| render thread | flat | flat |

**Owner check.** "Mt. Gagazet battle with Rikku holding a fire weapon (any elemental-strike gear), Remastered look:
the flame is about the size of her claw and burns on her hand, idle and while she attacks, not over her body.
Switch to Classic (F7): the flame sits in about the same place. Other members' fire weapons, too."

## Item 1: `2026-12-13_2000_bvyt00_a`: YKT-63's Thrust Kick: removal not animated

**Reproduced** on x-left with the solo formation `--battle=93,21,38` (devsave 73, default party
`020405ff00010306`): YKT-63 uses Thrust Kick only when it is the last enemy standing (its AI, logs/ai/m195.txt) and
never on a lone member (probe 8). Probes 9 and 10 kicked; Remastered clip `logs/kick-clip-remastered/watch-clip`
(1801 frames), tiles `pics/kick/rem-kick-tiles-a.png` (u300-378), `pics/kick/rem-kick-tiles.png` (u394-445),
`pics/kick/rem-kick-big.png`.
Classic (game-frames auto-battle, `--party=020405ff00010306`, magic 312 loaded): `pics/kick/cla-kick.mp4`
(60 fps, frames 300-660), `pics/kick/cla-kick-tiles.png` (f420-f443), `pics/kick/cla2-overview.png`. Same as
Remastered: the kick lands on Lulu with smoke and sparks, she stays standing, the camera cuts to YKT-63, and when it
cuts back she is gone. No fly-off in either look.

**What happens (per-update trace of every member, logs/kick-probe10/):** the kicked member (Lulu, c006, slot 3)
takes the hit with smoke and sparks at u347-369 and stays standing in her idle (0x61003/0x61004); the camera cuts
to a YKT close-up at u380-411; at u413/414 the game sets her hidden bits 0x12 (drawn=0, f2 0x111→0x110) and FFXU
turns her off; at u712 hide 0x8, motion 0x0. Her world matrix, root bone and motion never change between the hit
and the hide. The effect pass (`vfx=`) drew nothing for her on any update.

**Cause.** The game itself never moves or animates the kicked member:
- `ms_blow_process` (0x007891b0) only sets the escape flag (+0xdcd = 1, +0xdc8 = 0) when +0x617 bit 0 is set.
- The fly-off motion 0x39 is played only through `ms_set_death` (needs +0xdcc == 1 and a death motion), which a
  kicked member does not reach (its motion goes 0x61003 → 0x0 only).
- Magic 312 (Thrust Kick) animates only YKT-63: `MsEffectSetMotion` on A[0x198] = YKT, motions 0xb0-0xb2, plus
  effect objects attached at the target (`rcefObjAttachChrOpt`), camera and sound.
So the member is hidden while the camera looks at YKT-63, and FFXU shows exactly that. None of the brief's
suspects (B172/B176 clip overrides, ragdolls, B92 part rule, B292 not-a-target flag, the B181 VFX-pass gate) is
involved: the trace shows no motion to play, no early hide by FFXU, and an unmoved model in the game's own state.

**Change.** None for item 1 (no FFXU code is wrong). Lane-only tooling, committed: the pose trace logs the effect
pass state (77ebfb01e); `--pose-clip` records in fight mode; `GameFramesTest` honours `--party` so the game's
auto-battle can record the kick (0914e6a0b).

**Checked live:** Thrust Kick only (both looks, see above). Not checked live: Banish-type, Bribe exit, Yojimbo
leaving, other party ejections; the code path above (escape flag without a motion) is shared by them, so they are
expected to look the same; listed as follow-ups.

**Owner check.** "Bevelle, YKT-63 as the last enemy: when it Thrust Kicks someone, the camera cuts to YKT-63 and
the member is gone when it cuts back, in both looks; nothing in FFXU should cut them early or leave them standing.
Decide whether FFXU should add its own fly-off (see follow-up 1)."

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2 tools/xleft.sh sweep 7 15 27` on the lane player
(66fedac65 + the flame fixes): 3/3 self-checks PASS, 3/3 exact map/update matches, all within 12/255 (median / worst
mean RGB difference 6.889 / 9.183). logs/sweep.log.

## Follow-ups

1. **An FFXU-made removal for ejected members** (owner decision): while the game holds hide 0x12 with the escape
   flag (+0xdcd) set, FFXU could fly the body off and fade it (a short arc away from the attacker, then off),
   smooth between updates, instead of the cut. Covers Thrust Kick, Banish-type, Bribe exit, Yojimbo leaving and
   party ejections through one rule; needs the owner's yes since the game draws nothing there.
2. **Check the other ejections live**: Banish-type, Bribe exit, Yojimbo leaving, enemy ejections of party members;
   expected the same (escape flag, no motion) but not run here.
3. **`--pose-fight` stuck in Classic**: in the YKT-63 fight the tapper's Confirm doesn't advance Wakka's command
   window (window 16) in Classic, so `run-kick2.sh` stalls at u315-320 (logs/run-kick-clip-classic*.log); the
   game-frames auto-battle path works around it.
4. Remastered and Classic flame sizes for enemy burning weapons were not shot live (no enemy with flame gear in the
   developer saves used); they share the Compact path.
