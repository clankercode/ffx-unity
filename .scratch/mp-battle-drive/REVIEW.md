land
Reviewed at 03663280c (Opus 5.6 xhigh independent review 3, only c804d29f5..03663280c)

0 blockers, 0 majors, 1 minor. Review 2's major 1 and minors 1 to 3 are fixed, and I found no regression. The minor is a
limit for callers to know about; it does not hold up landing.

RAN means on the real game or as a test; READ means from the source only. Source paths are under
`native/ffx-unity-core/src/battle_sync/` unless said. My probes and logs are in `/tmp/mpbd-r3.i1ejB8/` (`p/` for the probes).

## Review 2's findings

| Finding | Fix | Verdict |
|---|---|---|
| Major 1, the sisters' own commands refused | 1087c090e | fixed |
| Minor 1, an early plain command is lost | 833879e78 | fixed; see the new minor for a third command |
| Minor 2, Scan waits for confirm | c03e1c0fb | fixed: it is in the page's limits, with what the caller must do |
| Minor 3, a developer save in game over | c03e1c0fb | fixed |

### Major 1: the first list (`allow.rs`, `listed`, `at_hand`)

- **Accepts what it should (RAN).** The lane's test records each sister's command in her own window and replays it on
  another save: 0x3124 by 0xf, 0x10 and 0x11, no UNFIT, 8 of 8 turns equal, with half and with all of the commands early.
- **More of their commands (RAN).** I played 0x3124, 0x3125, 0x3126, 0x3128 and 0x312a from their lists on save 7. Then I
  sent them all before the battle on save 109, each with a plain one behind it: no UNFIT, 8 of 8 and 5 of 5 turns equal.
- **Refuses the rest (RAN).** At 12 of the sisters' menu points I offered 538 hostile blocks first, and all were UNFIT.
  They include 0x206a, 0x3000 and 0x301f on ffffffff and on a real monster, another sister's commands, their own commands
  with wrong targets, with gil, and with two entries.
- **Review 1's three blocks at a party member's menu point (RAN).** Each is UNFIT 2 and the plain command resolves the turn.
- **Taken away (RAN).** With the `+0x690` bit of 0x3124 set in the game's memory, each sister's 0x3124 was UNFIT 2. With the
  bit cleared again it was accepted.
- **Nothing else got wider (READ).** For a command that is not in the first list, the new condition gives the same answer as
  the old one, but for one case: a command the script added can now also open its window for what that window lists.
  Monsters do not use this path.
- **The same list in every game (READ, ffx-rust).** The buffer is new for each battle and filled with 0xff. Only the actor's
  setup from the save block, a command learned, a debug function and the two script natives write it. No menu code does.

### Minor 1: the plain command behind another (`commands.rs`, `gate.rs`)

- RAN: bad, then plain, both before the battle: UNFIT 5, the plain one played at the same menu point, next turn 9 updates later.
- RAN: a plain one behind every good command: the recorded battle, all commands and turn hashes equal.
- READ: the queue keeps the order of arrival, a plain one is taken only after the one before it was refused, and `close`
  drops it when that one was good. A second plain one, or anything behind a plain one, is DUPLICATE.

### Minor 3: a developer save in game over (`battle_sync.rs`, `leave_first`; `game.rs`)

- RAN: refused with "err developer save refused: the battle is in game over; dismiss its screen first". The leave asked after
  it was answered within 30 updates, the screen stayed, and the save did not come later by itself.
- RAN (the lane's test): after confirm a newly asked developer save is taken.
- READ: a lost battle that is no game over still waits, since it ends by itself. The flag is cleared at each battle's start.
  The frontend's answer filter knows the text as a developer save's refusal.

## New finding

### Minor 1: bad, good and plain for one menu point split a game that is behind (RAN: `edge-ahead.log`, `edge-behind.log`)

- **What happens.** The same three commands in the same order: X (bad), Y (good), then the plain one.
  - A game at the menu point refuses X, plays Y and refuses the plain one as late.
  - A game that has not reached it yet refuses Y as DUPLICATE, then X as UNFIT, and plays the plain one.
  - The hashes of turn 2 differ. Before this round the second game stood still instead of splitting.
- **Why it is minor.** The page says that only the plain one may be sent before a game's own UNFIT, and the DUPLICATE tells the
  caller. Lane mp-battle-api at 52561fc4c cannot do it (READ): it takes the first command for a menu point and refuses any
  other, and each game answers its own UNFIT with the plain one.
- **Fix, at any time.** Say in the page that after a bad command the plain one is the only safe answer, unless every game has
  told its UNFIT. The sentence "Or another command does: the menu point has room again" invites the split.

## Checks run

| Check | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux --lib -- battle_sync` | 50 passed, 0 failed |
| `tools/native.sh test linux --test battle_sync_drive -- --test-threads=1` | 19 passed, 0 failed (2170 s); the real-clock test skips itself without its variable |
| `tools/native.sh test linux --test battle_sync_live` | 4 passed, 0 failed |
| `tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture` | 1 passed; events 38/38/38, common 38; the 38 lines byte-equal to battle-tap's baseline |
| Review 1's six recordings on another save | all EQUAL, every command the recorded one, no UNFIT |
| Review 2's 293 refusals offered again (267 and 26) | the same answer to every one |
| Exports of the lane's Linux and Windows builds | 369 and 369, the same list |
| `git merge-tree --write-tree ffxu-dev HEAD` (71a035a77) | exit 0, no conflict; `game.rs` changed on both sides, in different places |
| `python3 -I tools/check-privacy.py` | clean |
| `git status --short` | clean before and after |
| `r1-rec/` | 6 files, sha256 the same before and after, untracked |
| The lane's red logs | as the report says: 47 passed and 3 failed in the unit tests, and the three real-game tests failed |

## Not checked

- The real clock, the full native suite, a player, and two games over a network.
- The Windows library was not built or run by me; I read the export list of the lane's build.
- The merged tree was not built. EditMode was not run: this round's C# change is comments only.
- The sisters' 0x3056 and 0x3127 were not played on the real game. 0x3056 is in the lane's unit tests.
- Which other battles write a first list by script. The report names this too.
- My probes used the lane's Linux build of c03e1c0fb; 03663280c differs from it only in REPORT.md.
