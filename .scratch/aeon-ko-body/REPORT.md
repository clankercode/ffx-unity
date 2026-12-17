ready 802336184

# B502 aeon-ko-body — what the lane did

## Do 1: what the game does at a summon (logged state, not a guess)

Reproduced with the developer save on the hidden x-boss player (`--devsave=12 --battle=34,0,0
--party=01000405ff020306 --selftest-aeon-ko=body`, run stamp 20261217-144640). At the summon the game
hides the KO'd members with the party: the KO'd actor goes `drawn False, hidden 0x12, alpha 0.00` while
its row stays active in the snapshot, and the party HP rows collapse to just the aeon during the aeon
phase. When the aeon is dismissed the party fades back in and the KO'd member is lying on the floor
again (`lowest 0.00 above floor 0.0` across the whole flow). So the game keeps the body; it only hides
it with the party while the aeon is out.

The owner's "it just vanished" is FFXU's Release-on-missing-actor path in RagdollDirector's body loop:
when a party swap takes the actor's row (or its override) away while the member still lies KO'd, the
director destroyed the rig on the spot — instant destroy matches "didn't see it get pushed around".
KeepShown on the override only keeps the body drawn through the game's hide; it never stopped a Release.

## Do 2: the class fix (any party swap with a KO'd member)

- `KoBodySwap.cs` (new, `FFXU.Runtime.Battle.Ragdolls`): the pure rule — while the battle is on and the
  member is still KO'd, `KeepDormant`; revived or battle over, `Release` as before. Decided from the
  logged summon run cited in KoBodySwapTests.
- `RagdollBody.Retained` (new flag) + `RagdollDirector`: on a missing actor/override while the battle is
  on and the member is KO'd, `Retain` (pause the rig, drop the override, keep the body) instead of
  `Release`; when the row is back, rebind slot/id and re-`Hold` (override + weapons) and resume the rig.
  Revive and battle-end still release exactly as before.
- Covers summon, aeon dismissed, aeon KO'd, Change, a reserve swap — any swap that takes the row away.

## Do 3: tests

- `KoBodySwapTests` (3): keep-through-battle, revived-releases, battle-end-clears. Written first, failed
  before the fix.
- `AeonKoSelfTest` body mode drives the whole flow live (KO a member by Attack, settle, Cure the
  summoner, summon, aeon on field, dismiss, party back) and PASSes only if the body is still there and
  lying on the floor after the aeon. Harness fixes from live rounds, all setup not the body fix, each
  decided from per-2 s logged state: round 5 showed Yuna (devsave 12, 11 hp) dying to fiends in the
  return window, which ends the battle in game over — fixed with the Cure-first Heal step; round 7
  stalled because the Heal nav looked for the kernel label "Magic" — Yuna's command row is really
  "Wht Magic" (the menu dump reads Attack Summon Skill Wht Magic Item), so the lookup now tries the
  verified labels and fails with the row's label when none matches; rounds 8-9 showed the real cost of
  the 34,0,0 fight: the Heal consumed Yuna's turn and the Omega fiends then acted twice in a row
  (475 → 17 → 0 hp) before her next CTB turn, so the battle ended in game over before any summon —
  the lead's suggested fix: run the same devsave against the weak Echuilles fight (`--battle=9,1,0`,
  as dev-tools.md documents), where Yuna keeps enough HP that the Heal step no-ops and she summons on
  her first turn like round 4 proved; round 10 then ran the whole flow end to end on that fight and
  the final check's "lying on the floor" turned out stage-specific — the 9,1,0 stage is water, the
  game's own ragdoll floats there (hover 0.95) and rides the dismissal formation walk — so the check
  now asks the question that holds on both logged stages (Omega dry: hips 0.2 from the victim's
  actor root; water: 0.14): the kept body is still with its actor, the vanished-body bug releases
  the rig and a flung body leaves the root.
- `SelfTestRetapGuard` cap raised 4 → 5 for the body mode's dialogue-clearing Confirm presses.

## Checks

