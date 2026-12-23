# B612 mp-ai-stream: monsters choose from their own random stream in a shared battle (ParityV2)

Owner request, 2026-12-23: two-stage FFX multiplayer. Stage 1, native only, no Lua API number. Size S to M. Stack on
`lane/mp-battle-drive` (B606). Common rules: `.scratch/mp-plan/COMMON.md` in the main tree.

Why: monster scripts and the game's own cosmetic draws share one random word. Two games that draw a different number of
cosmetic values then choose different monster moves and split. With ParityV2 the monsters draw from a private stream
seeded by the battle's Start.

## What is known

- `.scratch/mp-plan/native.md` 8 and `mod.md` 4.9 give the generator, the seed (the Start's brnd[2], taken at the 0x16 pass)
  and the rule for who draws privately: worker +0xae low nibble 3, and its index +0x2e is that file's signal-0x3D worker.
- Both notes say FFXU cannot hook the two script randoms. That is out of date: B598 `mp-native-routes` routes them through the
  hook table (`native/ffx-unity-core/src/battle_routes.rs`, landed). Check that the hook can also tell WHICH worker asked. If
  it cannot, say what is missing before building around it.
- Vectors: `parity-v2-vectors.json` in `/data/ff33-wt/mp-main/docs` (`random16`, `random`, `randomSequence`, `actionWorkers`,
  `drawTest`, `battle_hash`). Read them from there at test time. That repository has no licence: use the document and the
  vectors, never its source.

## Do, one commit each, test first

1. The generator, against `random16`, `random` and `randomSequence`. Pure code, no game needed.
2. The rule for who draws privately, against `actionWorkers` and `drawTest`.
3. The hook in a driven battle: seed at the 0x16 pass, private draws only for those workers, only while the Start's rules
   carry ParityV2. The stream ends with the battle, on every way out.
4. The state hash under ParityV2, against `battle_hash`.
5. The replay test of B606 with the rule on, on the virtual clock and on the real clock under load, in a battle whose
   monsters really choose at random. Show that they do: the same battle from another seed must differ.

Own `native/ffx-unity-core/src/battle_sync/ai_stream.rs` and its test. In B606's files, add only the call sites.

## Checks

- With ParityV2 off or the tap disarmed nothing changes: `fast_paths_battle_ab` events byte-equal.
- `tools/native.sh` build, install, test, clippy; `tools/unity.sh check`. Vector tests that find no file say "skipped" and why.
- `docs/multiplayer-battle-tap.md`: a "ParityV2" part with the rule, what turns it on, and what was measured.

## Not this lane

Advertising the capability to other players (the co-op plugin decides), Lua, recordings of the desktop game (B613).
