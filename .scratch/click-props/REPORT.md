ready 91486e81

# B99 click-props: a held prop belongs to its holder

## Cause (save 79, Kilika map 46 ptkl13)

The hammers are separate actors: object models f064 and f065 (kind 5), bound to the hands of n176 (slot 3, element
34) and n029 (slot 4). Each hammer has a talk-flagged Atel worker of its own. That worker's stored position is the
room origin, with reach 2:

    talk worker 10 type 1 slot 10 at (0.0, 0.0, 0.0) reach 2.0, its actor drawn at (-153.8, 22.6, 220.3) (f064 kind 5 parent 3)
    talk worker 11 type 1 slot 11 at (0.0, 0.0, 0.0) reach 2.0, its actor drawn at (-117.2, 18.4, 171.5) (f065 kind 5 parent 4)

B70 picked type-1 workers by their actor's drawn bounds, so a hammer hit picked worker 10. The outline lit only the
hammer, and the walk went to the open floor nearest the worker's position (0,0,0):

    before: click at (340,375) picked worker 10 type 1 (actor #10 f064 kind 5, parent 3 element 34, ...),
            worker at (0.0, 0.0, 0.0), reach 2.0; approach (-1.4, 0.0, 3.2)
            -> destination 264.1 from the holder

## Fix

- `ClickToMoveMath.HolderOf` follows `Actor.Parent` to the character, with a depth cap and protection against broken
  chains and loops.
- `PickTalkTarget` skips a held prop's own talk worker (`IsPropTarget`) and grows the holder's pick box by the
  bounds of every prop it holds.
- `TalkHoverOutline.SetHover` outlines the holder and all its props.
- Clicking a prop is now a click on the holder, so B70's rules apply unchanged: it talks only if the game would pick
  that worker, otherwise it walks there. A prop whose holder can't be talked to is not a target; the click falls
  through to the floor.
- Every click logs one `ffx click-move:` line: the worker it picked, the floor hit, or "hit nothing to talk to and no
  floor: no walk".
- `--old-prop-click` restores B70's behaviour, for before/after runs.

The new log line after the fix:

    after: click at (339,372) picked worker 3 type 1 (actor #3 n176 kind 2, ...), worker at (-150.1, 20.0, 221.5),
           reach 13.0; approach (-148.7, 18.8, 219.2) -> destination 2.6 from the holder
    hover on the prop: worker 3, outline on slot 3 (prop #10, holder #3)

## Live runs on save 79 (`--selftest-click-props`, PASS)

- x-boss: in the before run the player walked off toward the room origin and ended 304.5 from the holder. In the
  after run the walk ended 14.1 from the holder.
- In every run a game scene ("Hey!") takes control at the end of the walk (`stop ControlLost`), so no talk starts.
  That scene is the game's own, not the click's.
- Pictures (in `.scratch/click-props/`):
  - `hover-before-crop.png`: only the hammer is outlined.
  - `hover-after-crop.png`: the worker and the hammer are outlined.
  - Full frames and click/after shots are in `xboss/` and `xleft/`.
- Clips (x-left, 60 fps):
  - `click-before.mp4` (477 frames: the long walk away);
  - `click-after.mp4` (74 frames, to the scene).
- Logs: `logs/`.

## Tests

- `tools/unity.sh check`: FFXU compile ok, after merging ffxu-dev at 91486e81.
- `tools/unity.sh test EditMode 'ClickPropsTests|ClickToMoveTests'`: 19/19 passed, 5 of them new in
  `ClickPropsTests`. The full suite was not run, because no shared code changed.

## Not checked live

- Guards, Besaid's tools and cutscene carries. The rule is generic: any actor whose `Parent` chain leads to a
  character.
- Clicks without player control are already refused by B70's gate, and `ffxu_talk_targets` returns 0 then.
