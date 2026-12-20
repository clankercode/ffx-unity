# Classic effects and cloth

The classic camera draws the FXDR main and DTT streams after transparent world geometry into the gamma target. DTT samples a resolved single-sample copy (`EffectRenderPasses.Copy`, MSAA resolved) without reading its own attachment. `EffectRenderPasses.GeometryPass` queries the copy's live `RenderGraph` `TextureUVOrigin` (`ctx.GetTextureUVOrigin(p.Copy) == TextureUVOrigin.BottomLeft`, packed into `_ffx_fb_params.w` via `FrameBufferSample.Bind`) rather than guessing from `#if UNITY_UV_STARTS_AT_TOP`, because URP's intermediate render-target copy is bottom-left on Vulkan just as on OpenGLCore. The distortion grid's captured UVs are y-down (`v = 0` is the visual top, flipped by `ffx-host`), so `ClassicScreenEffects.shader` flips V only on OpenGL (`!UNITY_UV_STARTS_AT_TOP`, where the copy's `v = 0` is the visual bottom). By contrast, FXDR `FrameBuffer` draws carry distinct FFX UV conventions by shader form (`_Form`): `KeDttSpr`/`KeDttMdl` (`_Form == 11`, `VSP_DTT_SPECIAL`, in either `PassMain` or `PassDtt`) carry y-up screen-space UVs in the game's 16:9 frame (`v = 0` visual bottom) and `ClassicEffect.shader` recovers each vertex's distortion offset against `StateView3D.GameViewProjection`, scales it by `Viewport.LayerScaleX/Y` with `vSign = copyBottomLeft ? +1 : -1`, adds it to `GetNormalizedScreenSpaceUV`, clamps within half a copy texel, and clamps PS2 full-opacity `2 * i.c.a` (`0x80` = `128/255` -> `1.00392`) via `saturate` without discarding; noise-blur (`_Form == 9`) is y-up 1:1 clip-space; screen-filter (`_Form == 10`) is y-down 1:1 clip-space; and model-segment `FrameBuffer` draws (`0xd00`/`0x1a00`, `_Form == 0`, such as Shiva's ice shards) carry direct authored y-down 16:9 UVs (`v = 0` visual top), scaled by `Viewport.LayerScaleX/Y` around `(0.5, 0.5)` and V-flipped whenever `copyBottomLeft`. That keeps fire, magic, water and summon reflections upright and aligned at every API (Vulkan, OpenGLCore), aspect ratio (16:9, 21:9, 4:3, portrait), render scale, upscaler, MSAA mode, `EffectBlend` frame and camera mode, with a safe local fallback when behind the game camera. For non-quad triangle meshes (`EffectBlend.Group` groups by 4 only for quad batches, keeping triangle meshes whole), `EffectBlend.TrianglesScrambled` withholds interpolation across updates when backface-cull compaction shifts or pops triangles from zero-area tail slots so meshes such as Shiva's crystals, Anima's portal/DTT meshes, and Yojimbo's reflection cone never smear across screen. ClassicPost then adds glow and decodes the image; after-post effects, capture fades, the distortion grid and filter slots run in that order before presentation/UI. As in gd-ffx's default path the grid samples the current image (no temporal smear), and the cross-fade and motion blur filter slots requiring frame history are not drawn.

FXDR reuses one ordered mesh and its staging buffers; CLTH reuses two capture frames and a float-texture atlas. The glTF primitive numbers select cloth vertices after skinning, and neighboring snapshots supply their world positions and weights. `FFX_NO_CLOTH=1` disables cloth; `FFX_CLOTH_DEBUG=1` tints vertices by their cloth displacement. The F9 frame view (B5's `FpsOverlay`) shows rolling effects and cloth CPU time and the most recent tick's managed allocation total (not total player or renderer allocations), read from `EffectsRuntime`; F1-F4 are the game's boosters and nothing here binds them.

**Growth hold, blend withhold and UV validity (B248 review, lanes B261 & B267).** When a game effect draw grows mid-update (same key, n-th draw, same texture, within `GrowthHold.MostApart` = 4 updates), its newly added tail slots can carry leftover memory before the game writes them. `GrowthHold.Apply` stamps `Draw.HeldVertices` once on each newly decoded capture before any consumer runs, so drawing paths (`EffectDrawView.Build`, always-1x `AtOne`, `FallingWaterShapes`, `Ui2dOverlay`, `FireScreenProbe`, `PyreflyCardTracker`) and measurement/detection readers (`FireDetector`, `WeaponFireTracker`, `ScreenFadeView`, `FallingWaterPlace`, `FieldPyreflies`, `FireRuntime`, and effect probes/self-tests) all read `Draw.VisibleVertices` for that one update; whole `Draw.Vertices` stays only for decode, `GrowthHold`, blend pairing, copies, raw capture census (`CensusDraws`), and raw paired index/vertex JSON dumps. `GrowthHold.WithholdHeld` marks the held tail slots unblendable (`GrowthHold.NeverBlend`) in both `EffectBlend` and always-1x `AtOne` states, so the next capture (same whole vertex count) blends only the old slots and starts the new slots cleanly. `EffectDrawView.UvSet` (`|UV| < UvLimit`, 64) applies only to textured draws (`Look.Textured`): untextured draws (save-sphere halos, Thunder Plains rain streaks and lightning bolts) never write UVs and `ClassicEffect.shader` does not read them.

**Undrawn vertices are never blend starts (lane B479).** A draw can also lay out new slots inside its old vertex count: kami04's mist sheets (14400_19, 192-352 vertices, the whole view) add a row of columns every second or so, and for an update or two those slots hold leftover memory (UV ~198/-58, colour (0,1,0.125,1)). Nothing grows, so `GrowthHold` holds nothing; `Build` drops those triangles because a corner's UV fails `UvSet`, so the update itself looks right. But `EffectBlend.Begin` kept the whole capture, and the next one (written, alpha 0.004-0.03) matched it and blended the row in from alpha 1: one frame of full-view green and violet bands. Checking UVs alone was not enough: some leftover corners hold UVs in range ((0,-16), (0.25,0.25)) beside an unwritten one. `GrowthHold.WithholdUndrawn` marks every vertex that no primitive `AppendPrimitives` would draw uses (same flags, UV and ground-special rules) as `NeverBlend` in the kept `EffectBlend` capture and in always-1x `AtOne` states. `--keep-unset-colours` keeps everything, as in Build; `--fx-blend-unwritten` turns it off for before/after runs.

**The sins02 cloud flash is the same class (lane B405).** The Sea of Sorrow cloud puffs (13824_19, 192-vertex SrcAlpha draws) keep both their vertex and index counts while their indices move between slots: a quad no index uses holds leftover memory (alpha 1, UVs that may be in range, a point ~170 units off), and the next update draws it as a new puff at alpha 0. Before B479 the blend faded it in from the leftover, a straight-edged bright quad for a frame or two, worse at x4 (more new slots per drawn frame). `WithholdUndrawn` covers it because it tests index coverage, not the UV or vertex count; `CloudSlotNoIndexUsesIsNotBlendedFromWhenItIsDrawn` pins the shape. The dev self-test `--selftest-cloud-flash=OUT` (`CloudFlashSelfTest`, devsave 109) counts drawn quads blended from a start at least 0.9 alpha brighter (`EffectDrawView.FlashQuads` HotStarts) and fails on any; `--fx-blend-unwritten` brings the flash back for before/after runs.

**Pair cross-fades are drawn whole (lane B296).** Some flipbook sprite batches cross-fade frames by drawing each quad
twice, in adjacent slots, at the same place with the same colours. The Bevelle waterfall-foot splashes (bvyt00
`fp2-4`/`fp9-12`, bvyt10 `fp1-3`, texture 13888) do this, so their draw size cycles 32 → 60 → 36 → 64 vertices.

Holding each growth drew only 32 of 60, or 36 of 64, on every other update. The splash light swung by a median 92%
from one update to the next. Drawn whole, the swing is about 2%. The holds flashed in both looks.

`GrowthHold.PairedQuads` now draws a growth whole when every new quad sits on its neighbour quad (within 2% of the
quad's size) with exactly equal colours. Stale B248 slots never pass, because their colours differ from their
neighbour's. `--fx-hold-last-only` turns this off as well.

**Carried-over ring-buffer quads and own-camera field effects (lane B393).** Ring-buffer particle emitters
(`pppDrawShapeField*`, `pppDrawShapeCamera*`) emit active slots in slot order; when a new particle spawns into an
earlier free slot before an expired slot retires (such as `bika03-fp15` cycling 56 → 60 → 56 vertices every 10 updates),
already-live quads shift up by +4 vertices into the tail. Holding that tail hid a full-brightness sand cloud for one
update every spawn cycle in both looks. `GrowthHold.CarriedQuads` keeps zero-allocation per-quad summaries of each quad draw's drawn vertices (skipping
`LineList` and non-quad triangle meshes) and draws a growth whole when every new tail quad matches a distinct previously
drawn quad 1-to-1 in size (±8% per update, capped at 25%), position (within max 12% of size or 1.5 u per update, capped
at 36%), and corner colours (±0.025 RGB, ±0.12 alpha per update capped at 0.35, allowing gradient-alpha quads with at
least one non-zero alpha corner); stale B248/azit03 slots and brand-new tail particles stay held, and
`--fx-hold-last-only` turns it off. For own cameras
(Third, First, Free), `CameraModes` supplies the drawn camera's field-space view matrix (`CameraMath.BuildFieldViewMatrix`)
to `vfx_cull` (`ffxu_fx_set_own_camera`), which substitutes it into `g_pppCameraMatrix` (`0x0230ff60`) strictly inside
`pppFpLoop` (restoring `g_pppCameraMatrix` and `g_pppFillMatrix` on return, and leaving Game camera untouched). Camera-
attached shells (`pppDrawMdlCamera*`, `pppDrawShapeCamera*`, `pppDrawRain*`, `pppDrawMdlInf*`), billboards, and
`drawMdl` flag `0x10` CPU winding tests then follow the drawn camera instead of floating around the invisible game
camera. `--no-own-vfx-camera` disables this override for A/B comparison.

**Flickering lights at 1× (lanes B43, B331; `AlwaysAtOne.cs`, `FlickerLightClassifier.cs`, `EffectDrawView.AtOne.cs`).** Above 1× while Settings › Game › "Flickering lights at normal speed" (`AlwaysAtOne.On`, `--always-1x`) is on, `EffectDrawView.AtOne` plays flickering lights and hand-listed falls at 30 ticks/s on the wall clock via `AtOnePlayhead` with GPU shader blending (`_ffx_fx_t` via `MaterialPropertyBlock`, uploading `_atMesh` once per 30 Hz state bracket) and 0.2 s cross-fades across segment jumps. `FlickerLightClassifier` runs zero-allocation on each decoded capture (`EffectOwners.PlacedByMatrixAt` filters out `0x10f` actor-attached and script-placed effects such as Save Spheres and Cloister pedestals, `AlwaysAtOne.IsFieldProgram` excludes `magic-*` battle spells and unowned draws, `FrameBuffer`/`VideoTexture` programs and far-coordinate/zero-size draws are disqualified, and flat horizontal water sheets `> 80 u` plus UV-scrolling/drifting flat water ripples are rejected while static-UV table light pools stay in) and qualifies any static map field program whose additive light draw (fixed vertex count, stationary centroid/size, mean per-vertex luminance) or compact stationary additive emitter (`<= 32 u`) loops in emitted brightness (`MinSamples = 10`, `MinReversals = 2`, `MinCv = 0.06`, `MinEffCv = 0.035`, `MinPeakSwingRatio = 0.15`). In `Build` and `AtOneTakeAt`, Remastered falling-water, underwater overlay, whole-ID `EffectReplacements`, and per-draw `EffectDrawFilter` (`FieldPyreflies`) keep priority ahead of `AtOne` so replaced fires/water/pyreflies never double-draw and F7 Classic↔Remastered toggles stay clean.

Use the Linux player with `FFX_NO_STEAM=1`, an isolated display and `--documents` under `.scratch/`; see [the reference runner](../../../../../../docs/reference-oracle.md). `--selftest-effects --devsave=7` checks the owned save-sphere draw and moving, matched cloth. `--selftest-effects-battle --devsave=7 --shot=.scratch/battle-fx.png --shots=3` requests formation (3,0,0) and captures drawn effects during the fight. Use the usual `--shot ... --hold-shot --hold-update=...` for field pictures (use `--shot=PATH` syntax).

## C# cloth (lanes B194, B208, B241, B242; `ClothFallback.cs` / `ClothFallbackJob.cs`)

When a cloth surface has no segment in the game's CLTH frame, the C# cloth drives it. That happens to a character
the game hid for its own camera (own camera modes draw it; `Ch_UpdateClothHideFlag` then skips its cloth), and to
the eight high-detail parts with no `c00x` match. The C# cloth is a position-based cloth on the surface's own mesh:
pins are vertices with COLOR_0.r ≤ 0.3 (the game's cloth weight; `StitchSeams` welds UV/normal seam splits within
0.02 bind units and bridges disconnected unpinned components within 0.15 bind units into the pinned graph before any
remaining pin-free piece is auto-pinned nearest its bone), edges enforce stretch and per-part compression stiffness,
tethers stop a free slot from moving further from its pin than its rest path along the mesh, and capsules fitted to
the body's vertices push it out. Per-part physics parameters (`FollowDamping`, `TerminalGravity`, `CompressStiffness`,
`SkinRetention`) come from the character's PS2 `.chr` strand records via `ffxu_classic_cloth_params`
(`ClothParams.FromStrand`), falling back to `ClothParams.Default` when no `.chr` entry exists. It steps on the drawn
game clock (sub-steps ≤ 1/60 s): paused holds, a cut or warp settles inside the parallel Burst job
(`ClothFallbackJob.SettleStart`, 4 steps from fresh game cloth or 36 steps from skin, off the main thread), and
×2/×4 runs the same cloth faster. It writes the same atlas texels as the game's cloth (free: position, weight 1;
pinned: the skinned position, weight 0), so the shader is unchanged. When the game's segment comes back, the surface
blends into it over 6 game updates. `--no-cloth-fallback` turns it off (the old bind-pose look);
`--cloth-fallback-force=c002,...` puts those models on it even while the game runs their cloth (for comparisons). Live
check: `--selftest-hd-sleeves` (accuracy against the game's cloth at ×1/×2/×4, close-ups, Third-person census, live
switches, cost). Its constants stay in C#: they are per-step physics inside the hot loop (IL2CPP), not looks an
owner tunes.

