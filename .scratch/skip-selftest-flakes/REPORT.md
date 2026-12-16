ready f5c8280a3: skip self-test done; the host-cost plan still fails fast, on a cause outside the harness (no product code touched).

## Changed
- `CutsceneSkipSelfTest`: cancel-and-restart waits (≤3 s) for a frame the skip's own start rule takes. 3 tests.
- `HostCostTest`: a battle entry waits for the field the player stands in (`FieldBack`) before asking, and reads the game thread's answer each frame, so a refusal fails at once (was a 60 s stall). 4 tests.
- C# only; no Lua surface.

## Causes
1. Skip restart: not reproduced (16 runs PASS on the player built before the fix). Derived from the review's log and code: the cancel returned true while the skip still ran, and the same-frame restart met a start clause read on the next frame's snapshot (control, or a menu).
2. Host-cost: not about ×4. The first battle of `7b@1,7b@2,7b@4` ends inside the ×2 window; the third entry asks for a new battle, the game answers `err no battle after 600 updates (asked 1 times)`, and the old harness never read it. `7b@1,7b@1` and `7b@4` PASS.

## Still failing
That battle never starts, asked at the flag's fall (2 runs) or from the settled field (2 runs): the flag stays raised, never taken. A developer save asked for there never settles either (4 runs). Other flows do take battles after a battle (20-battle leak check), so this flow is specific (save 7, battle 3,0,0, battle ending at ×2); cause not found, the lead's call.

## Checks
- `tools/unity.sh check`: compile ok; player build ok.
- EditMode (brief's filter): 129 passed, 0 failed; old rules planted: 124 passed, 5 failed: 4 rule tests and one fixture fault of mine (since fixed).
- Live (x-left, developer saves): skip self-test (save 71) 5/5 PASS twice, cancel and restart included. Host-cost `7b@1,7b@2,7b@4`: ×1 and ×2 windows PASS; `7b@4` FAIL with `--speed-fold=off` and `auto`. A reload first never settled.
- No picture.

## Follow-ups
- Native or host: why this after-battle field takes no battle request and no developer-save load.
- Host-cost windows run on after a battle ends: a ×4 "battle" window may measure the field's return.
- Save 72 failed the skip self-test before the fix (phase 2 timeout, 4 of 4); not rerun.

## Left
`.scratch/skip-selftest-flakes/`: prompt, report, scripts, logs for the review; raw player logs in `.scratch/xleft/`; x-left folder removed.
