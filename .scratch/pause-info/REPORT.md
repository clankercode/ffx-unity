ready 9b747f40

**Built** (`lane/pause-info`, ffxu-dev merged through 3aa218dd)

1. **Esc menu's left rail**: the room's map as a still, a place line and a play-time and last-save line; text only in a 2D room or a battle. C#, not Lua: no Lua overlay reaches into the warmed `PauseView` tree.
2. **Bug report**: Insert (rebindable; dev and release builds: it writes only under the data folder, sends nothing). One folder, `<data>/reports/<date>_<time>_<room>/`: `report.md`, `screenshot.png` (the frame before the box), `map.png`, `quick-save/`, `last-save/`, `snapshot.txt`, `player-log-tail.txt`. Ctrl+Enter files it ("Report saved: reports/…"), Esc discards.
3. **Lead's side**: `tools/bug-reports.py --data DIR` lists reports with their headers (the owner's: `~/.config/unity3d/ffx-unity/F F X Unity/reports/`).
4. **Part 4** (`cb31b5e8`): autosaves copied twice by two games on one save folder: now one copy per content under a kernel lock, no clobbering.

**Pictures** (`.scratch/pause-info/`): `view/rails.png` (16:9, 21:9, 4:3 in three rooms, both looks; a 2D room; UI scale 0.8 and 1.3; a battle), `view/left-reports.png`. **Example report**: `live/cost-field/reports/2026-12-07_0144_bsil00/`.

**Cost** (x-left, exclusive, 1920×1080; mean/p95/p99)

- Esc menu's first frame: cold 18.0–21.3 ms (21.3 once, a slow pause edge), warm 5.3–7.0; ffxu-dev 071, 073: 18.1–19.5, 5.2–8.0. Menu's own share (gate 1 ms): cold 12.6–16.3 against 13.9–15.5, warm 1.3–3.0 against 1.0–4.0: B111 moves the bench neither way. B111's own line, `still_ms`: 0.9 ms in the frame after an open; its first draw at a size, 4.9–7.1 ms, falls in the bench's cold open (frame 9.0–10.6 against 2.5–5.4: it opens before the room's map is in), with the map in play.
- Open, each frame: main-thread work 3.46/3.77/3.96 ms, render thread 1.15/1.46/1.57, GPU 2.68/3.65/4.46; ffxu-dev 072: 3.55/4.07/4.55, 1.08/1.43/1.52, 2.70/3.88/4.68. Shut: three compares.
- Filing a report (main-thread work): key's frame 5.3–6.8 ms; snapshot dump 4.3–5.9; map 5.3–8.5; box's first frame 0.4–9.3; longest frame key to toast 13–18 ms; render thread ≤2.0 ms, GPU ≤5.1 ms.

**Checks**

- `tools/unity.sh check`: ok. `tools/unity.sh test EditMode 'PauseInfoTests|FfxuKeysTests|RoomMapTests|MapRenderOrderTests|PcMenuTests|GameUiTests|SaveGuardTests|AutosaveKeeperTests|SavesMenuTests|DeveloperPageTests|DevToolsTests|PauseHoldsTests'`: 249 run, 249 passed, 0 failed, 0 skipped.
- Live (`tools/xleft.sh run --exclusive`, `--host x-boss run --headless`; exact lines in `live.sh`, `xb.sh`): `--selftest-aspects --aspect-scene=esc`: 10 PASS on x-left (+1 on ffxu-dev 072), 2 a build on x-boss; `--selftest-bug-report`: 5 PASS on each box; `--selftest-pc-menu-bench`: gate fail on both boxes and on ffxu-dev (x-left). x-boss, three builds: 7 PASS each.

**Known**: `map.png` is rail-sized; not run on IL2CPP. **Menu-open lane**: on ffxu-dev 073 a cold open is `UIElementsRepaintPanels` 11.2 ms + LateUpdate 3.8 ms.

**Kept** in `.scratch/pause-info`: logs, pictures, reports, scripts.
