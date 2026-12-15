# B381 baaj-underwater: the Remastered underwater look in Baaj, caustics above water, flashing overlays

Three owner reports, build 17x, Baaj ruins, Remastered. Read only their text and screenshots (and `snapshot.txt`);
never load or copy a report's saves:

1. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1618_bjyt02/` (Underwater Hall, map 49): "underwater look in
   remastered still looks wrong, maybe it's just baaj temple here?"
2. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1618_bjyt02_2/` (same room): "atmospheric looks wrong too. we have
   like caustics playing over above-water stuff for example."
3. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1723_bjyt08/` (Underwater Passage, map 295): "some of the effects
   over the screen here flash a bit".

## What is known

- The Remastered underwater look is R8 then B93 (`Runtime/Look/Underwater/`, `README.md` first; briefs
  `R8-underwater.md`, `B93-underwater-2.md`; evidence `.scratch/landed/underwater*`). B93 hid the game's screen-wide
  underwater overlays by kind (not by id) and added a clear look; `bjyt02-fp22` was R8's Baaj overlay id.
- Caustics: `Runtime/Look/Caustics/` (and `CausticGlass/`). The owner sees caustics on parts that are above the water
  line in a room that is partly underwater, so the caustics or the underwater look are gated per room (or per
  camera) rather than per pixel / per surface below the water.
- Flashing screen effects in bjyt08: the game's own screen effects (overlay sheets) and FFXU's capture/blend paths
  (B27 game-frames effect blend above ×1, B76 fx-capture, B331 light-flicker-1x). Find which effect flashes and why
  (a hidden-then-shown overlay, a sheet B93 hides on some frames only, a blend at speed, a frame where the look is
  off).

## Do

1. For each report, find the cause with evidence (which layer, shader, gate or effect id; frames where it differs).
2. Underwater look: in rooms that are partly above water, the underwater look and caustics apply only below the water
   surface (per pixel or per surface, by the room's own water plane/height if it has one); fully underwater rooms
   keep today's look. Compare the room with the game's Classic look and say what Remastered adds.
3. No flashing: every screen effect in bjyt08 is steady frame to frame at ×1 and ×2 (or matches the game's own
   flicker at ×1).
4. Fix the class: census every underwater or partly underwater room (Baaj `bjyt*`, Besaid/Luca/Macalania water
   rooms, the Via Purifico swim, the Sin rooms) for caustics over dry parts and for flashing overlays; fix all that
   share the cause.
5. Tests that fail first (the above-water gate; the steady overlay rule).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Underwater|Caustic|Fx|LiveLook|Water"` (narrow to what you
  touch).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater`, developer saves only (make one with the dev
  tools for bjyt02 and bjyt08 if none exists; say how): pictures in both looks of bjyt02 (above and below the water
  line) and bjyt08, and a frame-by-frame log (or short 60 fps clip) of the flashing overlay before and after.
  Look at every picture yourself and say what each shows.
- Cost: GPU and main-thread mean/p95 in bjyt02 before and after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- The bjyt02 encounter counter over the minimap and the "Z: surface / X: dive" hint (other reports).
- HD Tidus's shirt in bjyt12.
