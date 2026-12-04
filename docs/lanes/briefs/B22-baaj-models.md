# Lane B22 `baaj-models`: Klikk's size in battle, Rikku's goggles and the Al Bhed's guns

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 020, in Baaj Temple, on their own game save:
- **Klikk is not drawn in its battle.** The cutscene's Klikk and the CTB portrait show it, and some particles play,
  but the near cameras show no battle model. A far camera showed Klikk's body at about twice its size.
- **Rikku keeps her goggles on, and the Al Bhed have no guns**, in the cutscene after Klikk. Rikku takes her goggles
  off in that scene, but FFXU still draws them. Several Al Bhed hold their hands as if holding guns, and no gun is
  drawn.

The backlog entries have more detail: `docs/lanes/BACKLOG.md`, "Klikk is not drawn in its battle" and "Rikku keeps
her goggles on".

## The owner's save (read-only)

- The save is the main tree's `.scratch/owner-2026-12-04/baaj/ffx_019-klikk`, a game save, not developer save 19.
- Copy it into your worktree's `.scratch/` and load it with `--loadpack=<copy>`.
- Never write to the original. Delete every copy on x-left when you're done (`tools/xleft.sh clean`).

## What the lead found

- **Characters' root size.** `Runtime/StateView3D.cs` sets each character root's `localScale` from `RootScale(a.World)`
  (about line 366, and the doc comment at line 382). That is the size the game's root matrix carries on top of the
  model's own scale: most characters' is 1, and Valefor's is 4. If a monster's battle model already carries its
  size (in the imported glb, or a battle-only scale field), applying `RootScale` too would draw it twice as large,
  and a twice-large body puts the near cameras inside it. That fits "missing up close, twice the size from far". It
  is a lead, not a finding.
- **Hidden parts.** The game hides a part with a zero matrix, and FFXU turns that into a tiny scale
  (`StateView3D.cs` ~542). Goggles may instead be a mesh group or texture an event's model command switches.
- **Props on bones.** Weapons are bound to bones; see `--selftest-pose`'s weapon lines and the ragdolls lane's notes
  on weapon binding. Al Bhed guns may be a prop model the event attaches, which FFXU never loads.
- **The tools.** `docs/dev-tools.md`, "Pose": `--selftest-pose` logs what the snapshot gives each model (root-matrix
  scale, posed bones, weapon binding, what the game hides). `--battle=F,G,N` does the same in a battle, and
  `--loadpack=... --pose-watch=S --pose-tap` follows a scene.
- **How the game does it:** ffx-rust (`upstream/ffx-rust/crates/`, read-only), the ff33 knowledge index
  (`/data/projects/ff33`), and gd-ffx (`upstream/gd-ffx`), which draws the same models.

## What to build (in this order; ask the lead to land each part when it's green)

1. **Klikk's size.**
   - Log Klikk's actor scale, root matrix and model bounds in battle (from the save, or `--battle` with Klikk's
     formation), against the cutscene's.
   - Find which scale is applied twice, or which is missing, and fix the path for every monster that sets it, not
     Klikk alone.
   - Check a few other monsters and aeons, Valefor's 4 included, so that nothing else changes size.
2. **Hidden parts and props.**
   - Log the event's model and part commands for Rikku and the Al Bhed in the scene after Klikk, against what FFXU
     draws.
   - Honour them for every character: parts the game hides, and props attached to bones (load the prop model if
     FFXU doesn't).

## Checks

- **Pictures, before and after:** Klikk in battle from a near and a far camera; Rikku with her goggles off when the
  scene takes them off; the Al Bhed holding their guns. Classic and Remastered both.
- **A self-check that fails** if a monster's drawn bounds and the game's size differ by more than about 10%, run on
  Klikk and two other monsters. It must stop in about 5 s when stuck (RULES).
- **x-left:** runs with their GPU lines (others under 10%, box CPU under about 60%). Sweep only the saves your change
  can touch, the battle saves and a few with aeons. No full sweep (RULES).
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check.

## Files

- **You own:** this lane's changes to `Runtime/StateView3D.cs`'s character size, part and prop paths, a self-check
  in `Runtime/SelfTests/`, and their tests.
- **Small, named changes allowed in:**
  - the snapshot (native `ffx-unity-core` state and `Api/GameStateApi.g.cs` through its generator), if a scale,
    part or prop field is missing;
  - the importer, only if the glb's own scale is the cause.
- **Coordinate:**
  - `ragdolls` (R5) owns weapon placement on KO'd fighters, so don't change its weapon blend;
  - `cloister-doors` touches `StateView3D.cs`'s object matrix path, so keep to the character paths.

Commit in your worktree as `lane(baaj-models): ...`. Before "ready", run a review-and-fix pass with an independent
Opus reviewer at effort high or medium (never xhigh). Report in at most 400 words.
