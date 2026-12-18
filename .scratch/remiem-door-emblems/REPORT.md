ready 2b17697b1

The lit emblems are cut off by a depth tie with the door. A depth-tested overlay that writes no depth is now drawn nearer the camera, in both looks.

**What draws them.** Six effect draws of field program lmyt00-fp3: three flat cards at world x 746.79, flags 0x0b and 0x109, depth-tested, no depth write, the same in both looks.

**Cause.** The cards lie on the door, which sits about 1.2e-4 units in front of the card plane. The two rasterise to depths that differ only by noise, so the card loses the tie along a ragged edge, in Classic as in Remastered.

**Fix** (90909e8d5). An overlay is drawn nearer by the larger of 16 steps of a 24-bit depth buffer and 0.05 world units, as a share of its own distance (0.062 units at the door's 180 units). Draws that write depth or are not depth-tested are not moved.

**Reaching the moment.** No owner save: developer save 104, `--view-jump=290,1`, `--view-walk=700,358.0;745,357.5 --view-walk-keys --view-walk-seconds=25 --view-after=30`, then `--view-pose` cameras (a1104f196).

**Stills**, OpenGL Core on x-left, 1861x1011; share of each emblem lit, Remastered, before -> after:

- owner: 33.79/95.22/38.46 % -> 100 % each (Classic before 33.70/95.25/37.25 %)
- 56 units: 6.32/4.63/0.00 % -> 100 %
- 27 units: 11.16/-/0.00 % -> 100/-/100 %

In words: before, the top emblem is two fragments, the lower-left nearly whole, the lower-right a fragment; at 56 units only a green sliver, at 27 units none. After, all are whole and match the no-depth-test picture. Depth dumps: the card is in front of the door at 99.98-100.00 % of every box. On Vulkan (x-left, x-boss, 2574x1347) the emblems are whole before and after.

**Tests.** Build 0 errors. Filtered EditMode 46/46, also after merging ffxu-dev. Old shader: 44/46, failing `TheCardsMaterialCarriesThePull` and `TheShaderPullsTheVertexByAShareOfItsDistance`. Full EditMode before the merge: 6568 passed, 0 failed, 48 skipped.

**Pictures.** `/data/shared/ffxu-runs/remiem-door-emblems/out/r3-gl-{off,ship,always,door,cards}`, `r3-vk-{off,ship,always}`, `r3-boss-{off,ship,ship720}`; sheets `.scratch/remiem-door-emblems/r3/{owner,near56,near27}-{remastered,classic}.png`.

**Not verified.** The owner's exact pattern (top whole, lower two cut) was not reproduced; OpenGL at 2574x1347 is not available on x-left. An 8-step rule alone fixed the owner pose but not the close cameras. At 8 units the floor is 0.6 % of the distance. On Vulkan at 27 units, Classic, `always` differs by 14,742 px, cause unknown, not from the pull.

**Owner recheck.** The lit door at 2574x1347.
