ready f828b56b6
# B266 stop-screen report

**Cause.** The headline was the whole native reason, caller chain included, at 26 px bold, so a long chain filled the
panel. Every panel child had flexShrink 1: the report box (max 150 px, overflow hidden) collapsed to 19 px, the action
box shrank while its 44 px buttons spilled over the key hints and out of the panel.

**Fix.** `GameStoppedRules.ShortReason`: the headline drops the chain and ", an import", at most 80 characters
("The game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos)"). The report box is a ScrollView that takes the
free height (min 40 px); headline, buttons, status and key hints never shrink; panel maxHeight 92%. Below 600 px layer
height the four buttons sit in a 2×2 grid (arrows move by row/column). PgUp/PgDn and the right stick scroll the
report; the mouse wheel too. Copy report still copies the full report.

**Other views.** Load failure (SetupFlow.Failed): a native error with a chain gets the short line and the full error
in the scrolling body; footer never shrinks. Checked, fine already: bug-report confirm (short fixed text),
AnywhereLoadView (95% + scrolling lists), CharacterRename/NameEntry (ScrollViews).

**Tests.** `GameStoppedRules.LayoutProblems` + self-test `--stop-sizes` (long made-up chain, sizes × UI scales ×
looks). Old layout: FAIL, 20 faults at 1920×1080 (report box 19 px, buttons outside the panel). New: 16/16 ok
(1920×1080, 1440×1080, 2520×1080, 1280×600 × UI 1.0/1.5 × Classic/Remastered), self-test PASS. EditMode
`GameStopped` 12/12 (short headline, layout rule, compact grid keys). `tools/unity.sh check` ok.
`--selftest-firstrun=boot-error` PASS.

**Pictures.** All 16 looked at; cropped checks on 1920×1080 Rem, 2520×1080 UI 1.5, 1440×1080 Classic 1.5,
1280×600 Classic 1.5 and Rem 1.0 (final build): headline 2 lines, report scrolls, buttons and hints whole.

**Sweep.** `xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches.

**Review.** Opus medium: land with follow-ups, no must-fix. Fixed: grid Up/Down, keyboard/pad scrolling, copy
fallback keeps the chain, setup cuts only chained errors, key hints. Left: Substring may split a surrogate pair
(symbol names are ASCII); the self-test leaves the window at the last size tried; no EditMode test runs the real
flex layout (the self-test does).

**Left in .scratch:** stop-screen/ (logs, fixed copies, REPORT, STATE), xleft/stop-new + stop-final (pictures),
sweep/. Both boxes cleaned.
