land with follow-ups

Lane B595 mp-net (API 56: ffxu.net, one link to a multiplayer relay; --net-relay; net_state events). Stepped-workflow
review, agentType opus-5-6.

- Round 1 at b2057c6d2: fail, 2 majors + 3 minors (review-1.txt). A ws/wss peer that accepts TCP and then says
  nothing was never ended by the dial limit or Drop; a bad --net-relay fell back silently to the saved relay.
- Fix round 1 (fix-1.txt): both majors and the 3 minors fixed; the connection now owns its socket and the dial limit
  and Drop close it; a bad --net-relay is an error.
- Round 2 at 3a050a906: pass, 0 blockers, 0 majors, 2 minors, tests re-run by the reviewer (review-2.txt, 828 cases,
  827 passed, real relay on loopback).
- Dev merge e7d96ed92 (mp-bytes API 57 + native-routes: API 56 and 57 kept, CurrentApi 57): compile ok, EditMode via
  tools/tests/net_relay_tests.sh with the lane filter: 882 total, 881 passed, 0 failed, 1 skipped.

Follow-ups (BACKLOG):
(a) Net/NetSession.cs:248 and :363 with ResumeBackoff[0] = 0 (:73): every finished resume resets _tries, and the
    first resume try waits 0 ms, so a relay that accepts a resume and closes is dialled again at once (583
    connections in 2 s on loopback). Reset _tries only after the link has been up for about 5 s.
(b) Net/NetSession.cs:178 against docs/modding.md:3247 ("A lost connection"): an outage longer than the grace time
    ends in "closed", not in a new session. Say so in the guide (the mod must connect again), or go on with Fresh().
