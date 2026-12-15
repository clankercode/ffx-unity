# B425 ko-body: Rikku's ragdoll legs and floating, and the camera keeps a KO'd body in view

Owner reports, build 198, Remastered, ×2. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0035_nagi00_a/` (Calm Lands, `nagi00`, Catoblepas): "rikku's rag doll legs are a bit f'd up."
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0036_nagi00_a/` and `.scratch/owner-2026-12-16a/reports/2026-12-16_0036_nagi00_a_2/` (same): "her legs are a bit f'd up but that's
   actually not really an issue because she's been hit hard, but the more important thing is she's like not properly
   making contact with the ground. so she's frozen." / "maybe it's because of her ribbons or something having
   collision and not being flexible enough?"
3. `.scratch/owner-2026-12-16a/reports/2026-12-16_0019_nagi00_a/` (same fight): "when a party member has been KO'd and their ragdoll is no longer
   visible on screen, the camera should pull back a bit (within limits) to keep the body visible."

## What is known

- Ragdolls: R5, B192 ko-ragdoll, B278 ragdoll-crash, B345 ragdoll-float (f5d614684, in build 198: drift and tumble
  that fade over 9 s then sleep at the drooped height; Rikku's legs were folded under her before it).
  `Runtime/Battle/Ragdolls/` (RagdollBody, RagdollFloor, RagdollRig, RagdollPlan, RagdollModels).
- The 0036 screenshot: Rikku KO'd on Calm Lands grass, knees bent, feet raised, her blue ribbons (cloth) stiff out to
  the side; the body sleeps before reaching the floor. Suspects: ribbon/belt bones given colliders that prop the body,
  the sleep threshold reached mid-air, or the floor height read wrong on this battlefield.
- Battle cameras: B52 battle-cameras, `Runtime/UI/Battle/BattleCameras.md`.

## Do

1. Find why Rikku (and check every party member and aeon) can sleep off the floor; cloth/accessory bones never
   collide or hold the body up; a body never sleeps while any part is above the floor by more than a small margin.
2. Legs settle naturally (no folded or crossed-through knees); compare pictures for all seven characters.
3. Camera: while a KO'd body is off screen and the battle camera is FFXU's own (not a game script camera), pull back
   or widen within limits so the body is in frame; never fight a game camera; setting on by default.
4. Tests that fail first: ribbons excluded from colliders; no sleep above the floor; camera framing includes the body.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|BattleCamera|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-body`, developer saves only: KO pictures for each character
  on flat and sloped ground; a clip of the camera keeping a body in view.

Runner: Opus high.
