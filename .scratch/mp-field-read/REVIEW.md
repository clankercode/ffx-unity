land with follow-ups

Lane B599 mp-field-read (API 59: ffxu.state.leader yaw/speed/gait/model_id, ffxu.state.scene bits, scene_changed,
ffxu.field.actors). Stepped-workflow review, agentType opus-5-6.

- Round 1 at 893bb9329: fail, 2 majors + 7 minors (review-1.txt). actors() gave battle-arena rows on the results
  page; loading also read SceneLoading, so the results page toggled scene_changed.
- Fix round 1 (fix-1.txt): both majors and all 7 minors fixed, each with a test seen failing first; merged ffxu-dev
  at bd65c39e3 (mp-bytes API 57; CurrentApi 59).
- Round 2 at 46db7e755: pass, 4 minors, tests re-run by the reviewer (review-2.txt). The reviewer re-checked every
  round-1 finding at HEAD, and probed the SetNumber aliasing claim with a scratch test (15 read paths, all hold).
  Native: Linux 353 = Windows 353 exports.

Follow-ups (BACKLOG):
(a) docs/modding.md:3377: room.id stays the OLD room for about 12 updates after loading sets; fix the wording.
(b) leader.speed keeps its last value while the game is held (Esc menu): document it, or return 0 while paused.
    B605 presence sends speed 0 while ffxu.state.paused.
(c) docs: scene.bits differs from the desktop Pose's state byte in three ways (movie without player 36 vs 32;
    loading and menu are wider); one sentence naming them.
(d) THIRD-PARTY-NOTICES: name MetaTableModule.cs and TableIteratorsModule.cs for item 4; add the B596
    StringModule change as a fifth item.

Merged lane/mp-net (c0af40b1b, landed as f186bec1c) at ffa438175: ModHost.cs and ModRuntime.cs resolved as below;
compile ok; EditMode with relay tests (filter-merged.txt) 917 total, 916 passed, 0 failed, 1 skipped.

Merge note: lands after mp-net. ModHost.cs and ModRuntime.cs conflict with it: keep this lane's ulong trace mask
and its guard test; NetState (56) before SceneChanged (59) in the enum and EventNames.
