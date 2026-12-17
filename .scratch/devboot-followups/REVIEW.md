land with follow-ups (lead review, f7db810d9)

# B496 devboot-followups: lead review

Read the whole diff (9 files, +334/-32).

- A. `SaveLoadCheckpoint.CompareParty(rebuilt)`: the six fields MsSetSaveParam writes (maxHp, maxMp, stats,
  commands, hp, mp) are NotComparable with a reason on the developer-save boot; every other party field is still
  compared per member. Only the developer-save path passes `rebuilt: true` (the default stays false for other
  callers). Red test first (planted wrong ap still a mismatch). Right.
- B. `devboot: ` prefix on all three native lines (rebuilt, gave up in a battle, refused), filtered centrally in
  `FfxGame.RequestResults()`, so every reader of the shared queue gets answers only; `RequestAnswers` returns the
  same array when nothing is filtered (no alloc on the common path). `ShadowHarness.OnLog` keeps the first answer
  only. Native + EditMode red tests first.
- Live: shadow on devsave 108 72919/72919 match, saveLoad 366/366; smoke devsave 7 PASS; attributes PASS.
- Checks seen in the report: clippy, native 1058/0/4, compile, EditMode 143/143, filter check ok.

Follow-ups:
1. `docs/dev-tools.md` may still quote B490's un-prefixed rebuild line; tidy when that doc is next touched.
2. The note no longer reaches the `ffx: request:` log lines (it stays in the native log as `ffx: devboot: ...`);
   anyone grepping logs for the old line should grep `devboot:`.
