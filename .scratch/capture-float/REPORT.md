ready 6fa87bb58

B412 capture-float: CAPTURED floats over a captured fiend, through a new float-word call for mods (API 32).

Commits after the WIP 6f3a9b9ad: 9f7877b53 words counted; cdb9b7997 live kill check; 37b120060 and 3cbbf9bae merges of ffxu-dev (native rebuilt and installed); 3b54f8a40 allocation rule; ff42e672e tests follow the game; de7c73d64 the fix they forced; 6fa87bb58 owner check 395.

Brief items
1. ffxu.float_word(battler, text, spec), documented in docs/modding.md under API version 32: ring, net and plain styles. OVERKILL keeps its own float and shares the placement code.
2. capture-helper floats CAPTURED: a ring by default, a net by its setting "Captured effect".
3. Idle and while a word plays: 0 B a frame (EditMode); about 160 KB once, when the HUD view is first created.

The first live run found a real bug: no CAPTURED came while every test passed. Traced: when the arena's count rises, the dying Piranha is still listed and not dead, only off the arena's list. The mod took that for a living fiend. Fixed in de7c73d64; the new tests failed first on the old mod (2 of 34 failed, logs/fails-first-live.xml).

Tests: the brief's filter 0 of 380 failed (logs/full3.xml); tools/unity.sh check OK. Fail first: 24 of 30 failed before the feature (logs/stage-a.xml); with one piece taken out of the passing tree, the host's call doing nothing 24 of 34 failed and the mod never floating 7 of 34 failed (logs/fails-first-A.xml, -B.xml).

Live runs, developer save 7, battle 3,0,0 (two Piranhas), all PASS. x-boss, hidden: ring, net, both (with boss-bars), overkill (no Capture weapon): one attack, one fiend died, one word, none dropped, arena row 59 from 0 to 1; without a Capture weapon no word and no count moved. The word starts the frame the death is seen, at the fiend's centre. x-left, windowed: ring, net and both, 8 s clips.

Pictures in .scratch/capture-float (the log says what each shows; I cannot read images)
- shots/ring-captured-1..4.png (x-boss): 0.20, 0.40, 0.85 and 1.74 s after the word began: ring closing in, seal landed, word held, rising away.
- shots/net-captured-1..4.png: the net at the same ages.
- shots/both-captured-1..4.png and both-overkill-1..2.png: CAPTURED with OVERKILL. shots/overkill-overkill-1..2.png: OVERKILL alone.
- clips/ring-clip.mp4, net-clip.mp4, both-clip.mp4: 8.03 s at 60 fps, each frame at its own time (376 to 408 of 480 frames kept, worst gap 78 ms: drops are held, not sped up).

Not run: --capture-cost; any other save, arena or fiend.

Follow-up: a dying fiend is never read dead before it leaves the list (Piranhas), so code waiting for that flag sees no death; the native side could report a capture outright.
