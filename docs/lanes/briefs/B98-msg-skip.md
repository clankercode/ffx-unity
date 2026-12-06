# Lane B98 `msg-skip`: long unvoiced lines can be dismissed after a tenth of the game's lock

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the game's message wait, in `upstream/ffx-rust` (read-only): `crates/ffx-script/src/vm/bridge/native_msg.rs`
  (`Native_MsgWait` `0x0085b7c0` / `Native_MsgWaitEx` `0x0085abd0`, their poll `0x0085ae90`: the window closes
  only once `TOGetMessageStatus` (`0x008b7ca0`) is 3, "text shown", and the ctrl work's byte 0 bit 2 asks for it),
  `crates/ffx-system/src/window.rs` (the message window: state `+0x2c`, status `+0x2e`), `crates/ffx-menu/src/tk.rs`
  (`Msg_PollClose`), `docs/formats/text.md` (the `09` `{TIME:n}` code: the window's wait `+0xac` and the scroll
  timer `+0xb4` that `TOTextScrollTick_008df570` counts down), `docs/formats/script.md` (`0x007c`, `0x0084`,
  `0x7043`, `0x70a9`), `docs/formats/frame-timing.md` (waits in ticks; game speed);
- FFXU's side: `Runtime/UI/MessageView.cs` (FFXU draws the game's text; `Markup` leaves breaks and timers to the
  window), the input path for confirm/cancel into the game, and lane B42 resume-control and B60 skip-fmv for how
  FFXU already shortens waits without changing the game's script.

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "there are some long unvoiced dialogue msgs like this one [picture] that are slow to skip. like they wait for like
> 3-5s first. In FFXU we should just be able to skip them. If there is a dialog lock with a timer, are we able to
> just set it to be 1/10th of what it would normally be? That's a good compromise that still prevents a super quick
> double press from dismissing but gives more control to the player."

The picture: map 46 `/map/ptkl/ptkl13/` (Kilika), story 304, Script control, ×2, an NPC's line "Yeah, I'm
repairing this now, but it'll all be destroyed when Sin comes again…". It is at
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/owner-map46-unvoiced-msg.png`.

## What to do

1. **Find the lock with evidence.** On that line (and two other long unvoiced lines, one in Besaid), log per
   update from the window opening to the first frame a confirm press closes it: the window state (`+0x14`/`+0x2c`),
   the message status (`TOGetMessageStatus`), `+0xac`, `+0xb4`, the text-crawl position, and whether a confirm
   press is seen and dropped. Candidates, not conclusions: the text crawl (status reaches 3 only when every
   character is drawn, and a press during the crawl does not finish it here); a `{TIME}` wait in the line's text; the
   window's open animation; FFXU's own `MessageView` or input path holding the press; a script-side `WaitFrames`
   before the wait. Say which one it is, in ticks and seconds at ×1 and ×2.
2. **Cut the lock to a tenth.** Where the game holds a line that has no voice, let the player dismiss it after
   1/10 of the game's own lock (in game ticks, so it scales with game speed), with a floor so an instant double
   press can't skip two lines (about 0.15 s real time; say what you chose). A press inside the lock finishes the
   text crawl first, as the game does where it allows it. Do it at the narrowest seam: the wait's poll, the
   window's timer or crawl, or the press FFXU passes in. Never change the script's flow or story flags.
3. **Leave these exact:** voiced lines (the line must not close before the voice ends: `Native_SoundWait`
   `0x00d8`/`0x00d9`), lines that close themselves on a timer with no press (cutscene captions, `0x7043`/`0x70a9`),
   choice windows, number entry, tutorials, and battle messages. The 3-save sweep stays exact (no press, so nothing
   changes).
4. **A setting:** Settings › Game "Message skip: Fast (1/10) / Classic", default Fast; Classic gives the game's own
   lock. A Lua read of it (`ffxu.settings`) if lane B91's API has settings by then; otherwise say so.

## Saves

The owner's saves 71/72 (Kilika) are at `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/`
(read-only; copy into your own run folder for `--loadpack=`, never write or commit them, delete your copies when
done). Map 46 (`ptkl13`) is a short walk from the dock, or use the F12 Room Graph warp. Developer saves for Besaid.

## Checks

- EditMode tests for the rule (a lock of N ticks gives N/10 with the floor; a voiced line waits for its voice; a
  timed caption is untouched; Classic gives N).
- Live on x-left: the map 46 line, Fast and Classic, at ×1 and ×2: the time from the window opening to the
  first press that closes it (logged), and a 60 fps clip of each. A double press 50 ms apart closes one line, not
  two.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` (RULES: test only what you touched), `tools/xleft.sh sweep 7 15 27` (exact).

## When done

Write `.scratch/msg-skip/REPORT.md` in the worktree, first line `ready <sha>`: the lock found (with ticks and
seconds), the seam, the times before and after, the clips, the EditMode totals. Commit it with `git add -f` as the
last commit, and stop. A review follows (RULES).
