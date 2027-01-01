# B623 mp-duel-hud-and-autolife: Hide opponent turn commands/target HUD and respect Auto-Life in PvP duels

Owner reports, build 305 (`138a753b`), Remastered, game speed 2×. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01b/reports/2027-01-01_1904_nagi00_a/` — `nagi00_a` (PvP duel turn 10, `XertroV's turn: Auron`,
   opponent acting while local player controls Yuna/Lulu/Rikku):
   > "when it's not your turn (multiplayer duel), it shouldn't show the commands when it's not your turn (so should be
   > like fighting normal enemies where it's absent)"
   Screenshot shows bottom-left command/target panel (`< Back | Commands`, `?`, `Target: Yuna / Lu / Rikku`) and blue
   target highlight/diamond on Yuna even though it is the opponent's turn.
2. `.scratch/owner-2027-01-01b/reports/2027-01-01_1905_nagi00_a/` — `nagi00_a` (PvP duel turn 13, `XertroV's turn: Tidus`,
   opponent acting):
   > "see target window in bottom left now it's not my turn (connects to prior bug)"
   Screenshot again shows the bottom-left `? / Target` window and target indicator on Yuna during the opponent's turn.
3. `.scratch/owner-2027-01-01b/reports/2027-01-01_1911_nagi00_a/` — `nagi00_a` (PvP duel turn 29, Lulu alive at
   `4310/9999 HP` right after Auto-Life revived her, yet Duel box says `XertroV wins the duel`!):
   > "battle ended after lulu was KO'd, but she had autolife so res'd. but still the battle/duel ended."
   Log confirms: `[mod multiplayer] duel 008d0001: decided on turn 29: b_wins`.

## What is known

- **Part 1 — Opponent-turn command/target HUD (`1904`, `1905`):**
  - Relevant files:
    - `unity/FFXUnity/Assets/FFXU/Runtime/UI/BattleHudView.cs` (and partial files under `Runtime/UI/Battle/`)
    - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleSides.cs`
    - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleTargetArrow*` / world target ring/diamond/outline
    - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/SharedBattle.Duel.cs` (or wherever `BattleSides` / remote-turn state is updated)
  - Because all 6 duel fighters occupy party actor slots (`0..6`), FFX's native command/target state becomes open during
    the opponent's turn (while waiting for their remote command or while replaying their command). On the opponent's turn
    (and during any non-local player's turn in a duel), the command window, target list, status-strip above commands, and
    3D target highlight/diamond must be hidden — matching normal monster turns where no command/target UI is shown!
  - Also check Co-op remote-player turns to ensure we don't break Co-op (in Co-op, check whether hiding or showing
    remote commands is intentional; for PvP duels specifically, opponent commands & targeting MUST be hidden so you
    neither get UI clutter nor leak opponent targeting).
- **Part 2 — Auto-Life premature duel wipe (`1911`):**
  - Relevant files:
    - `native/ffx-unity-core/src/battle_sync/duel.rs` (lines ~254–287: `stand()` and `outcome()`, plus where `outcome()`
      is polled each update/turn!)
    - Reference desktop plugin (public domain CC0/Unlicense — safe to inspect & match):
      `/data/ff33-wt/mp-main/` (check how desktop PvP duel wipe checks handle Auto-Life / pending revives so both
      clients agree 100% on turn outcomes!).
  - Look at `duel.rs:254-260`:
    ```rust
    fn stand(mem: &impl Mem, actor: u32) -> Stand {
        let a = ms_get_chr(mem, actor);
        let on = |o: u32| mem.read::<u8>(a.wrapping_add(o)) != 0;
        let fled = on(FLED);
        let whole = on(IN_BATTLE) && on(LIVE as u32) && on(ACTIVE) && !on(KO) && !on(STONE);
        Stand { actor, able: whole && !fled && mem.read::<i32>(a.wrapping_add(HP)) > 0, fled }
    }
    ```
  - When a character with **Auto-Life** hits 0 HP, FFX sets `KO` / `HP == 0` momentarily and queues/plays the Auto-Life
    resurrection animation before restoring HP. `duel.rs` currently checks `!on(KO) && HP > 0` immediately without
    checking the actor's Auto-Life status flag (or pending Auto-Life revive / battle action completion), latching
    `Outcome::AWins`/`BWins` permanently on the first frame they hit 0 HP!

## Do

1. **Hide opponent command/target UI during opponent turns in PvP duels:**
   - When `BattleSides` is active (a duel) and the active/acting battler is NOT controlled by the local player (or no
     local turn is open), suppress the command menu, submenus, target picker list, command-associated status box, and 3D
     target selection highlight/reticle/diamond — matching normal enemy turns.
   - Verify local turns still show commands, Overdrive/Equip tabs, target list, and target highlight normally.
2. **Fix Auto-Life premature duel end in `native/ffx-unity-core/src/battle_sync/duel.rs`:**
   - Check the public-domain desktop plugin (`/data/ff33-wt/mp-main`) for the exact Auto-Life / duel-outcome rule so FFXU
     stays cross-implementation compatible with desktop and web peers!
   - Inspect FFX's Auto-Life status byte/flag and revive lifecycle in `ffx-rust` / `duel.rs`: an actor with Auto-Life
     (who is about to revive, or while Auto-Life is pending/resolving) must NOT cause their team to be counted as wiped!
     Also make sure once Auto-Life has been consumed and the actor is KO'd *without* Auto-Life (and no other teammate is
     able or reviving), the duel ends properly.
   - Check if `SharedBattle.Duel` / `duel_fight.lua` also inspects KO/HP on the C#/Lua side and make sure they agree
     with native.
3. **Tests (failing first):**
   - Rust unit tests in `duel.rs` (and native integration test if feasible): side with last actor KO'd while holding
     Auto-Life does NOT end the duel (`Outcome::None`); once revived stays `Outcome::None`; when KO'd a second time
     without Auto-Life ends cleanly (`AWins`/`BWins`).
   - EditMode tests for duel HUD: opponent turn hides command window, target list, and target highlight; local turn
     shows them.

## Checks

- `tools/native.sh build linux && tools/native.sh install-unity linux && tools/native.sh clippy`
- Targeted Rust tests (`tools/native.sh test` filtered to `duel` / `battle_sync` — do NOT run the whole 30-min suite)
- `tools/unity.sh check`
- `tools/check-test-filter.py` then targeted EditMode tests (`BattleHud|BattleSides|Duel`)
- Live/visual check (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mp-duel-hud-and-autolife`, developer saves only) confirming
  opponent turn has zero command/target HUD in a duel, and local turn works normally.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Do not touch duel battle camera framing (`B624`), lobby hotkeys (`B622`), or cloth physics (`B619`/`B620`/`B625`).
- Never copy AGPL web client code; consult only public-domain `/data/ff33-wt/mp-main`.
