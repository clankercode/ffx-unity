# Lane B132 `anim-layer-spec`: a design spec for an animation layer that survives model replacement

This lane writes a spec for the owner to approve. It changes no runtime code. Small throwaway measurements and
prototypes (in `.scratch/anim-layer-spec/`, never committed outside it) are fine where a number decides the design.

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Frame time is work, not the gap" and "Lua first, grow the API".
- `docs/lanes/BACKLOG.md`, the entry "An animation layer that survives model replacement" (the owner's ask and the
  lead's five-point proposal), and the speed and animation entries it says to group with ("Battle effects' animated
  textures lose frames at higher game speed", "3D objects animate in steps too", "Hair, tassels, sleeves and weapons
  at wrong angles").
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (the port's design) and `REQUIREMENTS.md`.
- The code that moves and reads bones today: `Runtime/StateView3D.cs` (posed bones copied onto the classic model,
  the blend of the last two updates), `Runtime/PoseJobs.cs`, `Runtime/Look/ModelDetail/` (`ModelRetarget.cs` and its
  README: B90/B116 already retarget `c00x` field actors to `c10x` cutscene models), `Runtime/Battle/Ragdolls/`,
  `Runtime/Effects/ClothView.cs`, the weapon group and the CTB portraits' head framing (`Runtime/UI/Battle/`), and
  how the native side hands over poses and motion ids (`native/`, the snapshot's character records).

Write in English. One commit per step (or more).

## The problem

FFXU copies the game's posed bones onto the classic model each update. Every pose is tied to the classic
skeleton's bone list, so a new or higher-detail model only moves if someone writes a retarget for it by hand (as
B90 did for `c10x`), and every system that reads bones (weapons, ragdolls, cloth, portraits, effects) reads the
classic bone indices directly. The owner wants a layer where replacement models "just work" later.

## What to do

1. **Survey.** List every place that reads or writes character bones today, with what it reads (bone index, name,
   world matrix) and why. List the game's skeleton families (`chr/skl/kNNN` motion groups) with bone counts, and
   how the game names a motion and its frame and speed in the snapshot. Measure today's pose cost per visible
   character (main thread and jobs, x-left `--exclusive`, a busy field room and a battle) as the baseline.
2. **Design.** A spec in `docs/superpowers/specs/2026-12-07-animation-layer-design.md` covering, at least:
   - the canonical rig per skeleton family (Unity Humanoid for people, or not, and why; named generic rigs for
     monster families), the rest-pose correction, and how a family's bone map is made and checked (by tool, not by
     hand per model);
   - pose retargeting by default from the game's pose to the canonical rig to whatever model is shown, and what a
     replacement model must provide to "just work";
   - clip overrides keyed by the game's motion ids, sampled at the game's motion frame and speed so the game keeps
     owning position, timing and events;
   - sampling at the drawn moment between game updates (smooth at any game speed and frame rate), and how this
     replaces today's two-update blend;
   - named sockets and how weapons, ragdolls, cloth, portrait framing, effects and the hand-back move onto them;
   - the Lua mod API surface (what a content pack registers, in hot-reloadable Lua where it fits);
   - Classic stays bit-exact (the sweep), and the cost budget: every visible character retargeted every frame
     within the 100 fps budget (Burst jobs, no per-frame allocations), with the numbers that back it;
   - a migration plan as a list of lanes, each small enough to review, in order, with what each proves.
   Offer two or three approaches where there is a real choice, with your recommendation, and list the open
   questions only the owner can answer.
3. **Prove the risky part.** If one step decides whether the design works (for example retarget cost for a full
   battle, or whether a Humanoid map holds for Kimahri and the Ronso), measure it with a throwaway prototype and put
   the numbers in the spec.

## Checks

- The spec has no placeholders, no contradictions, and every claim about today's code names the file.
- Lines at most 120 characters. `python3 -I tools/check-privacy.py` clean.
- No runtime code changed (`git diff --stat ffxu-dev...HEAD` shows only the spec, the report and docs).

## When done

Write `.scratch/anim-layer-spec/REPORT.md` in the worktree, first line `ready <sha>`: where the spec is, the
recommendation in a few lines, the measured numbers, the open questions for the owner, and the proposed lanes.
Commit it with `git add -f` as the last commit, clean your run folders on both boxes, and stop.
