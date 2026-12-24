land
Reviewed at 4c3749538 (Opus 5.6 xhigh independent review 3, findings 8 to 11 only)

# B614 mp-encounters: review 3

0 blockers, 0 majors, 0 new minors. Findings 8 to 11 of review 2 are fixed, and I found no regression in
`25cb1e672..4c3749538`. Two things for the lead are below: the merge conflicts and the old Windows library.

## Review 2's findings

| # | Commit | Verdict | How I checked it |
| --- | --- | --- | --- |
| 8 Major: room 365 | c7af2f56d | fixed | `check_mod_target` refuses it; unit test; live log; named in `docs/modding.md` |
| 9 Minor: rooms 230, 240, 321, 352 | c7af2f56d | fixed | the same four ways |
| 10 Minor: no test for the warp's -1 | 1cf784316 | fixed | `ReadWarp` is what `FieldWarp` runs; its 4 cases pass |
| 11 Minor: `zone` threw on -1 | 1cf784316 | fixed | `ReadZone` catches it, `why` reaches the mod; its 3 cases pass |

### Findings 8 and 9

- **The archive test ran here:** `ROOMS A MOD MAY NAME: 317, without a way out: []`, with 0 game-gated skips. Before the fix the
  lane's log has 322 rooms, and names 240 and 365. The difference is the five rooms.
- **A second count, without the test's code:** I read the map changes from review 2's disassembly of the 329 scripts. Also 317
  accepted rooms, each with a constant exit to another accepted room.
- **No closed circle of rooms**, which the test cannot see: 314 of the 317 all lead to each other. The other three (126, 166, 359)
  lead into those.
- **126, 166 and 359** are still accepted, though no script leads to them. That is right: in review 2's runs 126 gave control
  back, and 166 and 359 went on to other rooms.
- **The player's room graph** still goes to all five rooms. That is intended, and a test says so.

### Findings 10 and 11

- The tests put a fake native answer under the real `ReadZone` and `ReadWarp` and call them from Lua, twice each. The mod has to
  answer both times, so a stopped mod fails them.
- Without the catches, the lane's log shows the four -1 cases failing with `InvalidOperationException`.
- A real panic in `zone` gives -1 and no text, so the mod gets `nil, "native text call failed"`. One of the cases is exactly that.
- Not covered by a test: the one line each in `EncounterZoneOf` and `FieldWarp` that passes the real native call. Both read
  correctly.

## The lane's live log

`20261224-231516-1997112.log`, player and plug-in at c7af2f56d (only the report changed since): PASS.

```
ffx encounters: in the field: warp 365 0 false room 365 is a scene with no way out
ffx encounters: in the field: warp 230 0 false room 230 is a leftover the game never leads to
```

240, 321 and 352 are refused with the same words as 230. The self-check now wants `false room`, so a refusal because of the moment
no longer passes. `tools/log-scan.py` finds 0 error lines, and I found no panic or exception.

## Exports

No signature changed: the diff has no `extern "C"`, `DllImport` or header declaration line, only comments. The lists have 362 names
each and are the same set after sorting (`exports-*.txt` and `fix2-exports-*.txt`).

## Checks run

| Check | Result |
| --- | --- |
| `git status --short`, before and after | clean, HEAD 4c3749538 |
| `python3 -I tools/check-privacy.py` | clean |
| `tools/native.sh clippy` | exit 0, no warnings |
| `tools/native.sh test linux -p ffx-unity-core --lib -- encounter map_jump` | 36 passed, 0 failed, 0 ignored; 0 game-gated skips |
| `tools/unity.sh check` | ok |
| `tools/unity.sh test EditMode`, the brief's filter | 117 passed, 0 failed, 0 skipped |
| of those, `ModEncountersTests` | 79 passed |
| `git diff --check` | clean |

## For the lead

- **Conflicts with `ffxu-dev`** (f47c7f904) in `docs/dev-tools.md`, `ModHost.cs`, `ModManifest.cs` and `ModRuntime.cs`, as the report
  says. This review is of the lane alone: run the lane's tests again after the merge.
- **The Windows library in this worktree is from 79d962d00** and still accepts the five rooms. Build it again before a Windows
  package. The report says so too.

## Not checked

- No live run of my own; the lane's log is the evidence.
- The full native suite and the Windows build were not run.
- An exit in a script does not prove that the player reaches it. Most accepted rooms have not been visited.
