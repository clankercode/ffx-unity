# B483 walk-model-mod: choose who the player walks as in the field (+ Lua API)

Owner request, 2026-12-16 19:5x: "a plugin to choose the character model used in the overworld (for walking
around). In via purifico we get yuna as the walkable model, so it should be possible and hopefully easy. This task
also includes any lua API extensions required."

## What is known

- The game swaps the controlled character itself in Via Purifico (`bvyt` rooms put Yuna in control). Find which
  script op or field variable picks the controlled character, and whether its walk/run motions, collision, camera
  follow and footsteps come with it. Read `upstream/` (read-only) and the Atel views (B68 atel-view, B73
  atel-breaks) to find it.
- Outfits: B438 costume-cloth and B439 wedding outfit use `RetargetRig` canonical swaps; B302 x2 models; B482
  battle-outfit-models is changing the same area now (merge `ffxu-dev` before you touch `RetargetRig` or
  `ModelDetailSettings`).
- Menu models: B252 menu-models, B414 loading-showcase-models.
- Lua mods: `docs/` mod API pages, `Runtime/Modding/ModHost.Api*.cs` (the newest API version is the one to extend),
  bundled mods under the mods folder; RULES "Lua first, grow the API".

## Do

1. Research first and write what you find in the report: how the game picks the field leader, what breaks when it
   is not Tidus (scripts that address the player by id, cutscenes, talk triggers, save points, chocobos, the
   airship), and whether the swap can be done by the game's own mechanism or only by drawing another model on
   Tidus's actor.
2. Build a bundled Lua mod "Walking model": an Esc › Mods action (or a Settings › Mods row) to pick any party member
   (Tidus, Yuna, Auron, Wakka, Lulu, Kimahri, Rikku) and their outfits where FFXU has them.
3. Grow the API as needed, with sandbox limits and tests: e.g. `ffxu.field.leader_model()`,
   `ffxu.field.set_leader_model(id)`, a `leader_changed` event. Document it on the API pages and bump the version.
4. Safe by design: saves unchanged by the choice (or only FFXU's own settings); revert to the story's leader during
   cutscenes and story scenes that need it (or say why it is not needed); both looks (Classic/Remastered) and HD
   models; walk/run animations and feet on the ground.
5. A self-test that walks a chosen member in the field (also B439 follow-up (b)), with pictures.

## Checks

- `tools/native.sh` clippy + test if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|ModHost|WalkModel|RetargetRig|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live on x-left GPU with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-mod`, developer saves only: walk as
  Yuna, Auron and Rikku (one outfit swap) in two rooms, both looks; a cutscene start with a swapped leader; pictures.
- Cost: the field frame with a swap vs without.
