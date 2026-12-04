# gd-ffx reference oracle

[gd-ffx](../upstream/gd-ffx) is the Godot frontend to the same ffx-rust game core used by FFX Unity. Its screenshots answer what the port should draw at a given game state. They are not captures of the original Windows renderer and do not establish performance targets for Unity.

## Regenerate

Run from the repository root on Linux x86-64. Set `FFX_GAME_DIR` in the shell to the directory containing `FFX.exe` and `data/FFX_Data.vbf`, or leave it unset to use the read-only Steam library finder (`tools/find-game.sh`). The runner requires Bash, Rust/Cargo, a .NET SDK (prefers `dotnet-sdk-10`, then 9 or 11 under `$HOME/tools`), a working systemd user session, bubblewrap, Xvfb/xauth, GNU time, and Python 3. If Godot is missing it also needs curl, unzip and sha512sum.

```sh
tools/refs.sh                      # every save in both paths, UX, checks, benchmark
tools/refs.sh 7 classic            # one save; classic is the default
tools/refs.sh 7 remastered         # one save, remastered rendering
```

The driver serializes invocations on `.scratch/gd-ffx.lock`. It archives the pinned gd-ffx checkout into `.scratch/gd-ffx/`, leaving both submodules untouched. It builds the release extension with `FFX_RUST_DIR` set to the pinned core, `CARGO_BUILD_JOBS=6`, `CARGO_TARGET_DIR` set to `.build/gd-ffx-target`, and neither Unicorn nor Ruffle enabled. If that build fails, it restores gd-ffx's own lockfile and tries the locked Git dependency instead (`--locked`). It runs `dotnet build` and imports the copied project with Godot `--headless --editor --quit`; no export templates are needed. The project cap is 18 GB with no swap, and heavy jobs run at nice 10. Only the copy's `tools/capped.sh` is replaced: its parent is already capped and the replacement records the child's peak RSS with GNU time.

Runs use `FFX_NO_STEAM=1` and pass an explicit `--documents` directory under `.scratch/`; the game sees a read-only filesystem except for its copy and scratch state/output directories. No host display or session bus is inherited. Regeneration additionally uses a private network namespace and minimal devices. The original captures used the same Steam-disabled setup, read-only mounts and private Xvfb, but were launched before the network/device hardening. For maps, the driver uses `tools/sweep-devsaves.sh --pictures all OUT` with `FFX_SWEEP_ARGS=--render-path=classic`, then repeats with `--render-path=remastered`. The flag is supported by the pinned sweep; it does not require an F7 injection or an upstream edit. The fresh Xvfb session runs the Compatibility renderer (software Mesa) and Dummy audio. Remastered captures exercise the remastered choice *in Compatibility*, not Forward+/Vulkan, and individual surfaces or layered rooms may still draw classic content. `tools/ux-shots.sh OUT` takes the native-screen images; `tools/bench.sh besaid besaid-walk lchb battle battle-cloth -- --render-path=classic` measures the Debug C# assembly headlessly. Checks and benchmark use a separate importer cache from the sweeps.

### Build used

| Component | Version or revision |
|---|---|
| Godot Mono | `4.7.2.stable.mono.official.ed1daf0bf`; Linux x86-64 archive verified with the official release's `SHA512-SUMS.txt` |
| .NET | SDK `10.0.404`, runtime `10.0.15`; gd-ffx targets `net9.0` |
| Rust | `1.99.1`; copied extension release build succeeded |
| gd-ffx | `dc645817c93230b87d1724a4ef5358ea947b952e` |
| ffx-rust core | `0bdfabe4005b5163c2ae977c693244a097dd55e7`; gd-ffx's local patch covers seven crates including `ffx-host` |
| ffx-rust side dependencies | `d16f7fca4a5e379c57d2c8900f356e19e5f15217`; unpatched direct dependencies still follow gd-ffx's lockfile |

`dotnet build`: “Build succeeded. 0 Warning(s) 0 Error(s)”. The headless import registered the extension and exited 0. The captured GL renderer was Mesa Compatibility on llvmpipe. Upstream prints `SteamAPI_Init() failed` from the game's initialization path when using the Steam-disabled stub; the runner does not start Steam.

## Images and manifest

All output goes to `.scratch/refs/gd-ffx/`, ignored by git. Keep both the images and logs local: they can contain game material or local paths. Clean copies can be regenerated from the Steam install, not from the Git history.

