# Review lane airship-helper-default (glm-5.4, validating review)

You own the independent review of lane `airship-helper-default` in `/data/projects/ffx-unity-wt/airship-helper-default`
(branch `lane/airship-helper-default`). The lane's head is the branch's HEAD. The implementer's commit is `bd7c642e1`;
`8a189e355` merges `ffxu-dev` (one conflict, in `OWNER-CHECKS.md`, resolved by numbering this lane's owner check
338). The lane's own diff is `git diff ffxu-dev...HEAD`: 6 files, about 145 lines. Its report is
`.scratch/airship-helper-default/REPORT.md`.

## The request (the owner, 2026-12-15)

"AirshipHelper plugin should be enabled by default, and the 'show passwords' setting should be false by default (so
we have like a 'no spoilers' kinda mode by default, but keep the button that makes it easy to enable PW and spoilers
and easy unlocks, etc)."

## What the lane says it did

- `StreamingAssets/mods/airship-helper/mod.toml`: `enabled = true` (was `false`). `show_passwords` was already `false`
  by default and is unchanged; `main.lua` is untouched.
- `ModdingApi17Tests.cs`: the manifest assertion now expects on; three new tests.
- `AirshipHelperSelfTest.cs`: no longer rewrites the manifest. `ModsUiSelfTest.cs`: flips the card both ways.
- `docs/modding.md` (two places), `docs/lanes/OWNER-CHECKS.md` item 338.

## Check

1. **The default.** Is the bundled `airship-helper` mod on for a player with no saved choice, and off for one who
   switched it off? Read `ModHost.Load` (`_choice(id) ?? m.Manifest.Enabled`) and `ModRuntime.Toggle` (it stores the
   choice only where it differs from the manifest default). Do stale `EnabledMods` entries saved under the old default
   still mean on? Does anything else keep a bundled cheat-capable mod off or change behaviour when one runs (search
   `Manifest.Enabled`, `Manifest.Cheats`, `AllowCheatMods`, `BundledFolder`)? Do automated runs stay unaffected
   (`UserSettings.Automated`)?
2. **Passwords.** Hidden by default on every road: `mod.toml` `[settings]`, the `default` in `ffxu.ui.settings`, the
   start-up value in `main.lua`, the rows, the hint, the password screen (`format_pw_row`), the Settings row. Is any
   control that reveals them, or unlocks a destination, gone or broken? Are unlocks still gated by Allow cheat mods?
3. **What assumed the old default.** `AirshipHelperSelfTest.Prepare`; `ModsUiSelfTest` (is the starting state really
   restored, and do its in-place checks still mean what they did, in both starting states, on and off?); other
   self-tests that load the real bundled folder; tests that load `StreamingAssets/mods` (`BattleInfoTests` passes
   "no saved choice" for every other mod).
4. **The tests.** Do the three new tests test behaviour rather than text, with expectations derived by hand? Would
   each fail on a realistic regression: the manifest back to `enabled = false`; a password default flipped anywhere;
   a saved choice no longer winning? Anything vacuous, duplicated or mis-indexed (`ModHost.Click` takes a 1-based
   row)? Does a test leave shared state (`_state`, `_services`) behind?
5. **Docs.** Are `docs/modding.md` and owner check 338 true, and is the numbering right (337 is the mirrored-models
   item)? Run `python3 -I tools/check-privacy.py`.
6. **Scope and neatness.** Nothing beyond the request; consistent with the surrounding code and `docs/lanes/RULES.md`;
   the comments in `mod.toml` are true.

The implementer found and left alone, on purpose: Search coordinates and destination names still show with the
passwords hidden; the Airship Helper card has no description line. Say whether either should block landing.

## What you may do

- Read anything in the worktree and in its `docs/`. Run `git` commands that change nothing.
- You may run `tools/unity.sh test EditMode 'ModdingTests.Api17'` once, in the background, if you doubt
  `.scratch/airship-helper-default/results/` (four results XML) or `checks.txt`; wait for its exact PID. Nothing else
  that takes a build slot. No player runs. No pictures: glm-5.4 must not read images. The implementer looked at them
  (the NavMap window with rows `Pw #1` to `Pw #3`, **Show passwords** and both Unlock buttons; the Mods page with
  `4 of 9 running`).
- Do not edit, stage or commit anything. Do not run `tools/wt.sh land` or `rm`. Do not push. Never touch the main
  tree `/data/projects/ffx-unity`. No subagents.

## Finish

Write `.scratch/airship-helper-default/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or
`not ready`), line 2 `reviewed head <sha>`, then findings (each with file and line, and whether it blocks landing),
the checks you ran, and follow-ups. Return the same verdict as your last line: PASS or FAIL.
