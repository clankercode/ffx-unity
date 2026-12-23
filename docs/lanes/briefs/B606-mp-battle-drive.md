# B606 mp-battle-drive: battle drive: start by label in the guest order, load barrier, ParityV1 seed restore, menu gate, command inject, fiend seats (native)

Owner request 2026-12-23: two-stage FFX multiplayer for FFXU. Stage 1 extends the Lua mod API and the native layer with what a multiplayer plugin needs; stage 2 is a bundled multiplayer mod (OFF by default in every build) on its own long-lived branch that joins rooms on the existing ffx-multiplayer relay (Co-op and Fiend Master first, then every feature). This lane is stage 1, native, no Lua API number. It is the critical path (PLAN 3.2: native-routes > battle-tap >
battle-drive > battle-api > plugin-coop > plugin-fiendmaster).
STACKED on lane/mp-battle-tap (B603: arm/disarm, seed + block capture before `next` in the MsBattleExe 0x00781020 chain,
turn count, the state hash right after an accepted cue, the event ring with one polling export, the JSONL recorder; doc
docs/multiplayer-battle-tap.md in your tree), which already carries lane/mp-native-routes (B598, landed in ffxu-dev
29ac3534b: the carried patch routes MsRegistInputCue, MsCheckAutoInput, MsEffectLimitStart/Sync and the two script
randoms through the hook table). battle-tap is IN REVIEW: its code may still change. Before each item after the first,
run `git merge --no-edit lane/mp-battle-tap` (merge, never rebase); never edit its files beyond what your items need and
record any defect you find in it in notes and REPORT.md (the lead routes them).
LANE mp-battle-drive (B606). Read first (main tree .scratch/mp-plan/, read only): native.md sections 4 (RNG and battle
start, the host and GUEST orders, the load barrier, ParityV1, NoGameOver), 5 (commands and the menu gate, owned fiends,
seats), 6 (the hash and its exact moment), 12 (determinism hazards) and 13 (the proposed module); PLAN.md 3.3 for this
lane and mp-battle-tap; docs/multiplayer-battle-tap.md and native/ffx-unity-core/src/battle_sync.rs in your tree. The desktop mod's
reference behaviour is /data/ff33-wt/mp-main/src/Xertrov.Multiplayer/Game/BattleGame.cs (read only; it has NO licence:
read to learn the order of operations, never copy its code or comments).
Goal: FFXU can START and DRIVE a battle exactly as a guest or host of the desktop mod does, so mp-battle-api (API 61)
can expose it to Lua. Off by default: disarmed, every chain only calls `next` and nothing changes (prove it with
fast_paths_battle_ab, byte-equal events).
Owned paths: native/ffx-unity-core/src/battle_sync.rs and a new native/ffx-unity-core/src/battle_sync/ folder if the file grows past ~900 lines (move code,
keep the public names), native/ffx-unity-core/src/abi/battle_sync.rs (new ffxu_battle_sync_* exports; keep battle-tap's ones), the
matching native/include/ffx_unity_core.h lines, native/ffx-unity-core/tests/battle_sync_*.rs, the C# P/Invoke partial battle-tap added
(only new externs + struct layouts), docs/multiplayer-battle-tap.md (rename nothing; add a "Drive" part).
Keep out: autobattle.rs, save_borrow.rs (lane mp-save-borrow owns the guest save swap: you take a block as INPUT and
never write the player's own save), speed_up.rs, Lua/Modding (mp-battle-api), anything under upstream/.
Items, in order, one commit each, test-first:
1. Start by label: an armed Start (scene = map<<16|formation, a, b, first strike i8, 68 brnd words, rnd, rnd2,
   randFixed, an opaque 0x68C0 block given by the caller) runs the GUEST order of native.md 4 steps 2-6 (keep config and
   names, grid-kind bits 14-15 at +0x3D0C; eiAbmParaGet 0x00a54860 only with battle status 0 and g_BtlExe 0; copy again;
   first strike; MsBattleLabelExe; the seed written in the MsBattleExe chain). MsBattleLabelExe always returns -1: check
   g_BtlExe. Refusals (in battle, 0x0112ca2c == 1, bad sizes, disarmed) return a reason code, never a panic. Test:
   record a battle with battle-tap's recorder (devsave 7, battle 6, virtual clock), feed its Start back, and the turn-1
   hash equals the recording's. This is the lane's first go/no-go: write the result in notes either way.
2. Load barrier (Ready/Go): re-arm g_BtlReadHold 0x0112ca64 before `next` in a 0x00783020 chain until Go; an event
   "barrier reached"; Go releases it. At the exact pass through status 0x16 (the mod's test: hold drained, debug wait
   off, message window and SEP transfer clear, no actor's hit-terminate flag) restore the full seed (ParityV1). Never
   call MsGetRamChrCTBbasic to predict it (it writes). NoGameOver: set 0x200 in 0x01326b48 at Go when the Start asks.
   Tests: a held barrier holds for N updates and releases on Go; the seed at the 0x16 pass equals the Start's.
3. Menu gate: a seat mask (local / remote / host-decided per actor 0..0x1B) set before Start. Chain TOSetBtlActiveChr
   0x0089bb10: for a remote-owned actor do not call `next` (the turn waits) and emit "menu point (turn, actor, owner)";
   a command already queued for (turn, actor) wins. Test with a 60 s hold on the virtual clock (PLAN risk 7: check that
   FFXU's battle UI copes; say what you saw).
4. Commands: outgoing, chain MsSetBtlCommand 0x00792d60 and only when the block pointer is the menu record 0x023cc040
   (gil 0x023cc038) copy the 0x48 bytes + gil into the ring as "local command (turn, actor, bytes, gil)". Incoming, a
   queued command (turn, actor, 0x48 bytes, gil) is applied by calling MsSetBtlCommand at the menu point; reject
   block[0] != actor or block[3] > 3. The plain command ("act on instinct": byte 0 = actor, +3 = 0, +0x10 = 0, gil 0).
   Tests: a recorded battle replayed from its Start plus its recorded commands gives EVERY turn hash equal on the
   virtual clock.
5. Fiend seats: for seated monsters clear actor +0xdf3 so MsCheckAutoInput gives them a menu point (native.md 5 says
   untested: test it); a seated fiend whose master left stays at the menu point until the host's plain command.
   Test: a monster seat reaches the menu point, takes an injected command, and the battle goes on.
6. Real clock under load: the item-4 replay again on the real clock while another process loads the box (stress-ng or
   a busy loop you start and stop by PID). B222 found real-clock runs drift under load: this is the second go/no-go.
   Record turn-by-turn equality and, at the first split, which hashed field differs.
docs: the "Drive" part of docs/multiplayer-battle-tap.md: each export, the order of operations, what is refused, the
two go/no-go results, what is NOT done (ParityV2 = mp-ai-stream; Lua = mp-battle-api; a live two-game battle).
Split point if time runs short: items 1-2 are one coherent branch; stop there and list 3-6 in items_not_done.
Tests: tools/native.sh build linux; tools/native.sh install-unity linux; tools/native.sh test; tools/native.sh clippy;
tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture (identical events disarmed); your battle_sync_*
tests; tools/unity.sh check (the C# partial compiles). Windows: tools/native.sh build windows and compare export lists.
Recordings contain a save block: keep them under .scratch, never commit them.
First edit within 20 tool calls; first commit (item 1) within 60 minutes.
