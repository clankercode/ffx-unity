# B353 ctb-chains: turn-order portraits ignore thin chains, cloth and props when framing (Anima)

Owner bug report 2026-12-14 21:48 (build 179, Remastered, battle, `sins02_a`, Anima summoned, battler #13):
"The Anima avatar in CTB bar is too zoomed out due to the chains. If we have an existing way to deal with this
kinda thing, we should fit existing patterns." Text copy with screenshot (no saves):
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/2026-12-14_2148_sins02_a/` (`report.md`,
`screenshot.png`, `player-log-tail.txt`: the `ffx portraits: chr ... framed ...` lines show each battler's mode).

## What is known

- `Runtime/UI/Battle/BattlePortraits.cs` frames each avatar (`Aim`): party on head bones; fiends and aeons on the
  game's head point (`Face` / `HeadFrame`), else by shape modes from lane B37 (humanoid, quadruped, midpoint,
  frame-all), measured from the mesh's points (`solid`, `height`, `length`, `width`). Brief:
  `docs/lanes/briefs/B37-ctb-portraits.md`. Measuring tool: `PortraitSelfTest.cs`
  (`--selftest-portraits --devsave=N --battle=F,G,N --portrait-shots=DIR`).
- Anima's chains (long, thin parts far from her body) widen the bounds the framing uses, so her face ends up
  small in the disc.

## Do

1. Measure Anima's portrait now (a developer save with Anima, or an aeon battle) and which framing path it takes.
2. Fix the class with the existing pattern: thin, far-reaching parts (chains, long cloth, weapons, tails, effects
   attached to the model) must not set the frame. Prefer a robust extent (e.g. a trimmed or density-weighted set
   of points, or the head point when the model has one) over the raw bounds. Keep B37's modes and their pictures
   for the fiends that already look right.
3. EditMode tests that fail first: a body with long thin outliers frames like the body without them; the B37
   cases keep their mode and fill.
4. A census over every aeon and a spread of fiends (`--selftest-portraits` across developer saves and battles):
   fill share before/after; list any whose mode or fill changed, with pictures.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Portrait|BattleHud|Ctb"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains`), developer saves only: Anima and the other
  aeons, plus the Larva/Gold Element battle `--battle=34,0,0` from B37, both looks. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/ctb-chains/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, the rule, the census with
pictures, tests (fail before / pass after) and an owner-check line. Commit it last with `git add -f`.
