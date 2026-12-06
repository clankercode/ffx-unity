# B11 viewport — report

Branch `lane/viewport`, head: see the commit that adds this file. Merged with `ffxu-dev` at b7b29cc9 (B71, B73, B74 in).

## Slices and commits

1. **Resize black frame** (5702d171, 5c6b4ba7, ac6cd5b4).
   - **Cause, with evidence:** our X window had ForgetGravity and a black background pixel. On every size change the
     X server cleared the window to black before Unity drew the new frame. Unity's own picture was never black:
     0 of 700 captured frames.
   - **Fix:** `ResizeGuard` sets NorthWest bit gravity and background None on the player's window, in one
     `ChangeWindowAttributes` request (`WindowX11.SetResizeAttributes`). The old picture stays put, and a grown edge
     is no longer painted black.
   - **Check:** `--selftest-resize` (jumps / drag steps; `--resize-strict` also fails on edge strips).
2. **One aspect policy** (47dd4e53). `Runtime/Viewport.cs` decides the frame for any window shape.
   - The 4:3 box is always shown. Hor+ from 4:3 up, as the game does, so 16:9 is unchanged. Vert- below 4:3
     (ScaleY = (4/3)/aspect).
   - 2D-room layers follow the frame (LayerScaleX/Y). B51's side fill still caps rooms at their painting.
   - Projection tests are in `Tests/EditMode/ViewportTests.cs`, including a `ScreenPointToRay` round trip for
     B70's click-to-move.
3. **UI safe area** (29ee5d91, f5964c0e, 32f0a181, 7acef7bc).
   - `UI/SafeArea.cs` provides a centred box: 4:3..21:9 on landscape windows, 9:16..3:4 on portrait ones.
     `Ui.SafeArea` is the parent of every placed window: battle HUD, field menu, Esc/PC menu, saves, messages,
     pickups, booster, cloister, opening, battle end, and the welcome card.
   - Full-window layers stay on the panel root: dimmers, blur backdrops, curtains, movie bars.
   - The panel reference is 1280×720 (Expand). Portrait windows use 960×1280, so text at 9:16 is about 1.33× larger
     and the battle HUD keeps at least 960 units of width.
4. **Movie pillarbox and cutscene cap** (54cc3fe0, 21328d39, f6bc1c43).
   - **Movie pillarbox:** the bars are a dim, soft wash of the movie itself. The frame is shrunk to 48×27 with one
     blit per decoded frame, so there are no hard black bars.
   - **Cutscene cap:** on a window wider than the setting, the strips past the cap are blurred and darkened toward
     the edge. This is a post pass (`CutsceneCap`), and the projection is not changed, so nothing pops when a
     cutscene starts or ends. It fades over 0.25 s.
   - **Setting:** Settings › Display › Cutscene width (16:9 default / 21:9 / Full), stored in `UserSettings`.
   - **Not drawn:** at 16:9, outside cutscenes, in 2D rooms, or under a playing movie (f6bc1c43).
5. **Self-test:** `--selftest-aspects` (f5964c0e, ea31f7d2, 32f0a181).
   - Pictures at every shape, and `--aspect-cost` timings.
   - It waits for a lit picture before the first size, because a scene's fade-in is black.

## Numbers

- **EditMode** (at b7b29cc9, merged with B73): 1295 total, 1288 passed, 0 failed, 7 skipped (7acef7bc: 1292/1285/0/7).
- **Unity check:** ok. **Linux build:** succeeded. **Privacy check:** clean on every commit.
- **Sweep** (7, 18, 45 at 16:9, x-left): first run 3/3 PASS, 3/3 exact map/update matches, median / worst
  9.194 / 9.387. Rerun at 7acef7bc: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255, median / worst
  9.166 / 9.207.
- **Standard sweep 7, 15, 27** (the landing gate) at 7acef7bc, x-left: 3/3 PASS, 3 exact map/update matches (checkpoints matched), 3/3 within 12/255, median / worst
  6.909 / 9.086 (7: 9.086, 15: 6.909, 27: 6.668).
  - A 16:9 window draws the game's own frame: the policy's numbers are identity there (scaleY 1, cap 1), and the cap
    pass isn't registered.
- **Resize** (x-boss XWayland, 100 resizes per run; logs in `.scratch/b11/resize-*.out`):

  | Run | X window black | Edge strip in | Unity picture black |
  |---|---|---|---|
  | jumps, before | 86 resizes (90/4645 samples) | 49 | 0 |
  | drag, before | 97 (123/3080) | 27 | 0 |
  | jumps, after | **0** (0/4637) | 49 | 0/700 |
  | drag, after | **0** (0/2668) | 33 | 0/255 |

  Zero black frames over 100 resizes, both ways. What's left is the edge strip (see "Left").
