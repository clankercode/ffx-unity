ready 6e78fd199

B511 menu-model-fixes: Auron's two arms and wedding Yuna's back feathers, through one figure path.

Causes, with numbers (`--selftest-party-picker --devsave=82 --picker-models`, developer save 82)
- Auron (c003): the chooser drew all 17 submeshes whole. Model 1 is 5 of them (54, 1313, 188, 8, 48 triangles on
  bones 39, 40, 48, 84). The field's Auron in the room has them cut (`hidden 1 applied 1`); the game hides them on
  a menu Auron too (`TkCh_Allocate`). Now cut in the chooser and the reserve portraits.
- Wedding Yuna (c121 for c002): the chooser hung every chain straight down. The feather spray is `Cloth.0` (3 links),
  authored 91 degrees off straight down: drawn at 21 (through her back); field 90, chooser now 89. `Cloth.1` to
  `Cloth.6`: field 107/8/12/8/12/6, chooser now 104/11/13/8/12/7 (before: all 0).

What changed
- `Runtime/UI/MenuFigure.cs`: the one path (bones, retarget, chains, parts) for the chooser, formation and the
  battle's reserve portraits; the loading screen's party pool cuts the same parts (`StageParts`, whole on return).
- Parts: `MenuFigure.PartsMask`: the character's live field mask while its actor is in the room
  (`StateView3D.LiveHiddenMask`), else `HiddenParts.MenuDefault`; Rikku's claw still hides her forearm.
- Chains: `ClothChainDriver.CreateRetargeted` (the field's own call, moved there), stepped by game time.
- Census: `--picker-models` lines; the `world` line lists the field's characters with the same chain angles.
- `docs/cloth.md` "Menus: one figure path". Lua: nothing exposed (an engine rule, not mod data).

Checks (ffxu-dev merged at 929dd7e98; `check` and the filter last ran 12 commits earlier)
- Test first: `MenuFigureTests` (4) and the feather test red before the fix, green after.
- `tools/unity.sh check` ok; brief filter 244: 238 passed, 0 failed, 6 skipped; `check-test-filter.py` ok.
- Full EditMode (StateView3D touched): 5938: 5896 passed, 1 failed, 41 skipped. The one is `NativeExportsTests`
  (the merge brought 5 new native exports; the plug-in here was stale): plug-in rebuilt and installed; NativeExportsTests rerun 2 passed, 0 failed of 2.
- Live: picker self-test PASS (default and wedding outfit); sweep `7 15 27`: 3/3 PASS, checkpoints matched.
- Pictures, both looks with the hips close-up: `.scratch/menu-model-fixes/shots/{before,after}-{auron,wedding}/`.

Follow-ups
1. A headless census on x-left stalled on a keyboard step while a windowed run shared the box: run them one at a
   time (x-boss headless passed).
2. The close-up is B247's hips framing, not an arm shot.
