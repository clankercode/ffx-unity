ready 1026dc064

# B600 mp-figures: mod API 60, other players drawn in the field

## What is exposed
- `ffxu.field.figure{ model, name, color, visible }` -> handle, or `nil, why`; `f:pose{...}`, `f:set{...}`, `f:remove()`.
  8 figures a mod, 16 over all mods (own choice). Documented in docs/modding.md, `## API version 60`.
- Drawn in C# only: no engine actor, no collision, no game memory, nothing in saves.
- Both looks: Classic draws the standard field model; Remastered the HD one when high-detail field models are on, else the standard one.

## Commits
a9b26614a walk pose state per figure; 870f45795 playout; 6b0895dd1 rendering; 9c4b27726 Lua API;
d64fbb5b0 feet on the nearest floor + readable tags (two faults the pictures showed); 7973963bd docs.
Fix round 1 (each finding in fix-1.txt): 7804c7c6a playout; 5cd89e544 tags, cost, HD fallback; 749f5e5ac takes out the eval
menu helper of 0ffabbac8; 1ff72de36 tags fade past four levels. ffxu-dev merged up to 59f10712a (API 56, 57, 59).

## Tests (tree of 1026dc064)
- `tools/unity.sh check`: exit 0, "FFXU compile ok" (run before a last correction to docs/modding.md only).
- `tools/unity.sh test EditMode "RemoteFigure|WalkModel|ModdingApi38|Modding|ModBytes|ModFieldRead|LuaEvalTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  exit 0, 747 total, 744 passed, 0 failed, 3 skipped. check-test-filter.py: ok.
- Seen in two earlier runs: `ModdingTests.TasksGoWithTheirModOverAHundredReloads` failed (GC flake already in BACKLOG.md); it
  passed alone and in later full-filter runs.

## Pictures (.scratch/mp-figures/live/, not in git)
final-rem.png, final-cla.png, final-hd.png (3 figures beside the leader with tags: Remastered, Classic, HD models);
st-sheet.png (16 frames of a run, feet on a slope); room2b.png (after a room change, older tag style); bat.png (battle).
`--shot` switches the UI off, so tagged pictures must be taken with tools/lua.sh.

Fix round 1 (.scratch/mp-figures/fix/): j-crowd-crop.png (eight figures: spread, in one spot, the fade); e-close-crop.png (four
close together); g-hd-sheet.png (HD models, final plate); d-ramp-sheet.png (foot of the ramp in room 19).

## Frame cost of 7 figures before fix round 1 (x-boss, NOT x-left; room 70, 1280x720; 3 alternating rounds of 20 s; box under load 12 to 39)
| Remastered, ms | 0 figures mean / p95 | 7 figures mean / p95 |
| --- | --- | --- |
| main-thread work, waits taken out | 3.43 / 6.18 | 6.29 / 9.77 |
| render thread | 0.69 / 1.07 | 0.88 / 1.58 |
| GPU | 1.35 / 2.01 (2 rounds) | 1.85 / 2.78 |

About +2.9 ms of main-thread work, 0.4 ms a figure. The figures' own code is 0.93 ms; most of the rest that could be named is Unity
drawing and skinning seven more characters (draws 701 -> 1282). Classic, one round: main 2.78 -> 4.66 mean, 5.62 -> 7.15 p95.
One 0-figure GPU mean was a broken timestamp and is left out.

The reviewer's split of +2.83 ms (one round): LateUpdate scripts +1.35 (figures 0.90, the rest other scripts with the proof
mod's Lua), FinishFrameRendering +0.48, UpdateAllRenderers +0.33, skinned meshes +0.18, Update +0.05, about 0.44 unnamed.

GC: about 2 KB a frame without figures, about 7 KB with 7 (6.7 to 8.3). It follows the pose calls: 2.4 KB at one pose a
second. It is the mod's Lua and its call tables; no allocation was found in the stage by reading.

## After fix round 1 (build of 5cd89e544, x-boss, room 70, Remastered, 3 alternating rounds of 20 s, load 7 to 11)
The control now does the same Lua work without figures, so these are not like for like with the table above.

| ms | no figures mean / p95 | 7 figures mean / p95 |
| --- | --- | --- |
| main-thread work, waits taken out | 2.60 / 4.45 | 4.39 / 6.81 |
| render thread, mean | 0.56 | 0.65 |
| GPU, mean | 1.29 | 1.68 (2 rounds; one broken timestamp) |
| GC, KB a frame | 3.53 | 4.85 |

About +1.8 ms of main-thread work. The figures' own code is 0.45 to 0.52 ms. The fade (1ff72de36) came after this and was not
measured.

## Not done or not verified
- No blink, no blob shadow, no cloth or hair chains on figures (documented).
- Tags under the Esc menu not seen live from this branch: for the owner checks list. The rule is unit-tested. They were seen
  to hide once, with a dev helper that has been taken out again.
- Hiding in battle: unit-tested; bat.png shows none, but its camera looks elsewhere. Hiding in cutscenes not seen live.
- A tag held at the screen's edge: unit-tested, not seen live. A live F7 switch: not seen.
- Tags pass over each other for a moment when figures jump at once, and do not avoid the other figures' heads.
- That the old body stays until an HD body can be posed is by reading.
- No picture on a long steep slope; seen live only in rooms 70, 19 and 20.
- Cost on x-left. Facing was not compared side by side with the leader's.
- Item 1 has no before/after player picture; its evidence is the bone-by-bone test WalkModelFigurePoseTests.
