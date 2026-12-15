land with follow-ups
reviewed head c6a273e1e

# Review of lane B395 small-ui-fixes (glm-5.4, medium)

Reviewed `56de3b2a7` after merging `ffxu-dev` (`9fd7433c6`) as `cbb1bf3d0`, then three review commits on top:
`686149d27`, `fe1ff4034`, `045c54ddc`. No picture was viewed. Every value below comes from a log or a test.

## Update after the review: this lane's feature is mod API 24 (`c6a273e1e`)

- B396 primer-scan-budget took mod API 23 and landed first (`ec66eda72`), so the two `collapsible` fields moved to
  API 24 in `c6a273e1e`, a merge of `ffxu-dev` `ec66eda72` with the move: the gate (`Api >= 24`), `CurrentApi` 24,
  the bundled helper's `mod.toml` and header, `docs/modding.md` (an "API version 24" section after B396's 23, and
  the version lines) and the test pins. `ModdingApi23Tests.cs` is `ModdingApi24Tests.cs` now.
- The conflict was in `docs/modding.md` only: both lanes had added "API version 23" at the same place. B396's text
  stays under 23; this lane's is under 24, after it.
- Fails first, with the pins moved and the gate left at 23 (`review-fail-first-24.log`, `review-fail-first-24.xml`):
  5 of 383 failed. The one that matters: "an API 23 mod does not see the API 24 fields Expected: False But was:
  True". The other four are the pins ("Expected: 24 But was: 23") and the "fold" mod of API 24, refused by a player
  on 23.
- After the move: the review filter plus `BattleInfo` (it compares the newest API with the one before) is 383 total,
  383 passed, 0 failed, 0 inconclusive (`review-suite-24.log`, `review-suite-24.xml`). `tools/unity.sh check`:
  FFXU compile ok (`review-check-24.log`).
- Not repeated on `c6a273e1e`: the player build and the live runs of findings 1 to 5 ran on `045c54ddc`'s player.
  Besides the 34 commits merged from `ffxu-dev`, this lane changed only the gate's number, `CurrentApi` and the
  helper's `mod.toml`.
- Read "API 23" in the findings below as the number at the time of the review (`686149d27`). On this head it is 24.

## Findings

### 1. Interface scale slider (`968b88875`, `ac80c0677`): right

- A drag applies on the release only. `PcMenuScaleRow` writes in `Release()` (`if (Pending) _write(_stop)`) and in
  `Apply()`; nothing is written while the button is held, on a move or on a rest.
- Keyboard, pad and wheel steps applied at once before the lane (`Step` and `Reset` through `Apply`) and still do.
- Lost pointer capture: `PointerCaptureOutEvent` calls `Release()`, which writes the stop the row showed, once
  (a second call returns at `!_pressed`).
- A release outside the window: the slider holds the capture, so the up event reaches it. If the window never
  delivers that event, the next open frame sees the button let go (`Tick`) and releases. The menu closing while the
  button is held releases too (`OptionsPanel.Tick`).
- A press without a move writes nothing (`Pending` stays false).
- The value shown while dragging is the one written: the label and `_write` both take `InterfaceScale.Shown` of the
  same snapped stop.
- Subtitle size and the audio rows are not in the lane's diff. The UI folder changes are `OptionsPanel.cs` and
  `PcMenuScaleRow.cs`.
- Live A/B, x-left exclusive, 1920x1080, `--selftest-pc-menu-bench --devsave=7`, the `drag_rest` window
  (360 samples):

  | player | heap growth | main work mean / p95 / p99 / max | UI Toolkit max |
  |---|---|---|---|
  | release 197 (ffxu-dev `f22e21adb`) | 7,286,784 B | 4.726 / 4.806 / 30.303 / 82.909 ms | 64.32 ms |
  | this head | 0 B | 3.564 / 3.979 / 4.446 / 5.818 ms | 0.058 ms |

  This head, same window: render thread mean 1.318 ms, p99 2.048 ms; GPU mean 3.088 ms, p99 4.100 ms.
  `drag_each_frame` (58 samples) and `drag_hold` (150 samples) also grow the heap by 0 B.
- One thing was stale and is fixed (`045c54ddc`): the row's class comment and its summary in `OptionsPanel.cs` still
  said that a drag applies at once or on a rest. Comments only.

