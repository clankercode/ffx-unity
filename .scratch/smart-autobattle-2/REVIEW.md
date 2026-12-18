land with follow-ups
reviewed head 6ca8aad61

# B523 smart-autobattle-2: review

Reviewer: glm-5.4, independent review and fix. The lane's ready head was 22ae33440 (report 39ba978fb).
`ffxu-dev` was merged first (306b6e1a8), as the prompt asked. It had moved and B524 auto-run-until had landed,
so this branch now carries B524's mod code too (`lib/autorun.lua`, `mod.toml` `api = 51`). Six fix commits on
top of the merge: 5bf00a6ed, 562010e78, ad5e45379, 613d2fec1, 82bacf47b, 6ca8aad61.

## Verdict

Land. The feature works and its tests are real, but the review found six defects the lane had not: two in the
window layout (the lead's pictures), one budget hole of the class the lane claimed to have closed, one wasted
turn in auto-revive, default-profile rules that repeat every turn, and two harness weaknesses. All are fixed
with a red test first where the fix is code. The follow-ups are real but none blocks landing.

## Findings and fixes

### 1. The lead's pictures

**(1) Long quick-rule labels were cut mid-word at the panel's right edge.** A list's rows are buttons, and UI
Toolkit keeps a button's words on one line, so a row wider than its list was clipped ("(malboro_sv" for
"(malboro_swap)"); a button's own long label was clipped the same way at the button's edges.
Fix 5bf00a6ed: rows and button labels wrap at their spaces and are as tall as their lines. In the class: every
list and button of every mod window (`ModWindows.cs`). Test `ReviewB523ALongListRowWrapsInsideTheListAndIsNeverCut`
failed on the old code (the label 362 px wide on one line in a 253 px box).

**(2) After a drag the panel's last row slid under the party HUD panel** (B464 follow-up h). A window with
`avoid_hud` was moved clear of the HUD's panels only while it sat on its anchor; once the player dragged it,
nothing moved it again. The same panel was also taller than the room above the party panel at 720 px: pushed up
to clear it, it came back down at the screen's top edge.
Fix 562010e78:
- `AvoidAnchored` moves a dragged window too, from the corner the player chose (other mod windows do not move
  one the player placed). While the pointer holds it, it follows the pointer exactly; where it is dropped, it is
  moved clear.
- A window is never taller than the room a bottom HUD panel leaves above it (`View.RoomCap`): its body and its
  lists scroll in that room, and the cap comes off when the panel goes or the window fits.
- `FitRoomItems`' release wrote `StyleKeyword.Undefined`, which lays a list out at 0 px, so it stood at its
  80 px minimum again. It writes `StyleKeyword.Null` now.
Tests `ReviewB523B`, `C` and `E` fail on the old code; `D` guards that a dragged window is not moved off
another mod window. New still after a drag: see "New stills".

### 2. Budget stop (the lead's point 1)

