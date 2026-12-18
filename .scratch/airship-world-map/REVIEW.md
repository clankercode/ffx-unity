land with follow-ups
reviewed head 6d327adcb

# B463a airship-world-map — review (tech half)

Reviewed the implementer's tree (bf63d6d87 + REPORT 09b8b3517) after merging ffxu-dev
(257712e62, docs-only B524 side: BACKLOG / MODEL-NOTES / OWNER-CHECKS; no native/ came in,
so no plug-in rebuild was needed for the merge — installed and player plug-ins both verified
to carry `ffxu_completion_navmap`, 347 ffxu_ exports). Diff vs ffxu-dev: 47 files, ~6.3k lines.
Four findings fixed in this review (one commit each, red test first where code); the rest of the
review came out clean. Verdict: land with follow-ups — the follow-ups are the known product
gaps (password stand-in uvs, 19/20↔4/6 pairing, the enable flag), none of them blockers.

## Findings and fixes

1. **Esc/back was dead while Driving (trapped player).** `NavMapBoardFlow.Cancel()` no-opped
   outside Board, but the host claims Esc in Board *and* Driving, and the View's Back() calls
   `CancelRequested` in both. A player who changed their mind mid-drive was held until the
   drive stalled (3 s) or hit its move cap. Fixed: Cancel now covers Driving too — one Cancel
   tap, no Confirm, target cleared, then the game's list closing sends the flow to Off.
   Test `BackAbortsADriveWithOneCancelAndNoConfirm`. Commit df0bda202.

2. **Native NavMap read every frame while the list was shut.** `FactsOf` called the reader
   whenever the question wasn't up, even with layers 10–12 hidden — on map 382 the host pays a
   native call per frame for the whole time the NavMap is up, for a read nothing can use.
   Fixed: read only when `list && !ask`. Test `NoNativeReadWhileTheScreenIsShut` (counting
   reader: shut = 0 reads, list shown = 1, asking = still 1). Commit 0e9dd6c02.

3. **"Besaid - Ancient Road #2" in open sea — class cause found and fixed.** The lead's picture
   check and the REPORT's 5/6 count were the symptom. The coordinate is the game's own
   (B355 disassembly: search_2 bit2 X 72 Y 36 box trigger, same `SearchToUv` mapping as the
   other five — not a transcription error), and the uv (0.9, 0.55) sits inside the land part's
   bounds near the east coast. But the exact-point test read sea: `HeightAt` is a bilinear
   blend of four cells, so a place on a coast diagonal reads sea though its own cell is shore.
   Fix (class, not instance): `AirshipMapData.OnLand` — land at the point or within one
   heightfield cell — applied to *every* Search place, with `WetSearchPlaces` naming each wet
   place in the live log instead of passing a 5/6 count. Test
   `ACoastalPlaceReadsLandWithinOneCell` (exact blend ≤ sea, land one cell away counts; open
   sea still wet; census 6/6 all-land, 0/6 all-sea). Live proof after rebuild:
   `search-places-on-land=6/6 wet=none` in every run below. The pin still *draws* just off the
   greybox coastline (the sampled mesh edge, board-frame quantisation) — the game's own trigger
   box is where it is; B463b's Look owns how that reads visually. Commit 661ff4854.

4. **Per-frame allocations in label layout; mouse hover included unselectable pins.**
   `LayoutLabels` passed two lambdas to `AnchorOccluded` per label per frame (2 allocs × 9
   labels × 60 fps while open), and the mouse hover pick used no selectable filter, so a
   greyed (not-found) pin could show a hover state whose click then did nothing (the directional
   pick and the click guard already excluded them). Fixed: a delegate-free
   `AnchorOccluded(world, cam, anchor, mapSize, heightScale)` overload (the Func form stays for
   tests), and `PickNearest(pointer, _screenPts, _selectable, 60f)`. Commit 6d327adcb.

## Findings clean (no change)

1. **List lock-step (steps K–M).** One tap in flight (`RetapSeconds` + `KeysFree` gate on
   Up/Down busy state), answers' read ignored while the question is up (`IsThisList` length
   check in `Learn`, plus the host now doesn't even read then — finding 2), drive ends only on
   stall (3 s cursor-still) or the move cap (`2×(lastRow+1)`), never Confirm on a
   not-in-list row. Room change / load / list closing all funnel through `Enter(Off)` which
   resets the lock-step and clears the target; nothing can leave a held input behind (the host
   releases the capture on Off via `Hold(false)`, and the capture release blocks held keys).
