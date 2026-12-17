land
Lead review (B498 subtitle-speaker-badge, DeepSeek-Flash lane): land, no fixes.

- Default Badge via one constant (MessageView.SubtitleNameStyleDefault) used by the field initializer and the
  out-of-range fallback; migration copies the SubtitleScaleVersion pattern (version reset to 0 before
  FromJsonOverwrite, 0 → Badge once, other picks kept, later Tinted kept). A file without the field keeps the
  initializer (Badge) and isn't touched by the migration (1 ≠ 0): right.
- Tests: 5 new in SubtitleNameStyleTests cover the brief's cases; red step shown (CS1061); 215/215 on the merged
  tree; filter check ok.
- DeepSeek assessment: brief followed exactly, honest report (named the foreign-player TearDown inconclusive and
  the rerun). Clean small lane.
