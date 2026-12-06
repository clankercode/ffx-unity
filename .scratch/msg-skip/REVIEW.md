review msg-skip: land with follow-ups
e115ef0c

Opus-high review of lane B98 at e115ef0c (ready df315b56). Merged ffxu-dev (80 commits, clean) at 132512f6.
Fixes: none needed.

## Findings
- Rule (`msg_skip.rs`): only bank-0 field windows with type bit 0x1000, no 0x0400, no voice flags, no choice or
  number bits, normal pad function and a crawl > 0. Live traces agree. Classic and no-press paths write nothing.
  `g_PadPressed` is edge-triggered, so a held Confirm can't repeat. FAST_DISMISS closing all `{01}` pages is safe:
  MessageView shows every page in one box (lane clip at 0.9 s).
- Native safety: main-thread only, poisoned lock recovered, guest reads range-checked; register asserts only at start.
- Pause: ticks count per TOControlMessageWindow call and the floor only lengthens the lock (reviewed, not run).
- Setting: saved/loaded (test), CLI override locks the row, pushed live from `Ui` on change, no look guard.
- Follow-up (tests): `MessageSkip.DecidePress`/`EffectiveLock*`/`WindowKind` are used only by MsgSkipTests, so 3 of 5
  tests check a C# copy of the rule. The 6 native tests cover the real code.
- Follow-up: `--selftest-ux --devsave=7` stalls at the save-sphere choice on hidden x-boss in Fast and Classic alike
  (not this lane).

## Live (hidden x-boss, `--msg-trace`, taps every 50 ms)
- Besaid village devsave 8 w20 (111 ticks → 12): ×1 Classic 3901.5 ms / 117 upd → Fast 429.8 ms / 13 upd;
  ×2 Fast 199.1 ms; ×4 Fast 185.9 ms (21/12 ticks, 184/150 ms floor). First press only finished the crawl.
- Double press, devsave 27 map 77 w12: ×1 and ×2 PASS (line 2 held 600 ms, then closed).
- Choice: save sphere (devsave 7) `atel_flags=0x200`, eligible=false in both modes.
- Voiced: Besaid arrival (devsave 6): 6 windows `0x2002`, eligible=false, 0 actions; Fast/Classic same end state
  (story 113, gil 465), 67.22 / 67.26 s.

## Checks
native test 298 passed / 0 failed / 3 ignored; clippy clean; `unity.sh check` ok (before and after merge);
MsgSkipTests 5/5; sweep 7 15 27 (Fast default) 3/3 PASS, 3 exact map/update matches, worst mean 9.043;
check-privacy clean. Boxes cleaned (x-left 282M, x-boss 414M). Kept: review/ logs.