2. **Input ownership.** Board/Driving hold the game input (`GameHost.Capture` releases held
   game keys on first capture; the flow's own taps still reach the game). GameAsks releases
   the hold on purpose so the player answers the game's own question with their own input.
   Esc is claimed while the board is up (chained over the previous claim, restored on destroy),
   so the PC menu can't pop mid-board; closing hands the game's list back with its own cursor
   state untouched. No game input leaks while the 3D screen is open.
3. **Rooms3D under-floor pass + two UiOrder moves.** `RoomUnderFloor` only draws depth for the
   Classic camera in Classic look, and `TargetSize(backBuffer, …)` short-circuits the colour
   descriptor read for back-buffer cameras (the 985 exceptions/run the stage fix removed).
   `PlaceOverGameUi`'s two moves (`BringToFront`/`PlaceBehind` with `order:` comments) are
   guarded no-ops when already in place and move only the airship layer element. Rooms3DTests
   and UiOrderTests are in the run filter and pass (below); the sweep is exact 3/3.
4. **Destinations / memory.** 26 list ids with bit/map tables from B355 data; the one place
   table feeds both the board and the API-17 catalog (`ModAirshipDestinations.All` built from
   `AirshipMapData.Destinations`). The only writes to the game are the documented taps
   (Confirm/Cancel/Up/Down via `TapUpdates*`); the NavMap read is read-only. Nothing else in
   the diff writes game memory.
5. **Cost, closed.** With the board shut the host now does no native read (finding 2), the
   view's `LateUpdate` early-outs, and the stage camera/root are inactive — no per-frame work
   or allocations while shut beyond the host's own `Update` gate on map 382 (present only
   under `--airship-map-board`). Open cost measured below.

## Checks (this review, head 6d327adcb)

- `tools/unity.sh check` — FFXU compile ok.
- Filter (`.scratch/airship-world-map/filter.txt`):
  `AirshipMap|Airship|NavMap|WorldMap|Rooms3D|FrameClip|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
  — `check-test-filter.py --base ffxu-dev` ok (selects all 7 changed test classes).
  **212/212 passed, 0 failed** (one first-run failure was my own new test's geometry — the
  land cell sat two cells from the uv; corrected to a true coast-diagonal case, rerun green).
- Live lock-step chain (x-boss hidden, devsave 108, `--airship-map-board
  --airship-map-lockstep`): **PASS 9/9** — every found place brought the game's own cursor to
  its destination and the game asked about each; 0 exceptions; census `wet=none`.
- x-left windowed (1861×1024): self-test PASS, overlap census 0 unresolved, 9/9 on screen,
  worst drawn-vs-layout 0.5 px; 599 clip frames at 60 fps (median gap 16.7 ms, 0 skipped).
  Stills: `.scratch/airship-world-map/live/xleft-clip/airship-map-overview.png` (hover /
  selected siblings alongside; I viewed the overview — Spira reads as the game's coastline
  with labelled pins; the search_2 pin draws just off the sampled coast, see finding 3),
  `.scratch/airship-world-map/live/review382/airship-map-board.png` and `…-asks.png`.
- x-left cost (`--exclusive`, 20 s each phase): closed main mean 2.584 ms / GPU 1.936 ms;
  open main mean 4.287 ms / GPU 3.077 ms → **open +1.70 ms main / +1.14 ms GPU** (p99 main
  3.93→6.02 ms), render thread flat (0.720→0.725 ms). Same as the implementer's numbers —
  the delegate fix is allocation hygiene, not a frame-time change; the open cost is the stage
  MSAA render + label layout (follow-up below, not a long cost-cutting round).
- Sweep `7 15 27` (x-left): 3/3 PASS, exact map/update matches, within 12/255.
- Privacy clean on every commit; `git diff --name-only ffxu-dev...HEAD` holds no picture,
  frame, clip or dump (47 files). Both boxes cleaned (`xleft.sh clean airship-world-map`).

## Implementer quality (muse-wonder-full)

Strong. The method/report discipline is real: each step's planted-fault history, per-step gate
scripts that fail per step, live verdicts read from the log not exit codes, and the slips
self-reported (one `pgrep -f`, one stale plug-in chain, odd-width mp4) rather than hidden.
The lock-step design (learn the list, never act on the answers' read, KeysFree pacing, stall +
move-cap endings) held up under a hostile read — the four findings above are edge/hygiene
class, and two of them (the Esc trap, the shut-list native read) are the kind that only show
up when you trace the host against the flow. The one thing the implementer left open-ended —
"5/6 on land, cause unknown" — was correctly an unknown, but the census passing on a count
was the weak point; it is now a named per-place check (finding 3). The test suite is thorough
(97 AirshipMap tests before this review; the class rules the brief demanded — every place
checked against land — is now enforced by test, not by a log line).

## Follow-ups (not blockers)

- Password places keep greybox stand-in uvs (no measured position yet); 19↔bit4 / 20↔bit6
  pairing still assumed, unverified by a single-bit live save.
- Product enablement is still `--airship-map-board` only; making the board the default
  airship screen is a lead/design decision (B463b owns the Look; the flag is dev/self-test).
- Open-screen cost +1.7 ms main / +1.1 ms GPU: profile the stage camera pass + label layout
  if the owner feels it; p95/p99 above.
- search_2's pin draws just off the sampled coastline (the game's trigger box vs the 64-grid
  sampled mesh edge) — a Look/B463b judgement, or none.

## Owner check

On the airship bridge, open the destination list: the 3D board should show Spira labelled with
the places you've found. Pick one with mouse, keys or pad — the game's own "travel here?"
question should come up, answered with your own input. Esc (or back) should hand you the
game's own list back, sane.
