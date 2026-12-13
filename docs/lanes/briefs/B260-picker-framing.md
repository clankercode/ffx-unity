# B260 picker-framing: party picker cards keep held gear on screen

B252's follow-up (a). In the Triangle menu's party picker at 16:9, Tidus is the first card, and his sword blade
leaves the left edge of the screen. Each card is framed on the character's body only, so held gear (swords, staffs,
claws) can reach past its cell and off screen. B252's review left it because framing on gear bounds "would shrink or
shift every member's cell". See `/data/projects/ffx-unity/.scratch/landed/menu-models/REVIEW.md` (read-only).

1. **Find how a card is framed.** Read `PartyPickerStage.Frame` (`Runtime/UI/PartyPicker/PartyPickerStage.cs`) and
   how cells map to screen space at 4:3, 16:9 and 21:9.
2. **Keep gear inside the screen, for the class, not just Tidus.** Options, in order of preference:
   - keep each body's framing and size as they are, and clamp or shift only a card whose gear would cross the safe
     screen edge;
   - or frame on body plus gear, if pictures show the members still look the same size next to each other.
   Every member, both looks (Remastered and Classic), 4:3, 16:9 and 21:9: no gear past the screen edge, and no
   member visibly smaller than before. Gear past its own cell but still on screen is fine if it doesn't cover
   another card's face.
3. **Cost.** Framing must not add per-frame work; work done once per open is fine. Report the picker's own
   main-thread ms and GC bytes on its first open, before and after.
4. **Test.** An EditMode test of the framing rule: a member whose gear bound crosses the screen edge is brought
   inside; one whose gear doesn't cross keeps exactly today's framing.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker"`.
- Pictures on devsave 109: Triangle › Status, all seven members, both looks, at 4:3, 16:9 (1920×1080) and 21:9
  (2520×1080), before and after. Crop and zoom on Tidus's card and on the card with the widest gear.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/picker-framing tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/picker-framing`.
  - Developer saves only. Never use `~/.config/unity3d/`.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/picker-framing/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  - Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  - Then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides.
  - B258 `detail-load` (under review) also edits `PartyPickerStage.cs` (detail sync). Merge `ffxu-dev` when it
    lands.
- **Long jobs:** never sit waiting or end your turn to wait. Run them in the background, wait on their exact PID,
  and keep working.

## When done

1. Write `.scratch/picker-framing/REPORT.md` (at most about 400 words):
   - line 1 is `ready <sha>` (or `blocked <sha>`);
   - the cause, the fix (file:line) and the test;
   - the pictures and the measures, with numbers;
   - an owner-check line.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
