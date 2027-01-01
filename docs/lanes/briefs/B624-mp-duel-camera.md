# B624 mp-duel-camera: Duel battle camera perspective (behind player's party) and framing attacks/KOs

Owner reports, build 305 (`138a753b`), Remastered, game speed 2×. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01b/reports/2027-01-01_1905_nagi00_a_2/` — `nagi00_a` (PvP duel turn 13, Team B player
   controlling Tidus/Auron/Wakka on the left, while camera still sits behind Team A on the right):
   > "the camera here is like exactly the same as the other game, but it would be nice if it were -- like in typical
   > battles -- behind the party (that the player controls)"
2. `.scratch/owner-2027-01-01b/reports/2027-01-01_1906_nagi00_a/` — `nagi00_a` (PvP duel turn 16, Auron swinging/KOing
   opposing character):
   > "when hitting an opposing character and KOing them, they can fly outside the camera view, and the camera doesn't
   > adjust till after the turn changes to next character"
3. `.scratch/owner-2027-01-01b/reports/2027-01-01_1907_nagi00_a/` — `nagi00_a` (PvP duel turn 17, Rikku attacking Tidus
   who is completely offscreen to the left):
   > "sometimes, like rikku attacking tidus here, we can't see the character being attacked and they're offscreen. not
   > ideal. should fix as same time as other camera issues"
4. `.scratch/owner-2027-01-01b/reports/2027-01-01_1909_nagi00_a/` — `nagi00_a` (PvP duel turn 23, Tidus clipped off far
   left edge and KO'd Yuna at far right edge):
   > "camera"

## What is known

- Relevant files:
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleCameras.cs` and `BattleCameras.md`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleCameraBar.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleSides.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D*.cs` (where battle camera mode `Game` / `Auto` applies eye/target/FOV)
- In PvP duels (`BattleSides` active, Calm Lands duel arena `0x01A90005` / `nagi00_a`), Team A and Team B face each
  other across the field (all 6 are party actors in native FFX; native FFX's battle camera only knows about Team A's
  side and standard monster positions, not Team B's perspective or 6 spread-out party actors!).
- All 4 reports show `Camera · auto` (or `Camera: mode Game` with FFXU's battle auto camera) failing to:
  1. Orient the camera **behind the local player's own controlled team** (`BattleSides` knows which actors are `Mine` vs
     `Theirs`!) looking across toward the opposing team — so Team B currently views the battle from behind Team A!
  2. Frame **both the active attacker and their target(s)** (plus the whole active exchange, including knockback/KO
     positions) cleanly inside the viewport during attacks and KOs instead of leaving Tidus offscreen (`1907`), cutting
     actors off at the screen edges (`1909`), or leaving knocked-back/KO'd fighters offscreen until the next turn (`1906`).
- **Critical invariant:** Battle camera framing is **100% client-side visual only** — it MUST NOT mutate any native
  battle state, RNG, or turn hashes (both peers remain deterministic and in step even while viewing from opposite sides
  of the arena!).

## Do

1. Inspect `BattleCameras.cs`, `BattleSides.cs`, and how FFXU's battle camera (`Game` / `Auto` / `Overview` / `Free`)
   computes its eye, look-at, and FOV in duels vs normal battles.
2. When a PvP duel is active (`BattleSides` active) and the camera is in default/auto duel framing (not user-controlled
   Free camera):
   - **Behind-your-party perspective:** Anchor the base duel framing behind the **local player's team** (`Mine`) looking
     across toward the opposing team (`Theirs`), matching the classic FFX over-the-shoulder / behind-party feel for BOTH
     Team A and Team B (so each player sees their own 3 fighters in the foreground and the opponent's 3 fighters facing
     them across the arena!).
   - **Dynamic framing of active actors, targets & KOs:** Compute/expand the camera framing continuously each frame so
     all standing/relevant duelists — and especially the currently acting attacker, their live target(s), and any
     recently hit/knocked-back/KO'd actor — stay comfortably inside the camera frustum with smooth damping (no snapping,
     no offscreen targets like Rikku→Tidus in `1907`, no KO flying offscreen until next turn as in `1906`, and no edge
     clipping as in `1909`).
   - Preserve manual/Free camera override (`BattleCameraBar`) if the player switches camera modes.
3. Add deterministic EditMode tests (failing first) covering:
   - Team A vs Team B perspective: camera sits behind Team A for Team A's player and behind Team B for Team B's player,
     looking toward the opponent.
   - All 6 duelists + an attacker lunging toward a target + a knocked-back/KO'd target project well inside the viewport
     frustum (margin > 0 on left/right/top/bottom) immediately during the action, not waiting for the next turn.
   - Zero impact on normal non-duel battle camera behavior.

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then targeted EditMode tests (`BattleCamera|BattleSides|Duel`)
- Live screenshots on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mp-duel-camera`, developer saves only): Team A
  view AND Team B view of a live 3v3 duel (idle/turn start, mid-attack framing both attacker and target, and mid-KO
  knockback), confirming both sides sit behind their own team and keep everyone cleanly in frame.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Do not touch duel HUD command hiding or native Auto-Life logic (`B623`), lobby hotkeys (`B622`), or cloth physics
  (`B619`/`B620`/`B625`).
