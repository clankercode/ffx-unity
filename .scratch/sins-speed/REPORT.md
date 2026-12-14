ready 7e0275708

# B351 sins-speed

**Cause.** Speed above ×1 works only when `Sg_FrameSync` folds due frames into one tick, which needs `Sg_CanSpeedUp` (0x0081fd30) to say yes. It says yes at once only for the PC booster; FFXU speed scales the host clock, so the game's refusals stay. sins02 (hash 503) refuses whenever the player has control (`getUCStatus`): one tick per update at every speed. Not a mini-game hold; battle has another hash.

**Census** (`speed_up::refusal`, matched to ffx-sg's port of the original on 50,000 random inputs):
- Control refusals: klyt00, **sins02**, mtgz00, guad00, kino02, bika04, bsil01, guad06.
- Story points: maca00, mihn06, bsvr00, ssbt03, lmyt01, stbv01, maps 95/120/127, hashes 6991/1761 (unnamed).
- Also: 8 battle magics, video without movie camera, movie fade, 3 shatter buffers.
- Real mini-games (booster maps/magic, icicles, ...) are FFXU holds that drop to ×1 first. sins00 never refuses.

**Fix.** `native/ffx-unity-core/src/speed_up.rs` chains `Sg_CanSpeedUp`: above ×1 it answers yes, as the booster does; at ×1 the game's answer stands. Logs the refusal reason once per change (`ffxu speed-up: ...`); `FFXU_SPEED_UP_REFUSALS=1` keeps the game's answer for A/B. Docs: `dev-tools.md`, `performance.md`.

**Tests.** 5 native tests; fix stubbed out: 2 fail (`above_x1_every_refusal_folds_like_the_booster`, `every_control_level_is_a_logged_room`); fixed: 5/5. Clippy clean, native 776/0/4, compile ok, EditMode "Minigame|Speed|GameRate" 104/104.

**Live** (x-left exclusive, devsave 109 = sins02, 8 s windows), ticks/s (upd/s, yes/no):

| | ×1 | ×2 | ×4 |
|---|---|---|---|
| before | 19.4 (19.4, 0/155) | 19.1 (19.0, 0/152) | 18.6 (18.6, 0/148) |
| after | 20.0 (20.1, 0/160) | 61.1 (9.2, 74/0) | 66.3 (7.4, 59/0) |

sins00 (devsave 108): 30.0/60.1/120.4 before, 30.1/60.2/120.3 after. sins02 ×4 is capped by host cost: frame work ×1 49.9 ms (update 13.4, render 35.9), ×2 108.7 (70.7/37.1), ×4 135.9 (95.9/39.4). GPU during the run: others 0.7% mean, 1.1% max, GPU busy 26%.

Icicles (devsave 108) at player ×2: "x1 for a challenge loop ... player speed x2 kept", PASS. Sweep 7 15 27: 3/3 PASS, exact, worst 9.3/255.

**Owner check:** in sins02 at ×2/×4 walk around; it should run clearly faster than ×1 (×4 is about 3.3×, limited by the room's cost). Battle and timed mini-games unchanged.

**Leftovers.** Hashes 6991/1761 unnamed. sins02 update cost limits ×4 (BACKLOG candidate). Nothing changed upstream.
