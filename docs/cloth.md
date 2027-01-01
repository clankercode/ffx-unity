# Cloth and chains: how they work and how they have broken

Cloth has been troublesome (the owner, 2026-12-16: "We should maintain docs and/or a guide for fabric stuff since it's
been troublesome for us in the past"). This page says which code moves which piece, the knobs, the tests and pictures a
change needs, and what went wrong before. Read it before touching any of the files below.

## Which code moves a piece

A character's cloth is moved by one of four paths. Find the right one first: a fix in the wrong path changes nothing.

| What | Path | File |
|---|---|---|
| A game model's cloth surface (skirts, sleeves, coats) the game simulates | the game's own PS2 cloth, read each update and drawn by the shader | `Runtime/Effects/ClothView.cs` (gd-ffx port) |
| A cloth surface the game does not run this update: a character the game culled for its own camera but an own camera (Third, First, Free) shows, or a `c10x` part with no `c00x` twin | FFXU's position-based cloth, Burst job | `Runtime/Effects/ClothFallback.cs`, `ClothFallbackJob.cs` |
| A swapped high-detail `c10x` model's cloth | the low-poly `c00x` cloth carried across by barycentric transfer; narrow strips modelled sticking out are pivoted down once | `Runtime/Look/ModelDetail/HighDetailClothRetarget.cs`, `HighDetailClothDrape.cs` |
| A replacement model's bone chains: FFX-2 outfits, the wedding dress (`c121`/`c043`), pack models, the stand-in's ponytail | the chain driver: game-clock springs on the bones | `Runtime/Animation/ClothChains.cs` (`ClothChainDriver`) |

Skin weights that hang a free cloth vertex from the legs (drawn by its skin when nothing simulates it) are fixed at load
by `Runtime/Effects/GarmentSkin.cs` (B247): such a vertex follows the pin it hangs from, never a leg joint deeper than
that pin.

## The chain driver (`ClothChainDriver`)

### Built

- `StateView3D` builds one driver per shown replacement model (`ClothChainDriver.Create`, about line 974 for rig-map
  models, 1125 for retarget models). Classic models get none: zero cost.
- `BuildSpecsFromRigMap` reads the model's rig map: each `Cloth.*` and `Hair.*` chain (not eyelids, not a chain that
  overlaps mapped canonical bones) becomes a `ClothChainSpec`. `SpecFor` sets its kind:
  - **hair** (`Hair.*`): the party hair spring (`HairSpring`, B442);
  - **drape** (`Cloth.*` whose authored links hang within `OrnamentAngleDeg` = 50° of straight down): Verlet with
    gravity (`DrapeWithGravity`), body collision always on;
  - **ornament** (`Cloth.*` whose links stand out more than 50° from down: feathers, a hood, bows): springs back to its
    authored shape (`HairSpring` with `OrnamentStiffness`) and collides with the body (`BodyCollision`, B438).
- A chain stops at a bone the model lacks, at a mapped canonical bone, or at one that does not hang below the one before
  (B442, `ChainBones`).
- Sibling strands (B469): when a named chain's root is a branching joint (the wedding dress's waist sprays), the other
  unbranched strands under it that no chain names are driven too, as `{name}.1`, `{name}.2`, with the same rules. Before
  B469 only the named strand moved and its twin stayed rigid, so the pair splayed apart.
- A chain whose joint also carries another strand is not turned at that joint (B438, `CarriesOtherStrand`): turning it
  would drag the other strand along.
- Hair starts where it leaves the skull (B507, `DropSkullLinks`): leading hair joints within `SkullHugRadii` = 1.2
  skull radii of the head joint (skull radius `SkullRadiusOfHeight` = 0.115 of the head's height above the feet) stay
  rigid on the head. Turned with the chain they lifted the crown off the skull on another member's motions
  (`x2_c201` crown 0.91 → 0.02 of a head radius). From a quarter of a skull radius under the head joint
  down, a joint counts only inside the skull itself (B577, `SkullLowDepth` = 0.25): Rikku's braids (`c007` Hair.0
  83, 1.80 from the head joint and 0.80 under it, skull 1.61) start below the head joint but inside the hug margin,
  and the plain distance rule held them rigid so they stuck out instead of hanging.
