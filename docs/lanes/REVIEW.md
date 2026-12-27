# Review-and-fix stage (every lane)

A lane is done only after an independent review and the fixes it calls for. The reviewer is a
different agent from the implementer (an Opus agent), working in the same repository under the
same rules (`docs/lanes/RULES.md`).

## Inputs

- the lane's brief (quoted in the review request), its report, and its commits
  (`git log --format='%h %s' --grep='^lane(<name>)'`, `git show <commit>`);
- the design (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`), the porting guide
  (`docs/porting-godot-to-unity.md`) for Unity lanes, and the upstream source a port came from
  (`upstream/gd-ffx`, `upstream/ffx-rust`).

## Steps

1. **Run the lane's checks yourself** (the commands in its brief and report) before reading the
   code. A check that fails is the first finding.
2. **Review against the brief**: every deliverable present and working; nothing claimed in the
   report without evidence; the scope kept (no edits to other lanes' files).
3. **Review the code** for: correctness against the upstream source it ports (same behaviour,
   same values); memory and thread safety at the native boundary (lifetimes of held buffers,
   calls from the wrong thread, panics crossing `extern "C"`, null handles); per-frame
   allocations and other costs against the >100 fps budget; error paths (a missing game folder,
   a missing library, a stopped game); the rules (privacy, licence headers, nothing of the game
   committed, `upstream/` untouched).
4. **Fix** what you find, in the lane's files, with commits `lane(<name>): review: <what>`.
   Fix bugs and rule breaks; do not restyle or refactor working code here. Send what you would
   refactor back as ideas (below). When a fix needs another lane's files, write it up instead.
5. **Run the checks again** after the fixes.

## Report (at most 300 words)

Write it to `.scratch/<lane>/REVIEW.md` and don't commit it. The first line is the verdict and the lane's head commit
after your fixes: `land <sha>` or `hold <sha>`. The land batch reads that line and skips a lane whose head has moved.

Findings by severity (each: file:line, what, fixed or not, and why not), the checks' results
before and after (quoted key lines), and anything the lead must decide.

## Refactor ideas (a separate file, never part of the verdict)

While you read, note what should be simpler: a block copied from elsewhere, code nothing calls, an old path
still there after its replacement, a switch with one value, a test-only method in product code, a comment that
tells history or no longer matches. Write them to `.scratch/<lane>/REFACTOR-IDEAS.md`, not in the review:

- one line each: `file:line`, what to change, about how many lines go, the risk (low, medium, high);
- at most ten, the best first; no ideas is a fine answer, then write no file;
- they never hold up the lane and never change PASS or FAIL. A bug is a finding, not an idea.

End the review with `Refactor ideas: N` and the path. The lead reads them after the land and turns the good ones
into a small lane of their own, or one line in `docs/lanes/BACKLOG.md`; the rest stay in the ticket log.