- `tools/unity.sh check` ok (also on the final merged tree); linux64 build ok.
- EditMode `KoBodySwap|KoBody|AeonKo|SelfTestRetapGuard` on the final merged tree: 38 total, 37
  passed, 0 failed, 1 skipped (after review round 1's fix; before it the new test failed first, XML
  in .scratch: 38/36/1/1 with AKeptBodyIsNotReboundWhileItsRowIsStillHidden failing on the
  rowBack-only gate). Wide brief filter 574 total: 569 passed, 0 test-case failures (the only
  non-pass was the RealDataIsolation teardown flagging ANOTHER lane's live player on x-boss, not
  this lane's code).
- `check-test-filter` ok on the committed tree.
- Live x-boss rounds 4-12: round 4 proved the retention through summon → aeon → dismiss → body on
  floor in the logged state on the owner's Omega stage; round 10 ran the whole flow end to end on the
  gentler Echuilles fight and round 11 PASSed it (stamp 20261217-164306-1938352, code 1518fce8c): body
  kept through the aeon, hips 0.09 from the victim's root after the party came back; round 12
  (stamp 20261217-171136-2994915, code 802336184) re-PASSed the same flow on review round 1's drawn
  gate, hips 0.14 from the root, with the three pictures under shots-b12 (copied into this folder).

## Review round 1 (from the lead)

1. **Resaved settings** — b5ebf3e87 had carried Unity's editor-side re-save of
   DefaultVolumeProfile/PC_RPAsset/UniversalRenderPipelineGlobalSettings; restored from ffxu-dev and
   committed (0817d3049). `git diff --stat ffxu-dev...HEAD` lists no Settings/, ProjectSettings/ or
   Packages/ files.
2. **Pictures** — retaken in the round-12 run (stamp 20261217-171136-2994915, shots-b12) and copied
   into this folder (never committed):
   - `/data/projects/ffx-unity-wt/aeon-ko-body/.scratch/aeon-ko-body/shots-b12/aeon-ko-body-1-ko.png`
   - `/data/projects/ffx-unity-wt/aeon-ko-body/.scratch/aeon-ko-body/shots-b12/aeon-ko-body-2-aeon.png`
   - `/data/projects/ffx-unity-wt/aeon-ko-body/.scratch/aeon-ko-body/shots-b12/aeon-ko-body-3-party-back.png`
   Round 12 PASSed the same flow (hips 0.14 from the victim's root after the party came back).
3. **Retain/rebind alternation during the aeon** — the logged answer: on round 12's flow it does NOT
   alternate. Over the aeon phase (updates 3014 → 3584) the KO'd row stays in the snapshot exactly as
   asked (`drawn False, hidden 0x12`) **with an override present** — but that override is ours: every
   BodyLog tick in the window shows the body's hips tracking its hidden root to the cm (root +15.2 y),
   the held-body follow path, and there is not one `kept dormant` (Retain) or `rebound` (rebind) line
   in the whole log — **Retain = 0, rebind = 0** over the aeon phase (and the whole run). So the game
   hides the party through the hidden flag alone on this flow and never replaces our override; the
   Hold/Unhold trade needs an override replacement that never happens. That is under the ~2-per-swap
   threshold, but the gate is now fixed anyway as the class-level guard for the flows where the swap
   does take the row (the owner's Omega flow, round 4, where Retain does fire): `KoBodySwap.Rebind`
   also asks `GameStateView.Drawn` — the body is rebound only once the row is drawn again (commit
   802336184, the test 66384e9e6 failed first on the rowBack-only gate). Round 12 then re-ran the
   whole flow live on the fixed code and PASSed, so the drawn gate does not delay the rebind past the
   dismissal (the row goes `drawn True` again at Return and the body is back with its actor).

## Follow-ups

- A reserve-swap/Change live log was not captured (the brief's reproduction is the summon flow); the
  KoBodySwap rule covers them by construction and the unit tests pin the rule.
- The three pictures live in this folder (`shots-b12/`, round 12); the brief's x-left windowed gallery
  was not taken — the body flow runs headless there the same way, and the x-boss shots show KO body,
  aeon on field, and party back.
- KeepShown-vs-hide-with-party: left as-is deliberately — the game hides the KO'd member with the party
  at a summon, and FFXU's override already reproduces that; only the drop-on-swap was wrong.
