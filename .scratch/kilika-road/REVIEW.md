review kilika-road: land with follow-ups
8fc1b657

# Review of lane B110 `kilika-road`

Reviewed the branch at 490e37d5 (code at 8fc1b657), merged `ffxu-dev` (63 commits, no conflicts, 1b99824f), and
fixed what I found. The reviewer was a different model family from the implementer.

## Findings and fixes (one commit each)

1. **fxowner.rs: entries past 128 read the wrong table** (minor, latent). `MAX_ENTRIES` was 512, but `g_FpRun` holds
   only 128 run records before `g_FpDisp` begins (0x4000 / 0x80). A count over 128 would have read display records
   as run records (position, counter). It is now capped at that space, with a compile-time assert.
   d8231412. Every other read has a null and map check (`Mem::u32/u16` take `is_mapped`). Reads happen only in the
   snapshot observer on the game thread. The 32-byte record matches `ffx_unity_fx.h` and `FpEntry.Decode`.
2. **FireRuntime: past the 32-slot cap, a card was hidden with nothing drawn in its place** (minor, latent: the most
   fires in a catalogued room is 24, azit03). The card is now hidden only for a drawn fire, a helper layer or a
   mirrored half. Test added. 326db9fb.
3. **FireRuntime: the old look-based detector ran on a room's first frames, and the table was read every frame**
   (medium). When the plug-in had no table yet for the shown update, `fpEntries` was null, so that frame ran the old
   screen-space detector. It now waits for the table, and the old path stays only for an older plug-in or
   `--fire-census-legacy`. The table was also copied and decoded every frame in Classic, with the fire off, and in
   rooms with no catalogued fire. `LevelKeyOf` also made a new string every frame. Now the table is read only for a
   Remastered fire in a catalogued room, and the room key is cut once per room. 579affdf.
4. **The catalogue had no check** (minor). A repeated (room, program) pair would silently replace the earlier rule in
   the index. New test `FireCatalogueRulesAreUniqueAndEveryHelperLayerHasAPrimary`. ecb11118.
5. **The new dev flags were not documented** (`--selftest-fire-census` and its options, `--no-vfx-cull-bypass`, the
   torch-bob cull checks). Added to `docs/dev-tools.md`. 7f8e2896.

Checked, no change needed:
- **vfx_cull.rs** chains Rust hooks and never patches code bytes. With the bypass off (the Game camera), all four
  hooks call `next` with no writes. With it on, they clear a data flag for the call and restore it through `Drop`
  guards, on every path including unwinding. The callees only read those fields (`h4x_shape`, `h4y_shp`).
  `pppCheckViewCylinder` has one caller (`pppFpLoop`) and is bypassed only on the main thread.
- **Bypass on/off:** set every frame in `CameraModes` and off in the Game camera, battles (Third and First give way),
  room changes, with no game, and in `OnDestroy`. The native side resets at boot and stop.
- **Live check, Classic, Third person, klyt01:** with the bypass on, the game's own cards sit on their braziers (no
  smears).
- **The catalogue path follows the game's state:** a hidden, ended or not-started entry (`Fp_Restart`,
  `-0x1000`) drops its fire and gives back its card, and a fire placed by matrix moves every frame.
- **Room change and F7** release every card, so nothing leaks between rooms.
- **The flora rule** takes the lowest water triangle above a point with at least 4.5 u of depth. That handles two
  water levels and broken meshes.
- **The cone rule** needs no colour stream on the whole mesh and every material untextured COLOR0 alpha-to-coverage,
  so a mixed mesh is never hidden.

## Is the catalogue a rule or a list?

It is a list, typed by hand: 78 rules in 41 rooms. **68 rules carry their own `scaleMul` and 50 their own
`offsetYMul`** (0.4 to 6.0). That is hand placement in disguise. Nothing in the repository regenerates the list or
checks it against the archive (the offline walk the report describes was not committed), so a missed room would not
show up. It is too big to fix in this review: see follow-ups 1 and 2.

