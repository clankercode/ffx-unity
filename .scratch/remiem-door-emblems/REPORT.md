blocked 235f8b1ad

B552 remiem-door-emblems: the owner's report is not reproduced, so there is no fix.

**Built** (d6a60574d): dev-build self-test `--selftest-view-shot=DIR` (stills of a held room moment from chosen camera poses, both looks; `--view-fov`, `--view-wait-camera`) and `CameraModes.SetFreeFovForTest`, documented in `docs/dev-tools.md`. No product code changed.

**Finding**: at the owner's exact camera (snapshot eye 567.84,-87.23,356.42, target 672.30,-103.90,358.14, FOV 37.16 degrees), devsave 84, held update 160, the Remiem door shows all three emblems whole in Remastered and in Classic.

- 1280x720: |Remastered - Classic| mean 0.352/255 (p99 6, max 86). The door area differs by 1255 px, none on the emblems (side pillars and floor only).
- Owner's window 2574x1347: mean 0.394, emblems whole.
- x-left GPU, OpenGL Core (the owner's API), 1861x1011: mean 0.350, emblems whole; emblem boxes differ from the software still by mean 1.6-1.7/255.
- Passes off: `--path-detail=off` and `--shadows=off` are pixel-identical to the baseline; `--ao=off` differs by mean 0.309 (floor and pillars). B503's depth offset has no code in the tree.

**Commands**: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/remiem-door-emblems tools/xleft.sh --host x-boss run --headless --fresh --timeout 170 -- --mute --devsave=84 --shot=OUT/view.png --hold-shot --selftest-view-shot=OUT/DIR --view-fov=37.16 "--view-pose=owner,567.84,87.23,356.42,672.30,103.90,358.14"` (PASS, every run; the same on x-left with `--api glcore`). `tools/unity.sh check` exit 0. `python3 -I tools/check-test-filter.py "<filter>"` exit 0. `tools/unity.sh test EditMode "Camera|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` 242/242.

**Pictures** (`.scratch/remiem-door-emblems/sheets/`): `sheet-owner-pose.png`, `sheet-owner-window.png`, `sheet-passes.png`, `sheet-emblem-zoom.png`, `sheet-look-diff.png`, `sheet-gpu-glcore.png`.

**Known not to work**: the owner's moment is unreachable. Devsave 84 loads map 290 scenario 2400 and its game camera stays at (354.24, 83.69, 361.94) for 1974 updates, 213.7 from the owner's eye (`--view-wait-camera` FAIL). The owner was in event lm/lmyt0000 frame 223, story 2915. No new tests, sweep or cost run: no rule changed.

**Next lane needs**: a save inside that event at story 2915, or an owner screenshot. Then rerun the command above with `--view-wait-camera=567.84,87.23,356.42,3` in both looks.
