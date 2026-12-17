# Model notes: how each lane model did

The lead writes one row per finished lane for any model on trial: what the lane asked for, the review verdict, the fixes
the review needed, and anything the model did well or badly. Evidence for picking runners.

## DeepSeek-Flash (trial 2026-12-17, paused the same day)

Agent type `deepseek-flash`; shares the MiniMax quota; at most 10 at once. Cannot read images: the lead looks at
pictures. The owner (12-17): give it hard lanes too, with Opus reviews. Paused 12-17 afternoon: it used more of the
shared MiniMax quota than expected; its running lanes (B496, B499, B400, B500, B501-B506) moved to glm-5.3-flash.

| Lane | Size | Verdict | Fixes in review | Notes |
|---|---|---|---|---|
| B498 subtitle-speaker-badge | small (settings default + migration) | lead review: land | 0 | brief followed exactly; red step shown (CS1061); 215/215; honest about a foreign-player TearDown inconclusive and the clean rerun |

## glm-5.3-flash (trial from 2026-12-17, the lanes moved from DeepSeek-Flash)

Agent type `glm53-flash`. Cannot read images: the lead looks at pictures. Started staggered so the glm API isn't hit
at once. Rows note when a lane began on DeepSeek-Flash.

| Lane | Size | Verdict | Fixes in review | Notes |
|---|---|---|---|---|
| B496 devboot-followups | small-medium (native + C#, 2 parts) | lead review: land with follow-ups | 0 | began on DeepSeek-Flash; red tests first for both parts (native + EditMode); live shadow 72919/72919; forgot `--mods` once and said so, kept both logs; clear report |
| B500 release-checks-2 | small-medium (shell, release.sh) | glm54-medium review: land with follow-ups | 1 | began on DeepSeek-Flash; added a check the brief asked for, verified live on x-boss; a verdict regex that took `PASSING` as PASS (latent, reviewer fixed); one comment miscounted x-left slots |
| B504 results-open-glass | medium (UI, BattleEndView) | lead review: land | 1 | began on DeepSeek-Flash; fail-first EditMode at two UI scales; live per-frame alpha clip both looks; missed that a close inside the fade-in jumped darker, fixed fail-first on request; thorough class audit of other panels |
| B502 aeon-ko-body | medium (C# battle, ragdolls) | Opus-high review: land with follow-ups | 1 revert | began on DeepSeek-Flash; good logging and self-test engineering, tests first; diagnosed without a log, never checked its fix ran (0 kept/rebound lines in 12 runs); Retain/rebind ping-ponged (Hold binds weapons only), pooled bones, Reach(false) not a pause; reviewer reverted the runtime change, self-test only landed |
| B505 slider-control | small-medium (C# UI, shared control) | Opus-medium review: land with follow-ups | 2 | began on DeepSeek-Flash; clean split row/slider, faithful port of the UI-scale release rule, 26 failing-first tests, honest live self-test (synthesized Ctrl labelled); missed that Confirm includes Space/C (typed chars applied the field) and two open value fields |

## DeepSeek-Flash, finished by muse-ember-1.1 (2026-12-17 evening)

The owner moved the three running DeepSeek-Flash lanes (B516-B518) to muse-ember-1.1 (xhigh) to finish them.

| Lane | Size | Verdict | Fixes in review | Notes |
|---|---|---|---|---|
| B517 soundtrack-toggle | medium (native game call + C# UI) | lead review: land with follow-ups | 1 | 777 DeepSeek + 413 muse-ember requests; exact native rule with tests first; honest live FAIL (Esc restore dropped mid-switch) and fix; both-direction live proof in field and battle with bank logs; the queue fix covered a second step, not a third (fixed fail-first when asked); no pictures (can't read images) |
| B516 magic-urn-helper | medium (Lua mod + game script research + native read) | lead review: land with follow-ups | 1 round (2 rule fixes) | DeepSeek first pass found the right scripts and the shared pick; first live harness took 2 tries; muse-ember fix round: long diagnostic loops on battle-worker storage addressing, each wrong guess caught by a failing test, ended descriptor-proven and corrected the lead's latch offset; live badge before/after a hit; never opened its own pictures |
