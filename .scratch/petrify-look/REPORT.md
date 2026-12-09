ready 1b79f318

## Cause & fixes
The HD game draws Petrify by calling `graphicEnableHSV` (`0x0064_0100`) and `graphicSetHSVParam` (`0x0064_3340`) on `Ch+0x830` (switching `PhyreChrLitShader` to `HSVPass` with `hsv_scale`) alongside `BtlChr` stone (`+0xdce != 0` or `+0x606 & 4 != 0`) and `g_EtChr +0x17 & 1`. FFXU never observed those HSV calls or battle stone flags, so petrified fighters froze in full colour.

Fixes (stayed in Rust/C#/HLSL rather than Lua: read-only native memory/hook observation, character/chunk URP shaders, and GPU-instanced shatter physics):
- **Native read-only observer:** `native/ffx-unity-core/src/actor_hsv.rs:160-325`, `abi/actor_hsv.rs:1-27`, `game.rs`, `native/include/ffx_unity_actor_hsv.h` — hooks `graphicEnableHSV`/`graphicSetHSVParam` read-only, merges with battle-only `BtlChr`/`g_EtChr` stone flags, prunes stale instances, and exposes `"AHSV"` via `ffxu_actor_hsv`.
- **Both looks + Remastered stone surface:** `Assets/FFXU/Interop/FfxGame.ActorHsv.cs`, `Runtime/ActorStoneLook.cs:147-370`, `Runtime/Shaders/PetrifyStone.hlsl:10-156`, `Runtime/Shaders/ClassicSurface.hlsl:288-307`, `ClassicCharacter.shader`, `ClassicCloth.shader`, `StateView3D.cs:399,1705-1925,2545` — restores exact game `HSVPass` in Classic & Remastered; adds Remastered rough/grey/lightly-cracked procedural limestone (0 cost when `stoneW == 0`), smooth game-clock in/out transitions (0.38s/0.22s, ×1/×2/×4), held-prop inheritance in Remastered only (Classic stays per-instance faithful), immediate clear on cure/battle-end/pool, and `--no-petrify-look`.
- **Shatter crumble & guards:** `Runtime/Effects/Remaster/StoneCrumble.cs`, `RemasterRuntime.cs:35-156`, `Resources/FfxuStoneChunk.shader`, `RagdollDirector.cs:305,312`, `PartyHairRuntime.cs:171`, `BattleModel.cs` — keeps the game's shatter VFX intact, adds a 144-chunk instanced 3D rock crumble in Remastered on `FxEvent.Death(DeathKind==7)`, freezes party hair, and prevents ragdolling on shatter.
- **Tests & docs:** `Tests/EditMode/PetrifyLookTests.cs`, `SelfTests/PetrifySelfTest.cs`, `SelfTests/BenchTest.cs`, `Effects/README.md`, `docs/dev-tools.md`.

## Pictures (`.scratch/petrify-look/shots/`)
- **Party (Djose Highroad `--devsave=45 --battle=30,0,4`):** `petrify-party-{before,before-closeup,remastered,closeup-remastered,classic,closeup-classic,cured,shatter-mid,shatter-rubble}.png`
- **Monsters (Besaid `--devsave=105 --battle=6,0,0`):** `petrify-monster-{before,classic,classic-shatter,remastered,remastered-shatter}.png`

## Checks & cost
- `tools/native.sh clippy`: 0 warnings; `tools/native.sh test`: 465/465 unit + all game-gated integration tests PASS (0 failed, 0 skipped).
- `tools/unity.sh check`: `FFXU compile ok`; `tools/unity.sh test EditMode "Battle|Status|Petrif|Material"`: 223/223 PASS (8/8 `PetrifyLookTests`).
- Live checks (`x-boss`, 0 log-scan errors): party petrify + Soft cure PASS (`peakWeight=1.00, midRamp=True, cureMidRamp=True`); party shatter PASS (`bursts=1, peakChunks=48, ragdoll=False`); monster Remastered PASS (`bursts=2, peakChunks=96`); monster Classic & Before PASS (`observed=2, bursts=0`); ×2 & ×4 speed PASS (`midRamp=True, peakWeight=1.00`).
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS (`7: 9.207`, `15: 6.896`, `27: 6.681`; median/worst `6.896/9.207`).
- Cost (`--exclusive` x-left, RX 5700 XT Vulkan, 1861×1024, Remastered, Djose `--battle=30,0,4 --bench-wait-petrify`, petrified fighter on screen, mean/p95 ms):
  - `--no-petrify-look` (196.6 fps, 623 draws, 1.0 KB GC/f): work `4.70/6.32`, render `1.42/1.82`, GPU `3.45/3.89`. `GPU during the run: others 0.5% on average, 1.1% at most (05:18:42 gnome-shell:1.1), over 30 samples; GPU busy 59% on average; shader clock 800-1940 MHz, memory clock 100-875 MHz; box CPU busy 29% on average, 33% at most`
  - B193 ON (197.0 fps, 622 draws, 1.0 KB GC/f): work `4.74/6.55`, render `1.37/1.79`, GPU `3.45/3.92`. `GPU during the run: others 0.5% on average, 1.2% at most (05:10:11 gnome-shell:1.2), over 30 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 28% on average, 34% at most`

## Leftovers & owner check
- Left in `.scratch/petrify-look/`: `PROMPT.md`, `REPORT.md`, `shots/` (14 cited PNGs).
- **Owner check:** Fight Basilisks on Djose Highroad (Remastered & Classic, ×1/×2/×4): Stone Gaze turns a party member smoothly into rough cracked grey stone (flat game grey in Classic), Soft/Esuna clears it smoothly, shattering crumbles into stone pieces alongside the game effect (no ragdoll), and Petrify Grenade on Besaid fiends turns them to stone and crumbles them cleanly.
