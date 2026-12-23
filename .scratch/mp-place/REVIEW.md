land

Lane B609 mp-place (API 65: `ffxu.state.place`, the `place_changed` event; read-only). Adversarial review, agentType
opus-5-6. This file was written by the next lead session from review-1.txt; the verdict is the reviewer's.

- Round 1 at 9a9896362: pass, 0 blockers, 0 majors, 5 minors. Tests re-run by the reviewer: 554 total, 553 passed,
  0 failed, 1 skipped (needs the game); check-test-filter ok.
- Lead fixes in 738056d2d, all five minors: F1 the place is forgotten while mods are off, F2 a test that reloads a mod,
  F3 how long to let a place settle, F4 the example survives a place without a name, F5 the report says the live log was
  not kept. The reviewer has not seen these. The next lead read the change and the whole mods-off path: the handlers are
  unloaded before the reset, so it fires no event, and the next reading counts.
- The merge of ffxu-dev dropped the closing fence of the API 60 example in docs/modding.md, which turned gate7 red
  (RemoteFigureApiTests.Api60TheExampleInTheDocsRuns). Put back in 8117ab8e5.

Landing waits for the EditMode gate of the stacked tree (text-input, place, world-marks), run in the mp-world-marks
worktree: .scratch/mp-world-marks/gate-stack.log.

Note for B608 mp-plugin-chat: a load can pass through another place (26, 25, 26 seen). Act on a change of region only, and
let it settle for about 1 s after scene.loading is false.

Not verified live: a place forced by a script, and a change inside one room.
