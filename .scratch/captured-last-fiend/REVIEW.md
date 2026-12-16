land with follow-ups (head 33fe6a476)

Review B478 captured-last-fiend (glm-5.4, high, review-and-fix), 2026-12-17.
Lane head fbd63583b, merged with ffxu-dev first (bba762150). One conflict, the capture-helper's
mod.toml; both sides kept: version 1.3.0, author FFXU, api 32. ffxu-dev had not changed UiOrder,
BattleEndView or the HUD code since the lane branched, so nothing of it moved under the merge.
It moved on during the review (B476 and B480 took owner checks 431 and 432), so it was merged a
second time (33fe6a476, the head; one conflict, the owner-check list, both sides kept). The second
merge changes none of the lane's files, so the live runs stand from 78e2cb4cf, the self-test fix;
compile and the EditMode tests were run again at the head.

## Findings

1. Cause and fix: right.
   - Before: `battle_end` cleared the HUD and took the word with it (at x4, 1.5-1.8 s in).
   - Now a live word plays to the end of its 2.11 s. It goes when its time is up, when the HUD is
     cleared, when the mod stops, when a battle begins and when the room changes.
   - Next battle inside the 2.5 s: `HudWords` is cleared on BattleStart, so no word of the old battle
     is drawn in the new one.
   - `BattleTail` (2.5 s after `battle_end`) ends on BattleStart and RoomEnter, and since this review
     on `UnloadAll` too (fix C). A per-mod `Reload(id)` keeps it, by design (follow-up e).
   - Kept places: 1.0 s of grace on the hitch-free clock.
   - Flee and escape: no capture, so no word.
   - Two edges stay open (follow-ups b and c). Neither is on a player's path.

2. Draw order: right after the lane, with one hole that is fixed.
   - `UiOrder.PlaceOverResults` puts the mod HUD layer right after `battle-results-backdrop`, under the
     safe area (Scan, name entry) and the front tier (Esc menu, toasts, bug report, save screens).
     `PlaceUnderGameUi` puts it back when the word has ended. A new `UiOrderTests` case pins it:
     `AWordLayerOverTheResultsStaysUnderTheGamesOwnScreensAndTheFrontTier`.
   - Hole (fix A): while the layer sat over the results every other thing a mod draws went with it:
     a `show = "field"` HUD, badge rows and detached floats were painted over the results' glass at
     x2 and faster, and dropped back under it when the word ended. Now only words are drawn there.
     Red then green: `OnlyTheWordIsDrawnOverTheResultsAndAModsFieldHudStaysUnderThem`.
   - The rule is now written where the others are: a third paragraph in `UiOrder`'s class summary,
     and `docs/modding.md`'s Checks paragraph names `UiOrderTests`.

3. `HitchFreeClock`: right. A struct, nothing allocated on its path (read, not measured again; the
   lane's 0 B stands). A step longer than 0.25 s counts as 0.25 s; a pause is held (`Hold`); the first
   call starts it. Live at x1 and x4 the word lived 2.10-2.11 s in all eight runs of this review.
   The hold was seen working in the last pass: the one-fiend x4 run pauses the game in battle for
   1.44 s before the kill, and the word's clock stood still for exactly that long (see fix D).

4. API: `docs/modding.md` says when the 2.5 s end (next battle, room change, every mod unloaded)
   and that only words are drawn over the results. No version note is needed: nothing new is
   exposed, the mod API number stays what ffxu-dev has, and `api = 32` in mod.toml still holds.
   No other bundled mod calls `ffxu.float_word`, so no other mod changes behaviour.

5. capture-helper 1.3.0: the last capture is worded once. Every run logs `CAPTURED words started 1,
   dropped 0, seen 1` for it (two words for two fiends in the two-fiend battles). The mid-battle path
   (B412, B452) is untouched: owner checks 399 and 407 read the same as before.

6. Tests: fail at c59607db8, pass at the head (counts below).

7. Owner check: 425 was taken by B441, and 431 (its first renumbering) by B476 while this review ran.
   The lane's check is now 433, after 432 (B480) and before `## Done`, text unchanged, `SHA` left for
   the lead (e7e17d150, then 33fe6a476). The lane's own REPORT.md still says 425.

## Fix D (78e2cb4cf): the self-test timed and described its stills on the wrong clock

Found in the second live pass, not by a test. `SeenWord.Start` is on the view's clock (real time
with pauses and long frames taken out), but the stills of the last word were taken and described
against real time. Where the game is paused in battle before the kill (the one-fiend x4 run:
1.44 s), the four stills `TAG-last-1..4` all came within 0.25 s of the word's start (meant for
0.15, 0.36, 0.80 and 1.70 s), and `TAG-last-end` said `alpha 0.00, rise 1.00` while the word was
drawn at alpha 0.42. The stills, their ages and `WordPlace` now use `view.AnimNow`. The two-fiend
x4 run has no such pause, so the lane's own pictures were right and hid it.
After: ages 0.16 / 0.36 / 0.80 / 1.71, and the end still reads `word age 1.74 s; alpha 0.49,
rise 0.52`. Self-test code has no EditMode test; it is checked live only.

## Commits after the lane head