| Group | Files | What the picture shows |
|---|---|---|
| `classic/`, `remastered/` | `devsave-N.png` | Full map view with characters, at one held game update |
| `classic/`, `remastered/` | `devsave-N-map.png` | The same held snapshot with characters hidden, for map comparisons |
| `ux/` | Names describe the native screens | Scripted UI states, not held map checkpoints |
| `checks/`, `bench/` | `*.log` | Self-check exits, frame and audio timing, process peak RSS |

`manifest.json` has a `schema_version` and an `images` object keyed by relative PNG path. Each entry has `devsave`, `level` (e.g. `/map/bsil/bsil00/`), `map_number` (decimal; Besaid `0x46` is `70`), `room` (`3d`, `2d_layers`, or `3d_with_2d_layers`), `render_path` (selected path), `width` and `height` (from the PNG), `held_update`, `kind`, `screen`, `selftest_passed`, and the Godot/frontend/core revisions. `ffx_rust_source` distinguishes a pinned-core build from a locked Git build; `ffx_rust_locked_dependency_revision` records the lockfile dependency even when the principal core is pinned. `null` means inapplicable or not established by the capture log, e.g. no developer save for startup and the load screen. In a battle the level is the battle stage; the runtime map number can still identify the field the battle was launched from.

## Compare Unity against the oracle

1. Boot the same developer save through the same path. Match the map/event, load completion, camera, projection, game update, rendering choice, and frame size (1280×720 in the save 7 smoke run). Omit debug overlays and compare unscaled frames in the same color space.
2. Start with `devsave-N-map.png`; hide character drawing, not simulation. Use the full image for character placement, pose and effects, and compare native screens separately at the same selection or dialog step.
3. Use gd-ffx's `tools/compare/regress.py` (Python with Pillow) on equally sized PNGs. It reports mean absolute RGB error on a 0–255 scale, the share of pixels off by more than 24, and the worst spatial cell, and writes a local diff PNG. Review the diff for cropping, camera, alpha and geometry errors; a low global mean can hide a small broken region.
4. Begin at 0.5/255 mean error for repeatability of gd-ffx map-only shots. Re-capture three times at the same update, then use `max(0.5, 1.5 × observed_noise + 0.3)` per save as a starting tolerance, not a requirement for Unity's different renderer. A noisy room (e.g. save 22's harbor camera or save 61's mist) may need a matched camera frame or region comparison instead. Establish separate tolerances on reviewed Unity captures rather than weakening the whole suite.

### Unity classic checkpoint

Run `tools/sweep.sh all` (or pass one or more save numbers) to force Classic with
`--look=classic`, which overrides both the look and effects for the process. A
capture without confirmation of the active Classic look and effects fails the
self-check. The sweep reports its raw count within 12/255 in `.scratch/sweep/`.
Saves 51, 53, 67, and 96 are marked noisy: exact-update launches can still
show different effect draws. Keep their raw scores, but use same-session
comparisons of a frozen frame to judge renderer changes on those saves. In
three independent Unity launches, saves 51 and 53 differed by up to 29.227
and 31.011/255 respectively, comparing only exact held updates. Supplying a
fixed seed did not establish repeatability for save 51; seed activation was
not confirmed.

The glow-order sweep passed all 110 Classic self-checks, matched 99 exact
map/update checkpoints, and scored 85/110 within 12/255 (median 7.382, worst
70.240), up from 82/110 (83/110 after retrying save 87). The raw result retains
save 29's loss: one sweep run landed on a different camera shot; 0 of 6 repeats
did. At the exact checkpoint, the frozen glow-before capture matched the
control at 9.730/255; forcing glow after Main increased the error to 11.435/255.

The picture waits for the room's 2D layers too (`MapLayers.Pending`, lane B19):
they are imported and read apart from the 3D model, and a sweep whose import
cache did not hold the room yet took save 68 (`hiku00`) without them, 66
instead of 3. Progress build 020 did so in 4 of 4 runs with that room taken
out of the cache; sweeps with a warm cache never showed it.

