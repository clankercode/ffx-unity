ready 73d363fe9
# B294 dialogue-pages

## 2026-12-13_2214_nagi00 (Calm Lands, ×2: "shows the next one briefly and closes it")

**Cause 1 (owner's line, unvoiced multi-page):** B98 Fast message skip. One Confirm on page 1 ran the game's page
callback for every remaining `{01}` page and closed the box (`FAST_DISMISS final=true`); MessageView shows one page at
a time, so the rest flashed by. Owner screenshot/snapshot match (unvoiced, next-page arrow, ×2).
At any speed. **Change:** a lock per page (starts when `+0x94` moves); with another page after it Confirm turns the
page (or finishes the crawl), never closes the box. **Class:** every unvoiced field box, all rooms.
**Before/after** (devsave 82 nagi00, talks 11/13/14 = 4+2+3 pages): before x1/x2 showed 3 of 9 pages, page 1 then
closed; after x1/x2/x4 9/9 pages, each 1.53-1.57 s, one press each, `PASS 9 pages, 0 fast, 0 skipped`.

**Cause 2 (voiced lines, FFXU speed):** the game closes a voiced line when its voice ends (`SndGetStreamState` 0),
after the same game updates at any speed. At ×1 that is the game's own (trace: voice flag off at tick 1026, closing
st2c=4 at 1027; "Tidus: Yeah!" 0.60 s). At ×2/×4 it was 1/speed: 0.32/0.15 s. **Change (above ×1 only, ×1 untouched,
no lead question needed):** the voice end is held until the line has been up as long as at ×1 (updates/30, cap 4 s)
or Confirm is pressed while the line is up. Not in battle. **After:** "Yeah!" 0.61 s ×2, 0.68 s ×4; every line one press.
Short lines the game closes at ×1 in 0.6-0.8 s keep that time (the test still flags them "fast": the game's own).

Choice boxes: Belgemine's Fight/Pass (worker 10) is up until answered; nothing of ours closes it.

## Tests
- Native msg_skip 12/12; clippy clean. Each new test fails without its change: `a_press_never_skips_a_page_with_another_after_it`
  (10/1 without), `a_voiced_line_stays_up_as_long_as_at_x1_above_x1` (10/1), `confirm_while_the_voice_plays_closes_the_line_with_one_press` (11/1).
- `unity.sh check` ok; EditMode `MsgSkip|Message|Subtitle|GameSpeed` 114/114.
- New self-test `--selftest-msg-pages` (docs/dev-tools.md): per-page seconds/updates/presses, fails on FAST or SKIPPED.
- Sweep 7 15 27 on the final player (73d363fe9, sweep2): 3/3 exact map/update, 3/3 within 12/255.

## Pictures, cost
Owner screenshot only. Cost not benchmarked (one lock + clock read per `SndGetStreamState` call above ×1).
Not merged: ffxu-dev moved 109 commits; only docs/dev-tools.md overlaps.

## Review
independent review: started by the lead

## Owner check
At ×2, Calm Lands (or any town NPC with a long text): talk to someone whose text has several pages. Each page stays
until you press Confirm; none flashes and closes. Then a voiced party chat at ×2/×4: each line stays up about as
long as at ×1 and one press moves on.
