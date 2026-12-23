land with follow-ups

Lane B600 mp-figures (API 60: ffxu.field.figure{...}, f:pose/set/remove; other players drawn in the field, C# only,
no engine actor, nothing in saves). Stepped-workflow review, agentType opus-5-6, with a visual reviewer.

- Round 1 at d9abc6dd0: fail. Code: 1 major (unbounded extrapolation speed, 660 units off) + 8 minors. Visual: 1 major
  (close tags overlap, unreadable) + 5 minors (review-1.txt, visual-1.txt). Lead fix plan fix-plan-1.md.
- Fix round 1 (fix-1.txt): every finding addressed; merged ffxu-dev 4 times (API 56, 57, 59).
- Round 2 at fbc4f2f24: code pass (6 minors), visual fail: 1 major (tags drawn over the Remastered held-black room
  entry) + 3 minors (review-2.txt, visual-2.txt).
- Fix round 2 (fix-2.txt): the major and 5 of 6 code minors fixed with tests; feet-on-bank partly fixed.
- Round 3 at 4675a81d2: code pass (4 minors), visual pass (5 minors); tests re-run by the reviewer: 764/761/0/3,
  check-test-filter ok; merge-tree with ffxu-dev 156367325 clean.

Follow-ups (BACKLOG):
(a) RemoteFigurePlayout.cs:214-233: a late pose that ends an extrapolation jumps in one frame (stop 200 ms late: 4.7
    units); ease the offset out over ~100 ms, not across a teleport; test the largest one-frame step.
(b) RemoteFigureStage.cs CoverTags: tags stay at full brightness over the game's fade from black after a warp; tag
    opacity = 1 - cover alpha (ScreenFadeCoverAlpha / FadeFilterAlpha), and the same over the triangle-menu blur close.
(c) REPORT.md: after a warp figures and tags first show one frame after the room (wq66/wq67); correct or fix.
(d) RemoteFigureStage.cs:186: reset the figures' scene gate under LoadCover like the leader's (by reading only).
(e) Tags overlap for 2-3 frames as figures run past each other, and the stack can swap sides as figures cross in
    depth: order hysteresis + x easing.
(f) Esc pause menu over figures and live F7 are not renderable headless (no eval menu helper); owner check.
(g) Cost after fix round 2 not measured on x-left (round 1: about +1.8 ms main-thread work for 7 figures on x-boss).

Merge note: lands after mp-field-read (in ffxu-dev). Upstream for B605 mp-plugin-presence (its G5 head-point note).
