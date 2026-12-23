# B611 mp-battle-api: `ffxu.battle_sync`, shared battles for mods (mod API 61)

Owner request, 2026-12-23: two-stage FFX multiplayer; co-op and "one player controls the fiends" come first. This is stage 1
and the last API lane before the co-op plugin. Size L, with a split point.

Stack on `lane/mp-battle-drive` (B606). Merge `lane/mp-save-borrow` (B601) once the lead says its review passed; the two
conflict in `native/ffx-unity-core/src/game.rs`, keep both sides. Common rules: `.scratch/mp-plan/COMMON.md` in the main tree.

## What is known

- The design is `.scratch/mp-plan/PLAN.md` 2.1 (gates) and 2.7 (every call, the events of `poll`, the native checks). Follow
  it; where the native lanes turned out different, follow them and say so.
- `docs/multiplayer-battle-tap.md` ("Drive", "For mp-battle-api" in B606's report) and `docs/multiplayer-save-borrow.md` say
  what the native exports do and what they leave to the caller.
- `mp-net` (API 56) has the pattern for a manifest key plus a player switch: `net = true` and "Allow network mods".
- The Start's layout: the desktop mod's `docs/design.md` and `docs/start-vectors.json` in `/data/ff33-wt/mp-main`, read only.
  That repository has no licence: implement from the document and the vectors, never from its source.

## Do

1. **Start codec in C#** (`Runtime/Modding/Net/StartCodec.cs`): strict, against every case of `start-vectors.json`, read from
   its own location at test time. It holds a 26,816-byte block, so it is not Lua. A wrong length, count or rule byte is a
   refusal with a reason.
2. **Gate and owner:** `shared_battle = true` in `mod.toml`, refused without `net`; covered by the "Allow network mods"
   switch; one mod at a time holds the battle, and it is released when the mod stops, fails or reloads.
3. **The battle calls** of 2.7, without the two fiend calls: `supported`, `acquire`, `release`, `arm`, `set_seats`,
   `start_message`, `read_start`, `apply_start`, `go`, `command`, `plain`, `poll`, `status`, `abort`. **This is the split point.**
4. **Fiend calls:** `bs.fiend(actor)` (moves with id, name, MP, usable, scope; legal targets) and `bs.fiend_command`.
5. `docs/modding.md`, section "API version 61", between 60 and 62, with an example that a test runs.

## Rules that must hold

- **No guest battle without a borrow.** The native drive writes over the live save block and does not keep it. `apply_start`
  must be impossible to reach without a successful borrow, checked natively or in one place that every path goes through.
- **Peer data is hostile.** Check length, actor equals `block[0]`, group count at most 3, command and target ranges, seat is
  remote, turn at most 1024 ahead, and that the label exists. Fuzz the codec and the commands.
- **The player is never trapped.** Nothing native limits the wait at the barrier or a menu point, so this layer needs a way
  out that works without the mod: mod stopped, link lost, Esc menu, load, title. Then the seats fall back, the battle ends
  alone, and a guest has its own block back.
- While a shared battle runs: speed x1, no simulation pause, save writers refused. Refuse to arm while another mod or a cheat
  changes battles (smart-autobattle, the enemy editor, file mods), and name it in the reason.
- No call takes an address, an offset or raw bytes to write.

## Checks

`tools/native.sh` build, install, test and clippy; `tools/unity.sh check`; `tools/unity.sh test EditMode` with
`BattleSync|ModNet|ModManifest|Modding` and the guards. One test per way out, each comparing the guest's whole block.

## Not this lane

ParityV2 (B612), encounters and warp (B614), overdrives (API 64), any plugin Lua, a live battle between two games.
