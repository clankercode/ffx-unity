ready 2fce2102

# B145 reserve-pose

**Motions** (x-boss, devsave 52, battle 34,0,0, reserve Tidus/Yuna/Kimahri/Auron). Each member plays its own battle
idle: c001 0x109e, c002 0x1047, c005 0x1011 (Kimahri, now seen live), c003 0x1000. Wakka (c004 0x1006), Lulu
(c006 0x1003) and Rikku (c007 0x1000) are in the table, read from the archive by the native test. No member needed the
field idle or the rest pose; both fallbacks are covered by EditMode tests.

**Fix.** The game core poses only actors that are in the battle. A new export `ffxu_classic_motion_clip` reads one clip
from the archive at run time, so nothing of the game is committed. `ReserveIdle` picks battle idle → the actor's field
motion → rest pose, caches the clip, and mirrors it into glTFast's −X space. Without that mirror every member faced
away. StateView3D plays the clip on the staged model every drawn frame, timed by the game's update plus Alpha, so it
blends between frames, follows game speed and holds while paused. `AimReserve` now uses `PersonFrame` (head and crown
bones plus body height), the same framing as the active portraits.

**Pictures** (`.scratch/reserve-pose/`): `before/` (arms out), `after/part2-list-after-{remastered,classic}[-b].png`
(-b is about 0.4 s later), and `after/rows-before-after-b.png`, which shows the reserve rows side by side.

**Cost** (x-boss, 1280×720, uncapped, swap screen open, 8 s per phase): idles playing vs held.
- Main-thread work: 3.03 / p95 4.94 / p99 5.82 ms vs 3.07 / 5.02 / 6.01 ms.
- Render: 1.23 / 1.53 / 1.72 ms vs 1.26 / 1.55 / 1.76 ms.
- GPU: 1.150 / 1.73 / 1.86 ms vs 1.149 / 1.72 / 1.85 ms.
- Change: main −0.04, render −0.03, GPU +0.001 ms, which is noise.
- Swap screen shut: no poses are played (the self-test checks this).

**Files.** Native: `ffx-import/src/chars.rs`, `ffx-unity-core/src/{classic.rs,abi/classic.rs}`. Unity:
`Runtime/ReserveIdle.cs` (new), `StateView3D.cs`, `Interop/FfxGame.Content.cs`, `UI/Battle/BattlePortraits.cs`,
`UI/Battle/BattleMenuUxSelfTest.cs`. Tests: `Tests/EditMode/ReserveIdleTests.cs` (new). Docs: `docs/dev-tools.md`.
No Lua: this is per-frame bone posing inside StateView3D, with nothing for mods to drive.

**Tests.**
- `BattleMenuUxSelfTest` part2-swap: PASS (4/4 portraits; every idle moved; 0 poses after the screen shut).
- Reserve cost run: PASS.
- `--selftest-portraits`: PASS (5/5).
- `tools/unity.sh check`: ok.
- EditMode `Portrait|BattleMenu|ReserveIdle`: 43/43.
- Full EditMode after merging ffxu-dev: 2042 run, 2032 passed, 0 failed, 10 skipped.
- Native: 343 passed, 0 failed, 2 ignored, plus the game-gated clip tests; clippy clean.

**Follow-up.** Only tested at 16:9. The lead's Opus review is still to come.
