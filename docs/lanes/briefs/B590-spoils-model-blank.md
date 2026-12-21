# B590 spoils-model-blank: the results screen's 3D weapon tile can stay empty

Owner report, build 281, Remastered, ×2. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-22a/reports/2026-12-22_0220_nagi07/` (Calm Lands arena `nagi07`, battle results after the
   Abaddon fight): "the weapon 3d didn't load on battle results screen. not sure if transient bug or a bigger
   issue". The screenshot: Equipment won lists Devastator (Rikku, 3,956 G); its tile is dark with only a tiny speck
   in the top-left corner, so the model is drawn but far too small or placed off centre, or the frame was taken
   before it loaded.

## What is known

- The 3D spoils: B107 drops-3d, B121 spoils-classic, B360 results-gear, B386 gear-exchange, B536 exchange-stolen.
  Code: `Runtime/UI/Battle/SpoilsModel.cs` (`SpoilsModelResolver`, `SpoilsModelRules`), `SpoilsModelStage.cs`,
  `Runtime/UI/BattleEndView.cs`; self-tests `ResultsGearSelfTest`, `GearExchangeSelfTest`.
- The battle had a steal and gear in one result (three columns; B526 checked that case by census only).
- The speck suggests framing: the bounds the stage fits to may be read before the mesh (or its skin) is ready, or a
  weapon whose rest pose is far from its origin is framed on the origin.

## Do

1. Reproduce: a battle on a developer save that drops a Rikku weapon (and a few other weapon models), ×1 and ×2,
   with and without a steal in the same result. Find whether it's load timing or framing.
2. Fix the class: every spoil model is framed from its real drawn bounds once it is ready, and the tile shows a
   loading state (not an empty box) until then. A census over all weapon models (w0xx for each character) checks
   each one fills its tile; a test fails if any comes out below a minimum on-screen size.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<filter>"` (check it with `tools/check-test-filter.py`).
- Live: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spoils-model-blank`, developer saves only, pictures of the results
  screen before and after, both looks.

Runner: glm54 high or Opus medium.
