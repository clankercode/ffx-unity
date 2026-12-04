# Lane R5 `ragdolls`: KO'd fighters fall as ragdolls, get pushed around, and run back when revived

Read `docs/lanes/RULES.md` first; its rules apply here. Then read:
- `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs`: `UpdateActors` and `BoneDriver` (how every character's bones
  are posed from the game's decoded pose each frame; this is where FFXU can take a body over);
- `native/ffx-unity-core/src/battle.rs` (FFXU's battle view: each battler's KO flag and its field character's
  `slot`) and the snapshot's `Battler` (`Dead`, `Exists`) and `Actor` (`Kind`, `Hidden`, `Motion`) in
  `Api/GameStateApi.g.cs`;
- ffx-rust `docs/formats/battle.md`: the battle actor, the command clean-up (`MsSetChrPosAfterSummon`,
  `MsReturnSummon`: how the party leaves for an aeon and comes back), `stat_death`, `MsRelife`.

## Why

The owner, 2026-12-04:
> "so when characters are KO'd and you summon an aeon they get up and run out of the way. Instead, when they're
> KO'd we should just let them ragdoll. And have physics with other stuff, so that if an aeon comes in and has a
> gust of wind and they're too close their body might get blown around, or if another enemy runs over/through them,
> they'll collide. Once they're revived they should run from wherever they get up back to their spot to keep
> fighting."

It has always looked funny; the owner wants it funnier, and physical. This is a Remastered-look feature: it changes
what is drawn, never what the game does.

## The rule that never bends

**The game is not changed.** Battle outcomes, turn order, timing, the game's positions, and what the game's scripts
see stay exactly as in Classic. FFXU only draws a body somewhere else, in another pose. Nothing waits for the
ragdoll: if the game needs the character (its turn, a revive, an action on it), the drawing catches up to the game,
never the other way round.

## Design

1. **Falling.** When a party battler's KO flag is set (FFXU's battle view, matched to the drawn actor by `slot`), FFXU
   takes over that body from the game's pose at the moment it is KO'd:
   - **The rig** is built at run time from the model's own skeleton (bone hierarchy and skin weights; no hand-made
     per-model assets): capsules on the bones that carry real weight (hips, spine, head, upper and lower limbs),
     joined with limited joints. Aim for 10 to 15 bodies a character. Cloth (`ClothView`) keeps working on the
     ragdoll's bones.
   - **The fall** starts from the game's current pose and velocity, so it crumples naturally from whatever the
     character was doing. Use the game's own death motion for the first moments if that looks better, then let go.
   - **The ground** is a collider at the battle floor (start with a plane at the party's foot height; use the battle
     map's mesh where the floor isn't flat, if it stays cheap). Bodies are kept inside the arena with soft bounds, so
     nobody is lost off screen.
2. **Staying down.** While KO'd, the body stays where physics leaves it:
   - when the game makes a KO'd member get up and run off for an aeon, FFXU keeps the body lying where it is
     (the game's pose and position for that character are ignored while KO'd);
   - when the game hides the KO'd member (the party off the field during an aeon's fight), FFXU keeps drawing the
     body;
   - when the party comes back after the aeon, a still-KO'd member stays where the body lies.
