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
| B506 arena-helper | large (Lua mod window + region rule from an all-rooms census, API 45-50) | muse-ember review: land with follow-ups, 3 fixes | 1 | majority-vote region rule from game data with a census that fails loudly, names bound by template structure (no game text in git), once-only migration with tests, event-driven Lua; keyed the region by the level-name stand-in (rare rooms hid), a stale-name push path and a migration newline edge; its filter missed two changed test classes, so batch 195 skipped it |
| B400 completionist (DeepSeek → glm-5.3-flash) | large (native readers + API 49 + Lua mod) | glm54-high review: land with follow-ups, 20 fixes | 20 | sound plumbing (gate, cache, refusal, zero-alloc poll), took every note over four rounds; counted what it assumed the game keeps: six groups wrong, three had a reader already in the tree, location tables hand-typed from memory, tests pinned its own tables (17 of 24 final tests fail on its ready code) |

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
| B501 map-fog-walls | medium-hard (C# map + fog shader) | Opus-high review: land with follow-ups, 7 fixes | 7 | began on DeepSeek-Flash; six rounds; real census at two pitches in both looks and honest limits; found the true root cause (vertex vs fragment NDC) in round 6 and fixed it at one shared formula; left per-draw census recording on in normal play, a raw Application.Quit, and committed six game-frame PNGs |

## DeepSeek-Flash, finished by muse-ember-1.1 (2026-12-17 evening)

The owner moved the three running DeepSeek-Flash lanes (B516-B518) to muse-ember-1.1 (xhigh) to finish them.

| Lane | Size | Verdict | Fixes in review | Notes |
|---|---|---|---|---|
| B517 soundtrack-toggle | medium (native game call + C# UI) | lead review: land with follow-ups | 1 | 777 DeepSeek + 413 muse-ember requests; exact native rule with tests first; honest live FAIL (Esc restore dropped mid-switch) and fix; both-direction live proof in field and battle with bank logs; the queue fix covered a second step, not a third (fixed fail-first when asked); no pictures (can't read images) |
| B516 magic-urn-helper | medium (Lua mod + game script research + native read) | lead review: land with follow-ups | 1 round (2 rule fixes) | DeepSeek first pass found the right scripts and the shared pick; first live harness took 2 tries; muse-ember fix round: long diagnostic loops on battle-worker storage addressing, each wrong guess caught by a failing test, ended descriptor-proven and corrected the lead's latch offset; live badge before/after a hit; never opened its own pictures |
| B518 save-editor-5 | medium-large (native save bytes + Lua mod window, API 47) | Opus-high review: land with follow-ups | 1 | native offsets, limits and refusals right, 12 native + 6 EditMode tests at ready, complete self-test/docs/stills, accurate report; missed the multi-frame redraw race in the Lua window (handlers read the live pick, not the drawn one), found by the review's red test |

## muse-wonder-1.0 / muse-wonder-full-1.0 (trial from 2026-12-17 late)

The owner (12-17 22:5x): up to 4 muse-wonder lanes; assess them. Running: B464, B515, B526, B527 (wonder), B463a
(wonder-full, method only; design goes to Opus). Early observation, before any lane finished: they often end a turn
mid-step on a line ending in ":" ("Fixing and restarting the build:", "Checking execution orders:") without the tool
call, and need a nudge to go on (B527 twice, B463a once, all 12-17 23:1x). B463a's METHOD.md was careful and complete.

| Lane | Size | Review | Rounds | Notes |
|---|---|---|---|---|
| B515 sphere-grid-stats (wonder) | medium (C# UI + grid model) | muse-ember review: land with follow-ups | 2 | pure model on the board's own kind table, lock counting shared with B508, honest "at most" label, pooled rows, tests first incl. a real layout test, merged ffxu-dev itself; reused AutoFillPlan.Stamp as the stats change gate without reading what it hashes (per-frame recompute), wheel zoomed the grid under the panel, English strings |
| B529 autofill-sweep-legs (ember) | medium (C# grid planner) | muse-ember review: land with follow-ups | 1 | red-first test, census helper and live self-test mode, kept B508's greedy and key rules, honest "not verified" list (keys=0); missed the double S.Lv charge on multi-segment legs, never tested the case its fallback was for (dead code in practice), quoted a 29.6 ms plan time with no baseline |
| B520 free-cam-nits (ember) | small (C# input/camera) | glm54-medium review: land with follow-ups | 1 | one red-first commit per item, take-back moved into GameHost with a source-scan guard that found two unnamed copies, full suite + 2 live self-tests; reasoned about the P press frame instead of testing it (wrong both ways), item 2 wiring had no test (its red was a compile error) |
| B522 urn-helper-2 (ember) | medium (native read + Lua mod) | glm54-medium review: land with follow-ups, 3 fixes | 1 | rule taken from the game's scripts with line refs, honest about what was not run; shipped a hit_mask its own logs showed set at battle start (fake written with the bug), unmeasured "allocates nothing" per-update poll |
| B521 watermark-nits (ember) | small (C# HUD) | glm54-medium review: land with follow-ups | 1 | compact correct items, caught the brief's filter gap; one commit for seven items, red at compile only, one test on an identity function that could not fail |
| B488 underwater-ragdoll-cost (glm54) | medium (C# ragdoll cost) | muse-ember review: land with follow-ups | 1 | measured end to end, named the root cause rather than tuning a constant; handed over an uncompiled merge head, follow-ups left without a home |
| B531 flora-near-shrink (ember) | medium (9 shaders + tests) | muse-ember review: land with follow-ups, no fixes | 1 | fixed the class across all layers incl. crystals' own share logic, dither in all 3 passes, mirrored-math tests + source-scan guard, honest cost note; answered the lake questions with pictures |
| B526 small-ui-fixes-6 (wonder → ember) | small-medium (4 UI items) | Opus review: land with follow-ups, 3 fixes | 2 | wonder found the right places and wrote most code, but never checked the results fix against its own still (name still elided) and built the cactuar sheet on the main thread; ember did a clean handoff with measured stills but passed a still showing "Sleeping Pow…" and re-ran a failing bika run six times without reading the cause |
| B527 sin-water-load-flash (wonder) | medium (C# texture load + reveal gate) | muse-ember-high review: land with follow-ups, 1 fix | 1 | proved the animated FXDR sequence lands an update late, before/after numbers, candid about the hold that never logged; missed the stacking 12 ms budget, the Update/LateUpdate gate lag and unbounded growth (the gate was inert, the fix rode on prefetch) |
| B528 battle-free-cam (ember) | small-medium (C# battle input + bar UI) | glm54-medium review: land with follow-ups, 5 fixes | 2 | clear REPORT, root-caused the lead's picture notes (measured the ctb-name bound), small and cost-aware; a focusable button in a no-focus bar, a test asserting the property it set rather than the behaviour |
| B533 fiend-plate-entry (ember) | medium (C# follow host) | muse-ember-high review: land with follow-ups, no fixes | 1 | found the two-part cause (spawn-pose envelope poisoning), numeric trace before the fix, red-first tests, fixed the class in the host, live on three battles; one misplaced test comment, tolerances easy to misread |
| B510 voice-line-missing (glm54) | medium-hard (native voice seams + census) | muse-ember review: land with follow-ups, no fixes | 0 | found the mechanism with numbers, built the census tooling, caught its own two dead-hook designs from live logs; spent long replaying the opening, two player builds on entries that never run, REPORT understated devsave 52 |
| B519 ko-body-stays (Opus high) | medium (C# ragdoll hold + StateView gate) | muse-ember review: land with follow-ups, 1 fix | 1 | numeric hold proof and live one-/two-KO legs; Change detection is an inference, left the shared-floor bug class as a test-stage artefact |
| B535 capture-region-rooms (ember) | medium (C# region lookup + window layout) | muse-ember review: land with follow-ups, 4 fixes | 2 | full 96-field census, deduped onto B506's tracker, fail-first tests; claimed "unfolded, zero clicks" from the item list without checking the drawn window (lead's still caught it) |
| B536 exchange-stolen-autosale (ember) | medium (C# results cards + auto-skip gate) | muse-ember review: land with follow-ups, 6 fixes | 2 | right root cause and a one-rule design reusing the screen's mark lookup; never ran Do 2 live, missed partial-record bounds and the 0x20 list state, a tautological test assert hid a bug |
| B512 battle-entry-effect (glm54) | medium-hard (native capture + screen pass + shader) | muse-ember-high review: land with follow-ups, 2 fixes | 1 | faithful decode from the game's make/draw incl. the offset asymmetry; red-first test for the white-stage fix; honest follow-ups; left decoded floats unchecked and an unguarded per-update trace print |
| B530 lua-eval (ember) | medium (dev channel + native read/write + Lua sandbox) | glm54-high review: land with follow-ups, 4 fixes | 1 | brief followed to the letter (gating, compiled out of release, sandbox reuse), good docs and transcript; a wait held the game's frame, short reads answered zeros, tests pinned too little to show either |
| B525 walk-model-keep (ember) | medium (C# scene gate + minigame reason + self-test mode) | muse-ember-high review: land with follow-ups, harness/doc fixes only | 1 | rule settled from measured talk/chest motion states, not taste; honest about what went unexercised (no map-204 save, 0 leader frames); kami03 walk harness fragile around random encounters |
| B464 autobattle-editor (wonder) | hard (Lua mod + host window API + chart) | glm54-high review: land with follow-ups, 4 rounds, ~20 fixes | 4 | ambitious, working editor and chart; broad host changes went too wide (opaque classes, Esc layer, cascade), list never clipped and HUD over the editor in its own 63-rule still; the reviewer carried most of the finish |
| B524 auto-run-until (ember) | medium-hard (host loop API + walk-mesh planner + Lua window) | muse-ember-high review: land with follow-ups, 4 fixes | 2 | solid single-owner API and honest REPORT; missed the scripted-scene class (window said Running through dialogue), grace timestamp leaked across runs, planner untestable inside the driver |
| B463a airship-world-map (wonder-full) | hard (native list lock-step + 3D board + input ownership) | muse-ember review: land with follow-ups, 4 fixes | 1 | strong method discipline (per-step planted faults, per-step gates, slips self-reported); lock-step held under a hostile read; missed Esc during a drive, a native read while shut, and judged search places by a 5/6 count instead of per place |
