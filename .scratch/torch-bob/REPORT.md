ready 5467f9d7

# Lane B97 `torch-bob`: Remastered torch flames hold still at ×2+

## Cause
`FireRuntime.StepDetection` passed raw single-capture AABB bounds (`FireDetector.DetectExtraFires`) directly to `FireReplacement.SetExtraFires` every capture revision. Kilika torch cards (`ptkl01-fp4..18`, `ptkl10-fp35..45`) spawn rising puffs at the bowl (`+0.07–0.12 u`/update over 8–16 updates, snapping down `1.1–1.9 u`; `dX,dZ≈0`), causing 4–15 Hz vertical bobbing at ×2/×4 (`ptkl01-fp4/fp5`: `1.33–1.51 u` / `6.5 px`; `ptkl10-fp35/fp36`: `1.17–1.46 u` / `10–14 px`). Always 1× on/off was identical (owner save 72 `fp4/fp5`: `1.22–1.71 u` off; Kilika torches aren't on `AlwaysAtOne`). Secondary bugs: `MaxDetected=12` churned 3 of Kilika dock's 15 torches; `MeasureEffect` scanned culled slots (pulling Zanarkand campfire Z `11.35 u` at ×4) and used per-frame `Lerp(0.03)`.

## Fix
- `Runtime/Look/Fire/FireAnchor.cs`: zero-alloc time-based anchor (`1 - exp(-dt/tau)`, invariant at 60/240 fps, frozen at `dt=0`). Settles onto bowl bottom (`latchBottom=true` torches/braziers; `false` campfire) and locks `Base/Radius/Height` (`max-min=0`). Envelope checks horizontal radius + vertical midpoint (`CenterY`) so pulsing braziers (`klyt05-fp8/fp9`) stay locked while moving emitters (slow walks, smooth lifts) unlock after `0.20 s`, track smoothly (`tau=0.08 s`), and re-lock at rest.
- `FireDetector.cs`: `MaxDetected` 12→16, skipped degenerate/zero-area/unset-colour triangles, kept own cards through steep pitch dips.
- `FireReplacement.cs`/`FireRuntime.cs`: 16-slot anchor pool (`MissCapturesToDrop=3`, 3-pass eviction), anchors parked across F7 toggles (wiped on room change), cached `IdOf` delegates. Shader flicker unchanged.
- `TorchBobSelfTest.cs` (`BuildFlavor.IsDev`) + `docs/dev-tools.md`: diagnostic and 60 fps clip check.

## Checks & Results
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "IntroFireTests|LiveLookTests"`: **47/47 passed** (`IntroFireTests` 24/24, `LiveLookTests` 23/23, 0 failed). No sweep (only `Runtime/Look/Fire/` changed). `python3 -I tools/check-privacy.py`: clean.
- Live 60 fps clips on `x-left` (`1860×1024`, 180 frames each, `.scratch/torch-bob/clips/{before,after}-{dock,square}-x{1,2,4}.mp4`), `base.y max-min` at ×1/×2/×4:
  - Dock (`ptkl01`, `devsave=13`): `fp4` `1.454/1.461/1.513→0.0000 u`; `fp5` `1.334/1.445/1.416→0.0000 u` (15/15 `0.00 px`).
  - Owner save 72 (`ptkl01`, Always 1× on/off): `fp4/5/7/8` `1.19–1.78→0.0000 u` settled (15/15).
  - Ruined Square (`ptkl10`, map 53): `fp35` `1.170/1.464/1.191→0.0000 u`; `fp36` `1.353/1.238/1.336→0.0000 u` (11/11 `0.00 px`; flicker `meanRGB=2.74`).
- Other fires & F7: campfire (`znkd06-fp0` `dY 1.20→0.0000 u`, `dZ 11.35→0.0000 u`), temple (`klyt05` 10/10 `0.0000 u`), Besaid (`bsvr00` 8/8 `0.0000 u`), woods (`klyt00`: 0), battle (`3,0,0`: 0), `--selftest-live-look` (`ptkl01`: `PASS`, `start→back2=0.000`).
- Independent review found 7 edge cases (slow walk/lift re-lock, F7 round-trip, cap-16 eviction, delegate allocs, `IsDev`, zero-area triangles); all fixed and re-verified.

## Notes
- **Lua:** stays in C# (zero-alloc per-frame URP fire mesh builder over `EffectDrawView` buffers).
- **Known issues:** none. **Leftovers:** `.scratch/torch-bob/{PROMPT.md,REPORT.md,clips/*.mp4}`; owner saves deleted and remote scratch cleaned on both boxes.
