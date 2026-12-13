land with follow-ups
reviewed head b0f2204c4

# B276 flame-stick review (Opus, high)

Lane head 114cb789c (code `ready c11e5d989`), merged with ffxu-dev at 262d32b9f, and review fix b0f2204c4. The gates
and the player were run at b0f2204c4.

## Findings

1. **Cause and fix confirmed.** B253 placed the flame on an anchor re-measured each capture from the game's sprites,
   which are posed at the capture's update, not at the drawn (blended) frame. That anchor then settled at 1/8 per
   capture, and the trail was a finite difference over the frame clock. Now `StateView3D.WeaponLine` gives the part
   transform and local grip/tip, and the tracker places the sheet on that line every frame (FireRuntime order 155,
   after StateView3D's poses at 100). The sprites only set how far along the line the fire runs. The trail steps on
   blended game time (`GameMoment` → `ReserveIdle.Clock`), with a cut and a jump-speed reset.
   - My own frames (`review/frames/{before,after}-x{1,2}-zoom.png`, clip frames 150-157): before, at ×2, the sheet
     floats above and behind the blade and starts mid-blade. After, at ×1 and ×2, it runs along the blade from grip
     to tip.
   - The plot agrees (before root 0.7-1.0 u mean, spikes to 2+ at ×1.5/×2).
   - Caveat: the lane's "after 0.000" numbers are measured against `WeaponLine` itself, so they prove the flame
     follows the line, not that the line is the blade. The frames are the evidence that the line is the blade, for
     Auron's and Tidus's swords.
2. **Lulu's doll (the lane's follow-up): same class, fixed (b0f2204c4).**
   - The doll is a skinned part, so its `localBounds` move about the part as it is posed. Its line length varies
     3.56-4.53 u, while the blades are constant at 13.46/15.78.
   - The tracker copied grip/tip/centre only when a capture was observed. Every off frame in the lane's track was the
     second drawn frame of the same update (same `snapUpd`, alpha 0.82-0.92), and those are exactly the frames where
     the drawn bounds had moved on from the capture's copy.
   - Fix: `EmitSources` re-reads `WeaponLine` each frame for the part it already holds. A different part still waits
     for the next capture, which keeps the swap and pool-reuse logic.
   - Cost: one cached lookup per tracked weapon (at most 8), no allocation.
   - Live (x-boss, b0f2204c4): every tracked weapon at ×1/×1.5/×2 is 0.000 off its line (max 0.000; the ×1.5 max
     was 0.288 before).
3. **The class.**
   - Party blades and gear: both go through the same line path.
   - Enemies: the owner/weapon lookup is the same code (actor kind 4 with a parent). No developer save reached a
     burning enemy weapon (not run live; follow-up).
   - Weapons with no readable mesh: fall back to B253's sprite anchor and `ClipRun`. The trail still steps on game
     time there, because `dt` is replaced by the game clock before both branches.
   - Hidden weapons: `onLine` needs the part `activeInHierarchy`, and `isShown` skips the flame.
   - Swapped weapons: a model change resets the slot, a new part resets the run, and pooled parts are compared by
     reference.
   - F7, leaving a battle, room change: `Reset()` on inactive, and the live checks pass (below).
4. **Cost.**
   - `WeaponLine` caches the largest part per PoolKey; no per-frame mesh scans; `MeshOf` uses `TryGetComponent` only
     when the part has no stored mesh. No per-frame allocation.
   - The lane's exclusive x-left run (3 flames, off→on): main work 3.354/5.069 → 3.255/4.821 ms, GPU 3.095/4.148 →
     3.119/4.223 ms (mean/p95). Flat.
   - Not re-measured after my fix: one lookup per weapon.
5. **Smoothness.** The sheet's root is placed through the drawn part every frame. The lean follows with
   `1-exp(-12·dt)` on game time, capped at 0.85 × the flame's height. `lean/blade-speed` falls with speed
   (0.025/0.016/0.013 at ×1/×1.5/×2), the expected result for a fixed game-time lag: a faster game swing moves more
   per game second, and the lean is capped.

## Fixes

- b0f2204c4: gear and blades follow the line as drawn every frame, not only at captures, plus the test
  `GearFollowsItsMeshEveryDrawnFrameNotOnlyAtCaptures`.
- 262d32b9f: merged ffxu-dev (67 commits, clean). The native plug-in was rebuilt and installed at b0f2204c4 before the
  player build.

## Checks (all at b0f2204c4 unless noted)

- `tools/unity.sh check`: FFXU compile ok (also on the lane head).
- `tools/unity.sh test EditMode "Fire|WeaponFlame|TorchBob"`: 99/99. The lane head gave 97/97.
- Mutation (one Unity run, both mutations at once):
  - Line refresh off: the doll test fails (0.608 off).
  - Game-time trail off: the speed test fails (×1.5 leans -0.368 against -0.263 at ×1).
  - Code restored afterwards.
- Sweep, `FFXU_XLEFT_DIR=…/flame-stick-review tools/xleft.sh sweep 7 15 27` (player synced at b0f2204c4): 3/3 PASS,
  3 exact map/update matches, worst mean 9.18/255.
- Live track on x-boss, hidden (devsave 32, Thunder Plains battle 18,0,5, Firestrike on Tidus/Auron/Lulu):
  - ×1/×1.5/×2: root, tip and middle 0.000 off the line, 0.000 px.
  - F7 PASS: no Remastered flames in Classic; the flames are back 1 frame after switching back.
  - Battle won and re-entered: PASS, first lean 0.000.
- Both boxes cleaned (`clean --all`, x-left and x-boss).

## Follow-ups

1. Enemy burning weapon not seen live (no developer save reaches one). Run the track on one when a save allows.
2. `WeaponLine` takes the largest part's longest local bounds axis. A weapon whose largest mesh is not its blade
   (a big guard or hilt), or whose blade lies diagonal in its bounds, would put the line off the blade. A census over
   all weapon models (line against the mesh's own principal axis) would settle it.
3. The lane's track numbers are self-referential (measured against `WeaponLine`). Add one image-based check (fire
   pixels against blade pixels) so a wrong line would show.
4. Fallback path (no readable mesh) still uses B253's sprite anchor, which lags. Its trail is on game time.

## Owner check

In the Thunder Plains (or any battle with Firestrike or another weapon fire), at ×1, ×1.5 and ×2:

- Watch Auron's and Tidus's swords at rest and through attacks. The fire should sit on the blade from grip to tip and
  trail it a little, by about the same amount at every speed, with no jumps on small movements.
- Watch Lulu's doll. Its fire should stay on the doll without twitching, ×1.5 included.
- Press F7 twice in battle. The fire comes back on the weapons at once.
