# Lane R1b `pyreflies`: finish and polish the PyreSmoke pyreflies

Opus, effort high. The owner, 2026-12-05: "finish the new pyreflies and polish it -- the standard is high, it must
be beautiful, mysterious, and evoke the mystery and energy of pyreflies."

## Where it starts

- **The design:** PyreSmoke, commits 153e428 and 31d253f on `lane/fx-remaster`. It draws camera-facing quads with
  one shader (`FfxuPyreSmoke.shader`, `PyreSmoke.cs`). A trail is a slice through drifting, warped 3D noise, in
  iridescent colours, with a bright head, faint cross streaks and ghost rings. The trail history is in game time.
  `--fx-sandbox-smoke` (FxSandbox.cs) draws three pyreflies on wandering paths.
- **The part-1 lane's notes:** `lane/fx-remaster`, `.scratch/r1/HANDOVER.md` (pyre-smoke, Opus medium). Read it
  first. The older `.scratch/r1/HANDOFF.md` has the owner's words in order.
- **The gallery:** `~/served-html/ffxu/fx/pyreflies/`, group `pyresmoke`, with two 60 fps sandbox clips.
  `index.html` is static: build it with `~/served-html/scripts/build-gallery.py` from `manifest.json`, and run that
  script's checker.

## This lane's branch

`lane/pyreflies`, worktree `/data/projects/ffx-unity-wt/pyreflies`, from `ffxu-dev`. Bring over only what PyreSmoke
needs from `lane/fx-remaster`: the shader, the component, the sandbox flag and its noise texture. Cherry-pick or copy
them. Don't merge that branch: it carries the old VFX Graph stack (FfxuPyreflies.vfx/.hlsl, FfxuVfxBuilder, the
beam and swirl variants), which the owner paused and nobody has reviewed. None of it lands.

On `ffxu-dev`, `InstallPyreflies` is an empty partial method, so every death draws the game's own (Classic)
pyreflies today. The earlier lands (44b5664, 614bf72) brought in only that seam and the footprints.

## What the owner wants the pyreflies to be

In their words, over two days:
1. "absolutely gorgeous (and work at any fps)".
2. "replicate the laser-slice-thru-smoke kind of effect": a hard, bright line where light cuts through smoke.
3. "making the light spots connect to trails always, adding subtle lens flares".
4. "all of the smoke from pyreflies is colorful/irridescent. none of it is boring and gray."
5. "a swirling smokey pattern, more defined like it has caustics".
6. Now: beautiful, mysterious, and carrying the mystery and energy of pyreflies. In the story they are the
   spirit-energy of the dead, drifting up and away. They should feel alive and a little unknowable: they swirl,
   pulse and rise, not just slide along a path.

The owner judges by eye from the gallery. Earlier lanes lost their way by iterating on numbers without looking.
Look at your own frames every round, at full size and in crops, and say plainly what's still wrong.

## Known flaws to fix first (from part 1)

- Each quad's rectangle shows faintly where the halo is cut at its edge (a hard edge around x 1200 at 2.5 s in
  `pyresmoke-sandbox.mp4`, and a clipped arc at the bottom right).
- Stair-step banding in the trail, from noise that's too coarse.
- Fan or arc artefacts where the path turns sharply.
- Ghost rings that read as plain circles.
- Smoke that looks like painted ribbons rather than lit, volumetric smoke; slow motion; no hard "laser" cut line.

## Scope

1. **First proper draft.**
   - Fix the flaws above.
   - Hook into a real death through the `InstallPyreflies` seam: flies spawn from the fiend's body points and follow
     the game's death timing.
   - A native fix in `fxevents.rs` only if the hook needs one (part 1 mentions "Kept" owners), with a native test.
   - A setting, Pyreflies: Classic / Smoke. Under the Remastered look the default is Smoke; under `--look=classic`
     it's Classic.
   - Remove the debug flag `--pyre-dbg`. Keep `--fx-sandbox-smoke` as a developer flag.
   - EditMode tests for the hook's spawn logic and the setting.
2. **Gallery update 1 (the draft).**
   - A new group, "PyreSmoke draft".
   - Clips: the sandbox at 1920x1080, a 1:1 crop of one pyrefly, and an in-game clip from a real death showing
     Classic beside Smoke.
   - A short note: what changed, and what's still wrong.
   - Then message the lead "draft in gallery".
3. **Polish rounds.** Iterate on the look until it meets the standard above. For each round:
   - make a change;
   - render on x-left;
   - look at the frames (full size and crops) and judge against the six points above;
   - write one line in `.scratch/r1b/ROUNDS.md` (round number, what changed, what you saw, what's next).
   Keep the best clips of key rounds. Stop when another round no longer makes it clearly better, or after about
   20 rounds, whichever comes first.
4. **Gallery update 2 (the polished version).**
   - A new group, "PyreSmoke polished".
   - The same three kinds of clip as the draft, plus a before/after against the draft.
   - Say how many polish rounds there were, and what each key round changed (from ROUNDS.md).
   - Then message the lead "polished in gallery".
5. **Cost.**
   - One `--exclusive` run (300 s at most) at 1080p during a death: the GPU time with Smoke against Classic, for
     the worst case (several fiends dying at once).
   - The whole game must stay above 100 fps on x-left.
6. **Ready.**
   - Gates green on the lane: clippy, native tests, `tools/unity.sh check`, EditMode.
   - Message the lead "ready". The lead runs an Opus review-and-fix and lands it.

## Rules

- Players run only on x-left, through `tools/xleft.sh`. The GPU lock is shared; use `--exclusive` only for the
  cost run.
- Every run: `FFX_NO_STEAM=1` and an isolated data dir.
- Clips at 60 fps, played at real speed (one picture per 1/60 s of game time).
- Nothing of the game is committed or shipped. Clips in the gallery are fine.
- Run the privacy check after `git add`, then commit.
- Commit messages carry no attribution lines.
- Kill only your own processes, by exact PID.
- Never close the Unity Hub editor.
- Clean up `.scratch` and your x-left folders at the end.
- Don't touch `lane/fx-remaster`; it stays as the record.
- See `docs/lanes/RULES.md`.

## Files

- `unity/FFXUnity/Assets/FFXU/Effects/Resources/FfxuPyreSmoke.shader` (from fx-remaster)
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/PyreSmoke.cs` (from fx-remaster)
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/FxSandbox.cs` (the `--fx-sandbox-smoke` flag). It isn't on
  `ffxu-dev`: fx-remaster added it in c899a50 (284 lines), along with the beam/swirl sandbox. Bring over only the
  sandbox frame and the smoke mode, not the VFX variants.
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/RemasterDefaults.cs:14`: the `InstallPyreflies` seam
- `native/ffx-unity-core/src/fxevents.rs` (death events and owners)
- 31d253f also rewrote URP settings assets (PC_RPAsset, DefaultVolumeProfile, URP global settings,
  ProjectSettings). Don't bring those over unless the effect needs them, and if it does, say why.
- The settings page (Settings → Graphics or Effects)
