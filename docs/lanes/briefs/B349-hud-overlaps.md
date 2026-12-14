# B349 hud-overlaps: HUD pieces avoid each other smoothly (fiend bars, command menu, capture counter, minimap)

Owner bug reports (2026-12-14). Text copies with screenshots (no saves) under
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/`:
- 2147 (`2026-12-14_2147_sins02_a/`, battle): "the 'Exoray A' fiend health bar jitters because it is conflicting
  with the command menu. perhaps a smooth adjustment that is 0 far away and ramps up as you get closer would
  prevent this."
- 2157 (`2026-12-14_2157_sins02_a/`, battle): "capture helper overlaps with fiend bar (from bossbars). i think we
  have another issue for redoing the captured helper counter thing."
- Earlier (build 171, field): the encounter counter window overlaps the minimap; "capture 0/10" sits over HP bars;
  the owner floated a left-side panel.

## Do

1. One shared rule for HUD pieces that can meet: fiend/boss bars (the bundled boss-bars mod's draw calls through
   `ModHudView`), the command menu, the capture helper/encounter counter, the minimap, party HP. Each piece has
   a keep-out rectangle; a piece near another is pushed by an amount that is 0 beyond a margin and ramps smoothly
   (no frame-to-frame jitter, no snapping; eased over time) as they get closer. Fix the class, not one pair.
2. Move the capture helper / encounter counter so it overlaps neither the fiend bars nor the minimap (a left-side
   spot if that reads best); keep it readable at 16:9 and 21:9.
3. EditMode tests that fail first: the push curve (0 far, monotone, continuous), two pieces approaching over frames
   without oscillation, and no overlap at the screen sizes the HUD tests use.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|HudAnim|Modding|BattleHud|Capture|Minimap"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps`), developer saves only: a battle with a
  fiend bar near the command menu (a clip at 60 fps showing no jitter), a capture battle in the Calm Lands if a
  developer save reaches one, and the field counter with the minimap. Both looks.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/hud-overlaps/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the rule, which pieces use it,
tests (fail before / pass after), pictures and clips, and an owner-check line. Commit it last with `git add -f`.
