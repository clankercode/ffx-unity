ready 55a74dc44

# B510 voice-line-missing: report

Lane head 55a74dc44 (ffxu-dev merged 05:00), this report committed on top. Evidence: `.scratch/voice-line-missing/` (FINDINGS.md, tools/, logs/, runs/), player logs `.scratch/xleft/`.

## Cause, with numbers

Scene hiku08. Script pattern per voiced line: `VoiceStandby; wait 5; MsgOpen; until MsgGetState(0) == 2; VoiceStart`. The game reads a new line only when none is on standby.

- x1: 25 cues read, 25 started, each one update after its window.
- x2 before (build 5, log `20261217-231723-962537`): Lulu's `0x310c9492` read u1245 ev1140; her window is state 2 at u1251 and 3 at u1254, one game tick: her worker never sees state 2, no start. Cid's `0x311294c4` is never read (standby busy): subtitle only. At Cid's window two start commands of Lulu's line (u1577): her line under his subtitle, twice.
- x4 before: same shape (two starts u1536 ev1969).
- Side: FFXU at speed. ffx-rust's ports are faithful and the data is complete (every cue id is in VoiceIDMapper with US and JP samples), so no upstream note.

## Fix (native `voice_cue.rs`, same rule at every speed)

A line whose window closes before its start is released. The standby then answers "none", so the next cue is read. The released line's late start is refused, whatever is on standby. A fresh line is started once. A late start that never comes is forgotten (30 ticks of its window shown without it, or 1800 ticks).

Commits: 3598b0b72 (`--voice-log`), 173e89352 (guard), bf85b3160 (hooks on what the natives call, the ghost model), 55a74dc44 (merge).

The live census caught two hook defects that unit tests did not: hooks on the natives' entries never run (the script VM calls ported natives straight), and the readable context is the event's control work, shared by all its message workers.

## Census: before, then after (bf85b3160 player)

| run | before | after |
|---|---|---|
| hiku08 x1 | 25/25 | 25/25 |
| hiku08 x2 | 23 reads, 24 starts, 1 late, 1 doubled, Cid's cue never read | 24 reads, 23 starts, 0 late, 0 doubled |
| hiku08 x4 | 23 reads, 24 starts, 1 doubled, Cid's cue never read | 24 reads, 23 starts, 0 late, 0 doubled |
| devsave 52 x2, x4 | 37/37, 2 late | 37/37, 2 late (same two) |
| devsave 22 x2, x4 | 43/43 | 43/43 |
| devsave 8 x2, x4 | 31/31, 34/34 | 30/30, 33/33 |
| devsave 3 x2, x4 | 10/10 | 10/10 |
| devsave 5 x2 | 28/28 | 28/28 |

Reads/starts. After, at x2 (log `20261218-045848-309450`): Cid's cue read u1573 ev1480, started once u1580 ev1487; the late start refused in the same update. The one line not started is Lulu's, released by design. The guard chained 6 of 6 seams and released one line in hiku08 only. devsave 5 x4: not run after (its scene was not reached before either).

## Checks

- `tools/native.sh test linux voice_cue`: red then green three times (stub 9/9; entry seams 15/15; same control work 18/18); 18/18 on the merged tree; clippy clean.
- `tools/unity.sh check`: compile ok (55a74dc44, clean tree).
- `python3 -I tools/check-test-filter.py` on `VoiceLogTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: ok; EditMode with it 37/37.
- `FFXU build linux64` succeeded; the installed plug-in has the guard.
- Not run: a player built from the merged tree; the full EditMode suite (no shared code touched).

## Follow-ups

1. The root is open: why the window closes within one tick at x2 and above (hypothesis in FINDINGS.md). Until then a released line is skipped, not spoken.
2. Brother's "Sin!" `0x3106d1c1` is not shown at x2 and x4 by the talk-all driver, before and after. Its cue is never asked, so this is not the standby case; a player at x2 is unchecked.
3. `AtelExecSoftWareReset` asks the standby every tick and now hears "none" while a released line sits on it.
4. Only `Native_VoiceStandby_End` standbys are watched; the menu, battle and poll natives are not.

Cleaned: extracted game data deleted, run folders removed on x-boss and x-left. Left in `.scratch`: the lane's notes, tools, logs and summaries.