- A chain whose last element the model lacks keeps its end link (B507): the end's rest place comes from the rig map
  (`MapLocalOffset`, then `NodeSpace` into the drawn node's frame) and hangs on a `ClothEnd` node. Without it the last
  panel bone had no link and hung rigid from its parent.
- On another member's motions, an unmapped skin run between two canonical bones (a boot strap between foot and toes) is
  not cloth (B507: it flipped sides 35 times a minute in Rikku's idle).
- Nor is an unmapped run that leads into a limb (B620, `LeadsIntoLimb`): the bones below it skin the body and no cloth.
  Auron's arm tucked in his coat (`c103` 163-166, `c003` 98-101) is on no canonical bone, and a coat strap is skinned to
  its shoulder: taken for a strip, the arm swung down and the hand came out of the coat at his hip. Another player's
  figure has no chain driver, so there the same clip showed the arm right. A strip ends in its tip (Rikku's), and a
  garment that branches has cloth on its branches: both still hang.
- A garment's own legs are not cloth (B625, `IsGarmentLeg`; `--no-garment-legs` for the before picture): a `Cloth.*`
  chain whose first joint is at the hip and whose next is at the knee or on the shin, both within a quarter of the leg
  capsule's radius of that leg's axis. Seymour's robe (`c008`, `c108`: `Cloth.0`, `Cloth.1`) is skinned to such a second
  pair of legs, which his own clips pose, so it gets no chain and stays where the pose puts it. The nearest cloth of any
  other exported model is the wedding train's first joint at 0.49 of the radius.
- Unmapped chains on models without a rig map are found by `Discover` (names such as `Tail_*`, `hair`, `cloth`,
  `skirt`; not toes, fingers, jaw).
- A tail (`TailSpec`, `RestFromPose`, B568) rests on the pose its own clip gives it each tick, not on the straight bind:
  the spring's rest is the link's posed local turn, read before the step (a turn still equal to last tick's written
  one is kept). On the walker its own battle idle poses the tail, so Kimahri's hangs and curls instead of sticking out.

### Stepped

- `Tick` runs once per drawn frame, after `PoseBatch.Execute` (and after ragdolls), from `StateView3D` (about line
  2607), with **game time**: the drawn frame's game delta, so ×0.25, ×1, ×2 and ×4 all run the same physics per game
  second. Zero allocations.
- Drapes bend as one sheet (B577, `DrapeMaxBendDeg` = 45, `--no-drape-bend` for the before picture): each substep a
  draped link turns at most 45 degrees from its parent link's line, so a running panel no longer folds back on itself
  at a joint (owner, bvyt09: the back panel "a little bit too flexible"; panel fold p95 91 → 61 degrees at ×1, 88 → 45
  at ×4). 30 and 60 folded more at ×4; blending the rest aim toward the parent link did nothing to the fold and pushed
  `x2_c201`'s skirt into the leg (walk 0.28 → 0.75), so the limit is on the link itself.
- Drapes: Verlet at `ClothStepHz` = 120 substeps a second, at most `MaxClothSubsteps` = 16 a frame and
  `MaxStepSeconds` = 0.25 s a frame (B438 review: ×4 at 30 fps is still 1/120 s a substep). The spring is
  time-independent (B438).
- Drapes are fabric (B594, owner hiku05: the wedding train moved "like a jellyfish"; `--no-cloth-seams` for the
  before picture). `ClothFabric.cs`. Four rules, for every drape chain that is not a ragdoll's:
  - **Seams.** Drape chains that share skin (`FabricSeamMinVertices`, 3 or more skin vertices each weighted at least
    0.15 to both) are one sheet: matching joints are kept within `FabricStretch` (1.1) of their bind-pose gap,
    `FabricSeamPasses` (4) passes, after the physics, after the skin pass and after the floor rest, each time
    re-projecting the links to their exact length from the root down and keeping every joint on the floor. Only the
    pass after the physics keeps its move as velocity (not on a cut, at most 40 units/s); the later two move positions
    only. The seams have the last word over the skin pass (they keep the floor, not the legs): the census holds the
    leg depth. c121's panels stretched apart up to 8.5× before. Seams also form on FFX-2 Yuna's panels (x2_c001,
    x2_c201).
  - **Damping and pull.** The spring back to the hanging line is `DrapeRestPull` (0.6) of the spec's, and the drape
    is at least `DrapeDampingRatio` (3) of critical damping, so a stop settles without swinging back. Gravity is scaled
    with the pull (`DrapePullScalesGravity`), so a panel at rest lies where it did (without it, a train lying over a
    0.8 rib flickered); a push from outside (Game mode's wind) is scaled with it too. Ragdolls keep their own
    damping, gravity and lean, and get no seams.
  - **Authored lean.** A seamed panel's outward bias leans along its own authored root-to-hem direction, not away
    from the torso's axis: the torso-axis lean made the sheet wider than its seams allow, so the seams fought it
    every frame (tip lag 17.7 → 0.4).
  - **Side ledges.** The floor footprint's sideways samples (across the link) skip floor higher than the link's floor
    plus its radius (`SideLedgeLimit`; the link's floor is the best under its tip, middle and ends, so a crack under
    the tip alone refuses nothing): a ledge beside the link is a wall, not a floor to climb (a train dragged off a
    notched step jumped 1.3 with seams on). `--no-cloth-seams` turns it off too.
  `DrapePullScalesGravity`, `FabricAuthoredLean` and `SideLedgeLimit` have no test that switches them yet (a
  follow-up); their faults were measured during the lane.
  Measured at a walk-turn-stop (×1, ×2; 15/60/113 units/s): links +0.1 % max, seams ≤ +10.4 % (+309-752 % before),
  standing seams 10 % (202 %), overshoots 0-1 (1-6), settle 1.0-2.2 s (0.6 s before at the slow walk: slower, but no
  swing back). Census (`ClothChainCensusTests`), walk leg depth, every rule off → on: c121 0.536 → 0.205, x2_c201
  0.279 → 0.115, x2_c001 0.150 → 0.137, c006 0.959 → 0.898 (idle 0.055 → 0).
- Hair and ornaments: a second-order spring on each tip's offset from its moving rest tip, 60 Hz substeps, damped
  against the rest tip's own velocity; the rest velocity is low-passed over one 30 Hz update (B442 review) so a stop
  swings the same at every draw rate when the game moves in 30 Hz steps.
  At grazing arm contact a capsule's push on an ornament's **rest** can jump even when the final collision moves
  the tip by nothing (B619). For slow arms, rebase the spring offset and its rest history together: a change of
  equilibrium is not motion of the particle. Carry the previous link line in its parent frame as the collision
  side reference and limit free motion before collision. When an arm stays between the tip and its rest beyond
  a breath, guide the tip along the arm until the spring can return it to the authored side. A fast swing still
  gets the full spring response.
- Every animated piece is smooth between updates: the driver runs per drawn frame on the interpolated pose, never in
  30 Hz steps.
- Modes (`--anim-cloth=game|physics|off`): **Game** follows the game's PS2 cloth points when the spec has a PS2 binding
  (`TryStepGameCloth`), else falls back to Physics; **Physics** is the above; **Off** leaves the chain at rest.

### Collided

`CollideBody` (B438, B469) is **one rule for every chain with a body behind it**, drapes and ornaments alike. Nothing in
it names an outfit. Per link, after the solve:

1. pass 0 clamps the link to its cone (`MaxAngleDeg`: 75° drapes, 45° hair and ornaments);
2. `ResolveBodyCapsules` pushes the tip out of capsules fitted to the body's own bones: torso, neck, both arms, and both
   legs (`PushOutLeg`: thigh, shin, foot-to-toes with `FootRadiusOfShin` = 0.7 of the shin's radius);
3. `CollidePasses` = 4 passes, then the link keeps its length.

Then the skin (B507, `ClothSkinLegs.cs`): the capsules keep joints out of the legs, but the cloth drawn between joints
is not a joint. When the driver is built, up to `MaxSkinSamples` = 768 vertices of each drape chain's skin (at least
half their weight on the chain, `SkinSampleSpacing` = a quarter of a shin radius apart) are taken from the readable skinned
meshes, with the leg's own skin radius (90th percentile of the leg vertices' distance from the bone). Each tick, after
the chains, the samples are skinned on the CPU; one deeper in a thigh or shin than it was authored turns the highest
chain link that carries it (the link above the bone, each chain's own, ≤ 60° a pass, 4 passes, child links first). FFX-2 Yuna's hem is
skinned to two panel ends that pass the shin on either side, and Rikku's side panel is wider than its joint capsule:
every joint was outside, the skin 0.92-0.93 of a leg radius in.

A link turned about its origin moves skin near that origin hardly at all: a sample under a fifth of the link's reach
from its pivot is not levered (`SkinMinLever`). B577 sends such a sample's push up the chain to the nearest link above
it that does lever it (`LeveredKey`, switch `SkinLeverUp`). Before that, a seam just below a short link had no link
to move it. The wedding dress (c121) was 0.959 of a leg radius in on a walk; it is now 0.536 (census ceiling 0.55).
What is left is a different fault (follow-up): a back panel between both shins, where the two legs ask one link to
turn opposite ways. A pass keeps the larger push, and more passes only swing it (8 passes 0.534, 16 passes 0.839).

Which side of a bone a link is pushed to is the part that has broken most:

- **thigh**: the side the joint's authored place is on, read in the **thigh's own frame** (`RestInThigh`, B469). The
  thigh turns about the hip, so a joint carried with it keeps its side however far the leg swings. B438 read it in the
  hips' frame: with the thigh swung back and the shin kicked up, "behind the leg" in the hips' frame pointed into the
  knee, so the push went the wrong way.
- **shin and foot**: the side the link's origin (the joint before it, already placed) is on, when that origin is clear
  of the bone; else the authored side (`SideOf`, B469). Cloth is one sheet, so a link stays on the side its sheet is on.
- **torso and arms**: the authored side in the chain root's frame (`RestInRoot`, B438).
- Within `LegKeepSide` = 1.5 radii of a thigh or shin a link keeps its side even when the bone moves across it.
- A link whose two joints are both clear of a bone can still cut through it between them. `PushLinkClearOfLimb` (B469,
  shin and foot) turns such a link about its origin until its nearest point is clear; the thigh has B438's
  segment-capsule test.
- Leg tests run only for a link that can reach the part (`CanReach`, review B469): the link's segment within
  `LegKeepSide` radii of the part's bounding sphere. Every leg test moves a link only when it is that close, so the
  check changes no joint (`TheLegBroadPhaseChangesNoJoint`); it keeps waist-high ornaments, sleeves and hair from
  paying for three leg capsules every substep and pass.
- Arms (B577, `ArmLinkClear`): the whole link stays clear of the upper arm and the forearm, as the shin's does
  (`PushLinkClearOfLimb`). With only the tip tested, a forearm swinging between a waist feather's root and its tip
  went through the feather (owner, bvyt09).
- Hair chains collide with a head sphere and shoulder capsules (B185).
- The walk floor (B514, B577): a draped link's tip stays `FloorClearance` above the walk floor under **that tip**
  (`OnFloor`), not the plane under the character's root. Every drape chain, every outfit. The walk triangles within
  the cloth's reach (longest chain × 1.25 + 0.5, gathered a quarter wider) are gathered again only when the root has
  moved a quarter of that, the floor changed or the cloth grew. A tip further above the root's plane than the highest
  gathered corner skips the lookup; else it checks its own last triangle (`FloorTri`), then the highest triangle under
  it below its own joint. With none under it (an edge, a gap) it keeps the root's plane, as before. No allocations.
  maca01: the train's outer edge sank under a higher stretch of walk mesh, so the under-floor pass (which hides cloth
  more than 0.4 under the drawn floor) bit it frame to frame. Tests: `AHemRestsOnTheFloorUnderItNotThePlaneUnderTheFeet`
  (a floor that steps up 1.4 behind the character; 0.867 before) and `AHemOverAGapInTheWalkMeshKeepsTheRootFloor`.
- The drawn floor (B585, owner hiku19: the train "flickering a lot and clips into the ground a lot"). In a 3D room the
  walk mesh is the game's movement surface, not what is drawn: the Airship's floor plating stands above it, so the train
  lay under the plating and showed only over its lower channels, and which parts showed changed as she turned.
  `DrawnFloor` reads the 3D map's opaque upward triangles (RagdollFloor's rules: no sky shell, water, alpha-cut,
  blended or no-ZWrite material; normal y > 0.65) off the main thread once a map, into `FloorTris` (an XZ grid, about
  two triangles a cell). `WalkFloor.SetDrawn` publishes it beside the walk mesh; a rebuilt 2D room's own floor replaces
  both. A link's floor is the highest of the gathered walk triangles and the drawn floor's under it, no higher than its
  joint (`FloorUnder`). The drawn floor is asked through its grid, not gathered (a room has thousands of triangles).
  Pieces that move (room animations) are baked again where they are and searched outside the grid; hidden pieces are
  no floor. `--no-drawn-floor` turns it off.
- Highest first (B585): a link kept its last triangle while that triangle was still under it, so a link that met the
  lower of two overlapping floors stayed on it. Now the highest qualifying triangle wins; the last one only breaks a
  tie within `WalkFloor.TieHeight` (0.01).
- Every path (B585): the floor held only the Verlet substep. A cut snapped the chain to hanging straight down, a
  sleeping ragdoll's chain, a paused frame (dt 0) whose body moved, the hair spring and the skin pass's turns all left
  joints under the floor on the frames they drew. `RestOnFloor` runs after every step and pass and lifts any draped
  link whose tip is under the floor (root first; the chain's state turns with it). The skin pass (`CollideSkin`) also
  lifts sampled cloth skin under the floor (`FloorNeed`): the hem past the last joint and between two panels' ends.
  Tests: `AHemRestsOnTheDrawnFloorAboveTheWalkMesh`, `AHemIsOnTheFloorEveryFrameItIsDrawn`,
  `TheHemPastTheLastJointRestsOnTheFloor`, `ALinksFloorIsTheHighestUnderItNotTheLastItMet`,
  `TheDrawnFloorIsTheRoomsOpaqueUpwardTriangles`, `TheDrawnFloorStandsBesideTheWalkMeshAndARebuiltRoomsFloorWins`.
  Each has an off switch for the before case (`WalkFloor.UseDrawn`, `WalkFloor.HighestFirst`,
  `ClothChainDriver.FloorEveryPath`).
- One floor for joints and skin (B585): with the drawn floor in, the skin pass took any floor within StepUp (1.5) over
  a sample as its floor, so a plating rib under the skin between two resting joints turned whole panels up onto it,
  gravity dropped them back, and the train lying still took a new splayed shape every frame (live hiku19; the joint
  rule alone, `--no-skin-floor`, lay still). Now a skin sample rests on floor no higher than the floor its carrying
  links' tips rest on (the joint rule's floor, `LinkFloorY`) plus `SkinStepTolerance` (0.1, scaled): skin over a
  higher rib is at a riser, not on a floor. Test `ATrainLyingOnTheFloorLiesStill` (ribs 0, 0.15 and 0.8 high; joint
  and skin steps at most 0.02 a frame after 2 s): 1.75 a frame at 0.8 before, 0.009 after. Diagnosis switches
  `--no-rest-floor`, `--no-skin-floor`; census `--cloth-floor-trace` logs how far the floor under resting skin
  rises over its joints' floor.

- Cold start and standing contact (B619, owner omeg00). The field can draw an entire sheet before either
  asynchronous floor reader has published. While they load, use the plane at the feet. At the first real contact
  or a cut, lay the grounded links along their bind fan in the model frame, then solve seams without a kick,
  even at zero elapsed time. Projecting a hanging link out of a cross-slope can send adjacent panels across one
  another; the stretch limit alone cannot undo that fold. Once down, hold the supported end of each panel at
  world contacts, reprojecting lengths, floor and seams. A small fraction of slip each tick was still enough to
  sweep a hem sideways over a long idle. Release on a step or turn, a panel root moving beyond breathing
  distance from capture, or a contact no longer about a link away. A level pivot carries through repeated
  draws of the same game instant. After movement, wait until the sheet settles behind the body with its stitches
  in order. Capture after the final seam pass; apply before it. Flights intersecting the fan keep the tread rules
  below. A changed floor releases contact and moving pieces are checked again where the sheet lies.
- Slopes (B616, owner omeg00: "when facing looking downhill ... the train will like slide down in front of her").
  `ClothSlope.cs`; `--no-cloth-slope` for the before picture. Not on a ragdoll.
  - **Which links** (`OnSlope`, `Survey`). The rules are a link's own: they run only while a slope lies under its
    joint, its tip or between them, within its reach. A slope is a floor tilted 3 degrees or more whose triangle runs
    at least `SlopeMinRun` (1.25) along the slope; below 7 degrees it must also rise 0.3 (`SlopeMinRise`). A shorter
    triangle counts only if the floor goes on tilted the same way for that far (`GoesOn`: a hill in small triangles).
    So a deck plate's bevel is still met as a plate, and level floor beside a ramp is untouched to the last bit
    (`ATrainOnLevelFloorBesideASlopeIsNotTouched`). The first version switched the whole train on for one tilted
    triangle anywhere near: on hiku19's deck the train moved more at rest and the cloth cost 1.2 ms more. A link that
    has moved less than `GroundStill` (0.03) keeps what it found, as do the skin samples of the drawing lift.
  - **Friction** (`HoldOnSlope`). A link the floor carries was still pulled straight down, and the only way down along
    a slope is downhill: at 10 degrees the whole train lay in front of her from the first frame. The pull is now what
    Coulomb friction (`FloorFriction` = 1, 45 degrees) does not hold: into the floor, with a downhill part only on a
    steeper one. The panel's lean turns to run along the floor. A link hanging free is left alone.
  - **Bend** (`BendOnSlope`). `DrapeMaxBendDeg` is measured from the hanging link above; on a slope that link points
    partly downhill, so a link lying uphill was past the limit and was turned round to downhill a little every step.
    The hanging line is turned with the floor first.
  - **Floor up behind her** (`Climbs`, `Survey`). A link's floor was never above the joint it hangs from (a ledge is
    not a floor to climb). Where the floor slopes up, it is followed from under the joint to under the tip in steps of
    1.7 units, each going on from the last (`MaxClimb` = 1.2 rise over run). A level floor above a level one is still
    a ledge. The gather takes those higher walk triangles too, but only such a link may use them (`NearTris.High`).
    A tip that lies on such a floor keeps it while there is one at that height (`ClimbKeep`), whether or not each
    update's survey reaches it.
  - **Stairs** (`SetStairsApart`, fix 1). The walk mesh's ramp runs through drawn stairs, so ramp and treads are the
    highest floor in turn, every unit or two. With her on hiku19's platform and the train up its stairs, joints went up
    and down 2 to 4 units. A ramp that runs through level drawn treads (steps up to `TreadRise`, 2.5) is taken out of
    the cloth's floor: the train lies on the treads, and the ramp only says which way the friction holds it.
  - **Onto a floor by degrees** (`RiseByDegrees`, fix 1). With a slope or stairs near, a floor met from below lifts a
    tip at most `RiseSpeed` (20 units a second) and what the steepest slope rises under its own move, never by units in
    one update. This one also ends most of the older twitch over the platform's edge.
  - **Links at her waist** (`HangsFree`, fix 1). A link that ends over all the ground it could be over (every gathered
    corner, or the ground within `CloseReach` of her) is not surveyed at all.
  - **No floor there** (`_stand`). Past the walk mesh or over an edge the plane under her feet stands in for the
    missing floor, as before, for a train on level floor. When she stands on a slope that plane, carried past the far
    edge of a landing above it, passes over the train and threw the hem up. For a link on a slope, or hanging from one
    that is (`Carries`, whatever she stands on), the floor under the link's own joint goes on instead, or the link
    above's (`ChainState.Stand`), and one that passes over the link is none (`StandsOver`).
  - **Tip in a dip** (`OnFloorCapsule`). A tip was refused its floor when that triangle's plane, carried back to the
    joint, passed over the joint: right for the root's plane standing in for no floor, wrong for a triangle that is
    under the tip. On uneven ground tips sank up to 6 units.
  - **Footprint** (`FootprintOnSlope`). A slope further up is higher, which is no plate over the tip's floor; read as
    one it floated the train up to a unit. On a slope only opposite samples' mean and the link's middle count, and a
    sample over no floor says nothing.
  - **Grip** (`GripFloor`). Lying on uneven ground, the seams, the bend limit and the floor can each want a joint a
    little elsewhere. Once she has stood `GripAfterSeconds` (1.5) and the train lies out behind her, a sheet whose
    joints go to and fro is held (each 60th of a second half as far) until she moves.
  - **Turning on the spot.** A link on a slope lying in front of her leans back up to `LeanRound` (4) times harder
    until it has come round. From about 7 degrees that brings the train round behind her (12 degrees: in front of her
    in 8 of 24 half turns without the rules, 0 with them). On level ground, a held sheet turns with a pivot in
    place (B619): otherwise its middle panel can catch forward of the legs and stay there. This does not carry a
    walking turn, a train still settling or one on stairs. Those can still catch until she walks (B616 measured
    10 of 24 half turns on the level before B619; on a ramp of level treads 7 before B616, 4 after it).
  - **Drawing lift.** On a slope the drawn cloth may be lifted twice `DrawLiftMax`, to ground that rises between two
    joints, and a lift lets go over `LiftLetGoSeconds` (0.25) instead of at once.

### Reset

`Reset` clears every chain's history so the next tick snaps to rest with no velocity spike. `StateView3D` calls it when
a node goes back to the pool (about line 3048); a cut (`view.Cut`) makes the next tick snap too.

### The knobs

| Knob | Value | Where |
|---|---|---|
| Hair spring | stiffness 40, damping ratio 0.6, gravity 5.5, inertia 0.3 | `HairStiffness`, `HairDampingRatio`, `HairGravity`, `HairInertia` |
| Ornament cut-off and spring | 50° from down; stiffness 60 | `OrnamentAngleDeg`, `OrnamentStiffness` |
| Drape | stiffness 5.5, drag 0.25, outward bias 0.12, gravity 98.1 (rig-map models) | `SpecFor`, `StateView3D` |
| Cones | 75° drapes, 45° hair/ornaments | `SpecFor` |
| Substeps | 120 Hz drapes, ≤ 16 a frame, ≤ 0.25 s a frame | `ClothStepHz`, `MaxClothSubsteps`, `MaxStepSeconds` |
| Collision | 4 passes; keep side within 1.5 radii; foot 0.7 of shin | `CollidePasses`, `LegKeepSide`, `FootRadiusOfShin` |
| Skin out of legs | ≤ 768 samples, ¼ shin radius apart, ≤ 60° a pass, 4 passes; push goes up to a link with ≥ 0.2 reach of lever | `MaxSkinSamples`, `SkinSampleSpacing`, `SkinMinLever`, `SkinLeverUp` |
| Hair on the skull | 1.2 skull radii; skull 0.115 of head height; only inside the skull from 0.25 skull radii under the head | `SkullHugRadii`, `SkullRadiusOfHeight`, `SkullLowDepth` |
| Drape bend | at most 45 degrees from the parent link | `DrapeMaxBendDeg` |
| Fabric seams (B594) | ≤ 1.1 × rest gap, 4 passes, ≤ 512 seams; pull 0.6 with gravity × 0.6; ≥ 3 × critical damping | `FabricStretch`, `FabricSeamPasses`, `DrapeRestPull`, `DrapeDampingRatio`, `--no-cloth-seams` |
| Slopes (B616) | from 3 degrees over a run of 1.25; friction 1 (45 degrees); follows a floor up to 1.2 rise over run; grip after 1.5 s standing | `SlopeMinTilt`, `SlopeMinRun`, `FloorFriction`, `MaxClimb`, `RiseSpeed`, `TreadRise`, `GripAfterSeconds`, `--no-cloth-slope` |
| Arms | whole link clear of upper arm and forearm | `ArmLinkClear` |
| Ragdoll holder | drape along the body, gravity ×0.5, damping ×2.5, ≤ 40 units/s, sleeps after 0.25 s still | `Ragdoll*`, `--no-ragdoll-cloth` |
| Party hair profile per model | `c043`, `c121` (wedding) use Yuna's | `Runtime/Look/Hair/PartyHairProfile.cs` |

Lua: cloth runs inside the per-frame C# pose batch on the main thread with zero allocations; there is no Lua hook, and
these knobs are constants. A mod that wants to tune a chain needs a new API entry (per-chain stiffness or mode), not a
per-frame callback.

## FFXU's own cloth surface (`ClothFallback`)

Position-based cloth on the drawn game clock (paused with the game, ×1/×2/×4 alike, substeps ≤ 1/60 s, at most 8 a
frame). The surface's pinned slots (vertex colour red ≤ 0.3) follow the skin; the rest fall under gravity, keep their
bind-pose edge lengths, stay within their path length of the nearest pin (a tether), and are pushed out of the body's
colliders (`CollisionMargin` 0.08): one per bone with at least 24 body vertices of its own. A tube (a limb: most of
its vertices lie near the median distance from their principal axis) takes a capsule, that median as its radius. Any
other bone takes a box (B551): its vertices along their three principal axes, between their 2nd and 98th percentiles.
Before B551 such a bone (Tidus's chest under his hood and collar, a pelvis, a head) had no collider at all and the
cloth sank into it.

A limb's capsule lies along its bone, joint to joint (B620, `AlongBone`), where the skin goes round that line, lies
more evenly about it than about its own principal axis, and the two are over 10 degrees apart; its radius is then the
skin's 85th percentile. Joints without skin are looked through for the next one (the exporter leaves their bind pose
at the identity, so they seem to lie at the model's origin). A bone that alone carries only a ring or two of a leg has
skin wider than it is long, so the principal axis ran across the leg (84 degrees off on HD Auron's thighs, 42 on his
shins) and the coat went through both calves.

Per surface, a capsule shrinks to clear the bind pose of the part's free slots; a free slot that lies inside a box
leaves through the face it is nearest to, and that face comes in to 0.95 of the slot's distance from the centre, so no
slot of the bind pose is inside the box it collides with (the other faces stay). A collider that would shrink below a
fifth is dropped for that part. Per-part damping, gravity, anchors and compress stiffness come from the game's `.chr`
cloth-strand data (`(model, piece % 100)`, B208). `StitchSeams` welds UV and normal seam splits. The start settle (36
steps) runs in the Burst job. Before it, a free slot whose skin lies inside a limb leaves on the side it is modelled on
(`OwnSide`, B620): a start in mid-stride pushed some slots of Auron's coat out in front of the bent shin and their
neighbours out behind it, and the tail stayed hooked round the leg. Off with `--no-cloth-fallback`; force for a model
with `--cloth-fallback-force=c001,c005`.

## Tests and pictures a change needs

EditMode (run the filter for what you touched):

- `ClothSideTests`: chains keep their side over a swinging thigh (`AScarfOverASwingingThighKeepsItsSide`), move the same
  when frames come unevenly and at ×4, the wedding feathers keep their shape and stay out of the arm, both sprays are
  driven, the sprays return to rest after runs and stops at ×0.25/×1/×4, a running back-kick stays behind the dress
  panel at ×1/×4, the wedding models have Yuna's hair profile.
- `ClothChainRulesTests` (B507): hair on the skull stays with the head; hair starts where it leaves the skull; a chain
  with a missing end element keeps its end link; an unmapped run between canonical bones is not cloth; draped panels
  keep their skin out of the leg.
- `ClothChainRulesTests.Fabric` (B594): the wedding train through a walk-turn-stop at ×1/×2 and three speeds stretches
  no more than fabric (links ≤ 3 %, seams ≤ 20 %) and settles with at most one overshoot.
- `ATrainOpensOnFirstContactAndKeepsItsSpread` and `AFeatherAtTheEdgeOfABreathingArmDoesNotSnap` (B619):
  publish the floor after the cut, measure signed panel order, height, early steps and drift through 360 more idle
  frames, and check clearance, reversal and second differences at grazing arm contact (×1/×2/×4). A separate
  zero-time cut covers both readers, replacement of the support and reusing the driver with a new facing.
- `ClothChainRulesTests.Slope` (B616): the wedding train on slopes of 10, 20 and 35 degrees, facing down, up and
  across, standing, walking, stopped and turned round: behind her; not under the floor and seams ≤ 20 % up to the
  turn; still once it lies. On uneven ground the same with wider limits (a walking joint may go 0.8 to and fro over
  the bumps, and after the turn the train need only lie 5 behind). A break in a slope, a stepped ramp, a slope in
  small triangles, a landing above a ramp, a slope's edge and the end of the walk mesh; a level floor, and a level
  floor beside ramps, unchanged to the last bit; no allocation.
- `ClothChainRulesTests.GarmentLegs` (B625): a robe on a second pair of legs stays where its clip poses it, standing and
  walking at ×1/×2/×4, while a panel beside the leg still hangs. With `FFXU_HD_CENSUS_DIR`: Seymour's chains keep their
  side and stay out of his legs, and the rule takes only his two robe chains of every exported model.
- `ClothChainCensusTests` (B507, needs `FFXU_HD_CENSUS_DIR` with the exported glbs): every FFX-2 model on its own and on
  another member's motions, plus the wedding dress: crown move (≤ 0.05 of a head radius), the deepest cloth vertex in
  a leg's own skin walking and in the idle (≤ 0.25 of a leg radius) and side flips per minute of idle (0).
  Three models are held to their own walk limits until their panels are fixed, a ratchet that may only go down
  (`WalkDepthLimit`): `x2_c201` (HD Yuna) 0.60, `x2_c202` (HD Rikku) 0.60, `x2_c026` (Rikku) 0.50. Before B507
  they went 0.94, 0.65 and 0.65 into a leg; now 0.55, 0.55 and 0.45.
  `FFXU_CHAIN_TRACE_DIR` writes a per-frame trace per model.
- `HairMotionTests`: FFX-2 hair keeps its shape at a steady walk, swings on a stop, swings the same at every draw rate.
- `ClothLimbTests` (B620): an arm tucked in a coat keeps its pose on the walker while a strip and a branching garment
  hang; a coat stays off a leg whose own skin is a short ring. With `FFXU_HD_CENSUS_DIR`: Auron's tails against his legs
  standing, walking and running at x1 and x2 and started at sixteen moments of the stride, and no chain on his arm.
- `ClothFallbackTests`, `ClothJobStateTests`, `ClothCullTests`, `ClothGarmentTests`: the surface cloth, its Burst job and
  memory, the cull, the garment pins.
- The brief filter for cloth lanes:
  `tools/unity.sh test EditMode "Cloth|Hair|WeddingOutfit|Retarget|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.

Live, on x-left (`tools/xleft.sh`), developer saves only:

- **Run/stop clips at ×0.25, ×1 and ×2, 60 fps**, before and after:
  `--devsave=73 --yuna-outfit=wedding --camera=third --selftest-model-detail --md-actors=c002 --md-clip=DIR
  --md-clip-frames=N --md-run-stop=U --speed=S --fps-cap=60` (`--md-run-stop=U`: the leader runs U game updates, stands
  U, runs back; the same starts and stops at every speed). Look at the stops: a chain must settle where it rests
  standing, not somewhere new each time. Add `--md-clip-view=feet|body|face` to follow the first `--md-actors` actor
  with that close-up instead of the game camera (the feet and the hem are hard to judge from a room camera).
- **One battle stance**: `--battle=34,0,0 --md-victory` (or devsave 7 `--battle=8,0,4`).
- **Close-ups from behind and from the side**: the back of the legs and the panel in front of them.
- `tools/xleft.sh sweep 7 15 27`, exact.
- Cost on x-left `--exclusive`: main-thread work less waits, render thread, GPU, mean and p95, before and after.

## Past failures

- **B194 hd-sleeves**: Yuna's sleeves stuck straight out on a culled character (the game runs no cloth for it). FFXU's
  own cloth was added for those surfaces.
- **B208 cloth-drape**: FFXU's cloth hung about 0.5 bind units looser than the game's: one tuning for every part. Fixed
  by reading each part's own damping, gravity, anchors and compress stiffness from the `.chr`, welding seam splits
  (auto-pinned parts 40 → 9) and settling in the Burst job (cut and re-entry spikes 250-330 → 4-12 ms). Left: 9 parts
  pinned at their bone (`c104`, `c107`).
- **B218 cloth-cull-root**: the Free-camera census failed at random: the cull kept the first drawn frame's root while
  Free holds the game. Now one off-screen decision a frame, from the root drawn that frame.
- **B247 garment-pins**: a cloth vertex drawn by its skin followed the legs instead of hanging from where it is sewn
  on.
- **B438 costume-cloth**: FFX-2 Rikku's scarf flipped sides of her leg; the wedding feathers cut through Yuna's arm;
  cloth ran slow at ×4 (a 0.05 s step cap). Fixed with authored-side collision, the ornament rule and game-time
  substeps. Left: coupled-link scarf ends 0.26 off at ×4.
- **B469 wedding-dress-cloth** (this page): Yuna's heel came through the back of the wedding dress when running and in
  battle; the waist feathers turned at rest. Causes: the thigh's side was read in the hips' frame; there was no foot
  capsule and only joint tips were tested, so a link cut through the shin between its joints; the waist spray's twin
  strand was never driven. Fixed by the per-thigh frame, origin-side shin and foot, the foot capsule, the
  segment-through-limb push and sibling strands, for every chain.

- **B507 x2-yuna**: FFX-2 Yuna on Tidus's motions (walk-model mod): a lump at the crown, the side panel and the red
  rope through the legs, the hair tail flipping sides in the idle. Causes: hair joints on the skull were turned as
  chain links (crown 0.29-2.06 of a head radius); unmapped foot and hair runs became drapes that flipped 35 times a
  minute; chains lost their last link where the model lacks the end element (90, 93, 102, 108, 115, 121); and the skin
  between joints went 0.92-0.93 of a leg radius into the legs with every joint outside. Fixed by the skull rule, the
  unmapped-run rule, end links and the skin pass, for every model.
  Left over: Rikku's side panels (`x2_c026` Cloth.1 left thigh 0.45, `x2_c202` Cloth.0 right thigh 0.55) and HD
  Yuna's `x2_c201` Cloth.2 (left shin 0.55) still go into a leg walking. Their deepest vertices are weighted to the
  panel's first link (0.93-1.00), so turning it keeps them out only as far as the 60° turn cap allows (a follow-up).
- **B594 wedding-train-fabric**: Yuna's wedding train moved like jelly. Causes: the c121 skin is weighted across
  panels, so panels that each kept their own links stretched the skin between them up to 8.5×; the drape spring was
  under-damped (1-6 swings back after a stop); and the outward lean pushed the panels wider than the sheet. Fixed by
  seams, damping, a softer pull with gravity scaled, the authored lean and the side-ledge floor rule, for every drape.

- **B616 wedding-train-slope-friction**: on a slope Yuna's wedding train slid down in front of her and sank into uneven
  ground. Causes: nothing held a lying link against gravity along the floor; the bend limit was measured from a hanging
  link that points downhill of the floor; the floor uphill of a joint was taken for a ledge. The tests before it had
  only level floors with steps. Fixed for every drape chain ("Slopes" above).
- **B625 seymour-robe-cloth**: as the walking model, Seymour's robe flew up to one side and slammed down every few frames
  while he stood still (owner, omeg00, ×2). Cause: the rig map names the robe's own legs `Cloth.0` and `Cloth.1`; on
  another member's motions they became drapes. Their joints lie on the axis of the leg they are in, so the leg's capsule
  and the skin pass pushed them out every step, with no authored side to push to (`PushOutCapsule` needs a fifth of a
  radius), and the joint came out on another side each time: 83 side flips a minute standing, cloth 0.99 of a leg radius
  in. Neither FFXU's cloth surface nor the game speed had a part in it. Fixed by leaving such chains to the pose.

Lessons:

- A fix for one outfit is a fix for every chain: test the rule with a scarf, a panel and an ornament.
- "Which side" must be read in the frame of the bone that moves the link, not the chain root's.
- Test the segment, not only the tips, and the skin, not only the joints: a vertex on two bones goes where neither
  goes.
- Run every check at ×0.25, ×1 and ×4: speed bugs hide at ×1.
- Look at the model's own bones (a branching joint carries more than one strand) before tuning a spring.

## Menus: one figure path (lane B511)

Owner reports hiku05 (build 229): the party chooser showed Auron with two right arms (both looks) and wedding Yuna's
back feathers "rotated wrongly and clipping through her". The chooser and the battle's reserve portraits each staged
their own figure, with rules of their own. Both now build it through `Runtime/UI/MenuFigure.cs`, by the field's rules.

- Party chooser and formation (`PartyPickerStage`): parts by `MenuFigure.PartsMask`; a retargeted model gets the
  field's chain driver (`ClothChainDriver.CreateRetargeted`), a model on its own skeleton is hung; idle clip.
- Battle reserve portraits (`StateView3D.ReserveHolderCache`): the same parts rule, from the battle's own actor; the
  holder's field driver when it has one, else the same builder; idle clip.
- Loading showcase (`LoadingView`), party pool: a member staged whole on its own skeleton gets the same cuts
  (`MenuFigure.StageParts`) and is whole again when it goes back to its pool; no chain rule; `BoneDriver.Play`.
- Loading showcase's aeons and gear, aeon pages (`AeonPreviewPane`), enemy editor previews: no party model, so no
  character parts to cut and no retargeted chains; `BoneDriver.Play`.

Parts: while the character's actor is in the room, a menu shows what the field shows (`StateView3D.LiveHiddenMask`:
the character as drawn now answers before a second, hidden actor of the same model);
outside the room it gets the game's rule for a menu character (`HiddenParts.MenuDefault`: `TkCh_Allocate` hides
Auron's model 1 and shows Rikku's). The parts that go with a pose set follow the idle the figure plays (lane B542,
`HiddenParts.ForPose`): Auron has two right arms, model 1 free in the sleeve (his battle motions) and model 2 tucked
in his coat (his field motions); in a battle the game hides 2 and shows 1, in the field and its menus the other way
round. On his battle idle the chooser shows model 1; with the field's pair it drew the tucked hand stiff across his
chest beside an empty sleeve (owner report hiku19). No other party model hides parts by pose. Rikku's claw hides her
forearm on top of either. The cut is the instance's state,
so it is written again when an instance is re-staged or gets new detail meshes.

Chains step by the pose clock's game time: a pause holds them, a jump re-seeds them. The idle clock wraps at
its loop's end: that is one step across the seam, not a jump (review B511: the chains snapped back at every
turn before). A reserve portrait's chains are stepped by its figure alone: the world's cloth pass
(`StateView3D.TickReplacementCloth`) passes a holder whose figure has chains over, so they move once a frame, by one clock.

Numbers (developer save 82, the census above, before the fix). The chooser's c003 drew all 17 submeshes whole, the 5
of model 1 among them (1613 triangles on bones 39, 40, 48 and 84): one arm outside the coat and one inside. Wedding
Yuna (c121 standing in for c002): the feather spray is chain `Cloth.0`, 3 links, authored 91 degrees off straight
down; the chooser hung it at 21 degrees, through her back, while the 6 skirt and veil chains (authored 0) hung right.
After the fix the same two lines read (chooser, then the field's character): Auron's 5 submeshes of model 1 cut,
as the field's Auron in the room has them (`hidden 1 applied 1`); the feather spray at 89 degrees in the chooser
and 90 in the field; `Cloth.1` to `Cloth.6` at 104, 11, 13, 8, 12 and 7 degrees in the chooser, at 107, 8,
12, 8, 12 and 6 in the field. A model on its own skeleton keeps
the hang rule: the field moves those chains with the game's cloth, which does not run for a menu figure.

Census (`--selftest-party-picker --devsave=N --picker-models`, developers' saves): `ffx picker models:` lines list
each figure's submeshes by model id (`id:triangles`, `/cut` while clipped away, `@` the bones they follow) and each
chain's angle from straight down as authored and as posed. The `world` line (`StateView3D.HiddenPartsReport`) lists
the field's characters in the room with their masks, submeshes and the same chain angles, to compare number by
number. Review B511 made it a check: the `census` line counts the figures (`PartyPickerStage.PartsCensus`) and
the run fails when one cuts other parts than its character in the field has hidden (or, for a character outside
the room, than the game's menu rule says); Rikku's forearm under her claw is the one cut it leaves out. Tests:
`MenuFigureTests` (the rule over all eight party models, the outfits, the census),
`ClothSideTests.AMenuFigureKeepsTheWeddingFeathersAsTheFieldDoes` and
`ClothSideTests.AWrappedIdleClockStepsTheSpraysAcrossTheSeam`.
Nothing here is exposed to Lua: a figure rule is engine behaviour, not mod data.
Frame (`--picker-models`, review B511): the chooser's figures share one frame (`PartyPickerStage.PlaceParty`, the
owner's report of 12-18 02:35): one camera distance for every member, the most the party needs, and one floor line for
their feet, so each figure keeps its height against the others; a member is never scaled, whatever it wears. The
`frame` line (`PartyPickerStage.FrameCensus`) checks it: every figure on that distance, no figure's height (feet to
head) more than 1.3x the median (`MaxFitOverMedian`), and each figure's feet and head inside its cell, drawn as the
player sees a member under the cursor and not. The run fails when any is broken. A member drawn by
`--picker-closeup` is left out: that framing is 2.4x the whole body with the head cropped, a check's view of a
garment, not of the rule.
