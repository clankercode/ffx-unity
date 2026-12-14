# Lead note: quick review only (owner, 2026-12-14 22:2x)

The owner asked for grant-ap-spheres and wants only a quick review, provided tests pass. Scale down:
- Static read of the diff only: points 1-4 of the prompt, looking for real bugs (save corruption from grant_item
  bounds, a sandbox/permission hole, a stuck focus). No live x-left runs, no pictures.
- Tests: release 182 is running the full native tests and EditMode on this code now; don't re-run them. Run only
  the tests for a fix you make (`tools/unity.sh test EditMode "<filter>"` or `tools/native.sh test linux`).
- Fix only real bugs, each with a failing-first test. Then REVIEW.md as in the prompt, and stop. Aim for well
  under an hour.