- bba762150 merge ffxu-dev
- e7e17d150 owner check 425 -> 431
- 5582a57ff tests first (two new, both failing here)
- 3673afb06 fix A: only words are drawn over the results
- ed5983e7b fix B: the over-results flag is reset when the HUD layer is rebuilt or disposed
- 82b1f43ac fix C: `UnloadAll` ends the 2.5 s (mods off, or all reloaded, in the field took a word)
- 30d1b2488 docs: the UiOrder rule, `docs/modding.md`, `BattleTail`, stale comments
- b2ab3811d one doc line wrapped
- 78e2cb4cf fix D above
- 33fe6a476 second merge of ffxu-dev; owner check 431 -> 433

## Tests (EditMode, the review's filter)

- At c59607db8, the lane's failing-first base: 366 run, 358 passed, 8 failed (the lane saw 364;
  two tests from other lanes now match the `UiOrder` part of the filter).
- At 5582a57ff, the review's two tests before their fixes: 376 run, 374 passed, 2 failed, each at
  its intended assertion.
- At 30d1b2488: 376 run, 376 passed, 0 failed, 0 skipped.
- At 78e2cb4cf, the self-test fix: `tools/unity.sh check` says `FFXU compile ok`, 0 `error CS`;
  376 run, 376 passed, 0 failed, 0 skipped; `build linux64`: `Succeeded (0 errors)`.
- At 33fe6a476 (head, the second merge): `FFXU compile ok`, 0 `error CS`; 376 run, 376 passed,
  0 failed, 0 skipped. No build or live run: the merge changes none of the lane's files.

## Live runs (x-left, developer save 7, `--capture-kill-all`, self-test PASS and kill ok, exit 0)

Battle = seconds between the last death and the battle's end; live = how long the last word lived.
- 30d1b2488, first pass: one fiend x4 `3,0,1`: 1.975, live 2.10 | two fiends x4 `3,0,0`: 1.465,
  live 2.11 | x1: 7.053 and 5.768, live 2.09 and 2.11.
- 78e2cb4cf, last pass: x4 one fiend: 1.734, live 2.11, word at the end age 1.74 s alpha 0.49 |
  x4 two fiends: 1.442, live 2.10, at the end age 1.44 s alpha 0.97, 0.600 s later age 2.04 s
  alpha 0.02 | x1: 6.954 and 5.771, live 2.11 and 2.11.
- The last pass ran on a busy box: its x4 runs took 165 s each against about 30 s before, inside
  the 300 s limit.

## Stills for the lead (not read by me; `.scratch/xleft/capture-shots/`)

Of 78e2cb4cf, tags `fone4`, `ftwo4`, `fone1`, `ftwo1`:
- `ftwo4-last-end.png` should show the results' dark backdrop over the battlefield and
  `CAPTURED 2/10` still whole and readable where the last fiend stood.
- `ftwo4-last-end2.png`: 0.6 s later the results' panels are up and the word has risen away.
- `fone4-last-end.png`: the word half risen (alpha 0.49), still readable over the backdrop.
- `fone4-last-4.png` is a nearly black frame (mean RGB 4, 6, 6; the others are 23-51): the fade
  into the results at x4, 0.02 s before the battle's end. Worth a look for whether the word shows.
- `*-last-1..3.png`: the word beginning to show, settling, held.
- No other mod HUD should be over the results anywhere; only capture-helper was on, so that rule
  rests on the EditMode test, not on these pictures.
The lane's own stills (`one4-*`, `two4-*`, `one1-*`, `two1-*`) are in `.scratch/xleft/` unchanged.
The run folder on the box (`review-captured-last-fiend`) is removed; the logs are in
`.scratch/xleft/20261217-02*.log`.

## Follow-ups

a. The self-test's clip path (when a clip runs: `NearestFrame(clip.Times, wordStart + ...)`,
   `CaptureHelperSelfTest.cs` around 648-670) still sets real clip times against the view's clock:
   the same class as fix D, left because this lane's check does not run it.
b. A word first queued at `battle_end` for a fiend last drawn more than one hitch-free second ago
   is dropped. The 1.0 s kept-place grace stays as it is; only the long-hitch case is tested.
c. A load into the same map inside a word's 2.11 s does not clear it (developer paths only).
d. `_smoothHeads` stays stale after a battle until the next battle or room change (harmless).
e. A per-mod `Reload(id)` keeps the 2.5 s; only `UnloadAll` ends it.
f. Fix B has no test: it needs a live panel (the layer rebuilt or disposed while over the results).
g. The words-only rule (fix A) is covered by the EditMode test only; no live run had a second HUD
   mod on.
h. At x4 with one fiend the results come 1.73-1.98 s after the death: the word is already rising
   away (alpha 0.42-0.49) when they are up, and the screen is nearly black by its 1.71 s. With two
   fiends it is still held (alpha 0.97). At x1 it has long gone (2.11 s against 5.8-7.0 s), so the
   fix shows from x2 up. The owner's Garuda `25,0,6` in `kino01_a` was not run live.
i. The lane's REPORT.md still says owner check 425.
j. A few lines added under this review are 121-138 characters (cosmetic).
