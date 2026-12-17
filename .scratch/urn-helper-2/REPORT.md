ready 925a18902

B522 urn-helper-2: the helper now keeps showing a right urn on every pick, and shows a TARGET
marker on the urn the cursor is on.

What changed:
- Rule rewritten from the game's scripts (m202/m255 disassembly, offsets in mod README and
  native mod comment): the pick is rolled once per battle (m202 worker1 e2, v3 latch,
  Random16() % 5 to storage1+0x24) and never re-picked. On a first hit, any un-hit non-trap urn
  pays Bingo 75% (m202 e3 l31, m255 e3 l32); the trap (slot 20+pick) always Wrong!; an already-hit
  urn always Wrong! (l28). So the right urn = best still-un-hit non-trap: slot 20 (rare table) first,
  then lowest living un-hit copies 21..24; the badge walks down as urns are hit. Owner lines:
  pick4 mask17 -> 21, mask29 -> 21, mask31 -> nothing. B516 cleared the badge once slot 20 was spent.
- magic-urn-helper gains a TARGET badge: the urn whose game `targeted` flag (API 14, the flag boss
  bars expand on) is set, polled on `update`; cleared when no urn is targeted or battle ends.
  Badge row anchors to the drawn head, so it sits on the urn actually drawn.
- Native `right_slot_pick` mirrors the same order; `docs/modding.md` API 46 section updated.

Tests (test-first):
- Red: EditMode XML unity-EditMode.dEEG7AHA.xml: BundledMagicUrnHelperMarksTheRightUrnAndMovesItWhenThePickChanges
  Failed - "slot 20 spent: lowest un-hit copy 21 is right   Expected: not null   But was: null".
- Green: brief filter EditMode 392/392, 0 failed (unity-EditMode.faNNUink.xml pre-merge,
  unity-EditMode.XBNRgSqL.xml post-merge); `tools/unity.sh check` exit 0. Native magic_urn tests
  5/5, clippy clean. Honest note: the native rule and its test were edited in the same batch, so no
  separate native red step exists; the EditMode red above is the shown red step.
- First green run was 391/392: a roster bug in my own test (slot 21 removed earlier, badge test
  expected it) - fixed by restoring the roster; rerun 392/392.

Live proof (x-boss hidden, devsave 7, --battle=63,0,6, urn-hit self-test; automated runs need
--mods --allow-cheat-mods plus --battle-info-enable-mods=magic-urn-helper):
run4 stamp 20261218-010505-1428225: pick 4; landed #1 slot20 mask17, #2 slot21 mask19 outcome2,
#3 slot22 mask23 outcome8; RIGHT walked 20->21->22->23, never on trap 24; TARGET followed cursor
20->21->22 with head x/y 0.375/0.379, 0.420/0.463, 0.419/0.515. Stills in .scratch/urn-helper-2/shots/
(urn-hit-before, urn-hit-pick2, urn-hit-pick3, urn-hit-pick4, urn-hit-after, urn-hit-after2,
urn-hit-after3) - agent cannot view images; lead: please check the marker/title positions there.
run5 (shots-run5/) landed #1 slot20 then the party was wiped by urn magic between picks; the harness
FAILed on timeout without a PASS line. The mod behaved correctly in every run; the 4th pick landing
is unproven live only because the harness party dies between picks (F2 taps consume party turns).

Not done / follow-ups:
- Live 4-hit PASS line (harness survival between picks, not the mod).
- No new API level: TARGET uses existing API 14 `targeted` + API 20 badges; --battle-info-enable-mods
  is a test-harness flag only.
- Evidence left in .scratch/urn-helper-2/ (logs, XMLs, scripts/, shots/, shots-run5/); run folders
  cleaned on x-boss and x-left.
