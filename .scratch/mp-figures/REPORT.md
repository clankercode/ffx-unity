ready 7973963bd

# B600 mp-figures: mod API 60, other players drawn in the field

## What is exposed
- `ffxu.field.figure{ model, name, color, visible }` -> handle, or `nil, why`; `f:pose{...}`, `f:set{...}`, `f:remove()`.
  8 figures a mod, 16 over all mods (own choice). Documented in docs/modding.md, `## API version 60`.
- Drawn in C# only: no engine actor, no collision, no game memory, nothing in saves.
- Both looks: Classic draws the standard field model; Remastered the HD one when high-detail field models are on, else the standard one.

## Commits
a9b26614a walk pose state per figure; 870f45795 playout; 6b0895dd1 rendering; 9c4b27726 Lua API;
d64fbb5b0 feet on the nearest floor + readable tags (two faults the pictures showed); 7973963bd docs.

## Tests (tree of 7973963bd)
- `tools/unity.sh check`: exit 0, "FFXU compile ok".
- `tools/unity.sh test EditMode "RemoteFigure|WalkModel|ModdingApi38|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  exit 0, 625 total, 622 passed, 0 failed, 3 skipped. check-test-filter.py: ok.
- Seen once in an earlier run: `ModdingTests.TasksGoWithTheirModOverAHundredReloads` failed (GC flake already in BACKLOG.md); it
  passed alone and in both later full-filter runs.

## Pictures (.scratch/mp-figures/live/, not in git)
final-rem.png, final-cla.png, final-hd.png (3 figures beside the leader with tags: Remastered, Classic, HD models);
st-sheet.png (16 frames of a run, feet on a slope); room2b.png (after a room change, older tag style); bat.png (battle).
`--shot` switches the UI off, so tagged pictures must be taken with tools/lua.sh.

## Frame cost of 7 figures (x-boss, NOT x-left; room 70, 1280x720; 3 alternating rounds of 20 s; box under load 12 to 39)
| Remastered, ms | 0 figures mean / p95 | 7 figures mean / p95 |
| --- | --- | --- |
| main-thread work, waits taken out | 3.43 / 6.18 | 6.29 / 9.77 |
| render thread | 0.69 / 1.07 | 0.88 / 1.58 |
| GPU | 1.35 / 2.01 (2 rounds) | 1.85 / 2.78 |

About +2.9 ms of main-thread work, 0.4 ms a figure. The figures' own code is 0.93 ms; most of the rest that could be named is Unity
drawing and skinning seven more characters (draws 701 -> 1282). Classic, one round: main 2.78 -> 4.66 mean, 5.62 -> 7.15 p95.
Not optimised. One 0-figure GPU mean was a broken timestamp and is left out.

## Not done or not verified
- No blink and no blob shadow on figures (documented).
- Hiding in battle: unit-tested; bat.png shows none, but its camera looks elsewhere. Hiding in cutscenes and menus, and tags
  under the pause menu, were not seen live (the Escape tap opened no menu).
- Two tags can overlap when figures stand close together.
- Cost on x-left. Facing was not compared side by side with the leader's.
- Item 1 has no before/after player picture; its evidence is the bone-by-bone test WalkModelFigurePoseTests.
- Only rooms 70 and 19 were seen live.
