# B502 aeon-ko-body: a KO'd party member's body vanishes when an aeon is summoned

Owner report, build 219, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-17b/reports/2026-12-17_0041_omeg00_a/` (Omega Ruins battle, omeg00_a): "Rikku was KOd but then I summoned Anima and now
   rikku's body/ragdoll has disappeared. I didn't see it get pushed around, it just vanished."

## What is known

- KO bodies: B425 ko-body (d238e01f6, owner check 387), ragdolls R5/B345 (`Runtime/Battle/Ragdolls/`: RagdollDirector,
  RagdollBody, RagdollGuard, RagdollFloor); `SelfTests/AeonKoSelfTest.cs`, `Cameras/KoFraming.cs`,
  `SelfTests/RagdollSelfTest.cs`. Both B425 and B345 are in build 219.
- In the game, a summon sends the whole party off the field and the aeon takes the stage; on dismissal the party comes
  back. The KO'd member is part of that swap. Likely causes: the ragdoll is released/hidden when its fighter leaves for
  the summon and never rebuilt; or the game's own model is hidden while the ragdoll is also gone.
- What should happen: decide from the game. If the game hides the KO'd body with the party during the aeon, FFXU should
  too (then it must be there again after the aeon leaves); if the game keeps it, keep the ragdoll. Say what the game
  does (log line or the native state you read), not a guess.

## Do

1. Reproduce with a developer save (an aeon fight with a KO'd member; `--battle=` and a KO cheat or the self-test's
   way), log the ragdoll's and the model's state each step: KO, summon, aeon on field, dismiss/aeon KO, party back.
2. Fix the class: any party swap with a KO'd member (summon, aeon dismissed, aeon KO, Escape/Change in the menu, a
   reserve swap) keeps or restores the body the game's way.
3. Tests that fail first (EditMode rules for the director's state per event); extend `AeonKoSelfTest` to cover the
   KO-then-summon-then-return path with a PASS line.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|KoBody|KoFraming|AeonKo|Battle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names) and `python3 -I tools/check-test-filter.py` on it.
- Live on x-boss hidden with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeon-ko-body`, developer saves only: the self-test's
  PASS line, plus three pictures on x-left (KO body before summon, aeon on field, party back) for the lead to look at.

Runner: DeepSeek-Flash (trial); Opus-high review.