- **Cost** (x-left, Radeon RX 5700 XT, Vulkan):
  - **Bench, besaid devsave 7, 1861×1024** (`--bench` ignores `--size` and runs maximised):

    | | fps | p99 ms | main ms | GPU ms |
    |---|---|---|---|---|
    | Before (5c6b4ba7's base) | 228.3 | 10.10 | 4.38 | 2.88 |
    | Before, repeat | 224.6 | 10.16 | | |
    | After (ba4a99e2) | 227.3 | 10.14 | | |

    No change.
  - **16:9 against 32:9, `--aspect-cost`, `--exclusive`, field held, VSync off.** Mean/p95/p99 in ms:

    | Size | Main-thread work (minus waits) | Render thread | GPU | Between frames |
    |---|---|---|---|---|
    | 1600×900 | 3.171/3.601/4.070 | 0.831/1.129/1.215 | 2.335/3.120/3.140 | 3.47/4.00/4.52 |
    | 1920×540 | 3.192/3.623/4.054 | 0.836/1.143/1.237 | 2.356/2.623/2.644 | 3.51/4.02/4.57 |

    A second pass gave 3.43 / 3.34 main and 2.45 / 2.40 GPU. 32:9 costs the same as 16:9: the policy is a few
    multiplies a frame.
  - The old player has no `--aspect-cost`, so there is no before-lane number at 32:9.
  - The cutscene cap is a single 27-tap pass, only while it is drawn. It was not timed on its own.

## Pictures (`.scratch/b11/`)

- **Shapes:** 1440x1080 (4:3), 1920x1080 (16:9), 1920x822 (21:9), 1920x540 (32:9), 540x1080 (1:2), 608x1080 (9:16).
- **`pics/field/`** — Besaid, devsave 7, 3D, all six: PASS. 32:9 is Hor+; 1:2 and 9:16 are Vert- with the whole
  4:3 box.
- **`pics2/room2d/`** — 2D room, devsave 62, all six: PASS.
- **`pics2/battle/`** — battle 3,0,0, at 16:9, 32:9 and 9:16: PASS, and **`pics/battle/`** has all six (older UI
  reference).
- **`pics2/movie/`** — movie, devsave 22, all six: PASS; 32:9 shows the soft wash bars.
- **`pics2/cutscene/`** — devsave 30 (Luca, the Aurochs), all six: PASS. At 21:9 and 32:9 the cap is drawn
  (cap 0.761 / 0.500, shown 1.00): the 16:9 middle is sharp, and the strips past it are blurred and darker toward
  the edge. At 16:9 and below there is no cap.
- **`pics/esc/`** — Esc menu, all six; **`pics2/esc/`** — 16:9, 1:2 and 9:16 with the portrait reference.
- **`pics/welcome-*/`** — welcome at 4:3, 21:9, 32:9 and 9:16; **`pics2/welcome-*`** — 9:16 and 32:9 after 7acef7bc.
  Every run PASS; at 9:16 the card is centred and readable.

## Which screens break at 32:9 or 9:16

- **32:9:** none found. Battle HUD, Esc, field and welcome sit in the centred 21:9 box, and the world fills the
  window.
- **9:16:**
  - **Esc / PC menu:** readable, but the card is a narrow column with a lot of empty height (its layout is B7's,
    built for landscape). A vertical layout would use the space.
  - **Battle HUD:** fits. The CTB list runs down the right and the command menu sits bottom-left.
  - **Welcome:** card centred at 7acef7bc (it was off to the right before).
  - **Not pictured** (no automated way to reach them in this lane): field menu, save screen, F9/F12 overlays.

## Left / known

- **Edge strip:**
  - **What it is:** while a window grows, the new edge shows black until Unity draws at the new size. In the
    jumps run it showed in 49 of 100 resizes; in the drag run, 33 of 100.
  - **Why it stays:** only `_NET_WM_SYNC_REQUEST` would hide it, and Unity doesn't implement it.
  - **Check:** the self-test logs the strip, and `--resize-strict` fails on it.
- **Not checked:** XWayland on x-boss was the only resize test; native Wayland/Vulkan on x-left was not probed.
- **Field-of-view preference** (Classic / Wide, from the brief): not done. Only the cutscene width setting exists.
- **Effects and distortion grid:** not changed. They are lane R1's, and they cover the window at the pictured shapes.
- **Benchmark tool:** `--bench` ignores `--size` on x-left, which is why `--aspect-cost` exists.
- **Self-review:** a self-review helper was started, then stopped on the lead's request before it wrote anything.
  The agy review follows.
