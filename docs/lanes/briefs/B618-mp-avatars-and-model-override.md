# B618 mp-avatars-and-model-override: extra multiplayer avatar models (Jecht, Braska, ...) & plugin alt-model override

Owner reports, build 301 (`4e37fe0d`), Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`;
never load or copy a report's saves.

1. `.scratch/owner-2026-12-31a/reports/2026-12-31_1506_omeg00/` — `omeg00` (Omega Ruins, map 258, Multiplayer lobby
   Avatar picker showing only Auto + 7 party members):
   > "Shouldn't multiplayer allow for avatar/char models like jecht and braska too?"
2. `.scratch/owner-2026-12-31a/reports/2026-12-31_1858_omeg00/` — `omeg00` (Omega Ruins, map 258, Multiplayer room active
   with `walk-model` mod also enabled drawing Wedding Yuna while Avatar `Rikku` was selected):
   > "with multiplayer, it should detect if alt character models are being used and overwrite that while it's active.
   > (plugins should eb able to do this)"

## What is known
- **Multiplayer avatars (`1506`):**
  - `unity/FFXUnity/Assets/FFXU/Runtime/Field/RemoteFigures.cs` currently restricts `Supported(int model)` to `1..7`
    (`c001`–`c007` / `c101`–`c107`: Tidus, Yuna, Auron, Kimahri, Wakka, Lulu, Rikku).
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/avatars.lua` (`avatars.MODELS`) and `lib/lobby.lua`
    (`avatar_items`) only expose those 7 models.
  - Check what character/NPC models exist in FFX's archive with compatible humanoid/walkable rigs (e.g. Jecht, Braska,
    Seymour, Dona, Isaaru, Shelinda, Cid, etc. — especially Jecht & Braska as explicitly asked) and check wire
    compatibility with `Pose.model` (u8 on the relay, so 1..7 keep their exact IDs and extended IDs `8+` degrade cleanly
    to Auto on desktop/older clients!).
- **Alt character model detection & plugin override (`1858`):**
  - `unity/FFXUnity/Assets/FFXU/Runtime/WalkModel.cs` and `ModHost.Api38.cs` (`ffxu.field.leader_model()`,
    `ffxu.field.set_leader_model(id[, outfit])`) currently track a single `WalkModel.Owner` and allow `walk-model`
    (which is enabled in the owner's profile!) to draw Wedding Yuna on the local leader, while `Settings › Graphics ›
    Character models` (`CharacterCostumes`) can also override party member costumes (e.g. Yuna -> Wedding Dress `c121`,
    affecting both leader and remote figures if applied globally!).
  - Notice in `1858_omeg00/screenshot.png`: `walk-model` is active (showing Wedding Yuna on the local leader) AND the
    player picked `Rikku` in Multiplayer's Avatar tabs, expecting Multiplayer to detect alt character models and
    temporarily override them while multiplayer is active (and expose a clean plugin API so mods can override/yield
    alt character models cleanly and restore the player's prior model when the overriding mod leaves/stops — analogous
    to how API 70 lets multiplayer suspend Smarter Autobattle cleanly!).

## Do
1. **Plugin API for detecting and overriding alt character models (bump `ModManifest.CurrentApi` cleanly & document in
   `docs/modding.md`):**
   - Allow a plugin to detect whether an alt walking model or character costume override is active (`leader_model()`
     already reports `id`/`outfit`/`shown_model`/`status`; expose owner/override/costume state cleanly if needed) and
     **temporarily override** the leader's walking model (and optionally suppress global alt-costume swaps on the leader
     / remote figures while active) with a clean stack/precedence or suspend-and-restore mechanism:
     - When an overriding plugin (like `multiplayer`) sets an override, `walk-model`'s previous choice is remembered (not
       erased!) and restored automatically the moment the overriding plugin clears its override, leaves the room, or
       stops!
     - `walk-model` (and Esc › Mods status line) handles being overridden cleanly without fighting back or logging errors.
2. **Multiplayer local-model override (`mods/multiplayer/`):**
   - While connected to a multiplayer room, detect if an alt character model (`walk-model` or costume) is active and
     apply the player's chosen multiplayer avatar (or clean override when a specific avatar is selected / room is active),
     restoring the player's prior `walk-model` / alt model automatically when leaving the room or disabling multiplayer!
3. **Additional avatar models (Jecht, Braska, and any other clean playable-rig FFX characters):**
   - Extend `RemoteFigures.cs` (and `WalkModel.cs` so the local leader can also walk as Jecht/Braska when selected as
     multiplayer avatar!) to support Jecht and Braska (and any other verified walkable humanoid NPCs that fit cleanly
     without broken rigs or missing animations; check canonical rig / retargeting in FFXU).
   - Update `mods/multiplayer/lib/avatars.lua` & `lib/lobby.lua` so the Avatar selector exposes the new models cleanly
     within the 1280×720 lobby window budget (zero scroll overflow, zero budget regressions).
   - Preserve wire compatibility: `1..7` remain unchanged; `8+` encode cleanly in `Pose.model` (u8) and fall back cleanly
     on clients that only know `1..7`.
4. **Tests (failing first):**
   - EditMode tests covering: plugin override & automatic restore of `WalkModel` on release/stop/disconnect, non-fighting
     behavior with bundled `walk-model`, Jecht & Braska model resolution/validation in `RemoteFigures` and `WalkModel`,
     `mods/multiplayer` lobby fit at 1280×720 and Pose round-trip for new avatar IDs, `ModdingTests`,
     `ModdingToastFitTests`, `UiWarmGlyphsTests`.

## Checks
- `tools/unity.sh check`
- `tools/unity.sh test EditMode "<WalkModel / RemoteFigures / ModApi38 / ModApi60 / Multiplayer / ModdingTests / UiWarmGlyphsTests filter>"` (verify with `tools/check-test-filter.py`)
- Live screenshot check on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mp-avatars-override`, developer saves only)
  confirming Jecht and Braska render cleanly with walk/idle animations and that entering/leaving multiplayer cleanly
  overrides and restores `walk-model`.
- `python3 -I tools/check-privacy.py`

## Not this lane
- Do not break `mods/multiplayer` default-off (`enabled = false`) or desktop Wander/Co-op wire compatibility.
