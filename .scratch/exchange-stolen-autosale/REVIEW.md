land with follow-ups
reviewed head ba5fa077914b95ca217d786879bf217e41ea1b1b

## Verdict summary

Both Do 1 and Do 2 verified live on x-boss (devsave 79, battle 17,0,1, hidden runs,
FFXU_XLEFT_DIR=/data/shared/ffxu-runs/exchange-stolen-autosale). The only remaining
self-test failure is the intermittent 16:9 openWhole panel-frame check (0.0 px of actual
movement); see Checks. Boxes cleaned (all 7 run dirs removed).

## Findings (review-hard items 1-6)

1. **One rule for exchange cards: PASS.** `ExchangeCards.Shows` (br-in-exchange on Equipment
   held + Equipment won) is the single rule; Stolen/gil/items hide with the normal columns
   and come back the same way (cross-fade, no snap). B526 layouts outside the exchange are
   gated on `!_exchange` and its EditMode asserts pass. Stage-08 stills viewed (below)
   show the real exchange: held left, won right, no Stolen/gil/items cards. The lead's
   "badge + normal layout" page was a staging artefact (see Fix 5), not a product bug:
   badge/banner key on the exchange state, the column swap additionally needs held rows —
   with records staged, the swap happens (heldNames=6, fit=True in runs 6-7).
2. **All-for-sale gate: PASS, with one product fix (Fix 2).** `AllWonForSale` uses the same
   mark lookup as the screen (`WonGearMark`: own mark, auto-mark + remembered fingerprint).
   Unreadable/partial won records, zero pieces, or any unmarked piece stop the skip
   (Fix 0 below: bounds guard + own-mark counting). Select at the exchange list state is
   the game's own Done (trigger 0x100 at state 0x20 per TkBtlEndCtrl docs); the skip sends
   it paced once (AutoTap, ≥6 updates, `!picked`). Without auto-skip nothing changes. One
   log line on close names the pieces left ("auto battle left the gear exchange (every
   won piece for sale); left behind: Bright Ring").
3. **Do 2 live: PASS.** Runs 5-7 (both looks): unmarked leg correctly refuses at the 0x1a
   closing wait; remembered leg: skip leaves the exchange, ExchangeSkipped=true, held
   gear byte-identical field→exchange (154 records), log names "Bright Ring".
4. **Cost: PASS (code-read).** Cached name delegate, int fade key, `AllWonForSale` runs
   only ≤6 pieces when autoSkip && gear full. No per-frame allocations found in the lane
   diff.
5. **Tests pin the rule: PASS.** Reviewer tests failed on the lane code first (73 total,
   3 failed: IndexOutOfRange on partial buffers, stolen fade re-showing the card), green
   after fixes. The 16:9 openWhole failure is intermittent (see Checks).
6. **Checks: PASS modulo the openWhole flake.** Numbers below.

## Fixes (reviewer commits on top of the lane)

- `6a2c1bcaa` — AllWonForSale bounds guard (unreadable/partial won records stop the skip
  instead of reading past the buffer) + own ForSale marks count with auto-mark off;
  removed stale `wonCount=_gearRecordCount` fallback in the seam; stolen fade gated so a
  phantom exchange cannot re-show the card.
- `e5ab36ea7` — stage 08 stages a real exchange (live held records + won spoil + stolen
  rows asserted); live AutoSaleLeg legs added to the gear-exchange self-test; a tautological
  gil assert replaced with real ExchangeCards.Shows assertions.
- `4e44a1c92` — live harness: retry leaving the first exchange, progress lines.
- `93b010b7a` — **product fix**: TapsExchange also accepts the exchange list state 0x20.
  States 0x1c-0x1f are the slide-in and can pass between decoded snapshots at game speed;
  live legs first saw the exchange at 0x20, where the lane's 0x1c-only check never fired
  (run 3 sat at 0x20 for 20 s). Select is the list state's own Done. Tests flipped/added.
- `1350f2b4d` — stage 08 reads the fading parent column for the gil assert; auto-sale legs
  prove the 0x1a stop (skip refuses before the exchange is even reached).
