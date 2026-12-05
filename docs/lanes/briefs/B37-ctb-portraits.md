# Lane B37 `ctb-portraits`: turn-order pictures framed by body type, and outlines for the party

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05, with a picture of a Larva in the turn-order (CTB) bar
(`.scratch/owner-2026-12-05/ctb-portraits/owner-larva.png`, main tree, read-only; copy it into your lane's `.scratch`
to look at it): "the avatars of enemies in CTB bar is not well placed sometimes, like for Larva, it's 1/3-1/2 unused.
The lightning elemental isn't great either. We might need a few modes for those avatars (like midpoint (show like
80% ish of body or something), frame-all for blocky fiends, or humanoid for people and similar, maybe also
quadrapeds need one too). Also let's add outlines for the characters in CTB too."

In the picture, the Larva fills only the lower-left half of its disc; the top and right are the backdrop.

**The repro the owner watched** (2026-12-05, lane battle-polish's run on x-left): the Thunder Plains battle
`--battle=34,0,0` (kami00, map 300, formation `kami00_00`: m209 Larva and m080 Gold Element, the "lightning
elemental"). Start there. The same battle table names more Thunder Plains fiends (Melusine, Kusariqqu, Aerouge,
Buer, Qactuar, Iron Giant) for the other modes.

## What FFXU does now (read it first)

`Runtime/UI/Battle/BattlePortraits.cs`, `Aim` (about line 897), frames each avatar in this order:
- **The party (index < 8):** on the head bones found in the bound pose (`FindHead`).
- **A fiend or an aeon with the game's head point:**
  - `Face`: the skin part that the head point's bone moves, framed by `FaceFrame` (lane B28);
  - else `HeadFrame` on the point itself (`HeadRadius`, `HeadDrop`, `HeadMinShare`).
- **Else a tall body:** head and shoulders from the top bones.
- **Else all of it:** `.30 × box diagonal`, centred on the mesh bounds' centre.

The outline (`Outline`, lane B28) is drawn only for fiends (`_outlined |= 1 << cell` when `b.Monster`), with
`OutlineColour` and `OutlineWidth`, by the `PortraitOutline` shader against the slot's flat backdrop.

`PortraitSelfTest.cs` (`--selftest-portraits --devsave=7 --battle=F,G,N --portrait-shots=DIR [--portrait-large]`)
saves each battler's avatar and logs its framing and how much of its disc the model fills. That's your measuring
tool.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Measure first.** The Larva and the Gold Element (`--battle=34,0,0`), then a quadruped (a Dingo or a wolf), a
   blocky or flying fiend, and a few others across the developer saves (`--battle=F,G,N`;
   `tools/sweep.py` or the battle tables name formations). For each, the avatar as it is now: the share of its disc
   the model fills and where the empty part is (fill by quadrant or centre offset). Write a table into the report.
   The Larva's problem is likely its centre: a face or head point low and to one side of a round body. Say what each
   one's framing path was (`Describe` logs it).
2. **Framing modes.** Classify each fiend into one of a few modes, from its shape (bounds, the head point, its bones)
   or a small table by model id where shape alone can't tell. The modes:
   - **humanoid:** head and shoulders, as the party;
   - **quadruped:** the head and front of the body, seen from the side and a little front;
   - **midpoint:** about 80% of the body, centred on its middle; for round or odd bodies like the Larva;
   - **frame-all:** the whole body, for blocky fiends and elementals.
   Then centre each picture on what it frames. The model should fill most of the disc, never a third of it, with no
   big empty half. Keep the camera smoothing, the cut-off in front of a face, and the backdrop rules. Add a way to
   force a mode for checking (`--portrait-mode=...`). Tests for the classification and the centring maths.
3. **Outlines for the party.** The party's avatars get the same outline as the fiends' (the owner: "add outlines for
   the characters in CTB too"). Aeons too. If the party's backdrop needs the same contrast choice for the outline to
   read, say so; keep the cost small (the fiends' outline costs about 0.02 ms).
4. **Live on the test box.** `--selftest-portraits` with `--portrait-large` on each battle from step 1, before and
   after; a contact sheet of before and after for every fiend measured, plus the party with outlines, in both looks.
   Also a picture of the bar as it shows in play.

## Checks

- Each measured fiend's disc share before and after; none below about 55% after (say which are and why).
- The 3-save sweep (7, 15, 27) stays exact at ×1 (pictures in the bar don't touch the game).
- Cost: the avatar pass with outlines on for everyone (the B28 profile flag or a short exclusive run); small is fine.
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed); native gates only if native changed.

## Files you own

`Runtime/UI/Battle/BattlePortraits.cs` (framing and outline), `PortraitSelfTest.cs`, the `PortraitOutline` shader if
needed, and your tests. Lane `battle-polish` is working on target outlines in the battle view (`BattleTargetOutline.cs`,
`BattleMenuView.cs`, `StateView3D.cs`): don't edit those. Merge `ffxu-dev` before you start and again before you say
ready. Unity re-saves settings assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/ctb-portraits`, then message the lead "ready ctb-portraits <sha>" with the modes and how each fiend
is classified, the before/after table, the contact sheets (paths), the checks with their numbers, and the cost.