Off screen (B194, B218): a character whose padded box (B35's, round its root) is outside the drawing camera's view is
neither posed nor stepped, and starts again like a cut when it comes back. `ClothView` decides that once a frame, per
character slot, from the root drawn that frame (`GameStateView.Actors()`, interpolated, settled while the Free camera
holds the game) and that frame's frustum; the cull, `FallbackOffScreen` and the census (`SkipsOffScreen(slot,
frame)`, read at the end of the frame) all read that one decision. B194 tested a root saved at the game update, so
in Free the cull kept the update's first-frame root (alpha 0.09) while the census read the settled one, and the two
disagreed near the box's edge (the B208 review's flaky Free census). `--no-cloth-cull` turns the cull off. The
C# cloth list is built on a game update, and again when `ClothFallback.Enabled` changes: while Free holds the game no
update comes, so a list built with the fallback off would stay empty (`--sleeves-cost-camera=free` measures Free).

Cost (B241): the main thread poses, packs and keeps books; the Burst job does the rest. A renderer's bones are read
once a frame for all of its cloth surfaces (`ClothFallback.PoseShared`, `BoneFrame`); the job writes the atlas texels
of every surface it steps (`ClothFallbackJob.Task.Texels`, one `NativeArray` copy a surface into `ClothView`'s atlas);
and the job is scheduled before the effects' work of the frame and completed after it (`ClothFallbackJob.Pack`,
`Schedule`, `Complete`; `EffectsRuntime.LateUpdate` calls `ClothView.CompleteStep`), so the main thread pays only
for what is left of the step when it comes back. Far from the drawing camera (`ClothFallback.FarNow`: the body would
be under 80 pixels high on that camera; back to full rate at 104) a character's cloth steps every other frame, over
both frames' game time (`FarStep`, one sub-step). The frame between (`FarHold`) does not move the surface's state:
the job draws the cloth at this frame's pins, each free slot its state's ahead by the frame's time at the state's
velocity (`Task.Lag`), with a sub-step's constraint passes over those places (edges, tethers, the body's capsules),
and tests its pins for a warp as a step's. That frame is measured as drawn and counts in the accuracy sample. Drawn
as it came, without the constraints, a pin moving fast left edges at 4-9x on the kino07 orbit (the B241 review;
the steps draw 1.5-1.8x). So the cloth never steps at a visible 30 Hz and does not trail its pins, which are drawn
as skinned now. The step back near covers the time the held frames owed, in full sub-steps (`LeaveFar`). A forced
or off-screen character is never far; `--no-cloth-far` and `--cloth-far=all` are for A/B runs.
A surface that began again (a cut, a first frame, a warp, a non-finite step) is known from the step's own report
(`ClothFallbackJob.Result.Started`), never from its kind: `ClothView.CompleteStep` counts starts, slip and the pins'
speed from it. Two surfaces of one renderer share a bone frame only over one skeleton, the same bones and bind poses
(`ClothFallback.SameSkeleton`). `--cloth-job=run|abab` steps on the main thread instead (a check of what the
workers save).

**Lane B243 (cloth-job-state): the state is the job's.** A C# cloth surface's simulation state (its places, velocities,
skin and texels, its topology's constants and the body's capsules) lives in persistent native ranges in
`ClothFallbackJob` (three arenas: slots, edges, capsules; grown without a per-frame allocation), taken at the surface's
first step and given back when it stops, on a room change, on quit and when the cloth view is disposed (`ClothView.Dispose`,
which the effects runtime's `OnDestroy` calls). A frame's `Pack` brings the job
only what changed: the bones as drawn (each renderer's read once and copied once into a native array), the step's time
and kind. The job skins every slot, takes the surface's scale and places the body's capsules; `Complete` copies nothing
back. `ClothFallbackJob.ReadState` copies a state into its managed arrays for whoever reads it (the hand-off to the
game's cloth, the checks' measures, the tests); the main thread poses nothing (tests: `ClothJobStateTests`).

The cloth list (B242, `ClothView.TickList` / `RefreshList` / `BuildList`) binds each drawn surface to what drives
it: the game's cloth (a segment of the CLTH frame, with its place in the atlas), a transferred or swapped segment, a
displacement group, the C# cloth, or nothing. It was built again on every game update, the game's frame read and
decoded twice each time (0.67 ms a list frame in the hall). It is kept now. An entry (`ClothView.Entry`) keeps its
source, place, base and the C# cloth driving it, and the actors it was built for are kept as `ActorKey`s (slot,
model instance, drawn and shown, replaced, away, swapped, forced, visual model). On a plain new update
(`RefreshList`) the actors' keys and the room are compared, every entry finds its segment in the new frame, only
the game's texels are read again (its points once; the frame before from the texel they replace when that is the
update written last) and no property block is written (`SetBase` writes one only when a base or mode changed). The
list is built again when the effects runtime asks (`ClothView.Tick`'s `rebuild`, from `ClothView.NeedsRebuild`: a posed or
pending model count, an actor attachment or pool swap, the look or model detail, or FFXU's own camera changed), the
C# cloth switched on or off, the game's frame is late or a retry, the view cut or the room changed, an actor came,
went or changed, or the new frame does not fit the list (a segment gone or of another size; the game drawing a
character again that the list draws skinned or from the C# cloth: building again hands the surface over). The scan
for the game's unmatched segments is one pass over them, on a kept update as on a built one. A displacement group is
an entry like the others (it keeps the group, and asks the new frame for the group's segments), and a surface forced
onto the C# cloth is measured against this update's segment on a kept update too. `ClothView.ListRebuildWhy` counts
what asked for each list built again on a new update (`ClothView.RebuildsSince`; the self-tests' list lines print
it). The rule is held by `ClothListTests` (EditMode).
`--cloth-list=rebuild` builds on every update as before (A/B runs). The B208 and cutscene self-tests print the
split: `ClothView` stamps the list (native read, swapped, match, decode, game, blocks, unmatched; `MeasureList`
gates them, so off they cost clock reads) and counts lists built again and kept. Cost in the Great Hall at x1
(B242): the list is 0.19-0.21 ms a frame under the Game and Third person cameras, built again in 1-2 % of the
frames that work on it.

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
and twinkling motes, all in thin-film colours. Every place is a function of game time alone (trail points are made at
exact multiples of `PyreFlight.Step`), so the picture is the same at any frame rate and still while the game is paused.
All of it is one mesh rebuilt on the CPU each frame via Burst jobs (`PyreSmoke.Jobs.cs`, lane B202; `--pyre-smoke-managed`
keeps the managed reference) and drawn in `PyreSmoke`'s own pass just after the Main effects as three submeshes /
specialised shader passes (`PyreSmokeRibbon`, `PyreSmokeLight`, `PyreSmokeFlash`, lane B210) so light and flash quads
stay free of the ribbon shader's register footprint. The integer-hash value noise is baked once into a `128×16×128`
`R16G16_UNorm` point texture (the exact 16-bit corners; the shader loads 8 and blends them in float as before) and the
palette into an `8192×1` half-float LUT, and large light quads lose only their dark height (`LightQuadYScale`, 36 px of
540). Ribbons keep their full width: a trim moved the strands and saved nothing measurable (B210 review). Together they
cut a 64-fly death's GPU cost on test-box from 1.14 to ~0.8 ms without changing the look or adding per-frame allocations.
Sizes come from the camera's projection matrix, not its field of view (the game sets the projection by hand), and a far
fiend's lights fly at least a share of the view's height. Two things the ribbons need: the half-width is capped by the
turn as seen on the screen (wider, the inner edge folds into a fan), and "across" reaches the shader times the
half-width, divided there (a ribbon piece is a trapezoid; "across" interpolated alone kinks at the triangles' diagonal,
a saw-tooth at every trail point). The developer's sandbox, `--no-game --fx-sandbox --fx-sandbox-smoke` (`FxSandbox`),
replays a death with no game, with `--fx-sandbox-clip=N`, `--fx-sandbox-bursts=K`, `--fx-sandbox-depth=D` and
`--fx-sandbox-follow=K`.

**Big bodies and the near camera (lane B581).** A death's count is `CountForRadius` of the body's sampled bulk radius:
12 up to radius 10, then 4 more per unit, now up to `MaxFlies = 200` (was 64), with `MaxBurstFlies = 400` lights
active at once (two of the largest deaths). The release stretch `√(count/12)` stops at `PyreFlight.StretchCap = 64`
flies, so 200 leave within about 3 s rather than 9. A fallback death held until the game stops drawing the body (a
boss's own end: Braska's Final Aeon) used to sample nothing by then and fell back to `FallbackRadius` (12 flies);
`PyreSmoke.KeepBody(slot)` now samples each monster's body while it is still drawn and `TakeKeptBody` releases the
death from that sample (`FromKeptBody`). Cutscene rows (`CutsceneDeaths`) count from the body too (`Flies = 0`),
capped per burst at `FliesPerBurst`. The census `--selftest-pyre-census=OUT.tsv
--pyre-census-battles=SAVE:F,G,N;...` (`PyreCensusSelfTest`) starts each battle, samples every monster's posed body
and writes its radius with the count before (64 cap) and after. Near the camera every pyrefly part keeps a screen
size: a ribbon's half-width is at most `NearMaxHalfPx` (80 px of 540) and the death's flash and the lights at most
`FlashMaxHalfPx` (160); past it the part keeps that width and its light drops by the same ratio
(`PyreSmokeMath.NearCap`), and lights fade out from twice the near plane to the plane (`NearFade`). Both builds do the
same; `ACameraInsideTheSwarmSeesCappedDimmedFliesTheSameInBothBuilds` puts the camera 1 m behind a fly's head. The
turn cap ignores trail segments shorter than float rounding at their distance from the origin (`TurnMinSegment`), so a
far tail tip's width is the same in both builds.

**Placed pyreflies & other scenes (lane B79).** Beside the age-driven death bursts, `PyreSmoke` exposes a lazily
allocated, zero-GC placed-fly pool (`MaxPlaced = 256` since B197, generational `PlacedFlyHandle`: `SpawnPlaced`, `SeedPlacedTrail`,
`UpdatePlaced`, `ReleasePlaced`, `ClearPlaced(group)`) that shares the same mesh, ribbon emitter (`EmitRibbon`) and
untouched shader without altering death-burst telemetry (`Started`, `FromBody`, `Showing`) or the synchronous burst
fast path when no placed flies live. While placed flies are active, `Build()` defers to `beginCameraRendering`
(`ClassicCamera`/`SandboxCamera` only, once per frame, skipped while paused unless the camera or fly state changes) so
callers registered after `PyreSmoke` incur zero frame lag. The burst-only path (no placed flies) keeps its mesh
on paused frames too (lane B207): it rebuilds only for a new burst, a camera pose/projection/pixel-size change, a
gamma flip (F7) or a jobs switch. `Runtime/Look/Fire/OpeningPyreflies.cs` and
`PyreflyCardTracker.cs` use this to replace the opening campfire scene's three emitters (`znkd06-fp5`, `-fp6`, `-fp17`)
1:1 per native card, grouping each pyrefly's draws by `(ProgIdx, hi32 = (uint)(draw.Key >> 32))` with a velocity-predicted
nearest-centre fallback, 1-capture grace, `GameStateView.Alpha` smoothing, and hard-cut clearing.

Survey notes (B79; the field wisps are now B197's, below):
- **Never match by bare texture stem (`14592` false-positive warning):** texture stems are PS2 GS VRAM TBP addresses
  that repeat across unrelated overlays; most overlays carrying TBP `14592` are fire, smoke or explosion sheets, not
  pyreflies. Always gate on explicit registered `<map>-fp<n>` effect IDs (or full effect context), never bare stem alone.
- **Cheap field-program reuse (174 pure emitters across 26 maps):** wisp pyreflies appear in two layouts of the same
  greenish-gold art — map-local 8×4 sprite sheets (18 pure FPs across 5 maps, including 3 additional script-triggered
  siblings on `znkd06` plus Zanarkand ruins/Bevelle/Macalania-area maps) and the shared battle-effect 8×2 sprite sheet
  (156 pure FPs across 21 maps, notably the Farplane, Zanarkand Dome, Zanarkand ruins, Cavern of the Stolen Fayth,
  Macalania Lake/Travel Agency, and Mushroom Rock aftermath). All 174 can reuse `PyreflyCardTracker` + `PyreSmoke`'s
  placed-fly pool via `<map>-fp<n>` registration once the tracker's texture classifier accepts the 8×2 shared and
  alternate map-local wisp stems and their companion head cores.
- **Not cheap (needs per-draw texture-filtered skipping in `EffectDrawView` or distinct art):** 13 mixed field FPs and
  62 `magic-*` battle overlays combine pyrefly wisps with 3D geometry/DTT/boss-effect draws in the same effect ID, so
  skipping whole effect IDs would hide non-pyrefly visuals. Distinct ambient effects (Macalania Woods diamond motes,
  Farplane backdrop ribbon meshes, scrolling aurora curtains, Guadosalam glow orbs) are not wisp cards and need
  separate treatment.

**Field and cutscene pyreflies (lane B197).** In Remastered every other field room's pyrefly cards are followed the
same way: `Look/Fire/FieldPyreflies.cs` is an `EffectDrawFilter` (the per-draw seam beside whole-ID `Skips`:
`EffectReplacements.RegisterDrawFilter`; `EffectDrawView.Build` calls `CaptureDraws` once and `SkipsDraw(i)` per draw).
It reads each capture with its own `PyreflyCardTracker` (192 flies, no eviction: a card past the capacity stays the
game's), places one `PyreSmoke` fly per card (group `0x197`, beside the opening's 64 in the 256-fly pool) and hides
only that card's draws, so a mixed program (genk01-fp9/10's pink orbs and starbursts, bvyt05, sins05-07) keeps its
other draws. A draw is pyrefly art by full path (`Look/Fire/FieldPyreflyArt.cs`): the map's own sheet in
`map/<area>/<map>/fp/tex/` (znkd06, zkrn00, zkrn01: `14592`+`14496`; bvyt00: `14340`+`14272`; genk01: `14336`+`14944`)
or the shared `dat_et/bat_eff/et_tex/` `16032` wisp with its `15456` core. Programs a whole-ID replacement owns (the
opening's) stay with B79. Classic, `--pyreflies=classic` and Effects: Classic draw the game's cards.
`--selftest-field-pyreflies=DIR` writes the census (`census.tsv`, `rooms.tsv`) and both looks' pictures.

**Cutscene deaths (lane B447).** A death the game plays in a cutscene (Seymour Flux on Gagazet, mtgz02) sends no
effect event, so B109/B428's battle deaths never see it; the game only lowers the body's actor alpha. The table
`Effects/Remaster/CutsceneDeaths.cs` (`Rows`: room code, model, `Bursts`, `Flies`, `Spacing`) names such deaths;
`CutsceneDeaths.Watcher`, ticked by `RemasterRuntime.Tick` only while the pyreflies replacement is on and the look
is Remastered, follows the row's body and, when its alpha first falls outside a battle (`FadeStarts`), plays the
row's bursts from the body's own surface (`PyreSmoke.TriggerFromRig` with the row's fly count), `Spacing` seconds
apart (`BurstsDue`). Seymour's row: 3 × 64 lights, the shared budget's whole (`MaxBurstFlies`). Another death is one
more row (`CutsceneDeathsTests` checks each). Each burst logs `ffxu cutscene death:`.

Left as the game's (follow-ups): Macalania Woods diamond motes (`mcfr*` `12864/13824/13888/13890/13920`), the
Farplane's ribbon meshes (`ikai01` fp5-41), the aurora curtains (sins04/05/09, dome02, bvyt09), Guadosalam's orbs
(`13856`/`13824` 128x64), the white glints that share genk01's file name (kino07-fp3, mihn00-fp4, lmyt01-fp0), the
Echuilles sheet (`chr/mon/m114` `16128`), the 62 mixed `magic-*` battle overlays and `et_battle.bin` part 0x58.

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

**Petrify look and shatter crumble (lane B193):**
- Native read-only observer (`native/ffx-unity-core/src/actor_hsv.rs`, `ffxu_actor_hsv` in
  `native/include/ffx_unity_actor_hsv.h`) watches `graphicEnableHSV` (`0x0064_0100`) and
  `graphicSetHSVParam` (`0x0064_3340`) alongside `BtlChr` stone status (`+0xdce` / `+0x606` bit 2)
  and `g_EtChr` stone lock (`+0x17` bit 0).
- In both Classic and Remastered, `ActorStoneLook` uploads `_FfxuHsvScale` per submesh so
  `ClassicCharacter` and `ClassicCloth` (`PetrifyStone.hlsl`) restore the game's `HSVPass`
  desaturation/value shift.
- In Remastered, `ActorStoneLook` also ramps `_FfxuStoneParams` on the game clock (smooth across
  ×1/×2/×4, cleared on cure/battle end/model pool) to render a rough, porous, lightly cracked
  limestone surface, freezes `PartyHairRuntime` sway while petrified, and prevents `RagdollDirector`
  from ragdolling a shattering stone party member.
- On petrify shatter (`FxEvent.Death` kind 7, part `0x39`), `RemasterRuntime` keeps the game's own
  shatter effect intact and triggers `StoneCrumble` (shader `FFXU/Remaster/StoneChunk`, 1 instanced
  draw call, fixed pool, zero per-frame allocations) to scatter angular stone chunks sampled from
  the fighter's posed mesh via `BodySampler`.
- Checks: `PetrifyLookTests` (EditMode); `--selftest-petrify=party --devsave=45 --battle=30,0,4 --petrify-cure --petrify-shots=DIR`
  and `--selftest-petrify=monster --devsave=N --battle=F,G,N --petrify-shots=DIR` (`--no-petrify-look`
  for before shots).

**Actor shade-colour pulses — Zombie, Berserk, Curse, and `Ch_SetShadeCol` (lane B326):**
- Extends `native/ffx-unity-core/src/actor_hsv.rs` (`"AHS2"`, 32 B/entry, `FLAG_TINT_ACTIVE = 16`, 32-update ring)
  with zero new hooks by reading `Ch +0x330/+0x33c/+0x348` (`FADE_SHADE_COL`) multiplied by `Ch +0x360` when
  `Ch +0x360 != +0x364` (excluding walkmesh `light` at `+0x36c` so field lighting stays exact).
- `ActorStoneLook` interpolates `_FfxuActorTint` between exact `previousUpdate` and `currentUpdate` on
  `ClassicCharacter` and `ClassicCloth` (`ClassicSurface.hlsl`) in both Classic and Remastered across ×1..×8,
  with zero-work steady state when neutral `(1,1,1)`.
- Checks: `StatusTintTests` (EditMode), `actor_status_tint` (native), and
  `--selftest-status-tint=all|natural --status-tint-shots=DIR [--status-tint-clip]` (`--no-status-tint` for before shots).