### 2. Airship helper fold (`305800b64`): right after one fix, and proven live

- Mechanism: a window whose mod passes `collapsible = true` folds when the mod asks `collapsed = true`. The mod's
  ask is taken the first time and again only when it changes. A title click flips the fold and holds until the ask
  changes. A window that stops being `collapsible` unfolds and forgets the click.
- Found and fixed (`686149d27`): two new `ffxu.ui.window` fields (`collapsible`, `collapsed`) were read for every
  mod, with no API gate and no number in `docs/modding.md`, while the report said `api = 17` stays ("no API bump").
  A mod written for API 17 could not have passed them, so they are an API addition. They are now gated on
  `m.Manifest.Api >= 23` (additive, as `bare` is API 10 and `style` API 21): `ModManifest.CurrentApi` is 23, the
  bundled helper's `mod.toml` says `api = 23`, and `docs/modding.md` has an "API version 23" section and says 23
  in its version lines.
- Fail first, on `cbb1bf3d0`: `ModdingApi23Tests.AnOlderModPassingCollapsibleGetsTheWindowItAlwaysHad` failed with
  "collapsible windows are mod API 23 Expected: 23 But was: 22", and its mods on API 17 and 22 folded
  ("Expected: False But was: True"). Log `.scratch/small-ui-fixes/review-failfirst.log`, XML
  `review-fail-first.xml` beside it.
- `docs/modding.md` also said a collapsible window takes the mouse on its title only. The code takes it where the
  window is drawn (`ModWindows.cs`: `w.Interactive || w.Collapsible`). The doc says that now (same commit).
- Pinned as drawn (`fe1ff4034`, `ModdingFoldViewTests.cs`): a folded window's title reads `> Title` and its body is
  not displayed; a left click on the title unfolds it; a plain window's title takes no click and shows no mark. The
  lane's own test read the state flags only. Test-only commit, so there is no fail-first on behaviour. Its first
  draft failed for a test reason (`SendEvent` is dropped on a tree without a panel); it now attaches to a live one.
- Live, x-boss headless 1280x720, `--selftest-airship-helper --devsave=108 --mods`, this head's player:
  `ffx selftest airship-helper: PASS: full ok: mask=0x7f5, landed map=21 (/map/bsil/bsil04/), save+reload ok,
  helperHiddenAfterLanding=True`. Twice, 42 s each (the second with the upscale probe of finding 3). The walker did
  not stall on map 374 this time. The lines that matter:
  `[mod airship-helper] loaded Airship Helper 1.0.0 (mod API 23)`;
  `navmap ready ... title='v Airship Destinations (0/9)'`;
  `unlocked all: mask=0x7f5 collapsed=True title='> Airship Destinations (9/9)'`;
  `password screen open, helper shown='Airship Passwords (3/3)'`.
  Logs: `.scratch/xleft/20261215-221441-1243171.log` and `.scratch/xleft/20261215-222433-1515757.log`.
- Pictures for the lead, fetched and not viewed, 1280x720, in `.scratch/small-ui-fixes/stills/`:
  `airship-helper-01-navmap-helper.png` (0/9, open), `airship-helper-03-unlocked-one.png`,
  `airship-helper-04-unlocked-all.png` (9/9, folded), `airship-helper-05-password-screen.png`,
  `airship-helper-06-list-unlocked.png`, `airship-helper-07-flew-unlocked.png`,
  `airship-helper-02-refused.png`.

### 3. 2D rooms at native resolution (`3978e8a8b`): right, and proven live with the probe

- Rule: a room with no 3D map (`StateView3D.Has3dMap`) gets render scale 1 and `GameUpscalePass` returns. A room
  with one keeps the setting and the pass.
