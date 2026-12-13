land with follow-ups
reviewed head 1d30bcdec (fa8740a91 = implementer ec05f2d59 + 1 review fix, then ffxu-dev 0c6667299 merged; compile ok after the merge)

# B284 reserve-weapons: review (Opus, high)

## Findings

1. **Reader shared and safe: OK.** `party_picker.rs` `read_gear_model` is the only reader of a member's
   weapon and armour model. `equipped_gear_models(mem, chr)` (pub(crate)) wraps it, and the picker and
   `battle::reserve_members` both call it, so there is no copy. The reader:
   - goes through `ms_get_save_weapon`, which clamps an index ≥200 to slot 0 and writes nothing when the name is 0;
   - treats a free record (+2 == 0) and a model of 0 as "no piece";
   - is read-only.

   `ffxu_battle_reserve_gear(g, out, cap)` returns -1 for a null or short buffer and otherwise the count of a
   fixed [u16;16]. It runs in its own `Overlay`. The gear fields stay out of the FXBV bytes, so the snapshot
   ABI is unchanged.
2. **One rule for every reserve member: OK.** Reserve cells take their gear from `ReserveGear.PiecesOf`, whether
   the member started in reserve or was swapped out. On-field cells still use the game's actors. Nothing else
   used B272's live-actor prop path in `StateView3D`. Regression checks:
   - B272/B145 tests (ReserveIdle 11, PartyPicker 43, Portrait*) pass;
   - the all-dev self-test with mods and encounters passes at 21:9.
3. **Lifetimes: one gap, fixed.** Pieces load once per holder+model+armour and are reused across reopen and
   swap. Pieces nobody wants are hidden, with at most 24 kept. `Clear()` runs when the battle ends and in
   OnDestroy, and destroys every piece.

   The gap: no live check covered leaving the battle. The swap-reopen self-test stopped while still in the
   battle, so a leak at battle end would only show in an EditMode test against a fake. My fix (below) closes it,
   and the live run confirms it: 10 pieces made = 10 destroyed. `PartyPickerStage` behaves as before; the only
   changes are shared statics (PointsOf/GearRoot/MatchFollow, and a static PointsCache, main thread only), and
   PartyPicker passes 43/43.
4. **Looks: OK.** I looked at the lane's pictures and my own runs, in both looks, at 16:9 and 21:9, after a swap:
   - every reserve portrait holds its weapon in the right hand, including Tidus after he is swapped out;
   - nothing floats or clips;
   - Rikku's c007 forearm stays hidden;
   - Classic is unchanged apart from the weapon.
5. **Tests: OK.** The new tests fail without their change. I ran two mutations myself:
   - native: removing the free-record (+2==0) check from `read_gear_model` made the test at battle.rs:2525 fail
     (rc 101);
   - C#: removing `DestroyPiece` from `ReserveGearStage.Clear` failed both ReserveGearStage tests (rc 8):
     "every piece made is destroyed when the battle ends".

## Fixes

- **fa8740a91** "swap-reopen self-test leaves the battle". `BattleMenuUxSelfTest` phase 45 now records the live
  gear count (Made − Destroyed). The new phase 46 cancels the open list, requests the battle win and waits until
  the party is off the field. It then fails unless `ReserveGear.Count == 0` and every piece made was destroyed.
  `docs/dev-tools.md` describes the step for `--battle-ux-swap-reopen`.

## Checks

On ec05f2d59, before the fix:
- `tools/native.sh clippy`: OK
- `tools/native.sh test`: core 574/0/2 (new reader test included)
- `tools/unity.sh check`: compile OK
- EditMode "Portrait|BattleMenu|ReserveIdle|PartyPicker|BattleInfo": 112/112. Covers ReserveIdle 11,
  PortraitFraming 23, PortraitOutline 11, PartyPicker 43 and BattleInfo 12, which includes the 3 ReserveGear tests.

On fa8740a91, after the fix:
- compile OK; the same EditMode filter again 112/112; native build and install, player build, sync OK.
- x-boss, devsave 51, battle 34,0,0, `--battle-ux-swap-reopen`:
  - 16:9: PASS (20261214-005458-1993483)
  - 21:9: PASS (20261214-005912-2116461)
  - Both: "4/4 reserve portraits hold their weapons, 3 among them; left the battle: 10 live gear pieces -> 0
    (made 10 = destroyed 10)", 0 log errors.
- x-boss all-dev (devsave 58, battle 34, mods + encounters) at 2560×1080: PASS "reserve weapons + aim statuses
  + ordinary enemy OD=0", reserve cells with held weapons 4/4, 0 log errors (20261214-005605-2031341).
- `tools/xleft.sh sweep 7 15 27`: 3/3 self-checks PASS, 3/3 exact map/update matches, median/worst 6.893/9.222.
  - An earlier sweep ran at the same time as a second copy of itself in the same folder, so its save-27 FAIL
    (mean=None) is not a result. I deleted it and reran the sweep alone; that rerun is the one above.
- Both boxes cleaned (`clean --all` on x-left and x-boss).

## Follow-ups

- The brief's EditMode filter has a "BattleMenu" term that matches no test class (it only hits method names, if any; the battle-menu classes are
  in BattleUiTests and BattlerPointsTests). Future briefs should name the fixtures they mean.
- `PartyPickerStage.PointsCache` is now static and shared between the picker and the battle stage. This is safe
  only on the main thread; note it if either moves to a job.
- `StateView3D.PlaceReserveGear` runs every frame but returns at once when nothing is wanted (0.033 ms/frame,
  0 B GC). It could be driven by changes instead, but there is no need now.
- Pieces nobody wants are kept up to 24 per battle (hidden). That is fine for an 8-member party; lower the cap
  if a mod allows larger rosters.

## Owner check

B284 reserve weapons:
1. Start a battle with someone in reserve and open the Change (Party) list. Every reserve portrait holds its
   weapon, in Remastered and Classic, and they stay when F7 switches looks.
2. Swap someone out, wait a turn and open the list again. The member you swapped out holds their weapon too.
3. Change a reserve member's weapon between battles. The new weapon shows.
4. Win or flee, then start another battle and open the list. The weapons are still right, with nothing doubled or
   left behind.
