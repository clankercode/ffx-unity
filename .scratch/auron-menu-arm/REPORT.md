ready dc7e450d1

# B542 auron-menu-arm

**Cause.** Auron (c003) has two right arms: model 1, the free arm in the sleeve, posed by his battle motions, and model 2, the arm tucked in his coat, posed by his field motions. The game shows one of them: battle hides 2 (motion 0x31001), and field and menus hide 1 (0x31064, `TkCh_Allocate`). The chooser played his *battle* idle with the *field* rule. The result was an empty sleeve plus a stiff tucked hand on a pose that wasn't made for it.

**Built (8a3269fa7).**
- `HiddenParts.PoseParts`, `BattleDefault` and `ForPose`: a model's pose-set parts follow the pose set the figure plays. A battle idle uses the battle pair, a field idle uses the menu/field pair, and the rest pose keeps the game's mask.
- `MenuFigure.PoseOf(clip)` passes this to every menu figure: the chooser stage and its census, the StateView3D reserve portraits, and the loading-screen party pool.
- Only c003 has pose parts. Outfit models (c10x/x2) still go all-or-nothing.
- The field is unchanged: it reads the game's live mask, and nothing outside menu figures calls `ForPose`.
- Tests: `EveryPartyFigureShowsTheGamesSubmeshesForThePoseItPlays` covers c001–c008 × battle/field/rest × in/out of room. `AnAuronFigureOnHisBattleIdleShowsTheArmInTheSleeve` was extended.
- Docs: docs/cloth.md, "Parts".

**Checks.**
- `tools/unity.sh check`: ok.
- `check-test-filter.py` on the brief's filter + `QuitCodes|SelfTestRetapGuard|FloatSortGuard`: ok.
- Full EditMode, because StateView3D changed: 6478 total, 6429 passed, 0 failed, 48 skipped. The filtered set was 177/177. The one inconclusive test is `RealDataIsolation`: another live player was using the data folder.
- Live run on x-boss, `--selftest-party-picker --devsave=82 --picker-models`:
  - Before: c003 cut model 1 and showed model 2.
  - After: c003 cuts model 2 and shows model 1.
  - Census 7/7 agree on every page. PASS.

**Sheets** (.scratch/auron-menu-arm/):
- `sheet-chooser-party.png` and `sheet-chooser-auron.png`: before/after × remastered/classic. After shows the arm hanging in the sleeve with the hand relaxed.
- `sheet-field-party.png`: whole party in the field, both looks. Auron's arm is in his coat, as in the game.

**Known not to work.** Nothing new. A figure with no clip (rest pose) keeps the game's state. The pose run's battle shots don't include Auron, who was not in that battle party.

**Lua.** Nothing exposed. It is the parts rule inside C# staging code, with no mod-facing surface.

**Next lane.** A new model with pose-bound alternates only needs a row in `PoseParts`/`BattleDefault`. Confirm it first with `--selftest-pose` hidden-model logs in battle and field.
