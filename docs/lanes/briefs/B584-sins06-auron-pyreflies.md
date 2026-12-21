# B584 sins06-auron-pyreflies: no pyreflies around Auron in the Dream's End close-up

Owner report, build 277 (`e9776b6c`), Remastered, ×1 motion speed, a cutscene (map 325 `sins06`, event `si/sins0600`).
Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-21a/reports/2026-12-21_1330_sins06/`: "I think this shot of auron in the cutscene should
   have pyreflies around him, but none are visible". The screenshot shows a close-up of Auron's profile, with Tidus's hair
   in front, against the starry sky and the Zanarkand skyline. No pyreflies are drawn.

## What is known

- B581 endgame-pyreflies (landed 65f3e16bc, BACKLOG line ~189) added `PyreSmokeMath.NearCap` and `NearFade` in
  `Effects/Remaster/PyreSmoke.cs`. Each ribbon is held to 80 px half-width, its light is dimmed by the same ratio,
  and it fades to 0 at the near plane. Its follow-up (a) says the lane's near stills never reproduced the owner's
  earlier sins06 close-up, so that fix is shown by rule only. Find out whether the near fade now hides every fly in
  this shot. It may cut too early, or scale with distance in a way that kills all flies at close-up framing. Other
  possible causes: the shot has no emitter at all, or the Classic look shows the game's own flies here and we drop them.
- Check the game's Classic look of the same frame first. If the game draws flies here, Remastered must too. If the
  game draws none, say so, and decide whether Remastered should add some (the owner expects them: Auron is unsent).
- Auron as an unsent: other unsent scenes (e.g. his farewell at the end) may share the cause. Census the cutscenes
  with pyreflies near a close-up camera.

## Do

1. Reproduce: a developer save near Dream's End (or `--warp`/room-warp to map 325 with the event) and a still of
   this shot in both looks. If no developer save reaches it, say what you used.
2. Fix the class: close-up shots keep visible flies. The near rule shrinks and dims them but never removes all flies
   in front of a close-up character. A test fails first on today's rule (e.g. a camera 0.5 m from a body: drawn
   count > 0, each fly's on-screen size within the cap).
3. No new cost at the endgame bursts B581 measured (the 200-fly kill); quote GPU and main, mean and p95.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PyreSmoke|IntroFire"` (plus any class you add, through
  `tools/check-test-filter.py`).
- Live stills before/after of this shot in both looks, plus one B581 kill still to show nothing got worse:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins06-auron-pyreflies`, x-left. Developer saves only. Sweep `7 15 27`.
- Lane by agy Gemini 4 Neon (pictures). List every picture path in REPORT.md.
