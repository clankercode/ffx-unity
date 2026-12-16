ready 373bc6f17

# Lane B452 capture-count: report

Branch `lane/capture-count`, two commits on `e97b7600a`:

- `deebc594d` lane(capture-count): CAPTURED names its capture (CAPTURED 7/10)
- `373bc6f17` lane(capture-count): a word for a fiend that just left the screen

The second commit is not in the brief. The brief's live check failed without it (see "The live run"), so the fix is
its own commit: the lead can land both, or the first alone.

## What changed

### 1. The word says which capture it was (`deebc594d`)

- `mods/capture-helper/main.lua` (mod 1.2.0): the word over a fiend that dies captured is `CAPTURED 7/10`, that
  kind's count after the capture over the arena's maximum. A pure function `word_text(count, max)` makes the text.
  Without two whole numbers, or past the word's limit, it gives the word alone (`CAPTURED`).
- In the mod, and the mod API stays at 32: `ffxu.float_word` takes 16 characters on one line, and `CAPTURED 10/10`
  is 14. No second line was needed.
- Word widths from the lane's notes (the HUD's layout function; no test pins them): `CAPTURED` 178 px,
  `CAPTURED 7/10` 265 px, `CAPTURED 10/10` 284 px on the 1600x900 canvas.
- Two of a kind taken in one hit say 6/10 and then 7/10, in battler order. To get there the mod now owes a row one
  word for each capture it has not said yet. That fixes a B412 bug found by the new tests: a kind captured twice in
  one battle got one word (B412 said one word a row a battle).
- The live self-test (`--capture-kill`) fails unless the word reads `CAPTURED n/10` with n the row's new count.
- Tests first: four new tests in `CaptureFloatTests` (30 in the class now): the text, the word through the mod, 6/10
  then 7/10 for two taken in one hit, and a kind captured twice in one battle. B412's tests still pass.
- Docs: `docs/modding.md` (the mod, the float-word entry, the test list), `docs/dev-tools.md` (`--capture-kill`).
- `docs/lanes/OWNER-CHECKS.md`: item 400 "CAPTURED says which capture it was". The lead renumbers.

### 2. A word for a fiend that just left the screen (`373bc6f17`)

A float word asked over a battler that is not on screen was dropped. In the brief's live check the captured fiend was
already gone from the battler list by the frame after the hit, so `CAPTURED` was dropped in every windowed run.

- `Runtime/Modding/LastDrawnHeads.cs` (new): where each battler was last drawn, in one fixed slot a battler (32),
  with the time. Nothing is allocated after it is made.
- `ModRuntime`: each tick `Screen2` remembers every battler it draws. `TryGetBattlerPoints` answers from those places
  when the battler left the screen within the last second (`LastDrawnHeads.GraceSeconds = 1.0`). It asks there only
  after the per-frame cache and the raw lookup both failed, so no answer that a battler on screen gives changes. The
  places are forgotten when the battle or the room changes (both places that reset the smoother).
- So for every mod: a word whose battler left the screen within the last second starts where the battler was last
  drawn; after that it is dropped, as before. `docs/modding.md` says so.
- Cost: not measured. The change is one struct copy per drawn battler per tick, and no allocation.
- `CaptureHelperSelfTest`: the word's log line now says where the battler is, and for one gone from the screen how
  long ago it was last drawn and where.
- Tests: 4 in `ModHudFloatWordTests`, through the runtime's lookup (the keep and its grace, a number with no slot,
  a word that starts where the battler was last drawn, a word dropped after the grace).
- `SmoothHeadCache`, `LastDrawnHeads` and two `...ForTest` members of `ModRuntime` are public: the modding assembly
  shares no internals with the EditMode tests.

## Test counts

Filter for the last three rows is the brief's (`Capture|FloatWord|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFonts`). Verdicts are read from the result XML, kept in
`.scratch/capture-count/logs/`.

