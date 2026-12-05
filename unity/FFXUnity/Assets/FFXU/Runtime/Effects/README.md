# Classic effects and cloth

The classic camera draws the FXDR main and DTT streams after transparent world geometry into the gamma target. DTT can sample a copy without reading its own attachment. FrameBuffer draws and the distortion grid sample that copy at the game's y-down UVs (v = 0 is the top of the screen). The copy is the full camera target. Flip V only where the copy's v = 0 is the visual bottom (`UNITY_UV_STARTS_AT_TOP` is off: OpenGL). On Vulkan the copy's v = 0 is the visual top; flipping there inverts the screen. ClassicPost then adds glow and decodes the image; after-post effects, capture fades, the distortion grid and filter slots run in that order before presentation/UI. As in gd-ffx's default path the grid samples the current image (no temporal smear), and the cross-fade and motion blur filter slots requiring frame history are not drawn.

FXDR reuses one ordered mesh and its staging buffers; CLTH reuses two capture frames and a float-texture atlas. The glTF primitive numbers select cloth vertices after skinning, and neighboring snapshots supply their world positions and weights. `FFX_NO_CLOTH=1` disables cloth; `FFX_CLOTH_DEBUG=1` tints vertices by their cloth displacement. The F9 frame view (B5's `FpsOverlay`) shows rolling effects and cloth CPU time and the most recent tick's managed allocation total (not total player or renderer allocations), read from `EffectsRuntime`; F1-F4 are the game's boosters and nothing here binds them.

Use the Linux player with `FFX_NO_STEAM=1`, an isolated display and `--documents` under `.scratch/`; see [the reference runner](../../../../../../docs/reference-oracle.md). `--selftest-effects --devsave=7` checks the owned save-sphere draw and moving, matched cloth. `--selftest-effects-battle --devsave=7 --shot=.scratch/battle-fx.png --shots=3` requests formation (3,0,0) and captures drawn effects during the fight. Use the usual `--shot ... --hold-shot --hold-update=...` for field pictures (use `--shot=PATH` syntax).

## Recreated effects (the replacement seam)

`Remaster/` holds FFXU's own versions of some of the game's effects, and the seam a mod uses to add more. The game
still runs every effect's logic, sound and timing; only the classic picture of a replaced effect is left out.

**Keys.** A replacement is registered with `EffectReplacements.Register(key, handler, setting)` under one of:

| Key | What it replaces |
| --- | --- |
| an effect's stable id, as `EffectView` gives it: `bsil00-fp15`, `magic-01e1` | every classic draw of that effect |
| `event-footstep-<surface>` (`EffectReplacements.FootstepKey`) | the walk effect of each step on that surface |
| `event-death` (`EffectReplacements.DeathKey`) | a battle actor's death effect |

**The handler** derives from `EffectReplacement`. For an id it gets `OnStart`, a `Tick` each frame with the anchor
(the centre of the skipped draws, interpolated between captures) and `OnStop`. For an event it gets `Accepts` as soon
as the game makes the event (no side effects: this decides whether the classic draws are skipped) and `OnEvent` when
the frames reach the event's update, with the character's transform and the event's position. Every call carries an
`EffectContext`: `Dt` and `Time` on the game's clock, the snapshot, the camera, and whether the target holds display
(gamma) values. One handler serves every instance of its effect, pools what it shows and must not allocate per frame.

**The game's clock.** `EffectClock` turns the update the views interpolate to into seconds (30 updates a second).
No new update means `Dt` is 0, so a paused game, a menu that holds the game and a held frame freeze every replacement,
and the game's speed setting carries them with it. Drive particles only from `Dt`, never from Unity's own time: that
is what makes a replacement the same at 30 and at 240 frames a second.

**Events** come from the native side (`native/include/ffx_unity_fx.h`, `fxevents.rs`): read-only hooks on the step
sound and walk effect, and on the battle starting a death effect. Each event has a serial; the draws of the game's
own effect for it carry the same serial in their owner word (`ffxu_fx_draw_owners`). `EffectDrawView.Build` asks
`EffectReplacements.Skips(id, owner)` per draw. `FootSurfaces` names what a step lands on from the ground's entry in
the game's effect table; entry 2 is sand (seen on Besaid's beach, not checked on other maps), and a level can
override an entry with `FootSurfaces.MapLevel`. A step on a surface without a name keeps the classic effect.

An update's draw owners are stored at its frame boundary, before its snapshot can be read (`fxevents::observe` is
registered ahead of the snapshots' observer), so a capture asked for by a snapshot's update always has them. When
that update is no longer kept, the game hands out its newest capture, which has no owners yet; `EffectDrawView` then
takes the capture of `ffxu_fx_owned_update` instead, and only while a replacement is on and an event was taken in the
last 600 updates. The events are polled again once the capture is chosen, so every event whose effect is in it has
been offered to its replacement. The foot-fall check fails if a capture is shown without owners or a draw is shown
of an event not yet offered (`EffectDrawView.FxOwnerMisses`, `FxEarlyDraws`).

