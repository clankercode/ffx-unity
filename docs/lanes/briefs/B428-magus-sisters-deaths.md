# B428 magus-sisters-deaths: a defeated sister stays visible, each fades into its own pyreflies; Belgemine's farewell

Owner reports, build 201, Remastered, ×2, Belgemine's last challenge (Remiem Temple, `lmyt01`). Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0206_lmyt01_a/`: "the magus sisters during this fight with belgamine, the 2 i killed first
   disappeared until i killed the 3rd and then they showed up just to fade out into pyreflies. they should show
   back up like that, but they should proabably stay visible too (i expect they would in the base game)"
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0215_lmyt01_a/`: "okay first magus sister down hung around, then 2nd one down evaporated and first
   disappeared."
3. `.scratch/owner-2026-12-16a/reports/2026-12-16_0215_lmyt01_a_2/`: "then all 3 showed up again to evaporate together"
4. `.scratch/owner-2026-12-16a/reports/2026-12-16_0216_lmyt01_a/`: "but in this latter instance, only the last one down produced remastered
   pyreflies"
5. `.scratch/owner-2026-12-16a/reports/2026-12-16_0217_lmyt01_a/`: "when i kill all 3 at once, they fade out okay though"
6. `.scratch/owner-2026-12-16a/reports/2026-12-16_0218_lmyt01/` (the cutscene after the fight, Belgemine: "Destroy Sin
   and save Spira."): "We should have more pyreflies or they should be more concentrated lower down so this scene is
   more dramatic/interesting"

## What is known

- The game's own behaviour for the Magus Sisters (a 3-part enemy group that dies together) decides when bodies go;
  FFXU's death fade and pyreflies are B109 pyrefly-count (`ActorFader`, BtlChr boss deaths), B210 pyre-gpu,
  `Runtime/Effects/Remaster/PyreSmoke.cs`, `Runtime/ActorFader.cs`. B92 multipart-battle, B338 bossbar-kill-overkill.
- Likely: FFXU hides a dead member (ActorFader alpha 0, or a "dead" flag) while the game keeps it posed for the group
  death; when the last dies the game re-shows all three and FFXU's death trigger only fires for the one it sees die,
  so only the last makes Remastered pyreflies. All three at once works because each sees its own death.
- Check Classic: what does the game draw for a dead sister before the last falls?

## Do

1. Find what the game does with a dead sister (flags, visibility, motion) and match it: if the game keeps her
   visible, FFXU does too.
2. Each sister fades with her own Remastered pyreflies when the game dissolves her, whether one at a time or together;
   no hide-then-reappear.
3. Fix the class: every enemy group whose members die together (check other linked-death fiends/bosses with the
   battle data) behaves the same.
4. Tests that fail first (group death bookkeeping); live check on a developer save with the Magus Sisters (or a
   stand-in group battle via `--battle`).

5. Belgemine's farewell (report 6): denser Remastered pyreflies, gathered lower around her as she is sent (event
   pyreflies, not a battle death: find which effect/program draws them); judge against Classic and keep the cost
   within the pyrefly budget (B210).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PyreSmoke|ActorFader|Multipart|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/magus-sisters-deaths`, developer saves only: frame strips of
  one-at-a-time and all-at-once kills, both looks.

Runner: Opus high.