| Run | What | Total / passed / failed |
| --- | --- | --- |
| `fails-first` | B412's old mod, the tests changed (filter `CaptureFloatTests`) | 30 / 18 / 12 |
| `fails-first-seq` | `EachCaptureOfAKindInTheBattleGetsItsOwnWord`, alone | 1 / 0 / 1 (`Expected: "C 4/10"`) |
| `fails-first-seq2` | the same test alone again, after an edit to it | 1 / 0 / 1 (`Expected: 2`, one word came) |
| `full` | after the mod change | 381 / 380 / 1 |
| `full2` | after a fix to the setup of one new test | 381 / 381 / 0 |
| `fix4` | after commit 2 (`FFXU compile ok`) | 385 / 385 / 0 |

- The 12 on the old mod: the four new tests, and eight of B412's whose expected word I changed from `CAPTURED` to
  `CAPTURED n/10` (each: `Expected: "CAPTURED 4/10" But was: "CAPTURED"`). One of the new tests died in the mod:
  `capture-helper/main.lua:(117,10-28): attempt to call a nil value` (`word_text` did not exist yet).
- The one failure in `full` was in a new test, not in the mod: the second half of
  `TwoOfAKindTakenInOneHitSaySixThenSevenInOrder` opens a new battle with the row at 5, and read the count (7) its
  own first half had left in the arena state. It now sets the count itself (`ArenaCount(13, 5)`).
- The four tests of commit 2 were not run failing. The seam they test is new with the commit. Their fails-first is the
  live run: FAIL before the change, PASS after.
- Three check runs before `fix4` (`fix`, `fix2`, `fix3`) did not compile. All three were mistakes in my test code (a
  type that was not yet public, `using` on a type that is not `IDisposable`, a static method calling an instance one).
  They are no evidence of behaviour; their logs are kept.

## The live run

