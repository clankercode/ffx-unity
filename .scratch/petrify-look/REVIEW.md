review petrify-look: land with follow-ups
1019586d

Reviewer: Opus (high), independent. Lane ready 1b79f318; reviewed at 1019586d (lane + two ffxu-dev merges:
24f8363f with B192 ko-ragdoll, 1019586d with B199/B200/B198 hair-roots). No code fixes were needed, so this file
is the only review commit.

## Hook safety (native/ffx-unity-core/src/actor_hsv.rs)
- Read-only: `on_enable_hsv` / `on_set_hsv_param` (actor_hsv.rs:165-186) copy `args.stack[0..5]` into a
  `Mutex<HashMap<inst, HsvRecord>>` and always `next.call(e, args)` with the args unchanged. Nothing is written to
  game memory; the return value is the original's.
- Calling convention: both originals are cdecl `(model, on)` / `(model, f0..f3)`. The stack slots match the callers
  `op_chara_hsv_make` 0x008079f0, `op_chara_hsv` 0x00807870 and `graphicResetHSV_00637c10` (via
  `graphicRegisterResetHSV`, a render delegation). Floats are read with `f32::from_bits`.
- Threads: hooks may run on the main or render-delegation thread; they only take `live_map()`. The update observer
  takes `live_map()` then `kept()`; the ABI takes only `kept()`. No path takes kept → live_map, so there is no lock
  inversion. Poisoned locks recover (`PoisonError::into_inner`).
- Panics: the hooks cannot panic (`first()/get()` with defaults, index only after `len() >= 5`). The ABI goes
  through `with_game` (catch_unwind).
- Bounds: every arena read goes through `reader()` with `is_mapped` (actor_hsv.rs:389-397). Slot mapping
  (`slot_of`) checks base, stride (0x880) and count. `MAX_SLOTS` caps the scan; `MAX_TRACKED` 256 caps the map.
- Prune / use-after-free: the map holds plain instance addresses, never dereferenced; stale ones are dropped each
  update when no ACTIVE `Ch+0x830` owns them (actor_hsv.rs:236-238). The map is cleared on update rewind (load).
- Cost per call: one HashMap insert under an uncontended mutex. The observer does ≤ MAX_SLOTS + 0x1f + 240 small
  reads per update.
- Sweep exactness: `tools/xleft.sh --host x-left sweep 7 15 27` → 3/3 PASS, 3 exact map/update matches,
  median/worst 6.898/9.349 (/255), the same as before the lane.
- Kill switch: `--no-petrify-look` turns off the look only (ActorStoneLook `_disabled`, crumble spawn gate,
  ragdoll/hair guards). The native hooks and observer still run; they are read-only and cheap (follow-up 2).
- Offsets checked against ffx-rust: BtlChr 0x011334d4 stride 0xf90 ×0x1f, +0xdc8 in battle, +0xdce stone,
  +0x606 bit 2; g_BtlStatus 0x0112a8e0; g_EtChr 0x012a22c0 240×0x20 +0x17 bit 0.

## Classic vs the game's HSVPass
I extracted PhyreChrLitShader's HSVPass pixel shader from the game's own data into my scratch folder only (not
committed) and translated it. The game computes V = max+1e-6, S = (V−min)/V+1e-6,
newS = sat(S + y/256), newV = sat(V + z/256), out = (newV/V)·((newS/S)(c−V)+V) when w ≥ 0, before vertex colour
and lighting; hue x is unused. `FfxuApplyGameHsv` (PetrifyStone.hlsl:10-22) is the same maths, with explicit
divide guards in place of the +1e-6 and a final saturate; at 8-bit output the difference is nil. Classic now
matches the game. Callers of graphicEnableHSV/SetHSVParam: op_chara_hsv_make, op_chara_hsv (both driven by the
VFX opcode `opu_clut_load` 0x00808000, so any effect script may use them), graphicResetHSV (clears to
(0,0,0,flip) and off). Weapons (kind 6) get the same calls.

## Findings (no blocking bugs; no fix commits)
- Ragdoll × B192 (RagdollDirector.cs:322,329): after both merges, `!IsSlotPetrified && !WasPetrified` sits in
  front of both `Fall` calls, and B192's floor code (RagdollFloor) is intact. `_stoneLook.Read` runs before
  `BeforeActors` (StateView3D.cs:398), so the guard sees the drawn update. Live: party shatter run `ragdoll=False`.
- Hair × B198 (PartyHairRuntime.cs:171): B198 doesn't touch this file; merged cleanly. A petrified actor is skipped,
  so its state goes stale and `DisableRenderer` zeroes the displacement: hair rests, never freezes mid-sway.
  Filtered EditMode (includes HairLaneTests) 269/271 pass, 0 fail, 2 skipped, after the B198 merge.
- MaterialPropertyBlocks: ActorStoneLook, HiddenParts, ClothView and PartyHair all Get→Set the same submesh
  block, so none erases another's values. ReleaseNode resets a non-default HSV/stone block (StateView3D.cs:2545),
  so pooled instances come back clean.
