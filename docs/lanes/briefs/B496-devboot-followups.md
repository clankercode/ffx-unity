# B496 devboot-followups: shadow compare and one result line after B490's rebuild

B490 devboot-sphere-totals follow-ups A and B (BACKLOG, B490). Since B490, a developer save's boot (`--devsave=N`)
runs the game's own load-path rebuild (native/ffx-unity-core/src/devboot.rs) on the frame after the developers'
loader copies the block. Two things downstream still assume the old behaviour.

## What is known

- A. `SaveLoadCheckpoint.CompareParty` (Runtime/Shadow/SaveLoadCheckpoint.cs ~136), used only with `--shadow`,
  compares the save file's `maxHp`, `maxMp` and `stats` with the live party. After the rebuild, saves like 108 differ
  (max HP 4420 live, 4520 in the file), so a `--shadow` run on such a save reports party mismatches that are not bugs.
  Devsave 7 is unchanged (its totals already match). docs/shadow.md describes the checkpoint.
- B. A dev-save request now gives two `RequestResults` lines: the load line, then devboot.rs's "developer save N: the
  sphere grid's totals rebuilt ..." (or "were not rebuilt: ...") line. Code that drains `RequestResults` expecting one
  answer per request can take the wrong one: e.g. RoomWarpSelfTest (Runtime/Debug/RoomGraph/RoomWarpSelfTest.cs)
  keeps the last line of its foreach.

## Do

1. A: decide which party fields the rebuild derives (max HP/MP, stats; check devboot.rs and save_editor/stats.rs) and
   mark them not comparable on a developer-save boot after a rebuild (`r.NotComparable` with the reason), or compare
   them against the rebuilt values. Keep every other party field compared. Fix the class: any field the rebuild
   writes, not only max HP. Test that fails first: a checkpoint with file max HP 4520 and live 4420 after a rebuild
   reports no mismatch, and a real mismatch in a non-derived field (e.g. `ap`) still does.
2. B: make the rebuilt line unmistakable for request drainers: either send it to the log only, or give it a prefix
   the readers skip. Find every `RequestResults()` reader that can run after a dev-save request (grep) and make sure
   each picks its own answer. Test that fails first (native or EditMode, whichever owns the rule).
3. Do not touch tools/release.sh (another lane is editing it).

## Checks

- If native changes: `tools/native.sh clippy`, `tools/native.sh test linux`, `build linux` + `install-unity linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shadow|SaveLoadCheckpoint|DevSave|SaveEditor|RoomWarp|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you touch), and `python3 -I tools/check-test-filter.py` on that filter.
- Live, hidden on x-boss via tools/xleft.sh, developer saves only: `--selftest-save-editor-attributes --devsave=108`
  PASS; one `--shadow --devsave=108` run showing no party mismatch on derived fields (quote the report lines); the
  release smoke on devsave 7 if native changed.
