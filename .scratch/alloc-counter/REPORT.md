ready 4c223bb7

Census (8 MiB planted; `--selftest-alloc-counter`, editor in PlayMode). Delta/growth in bytes:

| method | Linux Mono player | Linux IL2CPP player | editor |
|---|---|---|---|
| profiler `GC Allocated In Frame` | invalid (non-dev) | invalid (non-dev) | valid: 184 baseline, 8,392,148 planted |
| `GC.GetAllocatedBytesForCurrentThread` | 0 | 0 | 0 |
| Boehm `GC_get_total_bytes` | 8,388,656 | 8,388,656 | 8,388,736 |
| `GetMonoUsedSizeLong`, collector off | 8,392,704 | 8,392,704 | unavailable: editor refuses `GCMode` |
| `il2cpp_gc_get_used_size` (IL2CPP only) | n/a | 8,392,704 | n/a |

`Runtime/Debug/AllocCounter.cs` returns a cumulative total or -1, never a fake 0; success calls do not allocate. It uses Boehm in the editor/Mono player and a direct `__Internal` P/Invoke into IL2CPP's linked Boehm in GameAssembly (no reflection, IL2CPP-safe). `NotMeasurable` is the report text. The hidden selftest passed in both players at 8,388,656 vs 8,388,608 planted.

All runtime users now bracket it: FpsHud, FpsOverlay, EffectsRuntime, BenchTest/BenchSamples, FormationSelfTest, ShopSelfTest, EffectsTest, HotkeyCaptureTest, BattleUiSelfTest, BattleCameraSelfTest, BattlePortraits, Spoils3DSelfTest, FxSelfTest, LookTest, IntroFireSelfTest, FoliageSelfTest, LiveLook, BattleHudView, RagdollDirector, ClickToMoveController, MapView, ModRuntime, ModsSelfTest and PcMenuMeasurements. PcMenuMeasurements keeps its collector-off window only for live heap growth, which cumulative allocation cannot measure (reclaimed memory).

`--shot --loadpack` captured the 3D title map: it satisfied the old readiness test while the save was loaded, before the game entered the saved map. The fix waits for the startup pack to finish, title map 0x17 to be left, load/hold flags to clear, `World.Fading` false and the black cover gone. The developer-save-7 pack now shows `/map/bsil/bsil00/` with 11 models/73 objects (mean RGB 131.6/129.6/107.2; 99.3% nonblack).

Results screen (`--selftest-drops-3d --devsave=79 --battle=17,0,1 --drops-3d-cost`, x-left hidden): GC 162.351 B/frame spoils off, 162.644 on (4152/4260 frames). `--bench=besaid --devsave=7`: `gc_alloc_kb_per_frame` 0.629 (0.6 KB/frame).

Checks at e0a9f036: `tools/unity.sh check` pass; EditMode AllocCounterTests 3/3; PlayMode census 1/1; Mono and IL2CPP selftests PASS; `tools/xleft.sh sweep 7 15 27` 3/3 exact (means 9.282/6.897/6.667); drops cost PASS. No owner saves used. Evidence is in `.scratch/alloc-counter/evidence/`; both boxes' run folders are cleaned. Non-Linux builds report not measurable rather than 0.