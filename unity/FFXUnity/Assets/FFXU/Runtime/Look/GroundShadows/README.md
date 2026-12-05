# Soft character ground shadows (lane B57)

Soft, light-aligned ground shadows under visible nearby characters in **Classic**, and in **Remastered** while
Settings › Graphics › Shadows is **Off**. In Remastered with Shadows **Low** or **High**, this pass is removed from
`LookPasses` so the landed real-time shadows (`Runtime/Look/Shadows/`) draw with nothing extra on top.

## How it works

- **Draw rule** (`GroundShadowRule.ShouldDraw`): active whenever `ShadowSettings.Effective(setting, forceClassic) == ShadowLevel.Off`
  and characters are not hidden (`--hide-actors`, used by the map-only developer-save sweep) or suppressed (`--no-blob-shadows`).
- **Casters** (`GroundShadowRule.ShouldCast`): up to 24 nearest visible unattached characters (party, monsters, NPCs,
  aeons) within 450 game units of the camera, smoothly faded from 340 to 450 units.
- **Shape & projection** (`GroundShadowRule.BuildShape`, `FfxuGroundShadow.shader`): each frame after actors are posed,
  a 5-part silhouette (left/right feet, pelvis, torso, head) is extracted from the live posed skeleton (with bounds
  fallback for unskinned actors) and drawn as one tight, light-oriented decal volume box at
  `RenderPassEvent.BeforeRenderingTransparents`. The fragment shader reads the active scene depth buffer to conform to
  sloped and uneven ground, evaluates analytical soft capsule shadows along the room's key light (`ShadowRule.For`) plus
  grounded foot-contact AO, and rejects vertical surfaces and the character's own legs/boots via screen-space normals and
  a slope-aware cone test.

## Checks

```bash
# Classic stills (on vs off) and 60 fps walk clip on Besaid beach (devsave 7)
--look=classic --devsave=7 --assume-focus --language=en --selftest-ground-shadows --gs-walk=6

# Remastered stills (Shadows Off vs Shadows High)
--devsave=7 --assume-focus --language=en --selftest-ground-shadows

# Classic cost measurement (uncapped, --exclusive on test-box)
--look=classic --devsave=7 --assume-focus --language=en --selftest-ground-shadows --gs-skip-stills --gs-cost=12
```
