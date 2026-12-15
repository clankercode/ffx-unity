# B439 yuna-wedding-outfit: a third Yuna outfit choice, her high-poly wedding dress

Owner request 2026-12-16 (in chat): "in addition to ffx-2 yuna, add a choice to use her hi-poly wedding dress model,
too. So the choices are FFX, FFX-2, or wedding dress."

## What is known

- **The setting:** Settings › Graphics › Character models › Yuna is a two-way choice today, FFX or FFX-2.
  - Row: `UI/OptionsPanel.cs` (`OutfitLabels`, ~line 333).
  - Stored value: `UserSettings.YunaModel` (`""` = FFX, `"x2-gunner"` = FFX-2).
  - Command line: `--x2-yuna`.
  - Resolver: `Look/ModelDetail/ModelDetailSettings.cs` (`OutfitPair`, `ResolveModel`, `X2PoolKeys`, the
    Classic/Remastered + battle rules).
  - Earlier lane: B302 x2-models, `.scratch/landed/x2-models/FEASIBILITY.md`.
- **The model:** `c122` is the game's own HD wedding-dress Yuna (the Bevelle wedding). B302 lists it as a story
  outfit that falls back to FFX. It is FFX data, so unlike FFX-2 it needs no `FFX2_Data.vbf` and is always available.
- **What to find out:**
  - Whether a standard-detail wedding model exists. If one does, decide which detail level goes where (Classic,
    battle) the way `OutfitPair` does for FFX-2. If none does, use `c122` everywhere the swap applies; the owner asked
    for the high-poly one.
  - Its bones against `c102`/`c002`. It is the same character, so motions should map more directly than FFX-2's did.
    Check both the retarget path (`RetargetRig`) and whether a plain FFX skeleton map is enough.
  - Its cloth: the long skirt and the veil. Does the game ship cloth or strands for it, and do the B208 drape and
    `ClothChains` (B438 is adding FFX-2 Yuna's skirt now) cover it?
  - Its weapon socket (the staff in battle), its eyes and blink (`ProceduralBlink`), and its portrait and menu
    previews (party picker B150/B382, status page, loading showcase B414).

## Do

1. **The row becomes three-way:** FFX / FFX-2 / Wedding dress.
   - Keep the stored ids backward compatible (`""`, `"x2-gunner"`, plus a new one, e.g. `"wedding"`).
   - Wedding dress stays enabled when the FFX-2 data is missing; only FFX-2 greys out.
   - The description line names all three choices.
   - The command line accepts the new value.
   - The Lua/settings API, if it exposes the outfit, follows.
2. **Where it applies:** everywhere the FFX-2 swap does: field, battle, cutscenes, menus, portraits and previews, in
   both looks.
   - Story outfits keep their own models: the diver and underwater `c80x` variants stay as they are.
   - During the wedding scenes themselves, the swap is a no-op.
3. **Motion, cloth and face:**
   - Walk, run, battle idle/attack/hit/KO/victory and summon all play without stretched limbs or a broken pelvis.
     Run the B302 retarget checks.
   - The skirt and veil hang and swing, with no clipping through the legs at a walk. Share the rule with B438.
   - Eyes, blink and the mouth while talking all work.
   - The staff sits in her hand.
4. **Tests that fail first:**
   - the resolver picks `c122` for every Yuna id in each context, and keeps story outfits;
   - old settings files load unchanged;
   - the row's three states;
   - 0 B/frame from the swap after load.
5. **Cost:** an HD model in battle. Measure main/GPU against FFX Yuna and say what it is.

## Checks

- `tools/unity.sh check`; then
  `tools/unity.sh test EditMode "ModelDetail|Outfit|X2|Retarget|Cloth|Drape|PartyPicker|Portrait|OptionsPanel|PcSettings|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yuna-wedding-outfit`, developer saves only:
  - field walk: a 60 fps clip, Remastered and Classic;
  - a battle with her turn, a hit and victory;
  - a summon;
  - a cutscene;
  - the party picker and status page;
  - a contact sheet of stills for the lead.
- Sweep `7 15 27`, exact.

## Not this lane

- FFX-2 Yuna's own skirt cloth (B438).

Runner: Opus high (models, retarget, cloth, pictures). Coordinate with B438 on the shared skirt/drape rule:
whichever lands second merges and keeps both.
