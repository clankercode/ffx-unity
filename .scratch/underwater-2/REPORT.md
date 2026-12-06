ready cd3655ba

# B93 underwater-2

**Overlays** (Remastered hides each, Classic keeps the game's exactly):

| Scene | Found by | Hidden |
| --- | --- | --- |
| Echuilles `slik11` fp0/fp1 | kind | yes (R8: no) |
| Besaid fight `cdsp00_a` | list + kind | yes |
| Besaid `bsil03_a`, Gagazet `mtgz07_a`, Purifico `stbv00_a` | list + kind | yes (R8: no) |
| Extractor `genk09`, Sahagin Chiefs `lchb08` | kind | yes (R8: no) |
| Tros `cdsp07-fp11` | kind | yes (R8: no) |
| Baaj `bjyt02-fp22` | list | yes |
| Via Purifico field `stbv00-fp37` | kind | yes |
| Kilika inn 152 `ptkl14`, tavern 151 `ptkl08` | none drawn | now dry |

**Kilika:** reason `field`: the game's own water bits read 14 from a fresh load (no grid, no overlay). Fix: `field`
needs the swim grid or overlay drawn; 2D-only rooms get no look outside battle. The live check then caught the
tavern's own `ptkl08-fp0` hidden as an overlay; 2D-only rooms now skip that search (`WetForKind`). Live on
a425c7af: inn PASS (114 frames), tavern PASS (436), look 0, hidden 0.

**Look:** Clear (default): far fog, gentle blue-green grade, soft caustics, faint shafts and motes, wobble only far
away. Atmospheric: deeper, nearer fog. Settings › Graphics › Underwater Clear/Atmospheric/Off. Clips 57-60 fps.

**Gallery:** http://xsm:10435/ffxu/underwater-2/index.html (one question: which look; server left running).

**Cost** (x-left `--exclusive`, 1080p, mean/p95/p99 ms, Off → Clear; "GPU during the run: others 0.0% on average,
0.5% at most"): Besaid main work 1.97/3.10/3.47 → 1.97/3.03/3.36, render 0.85/1.11/1.23 → 0.87/1.15/1.23, GPU
2.14/2.45/2.46 → 2.20/3.28/3.29. Echuilles main 2.63/4.55/5.31 → 2.70/4.56/5.09, render 1.00/1.33/1.57 →
0.99/1.35/1.60, GPU 2.66/3.35/3.37 → 2.76/4.17/4.19. GPU mean: Clear +0.06/+0.10, Atmospheric +0.07/+0.09, R8
+0.12/+0.17.

**Clock check:** shared-GPU runs FAIL only frame timing (2-7 repeats), look right in every frame; Off logs the
same. Both exclusive runs PASS: 0 repeats, 0 jumps.

**Classic:** nothing hidden; Besaid PASS (overlay 460/460). Echuilles' overlay is found only by kind, so Classic's
self-test can't count it; Off proves it drawn, 413/413.

**Checks** (merged ffxu-dev at 5d93c209, nothing newer): `unity.sh check` ok; filtered Underwater EditMode 112/0/4;
full EditMode 1521: 1514 passed, 0 failed, 7 skipped; sweep 7 15 27 3/3 PASS, exact map/update matches, worst mean RGB
9.443. Owner-save copies deleted on both boxes; run folders cleaned.

Lua: nothing exposed; it is a render pass in C#.