The death event and its draw owners are proven in a kill watched in Unity (`--selftest-fx-pyreflies --devsave=7`:
both deaths taken, every classic draw of them skipped, none shown without an owner). A particle draw keeps its death's
owner for a moment after the death's unit has ended (`fxevents::Kept`). The walk effect's owners are proven on Besaid's
beach only.

**Switches.** `UserSettings.RemasteredEffects` is "Effects: Classic / Remastered"; `RemasteredPyreflies` and
`RemasteredFootsteps` switch one effect each. They are read every frame, so a menu can flip them while playing; what
is showing is killed at once. On the command line: `--fx-remaster=false`, `--fx-pyreflies=false`,
`--fx-footsteps=false`. The Graphics page's "Pyreflies: Smoke / Classic" (`UserSettings.ClassicPyreflies`, Smoke by
default; Classic under `--look=classic`) picks which pyreflies the Remastered look draws; `--pyreflies=smoke|classic`
overrides it for a run (`PyreflyLook`).

**The Smoke pyreflies** (`PyreSmoke`, `PyreFlight`, shader `FFXU/Remaster/PyreSmoke`) take a fiend's death (battle
actor 0x14 on): a flash, then twelve lights leave points of the fiend's body (`BodySampler`) one after another and
spiral up and away, each trailing smoke that stays where it was left. The smoke is a slice through swirling smoke
lit by a laser: braided strands of light that meet at the light and unwind as the smoke ages, faint caustic lines
and twinkling motes, all in thin-film colours; everything is computed in the shader, no texture. Every place is a
function of game time alone (trail points are made at exact multiples of `PyreFlight.Step`), so the picture is the
same at any frame rate and still while the game is paused. All of it is one mesh rebuilt on the CPU each frame
(ribbons facing the camera, a quad per light and per flash; nothing allocated) and drawn by `PyreSmoke`'s own pass
just after the Main effects. Sizes come from the camera's projection matrix, not its field of view (the game sets the
projection by hand), and a far fiend's lights fly at least a share of the view's height. Two things the ribbons
need: the half-width is capped by the turn as seen on the screen (wider, the inner edge folds into a fan), and
"across" reaches the shader times the half-width, divided there (a ribbon piece is a trapezoid; "across"
interpolated alone kinks at the triangles' diagonal, a saw-tooth at every trail point). The developer's sandbox,
`--no-game --fx-sandbox --fx-sandbox-smoke` (`FxSandbox`), replays a death with no game, with
`--fx-sandbox-clip=N`, `--fx-sandbox-bursts=K`, `--fx-sandbox-depth=D` and `--fx-sandbox-follow=K`.

**A mod's replacement**, in short:

```csharp
sealed class MyGlow : EffectReplacement
{
    public override void OnStart(string id, in EffectContext c) { /* take one from the pool, place it at c.Anchor */ }
    public override void Tick(string id, in EffectContext c)    { /* advance by c.Dt; id is null when not drawn */ }
    public override void OnStop(string id, in EffectContext c)  { /* let it fade in its own time */ }
    public override void Kill()                                 { /* everything off now */ }
}
EffectReplacements.Register("bsil00-fp15", new MyGlow(), "my-glow");
```

**Footprints** (`Footprints`, shader `FFXU/Remaster/Footprint`) are decals drawn by FFXU's own render pass: one
small box per print (at most 40, the one that ends first taken over), each pixel finding the ground behind it from
the scene's depth. The pass runs after the world's geometry and before the effects and the classic decode, into the
target the world was drawn to, so on the classic path the prints blend in gamma like everything else. The print's
shape, grain and relief are computed in the shader, with no texture, and it fades there from the effect clock, so a
live print costs one draw. The pass is enqueued from `Footprints` itself, only while a print is alive; under the
Classic look the pool is never made. (URP's `DecalProjector` and its Decal renderer feature were tried first and
dropped: that pass follows URP's own schedule and depth texture, not the classic world's passes, and the renderer
assets are shared with the classic path.)

Checks: `EffectReplacementTests` (EditMode: the registry, the skip, the switches, event decoding, the clock, no
allocation per frame); `PyreSmokeTests` (EditMode: the flight, the same trail at 30, 60 and 144 fps, the hook's
fiend-only take, no allocation per frame, the setting and its override); `--selftest-fx-footsteps --devsave=7` and `--selftest-fx-pyreflies --devsave=7` on the real
game, with `--shot-dir=`, `--fx-fps=N`, `--fx-expect-classic` (under `--look=classic`: nothing taken, nothing
skipped, no footprint pool) and `--fx-list-quads` (where each small classic draw falls in the pictures).
