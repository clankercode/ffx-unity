# B534 walk-model-physics-2: hair, sleeves, boots and tails on the walking model

Owner reports, build 236, Remastered, Macalania Woods North (`mcfr02`), walking model mod on (leader c001 drawn as
Yuna, then Kimahri), mostly ×0.5. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-18b/reports/2026-12-18_0132_mcfr02/` (Kimahri walking): "kimahri while walking needs tail
   physics. looks a bit silly otherwise."
2. `..._0133_mcfr02/`: "yuna while walking has crazy hair physics"; `..._0134_mcfr02/`: "see? yuna hair";
   `..._0134_mcfr02_3/`: "woah hair!"; `..._0134_mcfr02_4/`: "hair".
3. `..._0134_mcfr02_2/`: "and hair physics again. also she needs cloth physics for the sleaves and any other things
   she has that should move."
4. `..._0135_mcfr02/`: "yuna's boots clip through her dress while walking". The shot from behind shows a boot through
   the back of the skirt.

## What is known

- B514 walk-model-yuna (LANDED 2567e6dbf; BACKLOG, owner check 463) gave the walking model its own moves, hair springs
  on every model with hair, and cloth chains that feel the body's motion. B483 walk-model-mod (`Runtime/WalkModel.cs`).
- Hair: `Runtime/Look/Hair/` (PartyHairRuntime, HairStrands, PartyHairProfile, HairSpring), B442 hair-motion, B245,
  B305 hanging-braids (Yuna's tail, Kimahri's mane), B507 x2-yuna (rest-relative spring, abrupt idle swings fixed).
  "Crazy" at ×0.5: suspect the spring stepped per game update vs per frame, a time step that is wrong at low speed, or
  the walk-model root motion fed as a jump. Measure before guessing.
- Cloth: B208 cloth-drape, B194 hd-sleeves (HD sleeves), B438 costume-cloth, B469 wedding-dress-cloth; whether Yuna's
  sleeves get a drape on the walking model is the question. Boots through the skirt: leg capsules vs skirt chain on the
  walking model's own walk (B507 fixed the same on the FFX-2 skirt).
- Kimahri's tail: no hair/cloth spec today (check PartyHairProfile and the cloth specs for c003).

## Do

1. Measure first: per-frame hair tip travel and the spring's time step at ×0.5/×1/×2 with the walking model, against
   the same character as the real party leader in a cutscene-free room. Find the cause, fix the class (every model and
   speed), and test it.
2. Sleeves and other loose parts (Yuna's sleeves, obi ends; check every party model) get cloth on the walking model,
   as they have in battle/field where they already do. Kimahri gets a tail chain with the same body-motion feel.
3. The skirt stays outside the legs while walking and running (leg capsules on the walking model's skeleton).
4. Tests that fail first; a census over party models c001-c007 (and the costume models) of which loose parts have
   chains.

## Checks

- `tools/unity.sh check`; filtered EditMode (Hair|Cloth|WalkModel + `AllocationWindowsRuleTests|UiOrderTests`).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-physics-2`, developer saves only: 60 fps clips of Yuna
  and Kimahri walking in mcfr02 (or a nearby room) at ×0.5 and ×1, from behind and the side; before/after. Sweep
  `7 15 27`. Cost before/after.
