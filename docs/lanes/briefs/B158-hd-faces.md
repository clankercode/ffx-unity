# B158 hd-faces: high-detail field models move like the game's (mouths, hair, eyes, fingers, hands)

Owner bug reports (2026-12-08, builds 090/091, Remastered, Settings › Graphics › High-detail field models on):
- klyt11: "lulu's high res model in this cutscene at least doesn't lipsync (mouth stays closed, but it moves with
  lower poly model (toggled via f7 to confirm))"; "lulu's hair sticks out (needs to hang down instead)";
  "kimahri's eyes are a bit weird"; "kimahri's fingers here (high res model) look not good".
- klyt03: "yuna doesn't have mouth movements here, similar to lulu. also hand pose seems wrong."
- swin02: "tidus's mouth doesn't move. yuna's does now (didn't in a previous cutscene). we should make sure all the
  high poly models are rigged correctly. Wakka already worked, I know that much." Then: "Tidus's mouth works here,
  maybe because it was always the high poly model" (a cutscene that asks for `c101` itself).
- lchb03: "a strange marking over high poly faces sometimes ... Seymour ... a pattern over the close half of his
  face"; "seymour's mouth on high poly model doesn't move when his low poly model's mouth would".
- lchb13: "wakka's hair moves a bit when in the lower poly / classic mode, but doesn't in the high poly model (but it
  should)".

The owner also said (on the animation layer, 2026-12-08): lane 6 (B90's `c10x` models onto the new layer) waits
"once we've figured out lip sync, animations, fingers, etc." This lane is that work.

## Where the code is

`unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/` (lanes B90, B116): `ModelDetailSettings.cs` (the
`c00x → c10x` swap, `RetargetJaw`, `RemapHiddenPartsMask`), `ModelRetarget.cs` (5-pass bind-pose retarget: exact,
chain, finger, jaw matches; `R_low^-1 · R_high`), `HighDetailClothDrape.cs` (single-bone strips draped to a static
rest), `ProceduralBlink.cs` (eyelid elements), `README.md`. The game's own `c10x` path (a cutscene that asks for
the high model) already animates mouths and faces natively: compare against it.

## Do (fix the class, not each report)

1. **Census first.** For each swapped pair `c001..c008 → c101..c108`: which low-model bones the game animates in
   field and cutscene motions (jaw/mouth, eyes/eyelids, fingers, hair and cloth chains), and which of them reach a
   high-model bone through `ModelRetarget`, with what match kind. Also any face motion that is not a bone (texture
   animation `txAn`, UV scroll, a mouth texture swap, `MOUTH_AUTO_TALK`): how the low model shows a mouth and how
   the native `c10x` path does. Write the table into the report before fixing.
2. **Mouths.** Make every swapped model's mouth follow the game whenever the low model's would (Tidus, Yuna, Lulu,
   Seymour, and check Auron, Kimahri, Wakka, Rikku). Whatever drives it (bone, texture animation, blend), drive the
   high model the same way the native `c10x` path does.
3. **Hair and cloth chains.** Multi-bone chains the game animates (Wakka's hair, Lulu's braids) follow the game's
   motion on the high model; Lulu's hair hangs down instead of sticking out (check whether `HighDetailClothDrape`
   or an unmapped chain causes it).
4. **Eyes, fingers, hands.** Kimahri's eyes look right (eyelids/blink elements, eye bones); fingers bend as the
   low model's do (Kimahri, and check every model); hand poses match (Yuna). If a finger or hand can't map
   cleanly, keep the high model's bind pose for that part rather than a broken one, and list it.
5. **The face marking.** Find and fix the pattern on Seymour's high-detail face (lchb03): a texture/UV/normal
   issue, a second material, SSAO/outline, or a hidden-part mask (`RemapHiddenPartsMask`). Check the other models
   for the same.
6. **A self-check** that later lanes and the release can run: per swapped model in a cutscene with speech, the
   high model's mouth (and any chain) moves when the low model's does (e.g. the per-frame jaw angle or mouth state
   of both, correlated), plus the census as an EditMode test on recorded bone data if feasible.

## Saves

Owner save copies (read-only; copy into your run folder for `--loadpack=`, never write or commit them, delete your
copies when done), under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/`:
- `2026-12-08_1738_klyt11/last-save/ffx_000` and `2026-12-08_1741_klyt11/quick-save/` (Kilika temple, Lulu,
  Kimahri);
- `2026-12-08_1814_klyt03/last-save/ffx_099` (Yuna);
- `2026-12-08_1845_swin02/last-save/ffx_119` (the boat, Tidus/Yuna);
- `2026-12-08_1905_lchb03_2/last-save/ffx_129` (Seymour);
- `2026-12-08_1906_lchb13/last-save/ffx_131` (Wakka).
Each folder has the owner's `screenshot.png` and `report.md`. Developer saves as well for field rooms.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|ProceduralBlink"`.
- Live on x-left, High-detail on, Remastered: before/after pictures and a short 60 fps clip for each report's
  scene (mouth closed vs moving, hair, eyes, fingers, the face) under `.scratch/hd-faces/` (never in git). The
  self-check passes on at least the four mouth cases. High-detail Off and Classic are untouched (the sweep exact,
  `tools/xleft.sh sweep 7 15 27`). Cost with High-detail on (main-thread work, render, GPU; mean, p95) before/after.

## When done

`.scratch/hd-faces/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the census table, each report's cause
and fix, what could not be fixed and why, pictures/clips, cost, files changed, tests, owner-check text. Note
anything lane 6 (`anim-b90-onto-layer`) should know.