- Live, x-boss headless 1280x720, `--upscale-probe --render-scale=0.67 --upscaler=fsr1 --upscale-game`, one probe
  line a second:
  - map 263 (kami01, `--devsave=52`, no 3D model): `has3d False ... ran False src 1280x720 dst 1280x720`,
    57 lines, all the same.
  - map 70 (Besaid, `--devsave=7`): `has3d True ... ran True src 857x482 dst 1280x720`, 0.67 of the window.
  - map 382 (the NavMap, during the airship-helper run): `has3d True ... ran True src 857x482 dst 1280x720`,
    19 lines.
  - a battle started from the 2D room 263 (`--devsave=52 --battle=9,1,0 --selftest-battle-info=not-target`):
    `has3d True ... ran True src 857x482 dst 1280x720`. The battle's model is the 3D map then, so battles keep the
    setting whichever room they come from.
  - Logs: `.scratch/xleft/20261215-221523-1263925.log` (263), `20261215-221631-1297527.log` (70),
    `20261215-222202-1447983.log` (the battle), `20261215-222433-1515757.log` (382).
- Room tracker: `OptionsPanel.TickRenderScaleRoom` is a null check and two static reads a frame. It allocates
  nothing and writes `renderScale` only when the room's class changes. Bench windows on this head, menu closed and
  then open (`idle_cold`, `idle_warm`): heap growth 0 B over 300 frames each (release 197: 0 and 4096 B).
- To know: `--upscale-probe` prints only when the setting applies to the game, because the pass is registered only
  then. That is why the implementer's probe printed nothing. The sweep 7 15 27 runs at scale 1.0 with movies only,
  so its 3/3 exact cannot see this rule.
- To know: on entering a 3D room the first second reads `has3d False`, until the model is swapped in. The scale
  goes from 1 to the setting at that swap: one render-target resize per class change, under the load.

### 4. Logo probe (`66892f0ff`): right

- `IntroFireSelfTest.Install` returns at once unless `--selftest-intro-fire`, `--intro-fire-bench`,
  `--intro-pyrefly-bench`, `--intro-dump-cards` or `--intro-logo-probe` is on the command line. Dev-only and off by
  default; off costs five argument lookups at start-up and nothing per frame.
- Live, x-boss headless, `--selftest-intro-fire --intro-logo-probe --skip-intro=off`:
  `ffx selftest intro-fire: PASS (logo probe frames 2400 white-band 0 draw-lines 67 opaque-efs 0)`. 0 white lines
  in 75 probe lines. Log `.scratch/xleft/20261215-222851-1646818.log`.
- Without `--selftest-intro-fire` the probe flag alone does nothing: a 100 s run printed no probe line.
- The owner's white flash is not reproduced and not fixed. The probe samples one frame in five.

### 5. The pc-menu bench open gates: already failing on ffxu-dev

Same bench, same box, x-left exclusive, 1920x1080, `--selftest-pc-menu-bench --devsave=7`, one run each:

| line | release 197 (ffxu-dev `f22e21adb`) | this head `045c54ddc` |
|---|---|---|
| `open_cold` menu_ms (gate 1.0) | 4.301 FAIL | 4.295 FAIL |
| `open_cold` frame-0 main work / baseline | 9.942 / 3.981 ms | 10.211 / 4.071 ms |
| `open_cold` open call | 2.905 ms | 2.904 ms |
| `open_cold` frame-0 render thread / GPU | 0.879 / 4.615 ms | 1.102 / 3.116 ms |
| `open_warm` menu_ms (gate 1.0) | 1.437 FAIL | 2.205 FAIL |
| `open_scaled` menu_ms (gate 1.0) | 3.046 FAIL | -0.412 pass |
| `bug_report` longest (gate 15.0) | 15.902 FAIL | 11.338 pass |

- The open gates fail on ffxu-dev's own player, with the same cold-open numbers: pre-existing, not new in this
  lane. I compared with release 197 only and did not look further back.
