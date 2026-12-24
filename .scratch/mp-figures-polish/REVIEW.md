land with follow-ups

Lane mp-figures-polish (B600 remote figure follow-ups a–e: 100 ms late-pose ease, tag fade 1 - cover, same-frame warp
visibility, scene-gate reset under load, crossing-tag separation & leader-head avoidance). Two independent Opus 5.6
adversarial review rounds.

- Round 1 at `2f263dc54`: fail, 0 blockers + 1 major (stale extrapolated pose kept across non-drawn pause) + 2 minors
  (`review-1.txt`). Fixed in `fix-1.txt` (`bfae140bc`, `43589f6d3`).
- Round 2 at `186cae1c2` (code `43589f6d3`): PASS, 0 blockers, 0 majors, 1 minor (`review-2.txt`). Probe4 0.0% slides;
  8,725,001 tag-frames with 0 overlaps & 0 leader-head/HUD collisions; 0 bytes/frame. EditMode filter re-run green:
  227 total, 225 passed, 0 failed, 2 skipped (`WalkModelHairTests`), `check-test-filter.py` ok, `check-privacy.py` clean.

Follow-up (minor, r2):
(a) `RemoteFigureTag.cs:62,85`: a fading tag that lost its place in a dense crowd (>4 obstacles) isn't shifted off the
    head/other tags while fading out; soften "never" in `docs/modding.md` when next touched or zero opacity on collision.
