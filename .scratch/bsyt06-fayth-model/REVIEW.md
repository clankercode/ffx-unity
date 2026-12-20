land
reviewed head 987baf03b

Lead review (report-only lane, no code change).

- Read REPORT.md and iso/grid-pull.png. The isolation runs (fp3 skipped, overlay pull off/always, actors hidden,
  morph/clear-gaps/under-floor off, Classic) support the finding: the tan wedges are the game's own fayth relief
  in front of the bsyt06-fp3 rock layer (14848_19, flags 0x9), not a port fault.
- Agreed not to push the B552 overlay pull further (it would change every LessEqual overlay in every room).
- Diff vs ffxu-dev: REPORT.md only. No tests or sweep needed.
- Follow-up: a per-room hide only if the owner asks for it.
- Owner check: none (nothing in the game changed).
