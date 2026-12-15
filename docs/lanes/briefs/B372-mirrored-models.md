# B372 mirrored-models: Gemini B drawn inside out (and every other mirrored model)

Owner report 2026-12-15 09:55, build 186, Remastered, Sin · Sea of Sorrow battle (`/btlmap/sins/sins02_a/`):
"Gemini B here probably needs faces flipped or something. looks backwards/insideout". Read only the text and the
screenshot: `/data/projects/ffx-unity/.scratch/owner-2026-12-15/reports/2026-12-15_0955_sins02_a/` (`report.md`,
`screenshot.png`, `snapshot.txt`). Never load or copy a report's `quick-save/` or `last-save/`.

## What is known

- Gemini A and Gemini B are the same model; the game draws B as A's mirror image. In the screenshot B shows its
  inside faces (dark interior, missing front plates), A looks right. A mirrored transform (negative determinant)
  reverses triangle winding, so back-face culling hides the outside and shows the inside unless the cull mode (or
  winding) is flipped for that draw.
- FFXU draws battle models itself (`Runtime/Battle/`, `StateView3D`, `ObjectMatrix` = `Mirror * M * Mirror`, B191
  battle-models, B174 backfaces). B174 fixed a different backface class; check whether its rule covers a negative
  determinant at all.

## Do

1. Reproduce from a developer save (Room Graph warp or `--battle=` to the Gemini fight; ask nothing of owner saves).
   Pictures of A and B, both looks.
2. Fix the class, not Gemini: wherever FFXU builds a model's world matrix (battle, field, cutscene, menus, portraits,
   reflections and shadows), a negative determinant must flip culling (or winding) for that draw, in every pass that
   culls (main, depth/normals prepass, shadow caster, outline, mirror/SSR). No per-frame allocation; no extra pass.
3. Census: list every model the game draws mirrored (battle formations, field objects, cutscenes) and show a
   before/after picture of a few, so we know what else was inside out.
4. Classic look: check whether the game itself culls these (Classic must match the game).
5. Tests that fail first: the cull choice for a negative-determinant matrix, in each pass helper you touch.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|StateView|Backface|Outline|Shadow"` (adjust).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirrored-models`, developer saves only; look at the pictures
  yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirrored-models tools/xleft.sh --host x-left sweep 7 15 27` exact.
- Cost: main + GPU in the Gemini fight before/after (mean + p95).

## Not this lane

- Gemini's battle rules, other monsters' textures.