Developer save 7 only (`ffx: developer save 7 asked`), B412's capture self-test with the kill run, battle 3,0,0 (two
Piranhas), on x-left through `tools/xleft.sh`, one run at a time under `nice -n 15`, with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-count`. Player arguments: `--devsave=7 --battle=3,0,0 --mods
--assume-focus --selftest-timeout=160 --selftest-capture-helper=capture --capture-kill` (and `--headless`, or
`--capture-effect=net`, for the runs marked so).

### Before commit 2 (player from the working tree before commit 1, so labelled `e97b7600a`)

| Stamp | Run | Mod | Result |
| --- | --- | --- | --- |
| `20261216-124047-1380146` | windowed | this lane's | FAIL |
| `20261216-124437-1494552` | windowed | this lane's | FAIL |
| `20261216-124553-1538747` | headless | this lane's | PASS |
| `20261216-124800-1608985` | windowed | B412's old one (control) | FAIL |
| `20261216-124857-1638794` | windowed | this lane's, with trace lines | FAIL |

Every FAIL is the same line: `expected exactly one CAPTURED word over the captured fiend, got 0 started (1 dropped)`,
and before it: `kill: a fiend died: battler 20 gone from the list; arena row 59: 0 -> 1; words started 0, dropped 1`.

The control shows the drop is not this lane's doing: with B412's own mod the word is dropped too. (That player's
self-test already wanted `CAPTURED n/10`, and looks at the dropped word first, so the run says nothing about the old
text.)

Cause, from the trace run's log: the hit's sound banks load after `confirm 2` and before the first mod refresh that
sees the death (`0201_bank00.fsb`, `0000_bank00.fsb`, `1068_bank00.fsb`). That first refresh is `u=235` in the
trace, and by then the fiend is gone from the list and the arena count has already risen:

```
TRACE u=235 enemies_changed enemies=[#21 alive hp=nil row=59 n=1] cap59=1 shown=true lost=1 dying=1
TRACE u=235 enemies_changed WORD idx=20 row=59 n=0 now=1 from=0 text=CAPTURED 1/10
```

The word is asked over a battler that is no longer drawn, so it is dropped. The headless run passed because there the
fiend was `still listed as alive, but off the arena's list` at that refresh.

### After commit 2 (player from `373bc6f17`)

| Stamp | Run | Result | Word |
| --- | --- | --- | --- |
| `20261216-131308-2455743` | windowed, soft ring | PASS | `x=1074 y=481`, 1636x900 canvas |
| `20261216-131344-2474680` | headless, soft ring | PASS | `x=1055 y=481`, 1600x900 canvas |
| `20261216-131419-2493511` | windowed, net | PASS | `x=1073 y=481`, 1636x900 canvas |

The windowed ring run:

```
kill: a fiend died: battler 20 gone from the list; arena row 59: 0 -> 1; words started 1, dropped 0
kill: word 'CAPTURED 1/10' seen over battler 20 (Ring), age 0.000 s, alpha 0.00: x=1074 y=481 reach=144 px on the
  1636x900 canvas; the battler now: gone from the screen; where it was last drawn 0.02 s ago: head=(1185,319)
  centre=(1074,481) reach=144 px depth=39.8
```

All eight runs: `log-scan: ok` (0 exception or error lines). Exit 0 for the passes, 1 for the fails.

### Not run

- Two of a kind taken in one hit, live: the self-test kills one fiend. The 6/10 then 7/10 order is covered by the
  EditMode tests only, and owner check 400 asks for it in play.
- Any count but `1/10`, live.
- `--capture-cost` (B412's cost self-test).
- The cost of commit 2.

## Still for the lead

I did not read the pictures (glm-5.4). They are in `/data/projects/ffx-unity-wt/capture-count/.scratch/xleft/capture-shots/`:

- `win-captured-1..4.png`, `win.png`: windowed, soft ring.
- `net-captured-1..4.png`, `net.png`: windowed, net.
- `head-captured-1..4.png`, `head.png`: headless, soft ring.

`-1` is the ring closing in (word age 0.17 s, alpha 0.23), `-2` the seal landed (0.38 s, alpha 1.00), `-3` the word
held (0.82 s, alpha 1.00), `-4` the word rising away (1.72 s, alpha 0.53).

To check, in `win-captured-3.png` and `net-captured-3.png`: `CAPTURED 1/10` whole, centred where the Piranha stood,
over no other element. The fiend is dead when the word is seen (`the battler now: gone from the screen`), so expect
the word over the place it stood. Both pictures show `1/10` only.

## Follow-ups

1. Owner check 400: the count in play, both effects, and two of a kind taken in one hit (not seen live here).
2. The grace is 1.0 s of real time, one constant (`LastDrawnHeads.GraceSeconds`). A hitch longer than that between
   the fiend's last drawn frame and the mod's word still drops the word. Live the gap was one frame (0.02 s).
3. Commit 2 changes `ffxu.float_word` for every mod: a word over a battler that left the screen within the last
   second now starts where the battler was, where before it was dropped. Wanted for a fiend that dies. The reviewer
   may want to weigh it.
4. The hit's first frame still loads its sound banks. That long frame is the general cause here, and it is not
   touched by this lane.
5. Commit 2 is larger than a small lane's change (`ModRuntime.cs`, a new file, 4 tests). It is its own commit.

## Left in the worktree, and what was cleaned

- `.scratch/capture-count/` (2.1 MB): `PROMPT.md`, `REPORT.md`, the lane's three scripts (`run.sh`, `stage.sh`,
  `live.sh`), `trace-main.lua` (the traced copy of the mod, for the trace run) and `logs/` (every check, test,
  build, sync and live output, and the result XMLs cited above).
- `.scratch/xleft/` (16 MB): the eight player logs, `*.gpu-others.txt`, `latest.stamp` and `capture-shots/`.
- `.build/player/linux64` (194 MB): the player from `373bc6f17`. It goes with the worktree.
- The worktree's `.scratch/quickbuild.lock` and `unity.lock` are left: lock files, not mine to remove.
- Cleaned: on x-left the lane's whole folder, run folders and player (285 MB, `tools/xleft.sh clean --all`); locally
  the PID files, B412's old mod copy, and the editor's own logs and result files at the worktree's `.scratch/` top
  level. No job of this lane is running.
