land with follow-ups

Lane B597 mp-text-input (API 58: the `text_input` window item, ffxu.ui.focus; while a field has the keys, none reaches
the game, FFXU's shortcuts or another mod). Stepped-workflow review, agentType opus-5-6. This file was written by the next
lead session from the review files; the verdicts are the reviewer's.

- Round 1 at 8361717b4: fail, 3 majors + 7 minors (review-1.txt). Lead fix plan fix-plan-1.md, fixes in fix-1.txt.
- Round 2 at 823118fcc: fail, 1 major (keys beside the airship password screen) + 3 minors (review-2.txt). Fix plan
  fix-plan-2.md, which also carries the lead's finding G-A (dim filled field); fixes in fix-2.txt.
- Round 3 at c8790e4a8: pass, 0 blockers, 0 majors, 2 minors (review-3.txt). Every earlier major checked as fixed.
  Tests re-run by the reviewer: 1225 total, 1211 passed, 0 failed, 14 skipped (12 need the test relay, 1 the game
  folder, 1 a graphics device); check-test-filter ok; live --selftest-text-input PASS, 27 checks, x-boss hidden.

Follow-ups (BACKLOG):
(a) ModTextFields.cs LeaveStopped/KeyDown: after the game stops, only printable keys count as typing, so a field can let
    go during a held Backspace and the next key presses the recovery screen. Count every key-down but Esc, Enter and Tab.
(b) ModTextFields.cs Answer/KeyDown: a field opened from a mod's bound key has no guard for that key, so a held T may
    start the line with "ttt" (read in the code, not seen). Drop characters until the keys held at the focus are up.
    mp-plugin-chat opens its field this way: check it in that lane's review.
(c) Owner check: type on a real keyboard (plain text, dead keys, an input method if one is set up).

Not verified: real keyboard, input method, pad, system clipboard, Windows, IL2CPP; the password and stopped screens in
a player.

Merge note: ffxu-dev 40888fd90 is merged in. mp-place and mp-world-marks conflict with this lane in ModManifest.cs, so
they are stacked on it.