An explicit `--hold-update` parks the native game near the target and steps
it to that update before waiting for map and model imports. This pins the
snapshot ordinal, not the game's scene time. In a ten-save test-box-2 check, all
ten held the requested map/update, but saves **1, 21, 22, 45, and 53** exceeded
the earlier test-box sweep's mean RGB errors by more than 2/255. Use test-box
for those saves when judging regressions; keep their test-box-2 scores in the
raw report if captured there. This is a tested exception list, not a claim
about the other 100 saves. Save 53 also has independently measured effect
variation, so prefer a same-session frozen comparison for renderer changes.

For example, test-box-2 save 21 held global update 275 at event frame 511; the
oracle log's status samples bracketing that picture were event frames 240 and
294. Save 21's camera transform and FOV were identical in four probe runs
(test-box-2 scores 4.842 and 17.301/255), while save 22 at update 1234 had a
native vertical FOV of 21.09° on test-box-2 versus 32.24–33.77° on test-box;
Unity applied the camera it received in both cases. The published pictures
record their global update, not the exact event frame at capture; do not
infer an event-frame target from those periodic samples.

Two known oracle defects are kept in the raw scores rather than matched by
Unity:

- Save 4 (update 373): texture `13184` samples zero in the Compatibility
  repeat-sampler path. Hiding its six wall draws leaves the Godot pixels
  unchanged, but a fixed opaque texel and manual UV wrapping through the
  clamp sampler both make them visible. The decoded texture bytes match;
  substituting the oracle UVs alone does not remove Unity's lettering.
