land with follow-ups
reviewed head 28d7942fd (lane code c289cd05a + merge of ffxu-dev 0a551fc80)

# B292 battle-bars: independent review (Opus, high)

## 1. The rule matches the game

- **Cursor.** `MsGetCursorTarget` (ffx-rust `actor.rs`) starts from `MsGetChrBitSelect`'s present actors
  (`+0xdc8` set and `+0xdcd` escape clear). It then drops any actor whose `MsGetChrCursorFlag` (`+0xdd9`) is 0,
  plus busy-in-event, out-of-reach and dead actors. `MsCheckTargetsGone` uses `+0xdc8 && +0xdd9`.
- **The game's own list.** `MsGetBattleList` kind 0x13 is "monsters with an ID and the cursor flag":
  `+0xe != 0xffff && +0xdd9 != 0`. That is exactly the lane's `not_a_target` (inverted).
- **Other gates the cursor uses:**
  - Escaped (`+0xdcd`): `MsSetEscapeFlag` clears `+0xdc8` with it, so `battlers()` already drops the actor.
  - Removed/left (`damage_end.rs`, `death.rs`, `exchange.rs`): these clear `+0xdc8`, so the actor is dropped too.
  - Dead and petrified: kept on purpose (the `dead` flag; labels already skip dead).
  - Event-busy and out-of-reach: these depend on the command, so they belong to the target lists (B92), not to a
    roster.
  - No other field is needed.
- **Safe on every slot.** `battlers()` reads `+0xdd9` and `+0xe` inside the actor record it already reads (CHR
  array, 0x1f actors).
  - Party, reserve and aeons never trip the empty-slot rule: it needs index ≥ 20.
  - C# `Monster` is also `Index >= 20`, so native and C# agree on slots 28-30.
  - Battle setup (`save_param.rs` `present`) writes `0x101` to `+0xdd9`, so every formation actor starts as a
    target.
- **Party actors can lose the flag too.** The review's script audit over the lane's disassembly found that formation
  scripts clear the cursor flag on party slots in bsil05_51, bsil07_50/51, genk16_50, mihn00_50, bika00_10 and m111
  (always with properties 0x51 action and 0x53 CTB list: a scripted "out of the fight"). `Listed` then drops that
  member from `ffxu.state.battlers`.
  - This follows the documented rule (only real targets).
  - Party HP labels don't come from this list (the party panel reads the snapshot), so nothing visible is lost.
  - Noted for mod authors (follow-up 2).
- Non-immediate writes: m178 (Cindy) through `pushv` and cdsp07_00 through an add. The census cannot see these.
  They only matter for the count, since the runtime reads the live flag.

## 2. Changes mid-battle

- The flag is read on every battle-view update. `ModRuntime.Battlers` rebuilds the list from it on every update.
- `encounters.labels()` runs on every battle update and closes any label whose id was not seen in that pass. A
  battler that loses the flag therefore loses its label in the same update. One that regains it gets it back in
  the same update, with no stale entry and no flicker beyond the game's own toggles.
- `ModHost.PushBattlers` marks `enemies` changed when indices shift. `RonsoTracker` fires `enemies_changed`.
- B92 parts:
  - Sinscale m115 and Gate Locks m162/m171 never clear `+0xdd9` (census 0 rows). They clear only `+0xdd2`/`+0xdd7`.
  - The live stbv run listed both Gate Locks (picture).
  - The native test covers "exist + turn order cleared, cursor kept, stays a target".

## 3. Mods and API

- `encounters`: labels come from `ffxu.state.enemies`, so non-targets get no label (the fix).
- `ronso-hint`: icons over `s.enemies`; a non-target can't be Lanced, so losing it is right.
- `lightning-dodges`: no battler use.
- `capture-helper` (B291, landed on ffxu-dev during this review): icons over `s.enemies`, refreshed on
  `enemies_changed`. A monster that is not a target can't be captured, so dropping its icon is right.
- `arena-ui` (B289, also landed meanwhile): no battler use.
- Docs: `docs/modding.md` describes the rule. `docs/dev-tools.md` describes the self-test.
- A way to list non-targets: not needed now. No bundled mod wants one. The cheap way later is a per-battler
  `targetable_ever`/`not_target` field on an all-battlers list, under the next API version. Not added.

## 4. Both looks

All 8 lane pictures were looked at (`pics/{bvyt,hiku,stbv,bika}-{remastered,classic}.png`):

| Fight | Labels shown | Not shown |
|---|---|---|
| Bevelle | three Warrior Monk labels | rifles |
| Airship | Evrae 32000/32000 | Cid, Urn |
| Evrae Altana | Evrae Altana, Gate Lock A/B | Urn |
| Oasis | none | nothing over Yuna |