- Transitions: game-clock (interpolated GameTime), zero while paused/cut, reset on level change / leaving battle
  (ActorStoneLook.cs:170-235). Held props follow their holder's weight in Remastered only.
- Shader cost: the stone branch is a dynamic `if (stoneW > 1e-4)`; no new keyword, so the variant count is the
  same. With stoneW = 0 only the HSV early-out (`w < 0`) runs.
- Crumble (StoneCrumble.cs): fixed pool of 144 = 3 × 48, preallocated arrays, ring reuse, one DrawMeshInstanced
  with SetVectorArray, no per-frame allocation. Killed on Classic, master off, level change, Dispose. The
  game's shatter is not taken: `IsShatterEvent` is checked before `EffectReplacements.Take` and the event still goes
  through to the game.

## Pictures (mine, .scratch/petrify-look/review/shots/, not committed)
- `wakka-petrify-party-closeup-remastered.png`: Wakka (a party member the lane did not try; the lane used Tidus),
  ×2 speed, Remastered: rough grey cracked stone, the held blitzball turned to stone with him (holder rule).
- `wakka-petrify-party-closeup-classic.png`: same frame, Classic: the game's flat-grey HSV; the ball keeps its
  colour (per-instance, as the game).
- `wakka-petrify-party-remastered.png`: wide shot.
- I also checked the lane's 14 pictures (party/monster, before/Classic/Remastered/cured/shatter); they agree.

## Checks
- `tools/native.sh clippy`: 0 warnings. `tools/native.sh test`: 472 passed, 0 failed, 3 ignored (game-gated
  ran, 0 skipped).
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Battle|Status|Petrif|Material|Ragdoll|Hair"`: 264/264 at 24f8363f; 269 passed,
  0 failed, 2 skipped (271) at 1019586d.
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, exact; median/worst 6.898/9.349.
- Live (x-left hidden, 0 log-scan errors each):
  - Wakka ×2, Remastered + Classic: PASS (peakWeight 1.00, midRamp True).
  - Party ×4 petrify: weight 1.00, midRamp True. The cure step then timed out (self-test menu driving, follow-up 3).
  - Party shatter: PASS (bursts=1, peakChunks=48, ragdoll=False, game shatter plays).
  - Monster mode (devsave 105 6,0,0, also 6,0,1, and devsave 45 30,0,0): 0/3. The self-test never threw a grenade
    (follow-up 3).
- Cost, x-left `--exclusive`, RX 5700 XT Vulkan, 1861×1024, Remastered, kino04 battle `--battle=30,0,4
  --bench-wait-petrify` (petrified fighter on screen), 10 s window, mean/p95/p99 ms:
  - ON: work 4.77/6.45/7.22, render 1.47/1.84/2.01, GPU 3.52/3.92/4.24; 192.7 fps, 625 draws, 1.0 KB GC a frame.
    `GPU during the run: others 0.5% on average, 1.2% at most (06:21:05 gnome-shell:1.2), over 30 samples`
  - `--no-petrify-look`: work 4.75/6.55/7.33, render 1.40/1.81/1.98, GPU 3.44/3.83/4.19; 196.1 fps, 623 draws,
    1.0 KB GC a frame. `GPU during the run: others 0.5% on average, 1.3% at most (06:22:23 gnome-shell:1.3)`
  - Delta with stone on screen: main work +0.02 mean, render +0.07, GPU +0.08 mean / +0.09 p95; GC per frame
    unchanged (the 1.0 KB is the existing battle baseline, same in both).
- IL2CPP-safe: no reflection, no generic virtual calls over value types, `DllImport` with `EntryPointNotFound`
  guard; delegates none.

## Owner check
Fight the Basilisks on Mushroom Rock Road (devsave 45, Remastered and Classic, ×1/×2/×4). Stone Gaze should turn
a party member smoothly into rough, cracked grey stone in Remastered (held weapons/balls go to stone too) and into
the game's flat grey in Classic. Soft/Esuna should clear it smoothly, and a shatter should crumble into stone
pieces alongside the game's own effect, with no ragdoll. Also watch other spells/summons that tint characters: the
game's HSV pass is now applied for every effect that uses it, not only Petrify.

## Follow-ups
1. HSV for all `opu_clut_load` users: Classic and Remastered now show every effect-script HSV tint (faithful), not
   only Petrify. Owner to confirm no effect looks wrong.
2. `--no-petrify-look` leaves the native hooks on (look only). Fine as a diagnostic flag; a full off would need a
   startup switch for the hook chain.
3. PetrifySelfTest: monster mode failed 3/3 for me (no grenade thrown on devsave 105), and the ×4 cure step never
   found Soft. The lane's ×1 cure and shatter paths pass. Harden the item/menu driving, or pin a party with
   `--party`.
4. Not exercised live: cure mid-transition at ×4, Petrify → KO → Life, three bursts at once and twenty shatters in
   a row. Code review: the pool is capped at 144 and reuses slots, `Kill`/level change clear it, so these cannot
   leak.
