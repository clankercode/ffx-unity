ready 14d433292

**Cause and fix.** Every control-taking event clears the player flag while the leader stays on its slot;
`DecideWalk` looked only at the flag, so Tidus was drawn. A scene is a camera cut or a fade without control
(`WalkModel.IsScene`), 15 game updates on; the leader is also found by its last slot, so interactions keep the
walker. A fade that ends in a room change is an exit, not a scene. Walks survive random encounters (B525 c). New
self-tests `census`, `sphere`. Docs: `modding.md`, `dev-tools.md`. No Lua: a per-frame gate.

**Census:** 35 interactions, none cut or faded. Before: 30 of 31 drew Tidus throughout. After:
bsvr00 21 of 21 kept, omeg00 4 of 4 chests; the story scene hands back.

**Commands.** F = `WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- Fail first: `tools/unity.sh test EditMode "WalkModelTests.FailFirst"`: `ATyF6qMQ.xml` 2 run, 0 passed, 2 failed.
- `tools/unity.sh check`: compile ok. `python3 -I tools/check-test-filter.py "F"`: ok.
- `tools/unity.sh test EditMode "F"`: `xQYQpnHs.xml` 496 run, 493 passed, 0 failed, 3 skipped; merged:
  `xBVaWZwz.xml` 499/495/1/3, a `ModdingTests.TasksGoWithTheirModOverAHundredReloads` flake (not this lane's);
  rerun alone pass, filter again `R5McWrNt.xml` 499/496/0/3.
- `git merge ffxu-dev`: clean, 103 commits.
- Live (pre-merge player), all PASS: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-save-sphere tools/xleft.sh --host x-boss run --headless --fresh --timeout T -- --selftest-walk-model=MODE --devsave=N --mods --assume-focus [flags]`
  - `sphere --walk-sphere=32 --devsave=6 --walk-jump=17,0`: walker in all 3124 leader frames, 0 handed back.
  - `cutscene --devsave=71`: 166 scene frames, none as the walker.
  - `census --devsave=6 --walk-jump=17,0 --walk-talks=12,18-21 --walk-extra=9,23-27,30-39`: 21 of 21 kept.
  - `event --devsave=6 --battle=8,0,4`: 54 transitions, one battle won through the gate.
  - `walk --devsave=6 --walk-jump=162,0 --walk-choice=yuna-wedding --walk-cost=20`: 4 choices x 3 looks; main work
    2.98-4.23 ms mean, p99 6.6-7.4; GPU 1.6-1.9, p99 2.5-2.8.
- Both boxes cleaned (`clean --all`).

**Stills** (`stills/`; not viewed by me, each should show): `final-sphere-1-touch.png` Besaid, save-sphere window
open, leader still Yuna in the wedding dress, not Tidus; `final-sphere-3-end.png` same spot, windows closed,
control back: still Yuna; `final-cutscene-control.png` Bevelle scene over, Auron with control;
`final-event-talk-end.png`, `final-event-chest-end.png` after Keepa's talk, after a chest: still Auron;
`final-walk-yuna-wedding-remastered.png` Yuna in the wedding dress walking, room 162.

**Known gaps.** The owner's omeg00 sphere was not touched; the save screen was not opened. A scene with neither a cut
nor a fade keeps the walker. A walked exit is covered by tests only.

**Next lane.** An owner check of the omeg00 sphere with the walker. Left in `.scratch/`: logs, XMLs, patches, stills
(never tracked).