- The review's own live run (Airship, Remastered, `.scratch/battle-bars/review/pics/rv-hiku-remastered.png`, looked at):
  one label, `Evrae 32000/32000`; nothing over Cid or the Urn. Its Classic shot differs by 23.6/255 mean.
  Nit, not this lane's: the bar head prints the name and HP with no gap ("Evrae32000 / 32000"). ffxu-dev's
  d2ab9310c (B291 review, "bar head gap") fixes it: the post-merge picture reads "Evrae  32000 / 32000".
- Post-merge live picture (`pics/rv2-hiku-remastered.png`, looked at): one label over Evrae, none over Cid or the
  Urn. The translucent grey planes in it are Evrae's entrance (the lane's own `pics/hiku-remastered.png` shows the
  same at the same moment); the lane changes no drawing code.
- Remastered and Classic differ by 12-27/255 mean, except Oasis at 1.7/255. That scene is plain sand, and the
  Zu's CTB icon differs between looks, so the look did switch.

## 5. Tests and mutations

Review mutants hit the call sites the lane's mutants left alone:
- R1 native: `battlers()` reads `+0xdda` instead of `+0xdd9`. **Caught**: `not_a_target_is_the_cursor_flag_or_an_empty_
  monster_slot` fails ("a formation monster is a target"), exit 101.
- R2 C#: `EnemyLimitRules.ShouldShow` without `NotTarget`. **Caught**: `BattleInfoTests` 14/15, the one failure
  `AHolderBoundPartGetsNoGaugeEvenWithTheBarFlag`, exit 2.
- Both files restored with `git checkout` after each mutant (`.scratch/battle-bars/review/mutants.sh`).
- `ModRuntime.Battlers` is private and needs live `BattleData`, so no EditMode test reaches it. Its call site is
  covered only by the live `not-target` self-test (follow-up 1).

## Checks

On the lane head 95cd6cf93 (code at c289cd05a), logs in `.scratch/battle-bars/review/logs/pre-merge/`:
- `tools/native.sh clippy` clean; `tools/native.sh test` 679 passed / 0 failed / 4 ignored (same as the lane);
  native build + `install-unity` OK; `tools/unity.sh check` OK.
- `tools/unity.sh test EditMode "BattleInfo|Battle|Modding|EnemyLimit"` 321/321; player build linux64 OK.
- Live, x-left, Remastered, encounters mod on, `--selftest-battle-info=not-target --not-target-expect`:
  - Airship (devsave 58, battle 52,0,0): `PASS hidden=2 kept=1` (#20 Evrae target, listed, label; #21/#22
    not-target), log scan 0 errors. Picture looked at (section 4).
  - Evrae Altana (battle 55,1,0): `PASS hidden=1 kept=3` (#20-#22 Evrae Altana + both Gate Locks listed with
    labels, #23 Urn not-target), log scan 0 errors.
- Sweep 7 15 27: 3/3 PASS, 3/3 exact map/update matches, mean RGB 6.9 median / 9.1 worst.

After merging ffxu-dev 0a551fc80 (B291 capture-helper, B303 build-waits, B289 arena-ui; no conflicts) at
28d7942fd, logs in `.scratch/battle-bars/review/logs/`:
- clippy clean; native test 690 / 0 / 4 (+11 from ffxu-dev); native build + install OK; unity check OK.
- EditMode `BattleInfo|Battle|Modding|EnemyLimit` 327/327 (`.scratch/unity-EditMode.guE7KgQw.xml`); player build OK.
- Live Airship, Remastered, from 28d7942fd: `PASS hidden=2 kept=1`, log scan 0 errors; picture looked at (section 4).
- Sweep 7 15 27: 3/3 PASS, 3/3 exact, mean RGB 6.9 median / 9.3 worst.
- Both boxes cleaned (`--host x-left clean --all`: 388 MB removed; x-boss had nothing).
- ffxu-dev then moved to 783a1322c (B301 cloister-shiva: cloister files only, no overlap with this lane,
  `git merge-tree` clean). Not merged here so the reviewed head stays the one the gates ran on; the landing merge
  takes it.

Build-lock waits are recorded in the main tree's `.scratch/build-waits/battle-bars-review.md` (gates 32 min, 16 of
them queued; mutant R1 queued 314 s).

## Fixes

None. No code change was needed; the review commits only this file.

## Follow-ups

1. Make the `ModRuntime.Battlers` filter an internal static (`Listed` over a `BattleView`), so an EditMode test
   covers the call site, not just the property.
2. The modding docs could say that a party member a story script takes out of the fight (cursor, action and CTB
   flags cleared) also leaves `ffxu.state.battlers` while out.

## Owner check

With the Encounters mod on, in Remastered and again after F7 (Classic):
1. Oasis: nothing is labelled over Tidus or the party; the fiend keeps its label once revealed.
2. Airship deck, Evrae: only Evrae has an HP label; Cid and the Magic Urn have none.
3. Evrae Altana: Evrae Altana and both Gate Locks have labels; the Magic Urn has none.
4. Bevelle: the Warrior Monks have labels; the rifles have none and no enemy Overdrive gauge shows for them.
(These are the lane's four owner checks from REPORT.md; the review saw 2 and 3 live.)
