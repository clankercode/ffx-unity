# B507 x2-yuna: FFX-2 Yuna's hair, skirt, ribbon and hair tail

The FFX-2 Gunner Yuna model (B302 x2-models; cloth B438, hair motion B442) has four faults. All of them are in the
FFXU hair/cloth work on one model, so one lane fixes them together. Owner reports, build 227, Remastered, ×2. Read only
their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. **Hair at her right temple** (owner screenshot in chat, 2026-12-17 14:19; copy
   `.scratch/owner-2026-12-17c/yuna-hair.png`): "We kinda f'd up her hair (see box). probably when adding physics."
   The red box is on the picture's left (her right side), from the crown down to the eye. The top layer ends in a
   separate lump that sticks out. Below it, bare forehead and temple show between the lump and the side hair, which
   starts lower, near the eye. The game's model has one continuous layer of hair there, lying close to the head.
2. **Skirt through the leg**: `.scratch/owner-2026-12-17c/reports/2026-12-17_1418_genk04/` (Moonflow South Wharf,
   field): "yuna ffx-2 gunner model: her leg shows through the left side. the dress/skirt thing should interact with
   the leg so it doesn't clip into it." The long side panel hangs from her left hip. Her left leg (thigh to boot) shows
   through it, so the panel isn't kept on the outside of the leg. Zoom: `.scratch/owner-2026-12-17c/genk04-yuna-zoom.png`.
3. **Ribbon into the other leg** (owner in chat, 2026-12-17): "the ribbon she has on the other side clips into her
   leg". This is the long red rope or ribbon with the purple tie and tassel. It hangs from her back and right hip, down
   past the right thigh to the boot, and passes into the leg instead of lying against it. The same screenshots show it.
4. **Hair tail jumps in her idle**: `.scratch/owner-2026-12-17c/reports/2026-12-17_1423_genk01/` and `..._2/` (Moonflow
   South Bank, field, standing idle, taken a few seconds apart): "yuna ffx-2 model hair-tail left" / "hair-tail
   right". The owner in chat: "her long hair tail thing moves abruptly back and forth during her idle anim". In the
   two pictures the long red tail from the back of the head points to opposite sides. It snaps between sides in the
   idle when it should hang and sway. Zooms: `.scratch/owner-2026-12-17c/{3_genk01,genk01_2}-zoom.png`.

## What is known

- FFX-2 models: B302 x2-models (`--x2-proto=c002:x2_c001`, the Yuna swap setting); evidence `.scratch/landed/x2-models`.
- Cloth: B438 costume-cloth (`.scratch/landed/costume-cloth/REPORT.md`) found FFX-2 Yuna's skirt "already cloth (6
  chains, #302)". It added "cloth keeps its side of legs, arms and frames" (c1ba8d484), but the skirt here still
  goes through the leg. It also noted that x2_c001 cloth chains name elements missing from the glb (90, 93, 102, 108,
  115, 121), so some chains may be dropped or rooted wrong. B469 wedding-dress-cloth did the same work for the wedding
  outfit.
- Hair: B442 hair-motion (`.scratch/landed/hair-motion/REPORT.md`): "FFX-2 Yuna's Hair.0 was already intact"; `Hair*`
  specs use a rest-relative spring (`HairSpring`), and `ChainBones` walks through unmapped pivots. B305 hanging-braids
  gave Yuna's FFX tail world-space chains with gravity and body capsules. Code: `Runtime/Look/Hair/` (HairStrands,
  PartyHairRuntime, HairSurface, PartyHairProfile, HairMeshArrays), `Runtime/ClassicLibrary.Hair.cs`,
  `Animation/ClothChains.cs` (`ClothChainDriver`).
- Likely causes, to confirm and not assume:
  - (1) a hair chain or region whose root/pin mask takes in part of the top hair layer, or a head collider pushing it
    out;
  - (2)/(3) the skirt panel and the ribbon chain don't collide with the leg capsules, or the capsules are the wrong
    size or bones for this model;
  - (4) the tail's spring target flips side when the idle's head/neck turn crosses some angle (a sign flip in a
    rest-relative or swing-limit rule), or the chain is reset or re-rooted mid-idle.

## Do

1. **Find each cause with numbers before fixing it.** Render FFX-2 Yuna (developer save, swap on), close up:
   - the hair from the owner's angle, with the hair physics off, then each hair feature off one at a time (sway,
     strands, gap fill, rebuild);
   - the plain game model with no FFXU hair work;
   - a 60 fps clip of her idle, standing, for at least 10 s;
   - walks and turns, viewed from behind and from each side, to show the skirt and the ribbon against the legs.

   Log per frame: the tail's tip offset from rest (side to side), the deepest point of the skirt and ribbon inside
   the leg capsules, and how far the hair-crown vertices move from rest.
2. **Fix the class, not the spot:**
   - Hair that sits close to the skull in the game's model never moves away from it. This holds for every HD head with
     hair physics, not only this one.
   - Every cloth and hair chain on a character stays outside that character's leg and body capsules (FFX and FFX-2
     models, all outfits).
   - A chain's swing never flips side on its own while the body barely moves; the idle sways smoothly, as `all 3D
     animation smooth` requires.
   - Fix the x2_c001 chains whose elements are missing, if they are the cause.
3. **Tests that fail first** for each rule (EditMode). Add a census across all HD/FFX-2/outfit models: the
   crown-region displacement, the deepest point inside the leg capsules over a walk and the idle, and the tail's
   side flips per minute of idle. Each has a limit.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|PartyHair|HairStrands|HairSurface|Cloth|ClothChain|X2|Costume|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names) and `python3 -I tools/check-test-filter.py` on it.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-yuna`, developer saves only (genk01/genk04 if a
  developer save reaches them, otherwise any field room with FFX-2 Yuna leading). Take before and after shots of each
  of the four faults at 60 fps, plus the FFX Yuna, Rikku (both models) and wedding-dress views to show nothing else
  broke. Sweep `7 15 27`. Give the cost of the hair and cloth passes before and after (main + GPU, mean/p95).
- The lead looks at the pictures. List each one in the REPORT with what it should show.

Runner: Opus high (pictures, careful bisection); Opus-medium or glm54 review; the lead checks the pictures.
