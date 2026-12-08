# B161 fire-fixes: missing cloister flames, pale flames, fire on weapons and gear

Owner bug reports (2026-12-08, build 090), read-only copies with the owner's picture, snapshot and save under
`/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/`:
- `2026-12-08_1736_klyt10` (Kilika Trials, `klyt10`, picture in Classic): "Kilika cloister has these massive flames
  that are basically nonexistant in remastered look."
- `2026-12-08_1816_klyt01` (Kilika Pilgrimage Road, Remastered): "these remastered flames probably need to be a bit
  brighter".
- `2026-12-08_1817_klyt00_a` (Kilika Woods battle, Remastered): "Lulu's fire moggle weapon could use some
  remastering. this goes for all fire on weapons / gear."

## What is known

- Remastered fire: `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/` (`FireCatalogue.cs` rules from the game's own
  fire table `g_FpData`, `FireDetector`, `FireReplacement`, `FireRuntime`, `FireScreenProbe` (B136), the shader
  `Resources/FfxuRemasterFire.shader`). History in `docs/lanes/BACKLOG.md`: B59, B65, B110, B122 `fire-sizes`, B131
  `fire-looks`, B136 `fire-screen` and its open follow-ups (e)-(h).
- `FireCatalogue.cs:268` deliberately leaves out `klyt10` p13/p14 ("burning doorways", filed as cutscene infernos)
  and p28. The owner's "massive flames" are likely those doorways, or the five catalogued `klyt10` rules hide the
  game's cards and draw too little. Find out which from the owner's Classic picture and a Remastered picture at the
  same place.
- B136 follow-up (f): the flame ramp (`c3 = (1.0, 0.90, 0.62)`) reads pale at high `tempScale` and in daylight, with
  `klyt01` named. Follow-up (e): the probe measures unoccluded into an sRGB target while ClassicPost is depth-tested
  into UNorm, so some fires read brighter than Classic, and paired census medians matter (g). Fix the measure and
  the ramp, not per-room constants.
- Fire on weapons and gear (Lulu's moogle dolls with fire, fire-element weapons, and any equipment effect that draws
  flames) is the game's own battle effect, drawn as Classic today in both looks.

## Do (fix the class, not each report; Classic stays exact)

1. **Cloister flames.** Make large scripted fires that stay on screen during play (the `klyt10` doorways and any
   others like them: check every excluded program in the catalogue comment, and the census for fires never
   replaced) show in Remastered at least as strongly as in Classic. Either replace them with a Remastered look that
   fits their size and shape (a wall of fire, not a brazier), or keep the game's own draw in Remastered when no
   replacement fits. Nothing the game draws as fire may vanish in Remastered.
2. **Pale or dim flames.** Fix B136 (e)-(g) in the measure, so Remastered fires match Classic's on-screen strength
   (paired), and make the flame ramp read as fire in daylight (`klyt01`) as well as at night. One rule for all
   fires.
3. **Fire on weapons and gear.** Find how the game draws weapon and gear flames in battle (the effect, its owner
   bone or weapon model) and give them a Remastered look: the same fire language as the field fires (soft, warm,
   flickering, smooth between updates), following the weapon each frame. Cover every weapon and gear item that
   draws fire (a census over the weapon effect table if cheap), not only Lulu's moogle.
4. Lua first where it fits (a Settings row or tuning values), per RULES; the render work stays in C#.

## Saves

Copy the owner's saves you need into your run folder for `--loadpack=` (read-only originals; never write or commit
them; delete your copies when done): `klyt10` `last-save/ffx_000`, `klyt01` `last-save/ffx_101`, `klyt00_a`
`last-save/ffx_102` (a Kilika Woods battle with Lulu). Developer saves and `--battle=` for the rest.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob"` plus any new tests (the rule for
  scripted fires, the ramp, weapon fire placement).
- `--selftest-fire-census` (or the fire census self-test) over every catalogued room: no fire missing in Remastered,
  paired strength medians reported before/after.
- Live: before/after pictures per case in both looks, and one 60 fps clip of a weapon fire in battle, under
  `.scratch/fire-fixes/` (never in git); `tools/xleft.sh sweep 7 15 27` exact; cost (main-thread work, render, GPU;
  mean, p95) before/after in `klyt10` and in one battle.

## When done

`.scratch/fire-fixes/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix, pictures,
cost, files changed, tests, owner-check text.
