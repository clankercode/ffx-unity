ready 411e59b80

# B374 yojimbo-pay

**Cause.** FFXU drew the battle gil window (0x16 Pay, 0x15 Bribe/Spare Change) as one "Gil" row. A click or Enter on it confirmed the amount the game held, which is 0 when the window opens. The game takes 0 as a dismissal.

**Fixes**
- b7e4c7ee7, native: `ffxu_battle_gil_input` returns window, command, places, cursor digit, owned, most, amount and gil left.
- 83a6818b3, C#:
  - `GilPanel` shows the digits with the cursor digit lit, ▲/▼ per digit, gil held and gil after, and Max/Clear/Pay/Back.
  - The mouse reaches its target by tapping the game's own arrows. Confirm is sent only when the game holds the amount shown and it is above 0.
  - `GuardGilInput` keeps the mouse from the game and holds back a key or pad Confirm at 0.
  - Stayed in C#: the guard must run before `GameInput.Poll`.
- 411e59b80: `--selftest-gil` (with `--gil-start`) and docs.

**Failed first.** `GilEntryTests` on a stub: 11 of 13 failed, including "amount sent = amount shown" and "stray confirm at 0 not sent". All 13 pass now.

**Census**
- Pay 0x3122/0x16: checked live.
- Bribe 0x3121/0x15: same class; not reachable, since no one in devsave 109 has Bribe.
- Spare Change 0x3121 (0x3024): same class; not checked live.
- Field `TOFuncPadMessageInputValue` (O'aka, Yojimbo hire at nagi0600): B47 shows the digit and keys and pad reach it. Not reached live; mouse controls are a follow-up.

**Live runs** (x-left, `--exclusive`, devsave 109), all PASS:
- Stray Enter at 0 held back; Yojimbo stayed.
- Keys paid 1 (464275 → 464274).
- Mouse paid 1234 (→ 463040).
- Max paid 464275 (→ 0) in 6 taps.

**Pictures** (I looked at each)
- `shots7`: gil-02 000000 with the 0-gil note; gil-03 000001; gil-06 001234, After 463040.
- `shots-max`: gil-02 464275, After 0.
- Nit: in `shots7/gil-04`, "How much?" overlaps the title for one frame as the entry reopens; gil-05 is laid out correctly.

**Cost.** Not benchmarked. The panel and the native read run only while a gil window is open; other frames pay one bool check.

**Checks**
- `unity.sh check`: compile ok.
- EditMode `GilEntry|BattleMenu|BattleUi|MessageView|NumberEntry|Bribe`: 136/136.
- Native: clippy and build ok, install ok, `nm -D` 288 exports including the new one, tests 839/0/4.
- Sweep 7 15 27: 3/3 exact, worst mean 9.2/255.
- `check-privacy`: clean.

**Leftovers.** x-left cleaned. Kept in `.scratch/yojimbo-pay`: `logs/`, `shots7/`, `shots-max/` (24 MB).
