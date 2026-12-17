land
# B504 results-open-glass: lead review

Verdict: land.

- Round 1 (lead): the opening fix is right. The root sits at 1 from the first frame and only the content fades in
  over 0.26 s. Live clip numbers: the glass is 1.000 on the first frame, against 0.012 before. One leftover was
  found: `StartCloseFade` began the close fade from the content's appear value, so a close inside the fade-in made
  the glass jump darker.
- Round 2 (8b541f290): the close fade now starts from the root's drawn opacity (`DrawnOpacity(_root)`).
  - The fail-first test `ACloseThatStartsInsideTheOpenFadeDoesNotJumpTheGlassOrTheText` went from glass
    1.000 → 0.218 in one frame to at most one fade step.
  - `CloseFadeStart(1, 1) == 1` was added to ResultsSmoothTests.
  - Filter run: 240/240.
  - Merged ffxu-dev at 98257011b; compile ok.
- `check-test-filter` ok: both touched classes are selected.
- Follow-up: none needed. Owner check: the results panel's glass is whole from its first frame, and a fast skip or
  auto battle doesn't flash it darker on close.