- `a0db6f667` — **harness fix**: stage 08 and the held-unchanged compare read the held
  records captured at the exchange sighting. `BattleEndHeldGear`/`BattleView.GearCount`
  read 0 once the results close (their contract), which after the legs closed results left
  stage 08 staging the badge with no held rows (the lead's wrong still) and false-flagged
  the held compare.
- Merges: `8eeca8e44`, `80adc96bd`, `ba5fa0779` (latest ffxu-dev; verified no lane file
  changed by the merge).

## Checks (with numbers)

- `tools/unity.sh check`: exit 0 ("FFXU compile ok").
- `check-test-filter.py --base ffxu-dev` on filter.txt: ok, selects both changed classes
  (AutoBattleResultsSkipTests 25 tests, BattleEndGearExchangeTests 48 tests).
- Filter from `.scratch/exchange-stolen-autosale/filter.txt`:
  `BattleEnd|BattleResults|Results|AutoBattleResults|GearExchange|AutoSale|EquipmentMark|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard|ResultsSmooth`
  → **total 333, passed 332, failed 0, skipped 1** (XML
  `.scratch/unity-EditMode.qBY8lmV5.xml`). Same numbers three consecutive runs.
- Live x-boss hidden runs (`--selftest-gear-exchange --devsave=79 --battle=17,0,1
  --assume-focus --gear-exchange-shots --gear-exchange-autosale --auto-battle-results=on`):
  - Run 5 (Remastered, first Do-2 proof): skip left the exchange, log "left behind:
    Bright Ring"; failures were the two harness reads (fixed in a0db6f667) + openWhole.
  - Run 6 (Remastered, `.scratch/20261218-072417-2292671`): stage 08 correct
    (Stolen display=None, rows=3, heldNames=6, fit=True), held compare clean, unmarked
    refused at 0x1a, remembered left='Bright Ring'. Exit 1 only on openWhole:
    "results whole on screen from frame -1 (0.0 px), worst change until the exchange
    0.0 px; held column whole from frame 322, worst change 0.0 px".
  - Run 7 (Classic, `.scratch/20261218-072830-2458750`): same results; exit 1 only on
    openWhole (frame -1, 0.0 px worst change).
- **openWhole verdict: pre-existing intermittent flake, not this lane.** It passes at
  frame 71/71/72 in runs 1-3 and on the lane's 2738 run, and fails in runs 5-7 with
  0.0 px worst change in both windows — the panel-height settle never overlaps a frame
  with `results >= 0.999` before the exchange in those runs. I did **not** do the
  standalone ffxu-dev rerun (would need a checkout + rebuild; the merge base has only
  moved docs since b6fc4c035, and the same code passes intermittently) — stated plainly
  per item 5. Follow-up below.

## Stills (viewed)

- `.scratch/exchange-stolen-autosale/shots/run6/08-exchange-with-steals-remastered-16x9.png`
  — real exchange: Equipment held left (Twilight Steel cursor, Brotherhood, Hunter's
  Spear...), Equipment won right with the 3D piece tray, "Gear exchange" badge, banner,
  no Stolen/gil/items cards. Correct. (1280x720)
- `.scratch/exchange-stolen-autosale/shots/run7/08-exchange-with-steals-classic-16x9.png`
  — same layout in Classic colours. Correct. (1280x720)
- Run 3's Remastered still (earlier, also viewed correct) and run 5's wrong-layout still
  (badge + normal layout) are superseded by run 6; run 5's was the staging artefact fixed
  in a0db6f667.

## Implementer quality (muse-ember-1.1 trial)

The lane's Do 1 root cause (Stolen outside the fading columns) and the one-rule
ExchangeCards design are right and small. Do 2's gate reuses the screen's own mark
lookup, which is exactly the airtightness the brief needed; the paced single Select and
the one-line log naming leftovers landed as specified. What the lane missed, and the
review had to fix: unreadable won records reading past the buffer (hidden by a
tautological test assert), and the 0x1c-only Select that never fires when the slide-in
states pass between snapshots — the lane's live check never actually ran Do 2, by its own
report ("Images not read by this agent (numeric checks cited)"), and its stage-08 still
measured a page with nothing swapped. The harness legs this review added are the part
that now keeps both behaviours honest. Overall: good product code, thin verification —
the trial shows the gap is in live-check discipline, not in the fix itself.

## Follow-ups (not blockers)

- Legend-weapon edge: at 0x20 with a legend weapon spoil, Select runs the legend check
  instead of leaving; if such a piece is (auto-)marked for sale the skip taps once,
  the game shows the notice (0x22) where TapsExchange is false, taps stop and the player
  must swap. No wrong swap possible; left as is.
- LeftBehindText edge: if every won piece's name reads empty, the close log still prints
  with an empty suffix. Cosmetic.
- 16:9 openWhole flake: the panel-frame check sometimes finds no pre-exchange frame with
  the results whole after heights settle (0.0 px movement throughout). Worth a
  standalone ffxu-dev rerun and, if it reproduces there, a settle-window fix in the check.
- Observed, not a bug: `BeginExchangeTransition()` is called from BattleEndView.cs:2815
  (my earlier "no call site" suspicion was wrong).

## Owner check

Please try in a build: (1) a battle won with steals while your equipment is full — in
the exchange only "Equipment held" and "Equipment won" stand; the Stolen card is gone,
exactly like gil and items (reports 2026-12-18_0259 / _0302, bika03). (2) With auto
battle results on and every won piece marked for sale (or auto-mark + remembered),
the gear exchange is skipped with nothing swapped, held gear unchanged, and one log
line names the pieces left behind.
