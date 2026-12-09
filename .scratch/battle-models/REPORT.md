ready c6e5faf8

# B191 battle-models

## 1. Ipiria idle vertices (class fix)
**Cause:** the game mirrors bones between updates (Ipiria m023 tail elements 107-110). FFXU lerped the signed scale through
zero, so the vertices pinched to a point. **Fix:** poses of opposite hand snap to the nearer one:
`Runtime/PoseJobs.cs:57-63`, `Runtime/StateView3D.cs:1600-1605`. Tests: `MirroredBoneBlendTests`.

**Clips** (60 fps, 8 s): `.scratch/battle-models/clips/{before,after}-{rem,cla}-x{1,2}.mp4`.
**Full counts** (uncapped, `SpikeCensus.cs:60,81,232,267`). Same commit; old blend → fix; drawn faults (game-hidden + own):
Rem×1 70 (22+48) → 19 (19+0); Cla×1 77 (33+44) → 2 (2+0); Rem×2 174 (34+140) → 8 (8+0); Cla×2 165 (33+132) → 38 (38+0).
Blending's own faults go to **0**; the faults left are on elements the game itself hides.

**Census** (224 battles, 300 models, `census/one/provenance.tsv`):
- PASS 216. SKIP 6: no monster model (82-0-3, 93-22-1/3/4/5/6); new `SpikeCensus.Verdict`, with a test.
- Pre-existing failures:
  - 71-0-0: unported native 0x00638f50.
  - Sin 82-0-1: not a regression. Scripted; it doesn't end on build 111 either (update 570, `census/sin111/`). The census
    run saw 30 updates (rule >30); lane reruns PASS 2/2, 57 updates (`census/sinlane/`).
- Class: 11 models mirror bones (m022-m027, m034, m239, m245, m296, m298), with 24-260 switches each. Mirror faults: 0.
- The 10 battles with drawn faults, rerun with split counters (`census/split/`): 11 faults, 9 game-hidden, 2 other (m140
  turn faults in 76-0-0, same hand; a follow-up).
- Provenance: x-left ran 194 on 9685958e, x-boss 30 on build B (stamp-checked), none on old-blend build A. One `.run` per
  battle; reverse runners stop at the first forward `.run`, so none is counted twice.

## 2. Multi-part portraits
**Cause:** Sinspawn Gui's head is 0.5 units on a 186-unit body, so its portrait was blank. **Fix:** a part under 5% of its
body is pictured on the body, at the part's anchor: `BattlePortraits.cs:975, 1772-1830`. The self-test needs only listed
battlers (`PortraitSelfTest.cs:215-249`). Results: 7 of 8 PASS (Gui, Tanker, Tros, Geneaux, Sin's Fin, Echuilles, Ammes);
Ultima and Yojimbo never opened a command window. Pictures: `pics/27-0-0-*.png`, `pics/mp/*/`.

## Checks
- `check` OK; EditMode `Battle|Portrait|Ctb|Anim|Multipart|MirroredBone|SpikeCensus|PoseSelfTest` 277/277.
- Sweep 7 15 27: 3/3 PASS, exact, worst 9.2/255.
- Cost (x-left, exclusive, mean/p95): main 4.49/6.04 ms, render 1.17/1.61, GPU 3.28/3.67; one sign compare per bone.

## Owner check
Ipiria fight (Mi'ihen) at ×1 and ×2, both looks: the tail doesn't pinch. Sinspawn Gui: the head has a CTB portrait.

## Lua
None touched.