## Checks (after the fixes, at 1b99824f)

- `tools/native.sh test`: 306 passed, 0 failed, 3 ignored (the same before the fixes). `clippy`: exit 0.
- `tools/unity.sh check`: FFXU compile ok.
- EditMode `IntroFireTests|FloraTests|ClassicWorldTests|OpsCamerasTests`: 78/78 before, 79/79 after (with the new
  catalogue test). Full suite: 1676 total, 1669 passed, 0 failed, 7 skipped.
- **Census** (x-boss, `--selftest-fire-census`):

  | Room | Fires | Doubled | Missing | Set-ups (+extra) | Worst offset |
  |---|---|---|---|---|---|
  | klyt05 | 10/10 | 0 | 0 | 10/10 (+0) | 0.29r |
  | klyt03 | 16/16 | 0 | 0 | 16/16 (+0) | 0.23r |
  | lchb07 | 19/19 | 0 | 0 | 19/19 (+0) | 0.15r |
  | bsvr00 | 8/8 | 0 | 0 | 8/8 (+0) | not recorded |

  bsvr00 had to be run on its own (`--devsave=8`): reloading save 8 partway through the census timed out at bsvr02.
- **Cost, klyt05** (x-left `--exclusive`, Third person, 10 fires, uncapped). The run's line: `GPU during the run:
  others 0.5% on average, 1.1% at most ...; GPU busy 58%; ... box CPU busy 24% on average, 32% at most`.

  | Bypass | Main-thread work, mean / p95 / p99 | Render thread, mean / p95 / p99 | GPU, mean / p95 / p99 |
  |---|---|---|---|
  | off (n=5836) | 2.829 / 4.571 / 4.927 ms | 1.029 / 1.401 / 1.501 ms | 2.979 / 4.491 / 4.513 ms |
  | on (n=5800) | 2.889 / 4.876 / 5.152 ms | 1.043 / 1.451 / 1.569 ms | 2.999 / 4.515 / 4.536 ms |

  The bypass made 2656 bypasses a second. Bypasses during the cull check: 1868 in Third, 1596 in First, 0 in the
  Game camera.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map and update matches, mean RGB difference median 6.896, worst
  9.319.
- `python3 -I tools/check-privacy.py`: clean before every commit.

## Follow-ups

1. **Size fires by rule.** Size each fire from its own classic draws, keyed by its owner entry
   (`FireDetector.MeasureEffect` already does this for the campfire), set once per visit. That would replace the 68
   `scaleMul` and 50 `offsetYMul` values.
2. **Check the catalogue against the archive.** A native test should walk the `mapout.vpa` field-program tables,
   check each rule's `ExpectedCount`, and list fire-like programs that are not catalogued. That needs a signature for
   fire programs, such as their effect textures.
3. **Not reached live:** 17 catalogued rooms, including the battle stage azit03_a. It is also unverified that
   `g_FpData` holds the battle stage's table during a battle.
4. **Render-data flag:** `rd + 0xb6` is set to 1 when an effect is Z-clipped in the Game camera, and these paths never
   clear it. klyt01's cards look right in Third person, but other effect types should be looked at after a camera
   switch.
5. **Shadows lost?** The cone rule also turns off shadow casting for the "shadow-only floor blockers" in guad07,
   klyt05 and klyt11. Check whether Remastered lost shade there.
6. **Smaller items:**
   - `Fp_End` (`run + 0x1d`) is not read, so a fire a script ends burns at full until its part stops.
   - Entering Free from the Game camera steps the game one update.
   - Six water rooms now have 0 sea plants (bsvr00, dome07, klyt00, lchb04, mcyt02, sins02). There are no before
     numbers for them; a look at one would confirm 0 is right.
   - azit03's 24 fires (each with a light) have no cost measured.
7. **Commit messages:** the lane's own commits break the convention: no `lane(kilika-road):` subject and no body.
   They can't be changed without rewriting history.

`.scratch/kilika-road/review/` keeps the check logs and the census TSV; the run folders on both boxes are cleaned.
