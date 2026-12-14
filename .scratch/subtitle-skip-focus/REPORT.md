ready ad0d3cb51

**What changed.** Subtitles default to 140% (`SubtitleScale.Default`); 100% draws as before, and a saved 1.0 moves to 1.4 once (`SubtitleScaleVersion`). The skip no longer waits unfocused: B215's hold and `SkipHeldNotice` are gone. Four rules blocked its taps: the skip's focus check, FFXU taps sent only while focused, taps released at a focus loss, the game told inactive. Now the skip holds auto-input (`GameHost.HoldAutoInput`), keeping the game told active; `GameInput.Gates` sends FFXU's taps while the player's keys stay ignored unfocused.

**Frame cap.** Devsave 22, whole skip unfocused, `--background=save`: cap kept (31 fps), 599 game updates in 37.06 s; lifted, 577 in 38.06 s: 16 and 15 a second at ×8. The cap never slowed the game (own thread), only the skip's tap and stall decisions (30 a second). A running skip lifts it; the window's limit returns when it ends.

**Tests.** Filter 219/219. B215's `CutsceneSkipTests` are rewritten; 12 `CutsceneSkipAutoInputTests` and new `SubtitleScaleTests` added. Each old rule was planted alone (the new tests need the new API): 8 faults, each failing 1–5 tests (`mutations.txt`); 9 of 12 new tests fail so, 3 pin unchanged behaviour. `PauseView`'s wiring is live-proven only: `--skip-plant-hold` fails as it must.

**Live, x-left** (skip builds 2007d0566…ad0d3cb51, subtitles 71694ed04). `--selftest-cutscene-skip --skip-unfocused` passes on devsaves 6 and 22, cap kept or lifted. Neither scene has a line waiting for Confirm; the tap proof is `=choice` on devsave 7 (one tap unfocused, as focused). `--selftest-subtitle-scale`: settings, field and battle PASS at 1.40: 1861×1024 and 960×720 (Interface 162%), inside the dialogue window, clear of the battle menus. 32 pictures in `.scratch/xleft/subtitle-scale-shots/`. Main-thread work 2.537 ms mean, 3.256 p99 at 100%, 2.550 and 3.150 at 140%; GPU 1.95 ms mean, 2.95 p95 in both. Sweep 7 15 27: 3/3 exact.

**Minimized or hidden** is unchanged (not run live): with Pause while minimized the skip waits with the game; otherwise taps are decided at 10 Hz.

**Follow-ups.** `=choice` on devsave 7 ends with Control, not Choice, focused or not. `CloisterView` and Blitz Tech Copy's held key still wait for the focus (the hold fits them and the Sphere Grid sweep, bug 1321). OWNER-CHECKS #213 and #259 need new text. Lua: nothing exposed.

**Owner check:** try in build 176+: subtitles start at 140% (an old 100% moved once). Start a skip and click another window: it runs to the end at speed, no "waits" notice; your keys do nothing until you click back.
