land with follow-ups

Lane B601 mp-save-borrow (native guest save-block borrow, writer guard, restore on every exit, spoils, C# wrappers,
docs/multiplayer-save-borrow.md). Four independent Opus 5.6 adversarial review rounds.

- Round 1: fail, 1 blocker + 2 majors + 4 minors (`review-1.txt`). Fixed in `fix-1.txt`.
- Round 2: fail, 1 major + 4 minors (`review-2.txt`). Fixed in `fix-2.txt`.
- Round 3 at `b6a41ff90`: fail, 0 blockers + 2 majors (Esc menu boosters ungated; load/devsave after battle before
  results paid shared gains into guest save) + 1 minor (AP paid when no results screen ran) (`review-3.txt`). Fixed in
  `fix-3.txt` (merged `ffxu-dev` at `d7b494771`, all 363 exports audited in `writers.py`).
- Round 4 at `cbebc2ae6` (code `2eba355c2`): PASS, 0 blockers, 0 majors, 2 minors (`review-4.txt`). All 3 review-3
  findings verified fixed at runtime against the built library. Tests re-run green: `tools/native.sh test` 1253 passed,
  0 failed, 4 ignored (22/22 `save_borrow` scenes), `clippy` clean, `unity.sh check` ok, EditMode lane filter 194/194
  passed, `check-test-filter.py` ok, `check-privacy.py` clean.

Follow-ups (minor, r4):
(a) `save_borrow.rs:303-307,508,945`: `observe()` runs from `TrophyGetError` (called in both `animate` and `render`),
    so the 30/600/900-update waits expire in half the updates (15/300/450; ~15 s idle). No save is harmed; count by
    `exec.shared().clock.frame()` or update the constants/docs.
(b) `game.rs` job order: inbox `Job` runs before boundary jobs, so `request_battle` or `set_battle_party` issued right
    after `request_save_borrow` overtakes the borrow. Document in `ffx_unity_core.h`, `FfxGame.SaveBorrow.cs`, and
    `docs/multiplayer-save-borrow.md` (and enforce in B611 `mp-battle-api`) to wait for `save_borrow_state == 1`.
(c) Known/not this lane: a developer save during a battle hangs the game (with or without a borrow).