3. **Being pushed.**
   - **Other bodies:** every other battle character (monsters, the aeon, standing party members) gets kinematic
     colliders on its posed bones, moved by the game's pose each frame. A monster walking over a body or an aeon
     landing on it shoves it.
   - **Wind and blasts:** an aeon's entrance pushes nearby bodies outward from where it lands (a radial impulse
     sized to the aeon). Big hits (an overdrive, an aeon's attack) do the same from where they land, using FFXU's
     battle view (who acts on whom) and, where lane R1's effects layer knows an effect's position, that. Pick a
     handful of signature moments that read well and are cheap, and say which in the report.
   - **Funny, not broken:** exaggerate a little (bodies tumble and roll), but no jitter, no stretching, no bodies
     sinking through the floor or flying off, and nothing launched into the camera.
4. **Getting up and running back.** When the KO flag clears (Life, Phoenix Down, Auto-Life, the game's own revive):
   - blend from the ragdoll's pose into a getting-up pose at the body's place, facing the party's spot;
   - run from there to the game's position for that character, then hand the body back to the game's pose;
   - **budget:** about as long as the game's own revive takes. If the game starts something with that character
     before the run ends (its turn, a command, a hit), speed up and blend in; never delay the game. Never let the
     body pop.
   - **The run cycle:** the game's own run motion for that character. Find the cheapest correct way to get it (the
     game's party running in after an aeon, or the import's `chr-motions` decoded locally; nothing from the game is
     committed) and say which.
5. **What follows the body.** While a body is away from the game's position, the things drawn on it follow the body,
   not the game's spot: the battle UI's target marker (lane B10's), damage numbers on it, status effects drawn on
   it. The camera stays the game's.
6. **Time.** Physics runs on the game's clock: stopped while the game is paused (F12 pause, step, the Esc menu),
   scaled with the game speed (×1.5, ×2, ×4), deterministic enough that a replay of a save looks the same. Run it
   with `Physics.simulationMode = Script` and step it yourself.
7. **Looks and settings.**
   - Remastered only: `--look=classic` and the sweep keep the game's own behaviour (characters get up and run off).
   - A setting on B7's Gameplay (or Graphics) page: "KO'd fighters: Ragdoll / Classic", default Ragdoll. Add it
     after B7 lands; until then, a `--ragdolls=on|off` flag.
8. **Cost.** Physics for up to three ragdolls and their colliders: under 0.3 ms a frame on x-left at 1920×1080,
   nothing allocated per frame, and nothing at all when no one is KO'd. The >100 fps floor stays.
   - **Accepted by the owner, 2026-12-04:** the cost as measured. Three bodies falling took 0.316 ms a frame at 60 fps
     (cost run 3, 20261204-181024, with 8 and 2 solver iterations), 0.344 ms with the 12 and 4 the fall was reviewed
     with and keeps (cost run 2, 20261204-180650); `Physics.Simulate` was 0.25 to 0.28 of it. Lying: 0.16 to 0.17 ms.
     Nothing allocated. `--ragdoll-cost`'s limit is 0.4 ms.

## Out of scope (first slice)

- Monsters' deaths (their dissolve effects stay the game's). Mention whether a ragdoll for some monsters would work
  well later.
- The field (outside battle).
- Changing what the game does in any way.

## Checks

- **EditMode tests:** the rig builder on a test skeleton (body count, joints, limits); the hand-back blend arrives at
  the target pose within its budget; physics doesn't step while paused and steps 1.5 times as far at ×1.5.
- **Player runs** (`--language=en`, `--assume-focus`, a fresh `--data-dir`; on x-alpha or x-left through
  `tools/xleft.sh`, never on this machine, as RULES.md says), from a
  developer save or `--loadpack` in a battle where a party member can be KO'd and an aeon summoned (say which).
  A self-check flag `--selftest-ragdolls` drives it:
  - KO a member (the F12 tools or the game's own path), and check that the body falls and comes to rest on the
    floor, inside the arena;
  - summon an aeon, and check that the body stays (not running off), is pushed on the aeon's arrival, and is shoved
    by a monster's or the aeon's colliders;
  - revive it, and check that the body gets up where it lies, runs back, and hands back to the game's pose with no
    pop (bone positions within a small distance at the hand-back frame), before the character's next command plays;
  - **the game is unchanged:** the battle's snapshot fields (HP, CTB, turn order, the game's positions) are equal
    frame for frame between a run with ragdolls on and one with them off, from the same save and inputs.
- **Pictures and a short clip** in `.scratch/r5/`: a body lying after a KO, being pushed by an aeon, and the run
  back. Then the visual-review-and-fix skill until both reviews pass (it should look physical and a bit comic, not
  broken).
- **Real GPU:** a visible run on x-left (`tools/xleft.sh`) with frame times (the cost above).
- Linux build, EditMode tests, the privacy check.

## Files

- **You own:** new `Runtime/Battle/Ragdolls/` (the rig builder, the controller per body, the forces, the hand-back),
  its self-check and tests.
- **Small, named changes allowed in:** `StateView3D.cs` (a seam so a body's bones can be driven by someone other than
  the game's pose, with a blend weight; keep `BoneDriver`'s cost when unused), `UserSettings.cs` and B7's page (the
  setting, after B7 lands), and B10's target marker (to follow a moved body; coordinate with lane `battle-ui`).
  Battle-ui's slice 2 changes the battle UI and lands soon: build the rig, the physics and the `StateView3D` seam
  first, and touch the target marker only after `git merge ffxu-dev` has brought slice 2 in.
- If FFXU's battle view needs a field it doesn't have (for example the game's revive moment, or when the party leaves
  for an aeon), add it to `native/ffx-unity-core/src/battle.rs` as an additive field, without changing the ABI's
  version or existing fields.

Commit in your worktree, `lane(ragdolls): ...`. When a slice is green, ask the lead to land it. Report at most 400
words.
