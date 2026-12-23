land with follow-ups

Lane B607 mp-pair (tooling: tools/mp-pair.sh, a loopback relay plus one FFXU player and ffxmp-bot, or two players,
with a PASS/FAIL verdict). Stepped-workflow review, agentType opus-5-6, medium effort.

- Round 1 at b673f88ae: fail, 2 majors + 3 minors (review-1.txt). A TERM just after the player started left it
  running on x-left; the tests checked only local PIDs, so they could not see that.
- Fix round 1 (fix-1.txt, 34946be5d): the stop looks for the run at every turn and matches the box's processes by
  the launcher's PID; the stand-ins gained a box side, a late run folder, a deaf player and a full box; mod copies
  removed on every stop path; pick_host tested; a busy box is named. Merged lane/mp-plugin-presence at d492ecb6f.
- Round 2 at 0d0f4fefc: pass, 2 minors, tests re-run by the reviewer (review-2.txt): 78 checks exit 0; live
  --bot --host x-left PASS, room TKCT, steps met at 11 s, nothing left on x-left or here.

Follow-ups (BACKLOG):
(a) tools/mp-pair.sh:375: a stale last "Waiting..." line from the launcher (x-boss sends tmc output to files until
    the run ends) makes a running player get TERM, not a quit request, and prints "had not started". The verdict
    stays right. Fix: no wait once <who>.mod.log has lines; a stand-in test.
(b) tools/mp-pair.sh:500: --relay to a port with nothing listening is not checked; the run waits the whole timeout.
    Fix: one connect to 127.0.0.1:port before any player starts, "no relay answers at <url>".
(c) --two (two players) was not run in this round.

Merge note: the branch carries lane/mp-plugin-presence and lane/mp-plugin; it lands into lane/mp-plugin after
presence, never into ffxu-dev on its own.