- The warm and scaled opens move between pass and fail from run to run, on both players. `open_warm` read 0.707,
  1.334, 1.437 and 2.205 ms over four runs (the implementer's two and mine). The 1.0 ms gate sits inside that
  spread today.
- The implementer's `open_cold` was 5.288 and 5.655 ms.
- Logs: `.scratch/xleft/20261215-220506-1001306.log` (release 197), `.scratch/xleft/20261215-221608-1287697.log`
  (this head).

## Fixes, each its own commit

- `cbb1bf3d0`: merge of `ffxu-dev` `9fd7433c6` (8 commits behind, no shared file).
- `686149d27`: `collapsible` and `collapsed` are mod API 23. The gate in `ModHost.Api2.cs`, `CurrentApi` 23, the
  helper's `api = 23`, the `docs/modding.md` section and version lines, and its line on where a collapsible window
  takes the mouse. New `ModdingApi23Tests.cs`. Fails first: `review-failfirst.log`, `review-fail-first.xml`.
- `fe1ff4034`: new `ModdingFoldViewTests.cs`, the fold as drawn. Test only.
- `045c54ddc`: the scale row's comments say the size applies on the release. Comments only.

## Checks

- `tools/unity.sh check` on `045c54ddc`: FFXU compile ok.
- EditMode review filter on `045c54ddc`: 349 total, 349 passed, 0 failed, 0 inconclusive, 0 skipped
  (`.scratch/unity-EditMode.7yi0Wnkb.xml`). The filter is IntroFire, PcSettings, InterfaceScale, Modding, Airship,
  Upscal, QuitCodes, SelfTestRetapGuard, FloatSortGuard, AllocationWindowsRuleTests and UiOrderTests.
- Same filter on the merge `cbb1bf3d0`, before the fixes: 345 of 345 (`.scratch/small-ui-fixes/review-suite1.log`).
- The run between the fixes (`review-suite2.log`): 347 total, 345 passed, 2 inconclusive. The two
  (`ACutToastFitsTheRowAsItsFontDrawsItWhateverItsLetters`, `Api12GrantApChecksWhoAndAmountAndTheWaitingCap`) read
  the real settings while the owner's live player wrote them. Both passed in `review-suite3.log`, 4 of 4.
- `tools/unity.sh build linux64` on `045c54ddc`: Succeeded (0 errors).
- Live: findings 1 to 5. Players only through `tools/xleft.sh`, developer saves and empty data folders, run folder
  `small-ui-fixes-review` on both boxes. Both boxes cleaned (`clean --all`).
- `ffxu-dev` moved 19 commits while I reviewed (`9942fe799`: B389 and minimap-mouse). `git merge-tree` with it is
  clean and none of those commits touches a file of this lane. I did not re-test on top of it.

## Follow-ups for the lead

1. Mod API number, done in `c6a273e1e`: this lane's feature is API 24, after B396's 23. `lane/blitz-scorers-cheat`
   (written as 23) goes to 25, as the lead said: the same five places as here.
2. The logo white flash (owner report) is open: not reproduced in 2400 probed frames, and the probe looks at one
   frame in five. Next step is a probe on every frame around the logo, or the owner's own save (the owner's call).
3. Report 1750's cursor artifacts on map 382 are not FSR at scale 1.00 (the pass does not run). SMAA and the x2
   texture-animation blending are the candidates the implementer named; an owner check or a small lane.
4. The NavMap is a 3D map room, so with game upscaling on and a scale below 1 its 48 overlay layers are still
   upscaled (probe: map 382 `ran True`). If the owner wants the airship screens sharp, that needs its own rule.
5. Nits, not fixed: `GameUpscalePass.NoteProbe` asks `GameSettings.Flag("upscale-probe")` (a scan of the command
   line) on every call while the game pass is registered, probe on or off. Cache it next time the file is touched.
   `PcMenuScaleRow.Tick` has an unused `now` parameter.
6. B123's `open_cold` gate fails on ffxu-dev's player (4.3 ms against 1.0), and its warm and scaled gates flip
   between runs. That gate or its measurement needs a look, outside this lane.
7. Owner checks to add: drag the Interface scale slider (the size changes when the button is let go); Airship
   Destinations folded to `> Airship Destinations (9/9)` at nine found; a room without a 3D model stays sharp with
   game upscaling on.

## Left in the worktree

- `.scratch/small-ui-fixes/`: this file, the logs and XMLs named above (6 MB), `stills/` (7 pictures, 7.6 MB), and
  the files of the move to API 24: `review-fail-first-24.log` and `.xml`, `review-suite-24.log` and `.xml`,
  `review-check-24.log`, `move24.py` (the move as it was run).
- `.scratch/xleft/`: the player logs of my runs and the implementer's (3 MB in all).
- `.scratch/unity-EditMode.7yi0Wnkb.xml` (final run), `TkM8r5iA` and `2QPCFQb8` (the runs between).
- `.build/player/linux64`: the player built here for the live runs.
