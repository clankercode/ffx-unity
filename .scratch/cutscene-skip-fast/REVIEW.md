land with follow-ups
(final verdict: REVIEW2.md, second review "land", reviewed head 10f6db4c4)

B344 cutscene-skip-fast review (read-only; working tree at 472f6fc0c, same code as 08ec9b970)

Verdict: land with follow-ups. No blocker found. Every way out goes through `CutsceneSkip.Cancel`, so the speed restore is correct on all C# exit paths. The native choice guard checks each update from four signals, and its tests cover them.

1. Medium: the pacer's guard covers only part of C#'s stop rules (cutscene_skip.rs:139-146 vs CutsceneSkip.cs:557-563 and PauseView.cs:900-903). The pacer has no check for the Blitz match map (62), whose HUD windows "read as open messages; never auto-confirm". It also has no check for the title/boot map, a playing movie, FFXU's SaveScreen, host.Captured or PcMenuRouting. C# stops the skip only on its next Unity frame. At x16 the game thread runs several updates in that time, so the pacer can press Confirm in a Luca cutscene that rolls into the match. Fix: block map 62 and the title maps natively. Also push a native "ui blocked" flag, or clear the active flag the moment C# sees uiBlocked or a movie.

2. Low-medium: the native active flag can stay set after the game stops. PauseView.cs:761 skips `SetCutsceneSkipActive(false)` when `!game.IsRunning`. Ui.cs:557-560 returns before its push while the game is stopped. `msg_skip::reset` (msg_skip.rs:207) and `cutscene_skip::reset` never clear `CUTSCENE_SKIP_ACTIVE`. After a GameStopped cancel the next game starts with the skip "on" (pacer, and the lock waived even in Classic) until Ui's first push. Fix: the ABI ignores `g`, so drop the IsRunning guard; also clear the flag in reset.

3. Low: press counts are not tied to one skip. The pacer's own count restarts only when it sees active go false then true (cutscene_skip.rs:168-171). If C# cancels and restarts within one game update, `started()` zeroes PRESSES and the observer then writes the old count back. `Taps` then includes the previous skip's presses, and the choice self-test's `taps>=1` check can pass falsely. Fix: a generation counter that `started()` bumps and the observer checks.

4. Low (test evidence): in the before/after runs, skip6, skip22 and skip71 all report taps=0. Only the nagi choice run pressed once. So the measured gain is x16 alone, and the pacer is untested live on a dialogue-heavy scene. skip72 times out both before and after (already broken before this lane). Add one scene with many plain lines.

5. Low: the EditMode speed-restore test covers only Control, Choice and UserCancel. Ui, Battle, Menu, GameStopped and a hand-picked x16 are not covered, and no test pins "C# taps nothing while native presses advance" across a restart.

6. Nit: cutscene_skip.rs:46-47 and 107 compare pad handlers against raw symbol addresses. msg_skip uses `mem.rebase`. It works because the arena's image base is fixed, but it is inconsistent.

7. Nit: if a click and the chord land in the same frame, the click starts the skip and the chord cancels it. The speed is still restored exactly.

Verified OK: speed restore from every speed (16 == MaxSpeed, `NoteHandSpeed`). Old plug-in (-1): C# taps as before. The button never shows over Skip FMV or Skip tutorial: it checks MovieView/TutorialActive directly, not the other buttons' flags. 4 s clock with a 0.5 s gap. Settings row and `--skip-cutscene-button`. C# 9, IL2CPP-safe `EntryPointNotFoundException` pattern.
