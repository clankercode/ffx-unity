land with follow-ups

# B513 face-shadow-stripes: lead review (2026-12-17)

Reviewed `git diff ffxu-dev...0f6b57adc` (7 files, +191/-2) plus REPORT 32d03fba1 and its pictures.
Reviewed by the lead: the Opus slots were full (4/4) and glm-5.4 is paused for peak hours.

## Findings

- **Cause is measured, not guessed.** URP's `InterleavedGradientNoise` in `PickSamplePoint` (URP
  `ShaderLibrary/SSAO.hlsl:199`, called once per tap with the tap index) aliases to a 9.69 px diagonal.
  The predicted frequency (0.09025, -0.05010) matches the measured cheek (0.0905, -0.0500). Changing the
  shadow bias, the shadow resolution and turning off directional shadows did not remove it; only turning
  off SSAO did.
- **The fix is narrow.** `StableSSAO.shader` replaces only the per-tap phase with a stratified pattern
  (4x+7y mod 16 plus a per-tap hash), the same for every frame. Its scope is the URP header include.
  It keeps URP's estimator, radii, blur and composite passes (`UsePass` by name). It is wired in through
  the URP global settings' persistent SSAO shader resource. It covers every receiver, not just faces,
  so it fixes the whole class.
- **The upgrade seam is guarded.** `ShippedSsaoDoesNotProjectAnInterleavedGridOntoFaces` builds the real
  feature material. It checks the shader name, that the shader compiles, and that the pass count and pass
  names match URP's stock shader by index (URP picks passes by index). Our `SSAO.hlsl` has only the one
  `InterleavedGradientNoise` use, at l.199.
- **The pictures are right:**
  - `cheek-3x.png`: the AO-only residual has diagonal stripes before and none after (high-pass SD
    .48 -> .27).
  - `pairs.png` covers Tidus Vulkan and OpenGL, Yuna and Lulu.
  - `deck.png` is Classic vs fixed Remastered, labelled "not the reported cutscene".
  - `ground.png`: foot contact AO kept (14.19 -> 14.36).
- **Cost and gates:** frame time is flat (Besaid, exclusive x-left run). Full EditMode 5801/0/41,
  sweep 3/3. The held 120-frame clip at 58 fps shows zero cheek change.
- **Licence:** `THIRD-PARTY-NOTICES.md` credits the Unity Companion License for the included URP
  headers. No package source is bundled.

## Follow-ups

1. The owner should recheck the exact cinematic they reported. The lane used developer save 106 with
   the model-detail camera, not the owner's shot.
2. On a URP upgrade, recheck the `PickSamplePoint` noise call. The test catches a changed pass order
   but not a changed noise call site.

## Implementer quality (gpt-6.3-astra)

What it got right:
- It proved the cause by frequency match and by ablating every other suspect.
- The fix is minimal and leaves URP's pipeline alone.
- The guard tests the real material rather than a mock.
- Pictures are labelled, and the report is honest about what is not the owner's exact scene.
- It retook the held clip on a box to itself instead of presenting an 11 fps run.

What it missed: nothing found.
