ready 70f955fa0
B344 cutscene-skip-fast (owner reports 1010 + 1542)

Changed:
- Skip runs at x16 (was x8). The speed is restored exactly however it ends.
- New native pacer (cutscene_skip.rs): presses Confirm one game update down, one up, on the game's own update.
  Refuses: choice or number entry (mode 0x62, choice count, MSG rows, pad handlers), battle, menus, Esc,
  pause, bank != 0, player control, title/boot and Blitz match maps, movie or FFXU UI (C# hold).
  The per-page lock is waived while the skip runs.
- "Skip cutscene" button, lower left like Skip FMV. Shown after 4 s of an in-engine scene, only while the
  mouse moves. Never shown with Skip FMV/tutorial. Same skip as Ctrl+Shift+Right.
  Setting: Graphics > Movies > "Skip cutscene button"; flag --skip-cutscene-button.
- Lua: nothing exposed. The pacer must run under the native update observer (Lua can't reach it).
  The button is C# UI beside Skip FMV.

Before -> after (x-left, to control):
- devsave 6 bsil00: 16.53 -> 15.41 s
- devsave 22 lchb02: 38.77 -> 30.82 s (32.80 on fixed build)
- devsave 71 bvyt04: 3.17 -> 1.85 s
- devsave 72 bvyt10: FAIL both. Game ignores speed (Sg_CanSpeedUp); B351 fixes it.
- Choice (82, w20): stops at the choice, picked -1, speed back 1.5. PASS, also on the fixed build.
- Button (6): shown at 4.02 s, one click, x16 to control, speed back. PASS, also on the fixed build.

Tests: native 767/0 + clippy clean, export in nm. Unity check ok. EditMode Skip filter 198/0/1.
Sweep 7 15 27: 3/3 exact (median 6.891, worst 9.259).
Fail-before: the x16 and number-entry (0x40) tests fail on the old code (SkipSpeed 8, mode & 0x22).

Review: Opus high, "land with follow-ups". Fixed in 70f955fa0:
1. Native map and UI holds.
2. Active flag cleared on stop.
3. Per-skip press count (generation).
Open: 4 no live dialogue-heavy scene (all taps=0); 5 stop-reason test coverage; 6 raw pad addresses;
7 click + chord in one frame cancel.

Try in build 185 (first build with this lane): in an in-engine scene, move the mouse after 4 s and click
"Skip cutscene". It runs at x16 (7-40% shorter than x8 on the scenes above), stops at any choice and
leaves the speed as it was.

Scratch kept: REPORT.md, REVIEW.md, runs/ (selftest lines), reports/ (lead's).