**The lane's split had a hole.** `release_turn` split a turn's rule walk from its submit tail only once a slice
had been cut (`self.cut`), so a turn decided in the walk's first slice ran the whole of `release_turn` in one
resume. Measured on the default profile with 8 enemies and a 41-command catalog (Tidus, four turns, steps of
each resume from the turn's event to the submitted command):

| code | turn 1-3 | turn 4 (auto-revive decides in the first slice) |
|---|---|---|
| lane head | 150, then one resume of 7,441-7,459 | 150, then **one resume of 21,224** |
| now | 150; 14,497 / 13,523 / 13,523 (setup and slice 1); slices 459-4,875; tail 6,236-6,790; panel 703 | 150, 14,285, 6,549, 696 |

(150 is the event handler, which only starts the task; the first task resume holds the turn's setup and slice 1.)
21,224 is past the 20,000-step free floor, under which `ModBudget` never stops a call for time. The lane split only
after a cut, on the ground that the rule walk is what grows with a profile. Measured, the slices are small (459 to
4,875 steps at that battle size) and the resume that passed the floor was the unsplit first one. The lane's own
budget test passes on the lane's old Lua (see "Checks"), so it did not guard this.

Fix 82bacf47b: the walk/tail split is unconditional in a task, and the panel is its own resume. Same turns: worst
resume **14,497 of 20,000**, worst whole turn **13.1 ms** (19.2 ms before this fix). Test
`SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor` samples every resume of the four turns and
failed on the old code.

**Can a profile still hit the budget?** Not through its rule count: a slice is three rules and costs hundreds to
a few thousand steps. What remains is the first resume, 13.5-14.5k steps (72% of the floor) at this battle size:
the host's state tables for the turn (`ffxu.autobattle.state()` and the battler and enemy reads, charged by size).
I did not pin it to one call (follow-up 4). A profile's `custom:` terms cost one host call each, three per
slice at most.

**Allocation:** nothing per update. The mod allocates per turn (`collect_enemies`, `enemy_names`, `command_maps`,
the status map, at most `MAX_SKIPPED` skip strings); the panel draws only when something changed. This is from
reading the code, not from the allocation counter.

**Latency, not changed:** `ffxu.task` is resumed once per frame (`ModHost.ResumeTasks`), so each slice costs a
frame: the default profile takes 3-6 frames per turn; a 119-rule profile about 42 resumes (computed, three rules
per slice), 0.7 s at 60 fps.
Follow-up 3.

### 3. Auto-revive (the lead's point 2)

`lib/std.lua`, `Std.auto_revive`, is a routine like the game's own: it runs once per turn and returns nil when
there is nothing to do, so the profile goes on. It cannot loop.

- **Phoenix Down first, Life at 1 MP:** the routine takes a usable Phoenix Down first; Life only when there is
  none. See the owner question below.
- **No item and no MP:** nil; the profile goes on (no revive that turn, no repeated attempt).
- **Several KO'd at once:** party order, one revive per turn.
- **Zombie:** the game ignores a revive on a Zombie, and the routine did not know: it spent Phoenix Downs on a
  KO'd Zombie turn after turn, and Life after the Downs ran out. Fix ad5e45379: `collect_ko` passes a KO'd
  Zombie by. Test `SmartAutobattle2ReviewRevivePassesAKoZombieBy` failed on the old code. A Holy Water routine
  is the owner's call (follow-up 2).
- **An aeon on the field:** the benched members are not reported as KO'd, so nothing is attempted. Correct, but
  not covered by a test (follow-up 2).
- **A boss that forbids items:** the Phoenix Down is unusable, so Life is used when the actor has the MP for it,
  otherwise nothing.

### 4. Default-profile Malboro, Demonolith and Qactuar rules (the lead's point 3)

**They read the game's own names, not its ids.** `enemy:malboro` matches the localized display name by
substring, so it also matches "Great Malboro", and in any other language it matches nothing. `monster_id` is on
both enemy lists (`ffxu.state.enemies`, the autobattle state) and the engine ignores it. "Out of the way
elsewhere" holds only by name: no such fiend, no rule.

**They did not stay out of the way in their own fights.** None had a stop condition, so each fired every turn in
which the actor had the command: Provoke and Silence Buster on a fiend that already carried the status, the
Provoke swap every turn the actor lacked it, Hastega every turn with three Qactuars about.

Fix 613d2fec1: status terms for rules (`enemy_status`, `enemy_not_status`, `ally_status`, `ally_not_status`; a
named form counts only the enemies `enemy:<name>` counts; `enemy_not_status` is true while at least N such
enemies lack the status). The four rules use them, so they stop once the job is done, and the target pick
prefers the fiend without the status. The editor's When list offers the terms. `docs/modding.md` has a
"Status conditions" bullet. Tests `SmartAutobattle2ReviewRulesTests` (4): all four failed on the lane's rules;
two failed again on my first reading of the term (it stopped as soon as one of two Malboros was provoked) and
pass on the committed one.

### 5. Smaller findings, fixed in the same commits

- The editor's When list offered three names no rule term supports (`enemy_poisoned`, `enemy_zombie`,
  `enemy_sealable`) and its Target list two the picker cannot pick (`highest_hp`, `ally_first`). Removed
  (613d2fec1).
- Three comments were wrong: `DECIDE_A_SLICE` (613d2fec1), the walk/tail one in `main.lua` ("re-runs
  `release_turn` from the top", 82bacf47b), and the self-test's settle gate (6ca8aad61).

### 6. Harness: settle gate and Step-before-held-turn (the lead's point 4)

**They hide no product bug.** The settle gate accepts a live battle after 45 game updates when the window flag
still reads 0. That mirrors `BattleWinShortcut`, and the window flag is the one the native controller needs too
(`turn_ready` requires `g_BtlWindowOpen`, 0x023c_c08c, which `Menus.BattleWindow` reads). In the run that passed
the native `turn_ready` did report a ready turn later, so the flag opens after the battle's opening, later than
the settle wait can rely on. The lane's comment said the flag "never read non-zero on x-left in five runs",
which is more than its own diag shows. Reworded (6ca8aad61).

**The Step retry had a gap.** The first Step press goes out as soon as the native turn is ready, which can be
before the mod has held it (it decides over several frames now). The lane's retry only stepped a new turn
sequence, so an early press on a turn that then stayed the same was never repeated and the self-test waited out
its 12 s. Latent: the lane's run passed because the press came late enough. Fix 6ca8aad61: retry on the same
turn too, 2 s apart, at both Step sites; the turn-ready diag now carries the snapshot's window flag.
B464 follow-up 18 (devsave 7 waits out the timeout on a game over) is unchanged, follow-up 6.

### 7. Do the new tests fail on the old code? (the lead's point 5)

- **Review tests:** all six of the first review tests (zombie, four rules, budget) failed on the unfixed mod
  (`review/test-red6.log`, `review/lua-red3.log`); `ReviewB523A`, `B`, `C`, `E` failed on the old window code.
- **The lane's tests on the lane's old Lua** (`6294420ed`'s mod sources, filter `B523`, `review/test-old5.log`
  and `.xml`): 12 run, **6 failed, 6 passed**. The six that failed all drive the mod's behaviour: the Auto-revive
  switch, Phoenix Down first, the Malboro swap, Demonolith Silence, the profile verbs, the Qactuar rule. The six
  that passed are the five window tests (C# side, left in place by that run) and the lane's own budget test
  `B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`, which does not tell old from new.

## Checks

- Wide EditMode filter on 562010e78 (before the Lua fixes): 533 run, 532 passed, 0 failed, 1 skipped (needs real
  data). `review/test-wide1.log`.
- Narrow `SmartAutobattle2` after the status-term fix: 6 run, 6 passed. `review/test-narrow2.log`.
- Wide EditMode filter on the final head: 539 run, 538 passed, 0 failed, 1 skipped (needs real data).
  `review/test-wide2.log`.
- `AutoRunUntil` (B524's tests, same mod) on the final head: 22 run, 22 passed. `review/test-aru.log`.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok. Filter in `filter.txt`.
- `tools/unity.sh check`: `FFXU compile ok`, exit 0. `review/check.log`.
- `tools/unity.sh build linux64`: Succeeded (0 errors). `review/build.log`.
- x-left, `--selftest-smart-autobattle=defaults`, devsave 110, player 6ca8aad61, headless, 1920x1080: PASS, exit
  0, log-scan clean, `actions=6 drag=(1274,8)->(1094,10) logLines=6` (`review/live-defaults.log`). One of the six
  actions is an auto-revive Phoenix Down. The `f4off` self-test passed too: `autoActions=1 manualMenu=True
  targetOpened=True manualActed=True` (`review/live-f4off.log`). The new turn-ready diag of the defaults run reads
  `ready=True seq=1 actor=6 window=64`, and the settle diag of the other run `window=0` through the wait: the
  flag opens after the opening, as the reworded comment says.
- Not verified: how anything looks (the stills are described below, not seen); auto-revive with an aeon on the
  field; the named-fiend rules in a language other than English; the devsave 7 stall (B464 follow-up 18).
- `git diff --name-only ffxu-dev...HEAD`: no picture, frame, clip or dump.
- Every commit: re-saved Settings, ProjectSettings and Packages restored, `tools/check-privacy.py` clean.

## New tests

| file | tests | red on |
|---|---|---|
| `ModdingB523ReviewTests.cs` (the lane's file, five tests added) | `ReviewB523A`-`E` | A, B, C, E: old window code |
| `SmartAutobattle2ReviewTests.cs` | `RevivePassesAKoZombieBy` | old `std.lua` |
| `SmartAutobattle2ReviewRulesTests.cs` | 4 named-fiend rules | the lane's rules |
| `SmartAutobattle2ReviewBudgetTests.cs` | `DefaultProfileNoResumePassesTheFreeStepFloor` | old `main.lua` (21,224) |

## Implementer quality (muse-ember)

Good: a clean structure (compiled `when` terms with a cache, `split_when` that keeps `+N` counts, routines in
`std.lua`), a real test file written red first, useful diag lines in the self-test when the live run stalled,
and honest notes for the lead (the `swap_has` limits, the B524 API line).

Weak, in order of cost:
1. A budget claim without a measurement. The split was conditional on a cut, as if the rule walk were the part
   that grows; the slices are small, and the one resume that did pass the floor was left unsplit. Its budget test passes
   on its own old code, which would have shown that.
2. Default rules without a stop condition, in a mod whose promise is "smarter".
3. The revive routine against a status the game itself special-cases (Zombie).
4. Its own panel broke the window class twice: rows that cannot wrap, and `avoid_hud` that stops at the first
   drag (the B464 follow-up it was asked to keep).
5. An editor list that offers terms the engine does not have, and three comments that say what the code does not.

## Follow-ups

1. Named-fiend rules by `monster_id` (on both enemy lists; the ids for the three fiends need the game's monster
   table) or by a language-proof name. Today: a substring match on the localized display name.
2. Auto-revive: a Holy Water routine for a KO'd Zombie (owner's call); a test for an aeon on the field.
3. Decide latency: one resume per frame makes a turn 3-6 frames (default profile) to about 42 (119 rules).
   Time-based slices, or more than one per frame.
4. The first resume of a decision is 13.5-14.5k steps of the 20,000 floor at 8 enemies and 41 commands: the
   host's state reads for the turn. Not pinned to one call; a split or a lower charge would give the floor back.
5. `swap_has` does not guess abilities the host has not seen (the lane's note in `std.lua`).
6. B464 follow-up 18 (devsave 7 game over waits out the self-test timeout); follow-up h at the owner's own
   resolution and aspect.
7. B524 reconciliation, now real: `mod.toml` is `api = 51` on this branch because B524 landed and the lane
   merged `ffxu-dev`. B523's own changes need only 48 and touch none of B524's lines (`lib/autorun.lua`). Both
   were tested together here (22/22).

**Owner question:** "Phoenix Down first, Life only at 1 MP". The routine uses Phoenix Down whenever it has a
usable one and Life only when it has none (when Life's MP cost is met). If "only at 1 MP" meant something else
(Life only when it is the cheaper option), say so and it is a one-line change.

## Owner check

To try in a build:
- Smarter Autobattle panel in battle: the long rule labels wrap inside their list, and so do long button labels
  in every mod window.
- Drag the panel onto the party panel: where it is dropped it is moved clear, in both looks. At 720 px it scrolls
  in the room above the party panel instead of coming back down over it.
- A Malboro, Demonolith or Qactuar fight with the default profile: Provoke, Silence Buster and Hastega are used
  until the fiend has the status and not again; the Provoke swap does not repeat each turn.
- Auto-revive on: a KO'd Zombie is left alone; other KO'd members get a Phoenix Down.
- On devsave 110's `--battle=88,0,1` three members were KO'd in the first six turns (the JSONL log shows the
  revives in turns 4-6). The party may be too weak for that fight, or the rules spend turns on it; worth a look.

## New stills

I cannot look at pictures; each line says what the still should show.

All three are from the `defaults` run above (player 6ca8aad61, 1920x1080), in
`.scratch/smart-autobattle-2/review/stills/defaults/`, never committed:

- `defaults_rem.png`: Remastered. The Smarter Autobattle panel on its anchor at the top right (x=1274, y=8) over
  the paused battle, the Auto-revive checkbox ticked, the quick-rules list with whole labels: each row ends at a
  word edge or wraps onto a second line inside the list, none is cut at the right edge. The party panel at the
  bottom right is fully visible: the panel's last row ends above it.
- `defaults_drag_cla.png`: Classic, after the self-test dragged the panel 180 px left and 2 px down (to x=1094,
  y=10). The same panel, whole, at the top and clear of the party panel: no row of it under the HUD.
- `defaults_drag_rem.png`: Remastered, the same moment as the Classic still.

What to look for: a label cut mid-word at the panel's right edge (the lead's first picture), and any row of the
panel under the party panel (the second). In this drag the panel started above the party panel and was moved
left, so the "moved clear after a drop onto the party panel" path is covered by the tests (`ReviewB523B`, `C`),
not by these stills.

## Evidence

`.scratch/smart-autobattle-2/review/`: `test-*.log`, `test-old5.xml`, `runA.log`, `runB.log`,
`lua-red*.log`, `build_l2l3.py`, `check.log`, `build.log`, `live*.log`. Never committed as game files.
