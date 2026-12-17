land with follow-ups

# B516 magic-urn-helper — lead review of the fix round (DeepSeek-Flash lane, finished by muse-ember-1.1)

Reviewed the fix commits 7f2c80331..df8307b83 and the REPORT at 068a51846 against the lead's send-back
(lowest living copy on pick 0; an already-hit urn is spent).

## Findings

- **Rule (Lua `right_slot` and native `right_slot_pick`) now matches the game:** pick 1..4 -> slot 20 while it is alive
  and un-hit; pick 0 -> the lowest living un-hit copy 21..24; the trap slot (20 + pick) is never returned; a hit
  slot 20 clears rather than moving to a copy (only the real urn pays the rare prize table). Tests fail first
  (7f2c80331, then 281c64214 / df8307b83).
- **Hit latches read live, nothing written:** m202 worker1 v4 (storage 3 +0x10) and m255 worker0 v8 (+0xc), proven
  from the scripts' variable tables; the lane corrected the lead's note (v3/+0xc is the pick latch). The battle
  workers are found by the actor byte w+0xc0, storage 3 through w+0xb8; the native fake was rebuilt to that layout
  (red 0 vs 5, then green).
- **Live (x-boss, devsave 7, nagi05_06):** pick 4, badge RIGHT over Magic Urn A before the hit; Attack on slot 20,
  mask 16 -> 17, badge gone after. The lead viewed `shots/urn-hit-before.png` and `urn-hit-after.png`: they agree
  with the log.
- **Nit, not fixed:** `is_hit` tests an integer with `mask ~= math.floor(mask) == false`; it evaluates correctly
  (`(a ~= b) == false`) but reads badly. Left as is.

## Checks

- Native clippy clean, `magic_urn` 5/5, build + install ok; `tools/unity.sh check` ok; EditMode union 385/385.

## Follow-ups

1. pick 0 with the badge moving to a second copy had no live run (the run rolled pick 4); EditMode covers it.
2. `is_hit` readability (above).

## Implementer quality

DeepSeek-Flash first pass, finished by muse-ember-1.1 (xhigh). The fix round needed several long diagnostic loops
on how battle workers address their storage, but each wrong guess was caught by a failing test and ended in a
descriptor-proven answer; it also corrected the lead. Rating 4/5.
