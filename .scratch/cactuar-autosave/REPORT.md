ready 1f6524bb5

# B555 cactuar-autosave

**Built.** A new, original chibi cactuar for the desert (`bika*`) autosave indicator, in
`Runtime/UI/AutosaveCactuarSprite.cs`. It replaces B526's capsule class in `AutosaveChocobo.cs`.
- Drawn from SDF primitives only (AA, cel shading, dark outline); nothing from the game.
- A plump body with a big face (dot eyes, "o" mouth) and three spine tufts. The thin limbs bend exactly 90° at the
  elbows and knees.
- The run: two stiff mirrored poses that snap on landing and hold while the body hops and squashes (no crab scuttle).
- Same sheet, clock, mips, quad and fade as the chocobo: 10 frames of 160×128 at 15 fps, built on a worker. It
  scales with the UI and adds no per-frame work.
- Three looks sit behind one enum (`Look.Sprint/Mochi/Dash`), so a swap is one line (`Shipped`).

**Gallery:** http://x-boss:10435/ffxu/cactuar-autosave/index.html (option 0 is the old sprite).
- Flip, side-by-side and wipe per shot, at real size and 4×; 60 fps clips; the live clip is a reference.
- **No pick by the 45-min mark (17:10), so option 1 (`Look.Sprint`) ships**: a one-line swap of `Shipped` for any
  other. The server stays up (PID 4036530, port 10495); answers land in `answers-*.json` there.

**Commands and results**
- `tools/unity.sh check` (after `git merge ffxu-dev`, 1f6524bb5): compile ok.
- `check-test-filter.py "AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`:
  ok, selects all 1 changed class.
- `tools/unity.sh test EditMode` with that filter: 73/73 passed.
  - Per look: sheet size, frame count, green, dark outline, clear cell edge, frames differ, repeat builds identical.
  - The sheet is a mipped trilinear texture, and elbows and knees are exactly ±90° on every frame.
  - `ZeroGcPerFrameWhileTheCactuarIsShown`: 0 B over 185 frames in bika02.
- `tools/unity.sh build linux64`: Succeeded, 0 errors.
- Live, hidden on x-boss: `--selftest-autosave-chocobo=clip --devsave=82 --autosave-warp=137,0 --look=classic` (bika02)
  at 1920×1080: PASS, 203 frames, 0 skipped. Clip:
  `.scratch/cactuar-autosave/clip/cactuar-classic-60fps.mp4` (+ `-corner2x.mp4`).

**Known / next**
- Only Classic was run live, because it is the reliable desert recipe. Remastered draws the same UI sheet.
- The owner should judge the cactuar at their own UI scale in a build (owner check).

**Lua:** stayed in C#: a fixed procedural sheet built once on a worker; nothing for a mod to drive.

**Left in `.scratch/cactuar-autosave/`:**
`design/` (the .NET harness that renders the gallery sheets), `logs/`, `clip/` (live frames, mp4s, stills),
`viewer-check/`, and the scripts `live-clip.sh`, `encode-clip.sh`, `checks-2.sh`.