- Save 53 (update 321): the gray sheets come from grouping rain-line indices
  in threes. Both frontends currently do this, although the original game's
  `updateVFXRenderDataLine` emits two vertices and indices per line. In frozen
  captures with byte-identical repeats, hiding this colour form changes
  Unity by 54.443/255 and Godot by 32.722/255. With all effect geometry hidden
  in both, the images differ by 4.943/255. The original rain should be compared
  as lines, not tuned to the published triangles. Unity now draws render data
  kind 1 as lines (`docs/upstream/ffx-host-vfx-draw-topology.md`). In three
  exact-hold test-box runs per side, the line player scored 15.5–17.9 on save 53
  and the same player forced to triangles 26.1–48.5; the oracle still shows
  the sheets, so save 53's score now stays above 12 for the reference's sake.
  The same A/B left saves 1, 2, 6, 12, 20, 29, 47, 64, 91 and 108 within their
  run-to-run spread. Saves 1 (sky mist), 20 (the ship's camera bob, 3–4 px)
  and 30 (a camera pan) vary between sessions at the exact update, so judge
  them on several runs, not one.

Build the Linux player (`FFXU_UNITY_SOURCE=head tools/unity.sh build linux64`),
export `FFX_GAME_DIR` with `tools/find-game.sh`, and use a private display and
runtime directory. Keep the cache, saves, logs and pictures under `.scratch/`.
For save 7, run the following from the repository root (use the held update
from the local manifest):

```sh
mkdir -p .scratch/b2/data/documents
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
update=$(python3 -I -c 'import json; print(json.load(open(".scratch/refs/gd-ffx/manifest.json"))["images"]["classic/devsave-7-map.png"]["held_update"])')
FFX_NO_STEAM=1 LIBGL_ALWAYS_SOFTWARE=1 xvfb-run -a timeout 180 tools/capped.sh nice -n 10 \
  .build/player/linux64/FFXUnity.x86_64 -force-glcore -screen-width 1280 -screen-height 720 \
  -screen-fullscreen 0 --devsave=7 --shot=.scratch/b2/devsave-7-map.png \
  --hold-shot --hold-update="$update" --hide-actors --data-dir="$PWD/.scratch/b2/data" \
  --documents="$PWD/.scratch/b2/data/documents" -logFile "$PWD/.scratch/b2/shot.log"
tools/compare-refs.py .scratch/b2/devsave-7-map.png .scratch/refs/gd-ffx/classic/devsave-7-map.png
```

For the runtime structural check, replace the shot/hold/hide options with
`--selftest-besaid`. The classic path blends gamma values in an 8-bit UNorm
URP RenderGraph target; the glow and decode run before the final presentation.
The projected-layer shader is available for Phase C rebuilt content. The live
2D layer path uses the game's screen quad/depth projection. The snapshot has
no near plane field: the near plane is 0.5, matching gd-ffx. F3 shows rolling
mean, p50, p99 and maximum frame time via the shared `FFXU.Runtime.FrameStats`
collector. For a log of the warmed Besaid sample instead of a shot, request
`--bench-log=.scratch/b2/bench-summary.log --bench-seconds=15 --devsave=7` and use a
1920×1080 window on a private Xvfb at least that large. It quits after logging
the sample; llvmpipe results are CPU-rendered, not a GPU performance target.

## Local evidence

The runs retain full output in the local log directories. The first classic save 7 smoke captured both PNGs, each 1280×720: “hold: held at update 502” and “PASS (field /map/bsil/bsil00/ (map 46): 12 models (390 bones), 73 objects (0 without a mesh)”. The Dummy driver pumped at 48 kHz; the log reported 113 ms (113 ms mean queue + 0 ms device) and GNU time reported 1,920,516 KiB peak RSS. These audio figures do not measure speaker/device latency. Peak RSS is GNU time's maximum for a timed command, not combined memory for the slice.

| Headless check | Output excerpt |
|---|---|
| `--selftest` | “PASS (start-up opening: logo, autosave notice (frame 263), the game waited, Finish sent” |
| `--selftest-besaid --devsave=7` | “PASS (/map/bsil/bsil00/ shown, 12 character model(s) posed (390 bones), 73 object mesh(es) placed by the game” |
| `--selftest-battle --devsave=7 --battle=3,0,0` | “PASS (battle /btlmap/cdsp/cdsp00_a/: 7 models posed (234 bones)” and “10 damage number(s) popped, the game's 10” |
| `--selftest-menu --devsave=7` | PASS; native menu and party, “Gil 665    Time 1:07” |
| `--selftest-ux --devsave=7` | “FAIL at x2 the game ran 8.3 updates a second (x1 here: 20.0; its pace is 30)”; also “F1 changed nothing (speed level 0)” |
| `--selftest-{saves,mods,launcher,materialize} --no-game` | All four PASS; save headers/lists, layered packs, launcher settings/cache, and synthetic 256×256 material upscaled to 1024×1024 |

The additional `--selftest-audio --devsave=7` passed: “the sea effect c355 replaced by the stand-in (the game's silenced; the game's fade-in followed, volume 0.75)”. Final audio queue latency across game self-checks was 112–114 ms (0 ms Dummy output). The UX suite produced 22 PNGs: battle, Besaid, save and load exited with PASS, but its UX run reported “FAIL at x2 the game ran 20.6 updates a second (x1 here: 24.0; its pace is 30)”. F1 did work in that offscreen run. Timing assertions can be sensitive to shared-host load; the emitted UX pictures remain indexed, but their failed self-check is not treated as green.

All five benchmark scenes logged “ffx selftest: PASS”. Frame samples ran for 20.0 seconds each. These headless CPU-side measurements were taken on the shared host with a concurrent map sweep; Dummy rendering has no GPU cost. `bench/summary.log` contains upstream view timings, GC and hitch output; each scene log includes RSS and audio counters.

| Scene | Frames | FPS | Mean / p50 / p99 / max (ms) | Peak RSS (KiB) |
|---|---:|---:|---|---:|
| `besaid` | 20,916 | 1,046 | 0.96 / 0.57 / 7.74 / 270.72 | 946,112 |
| `besaid-walk` | 38,003 | 1,900 | 0.55 / 0.27 / 5.76 / 576.51 | 1,357,360 |
| `lchb` | 28,594 | 1,430 | 0.70 / 0.50 / 4.97 / 45.17 | 1,310,796 |
| `battle` | 52,041 | 2,602 | 0.38 / 0.29 / 2.73 / 60.27 | 1,136,392 |
| `battle-cloth` | 37,954 | 1,898 | 0.54 / 0.40 / 3.94 / 601.05 | 1,108,784 |

The full sweeps were still in progress when documented. The initial published inventory was 136 classic PNGs (saves 1–68), two remastered PNGs (save 7), and 22 native-screen PNGs. Remastered save 7 passed at update 527 with “drawn remastered (107 surface(s); lit materials: 0 PBR, 64 from the colour texture)”. This was not the same held update as the classic smoke, so the two are not a controlled image pair. See the phase-specific `sweep.log` and `manifest.json` for the current inventory; a missing capture is not a pass. Each full mode takes around an hour on the shared host. GPU/editor and exported-player checks were not run; they are outside this baseline.
