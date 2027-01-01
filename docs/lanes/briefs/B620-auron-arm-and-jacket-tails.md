# B620 auron-arm-and-jacket-tails: Auron's arm in walk/idle/stand and jacket tails clipping into legs

Owner reports, build 304 (`b0d26c48`), Remastered, game speed 2×. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01a/reports/2027-01-01_1724_omeg00/` — `omeg00` (Omega Ruins, map 258, leader `c001` with
   `walk-model` / Multiplayer Avatar set to Auron, HD `c103` in Remastered):
   > "auron's arm is not correct in the walking/idle/standing animations when used as a character. curiously, it looks
   > fine on the other game connected atm (multiplayer, on Xert1 game, there's no sleve physics but hand works)"
   Screenshot shows local player Auron (`XertroV`, right of `Xert1`) with an abnormal arm/sleeve pose while standing,
   whereas the remote multiplayer peer (`Xert1`, where no HD sleeve physics runs) renders Auron's arm/hand correctly.
2. `.scratch/owner-2027-01-01a/reports/2027-01-01_1725_omeg00/` — `omeg00` (same session, one minute later, viewed from
   behind):
   > "also, auron's jacket tails clip into his leg's as seen in screenshot on the right."
   Screenshot shows Auron from behind with his red coat/jacket tails clipping directly through his legs/calves.

## What is known

- Earlier lanes: B568 (`walk-model-auron`), B570 (`hd-auron-arm`), B194 (`hd-sleeves`), B534 (`walk-model-physics-2`),
  and B585/B594/B616 (cloth & leg push-out).
- Relevant runtime files:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/ModelRetarget.cs` (HD `c003 -> c103` pose set & tucked arm/hand)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothDrape.cs` (lines ~16, ~186: `c103` coat straps /
    sleeve exclusion)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothRetarget.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/RetargetClipPose.cs`, `RetargetFingers.cs`, `RetargetRig.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothChains.cs`, `ClothSkinLegs.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallback.cs`, `ClothFallbackJob.cs`, `ClothView.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/WalkModel.cs`, `StateView3D.Walk.cs`, `StateView3D.WalkPose.cs`
- Critical diagnostic clue from report `1724`: Auron's arm/hand looks **fine on the remote multiplayer figure** (which
  uses classic `c003` or skips HD sleeve physics / HD `c103` swap!), while the local walking model (`walk-model` /
  Remastered HD `c103`) shows the arm wrong in walking, idle, and standing animations. Compare the exact bone/cloth
  pipeline between local HD Auron (`c103` on `walk-model` AND as real leader) vs classic `c003` / remote avatar to pin
  whether `ClothFallback` / `HighDetailClothDrape` / `ModelRetarget` / `StateView3D.WalkPose` is mis-posing the arm or
  sleeve.
- For jacket tails (`1725`): Auron's long coat tails are driven by `ClothFallback` / `ClothChains` / `ClothSkinLegs` —
  check leg capsule radii, skin-leg push-out, and bind-pose / rest-pose penetration on both HD `c103` and classic `c003`
  during standing and walking.

## Do

1. Reproduce locally on a developer save (Remastered look, HD `c103`, AND Classic `c003` for comparison) with Auron both
   via `walk-model` and as real party leader, in standing, idle, and walking animations (front, side, back close-ups).
2. Fix the **arm/sleeve bug** at the class level: find why local HD Auron's arm/sleeve/hand is wrong in walk/idle/stand
   while the non-sleeve-physics figure looks fine. Fix the underlying retarget / cloth-drape / sleeve-exclusion /
   pose-set interaction so HD Auron's arm and tucked/free hand pose cleanly in walking, idle, and standing without
   breaking battle animations or other HD characters.
3. Fix the **jacket tails clipping into legs** at the class level: ensure Auron's coat/jacket tails stay outside his
   thighs/calves/knees in standing, idle, and walking (check leg colliders, `ClothSkinLegs`, `ClothFallback` capsules,
   and `HighDetailClothDrape` anchors/pins) without making the coat flare unnaturally or regressing other characters.
4. Add deterministic EditMode tests (failing first) covering both bugs (Auron arm/sleeve bone & cloth behavior in
   walk/idle/stand, and coat-tail clearance outside leg capsules/skin during standing and walking strides).

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then `tools/unity.sh test EditMode "WalkModel|Retarget|ModelDetail|Cloth"` (narrow to
  exact relevant fixtures so runs stay lean)
- Live pictures on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auron-arm-and-jacket-tails`, developer saves only):
  before/after close-up contact sheet of HD Auron (`c103`) and classic Auron (`c003`) standing, idle, and walking
  (front, side, and back showing arm + jacket tails), plus sweep `7 15 27` if shared cloth/drawing code changes.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Do not touch Yuna's wedding dress train or under-arm feathers (`B619`), or multiplayer chat (`B621`).
