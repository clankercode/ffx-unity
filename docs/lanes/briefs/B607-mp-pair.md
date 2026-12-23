# B607 mp-pair: mp-pair: one-command loopback relay + two FFXU players (or one plus ffxmp-bot) with a verdict (tooling)

Owner request 2026-12-23: two-stage FFX multiplayer for FFXU. Stage 1 extends the Lua mod API and the native layer with what a multiplayer plugin needs; stage 2 is a bundled multiplayer mod (OFF by default in every build) on its own long-lived branch that joins rooms on the existing ffx-multiplayer relay (Co-op and Fiend Master first, then every feature). This lane is tooling for stage 2 (no game code). STACKED on lane/mp-plugin (B604: the bundled multiplayer mod,
lobby, off by default) with lane/mp-plugin-presence (B605: Pose send/receive, avatars, place names) merged in. Both are
still in review or implementing. Your branch starts at lane/mp-plugin-presence (it carries lane/mp-plugin), NOT at
ffxu-dev: do not merge ffxu-dev (the lead resolves that in the upstream lanes). Before each item run `git merge
--no-edit lane/mp-plugin-presence`, then `git merge --no-edit lane/mp-plugin`, one at a time; if either conflicts,
`git merge --abort` and go on without it (write it in notes). Never edit their files (record defects in notes and
REPORT.md). Presence status when you start: Pose codec and sender committed; receive/avatars still being written, so
the "player shows the bot's figure" half of item 1 may not be checkable yet: then PASS on the bot side alone and say so.
LANE mp-pair (B607). Read first (main tree .scratch/mp-plan/, read only): PLAN.md 3.3 (mp-pair) and 3.4 (stage 2
rules, off by default); in your tree lane/mp-plugin's .scratch/mp-plugin/live/live.sh (the recipe for one player with
a COPY of the mod enabled in the run's data folder, --net-relay, --allow-network-mods; never edit the tree's
mod.toml), tools/xleft.sh (players only through it; x-left first, --host x-boss only if x-left is busy), the relay's
/data/ff33-wt/mps-main/target/release/ffx-multiplayer-server --help and ffxmp-bot --help (--presence-sim, --room,
--center, the JSON it prints), /data/ff33-wt/mps-main/docs/protocol.md near "presence-sim".
Owned paths: tools/mp-pair.sh (new), tools/tests/mp_pair_tests.sh (new), the lines for it in docs/dev-tools.md, and
.scratch/mp-pair/ in your worktree. Keep out: everything under unity/ and native/, the plugin's files, tools/xleft.sh
(call it; report gaps).
Items, in order, one commit each, test-first where it can be:
1. tools/mp-pair.sh --bot: start the loopback relay on a free 127.0.0.1 port (never any other host; refuse a
   non-loopback --relay), one player through tools/xleft.sh with its own run folder and data folder, the mod copy
   enabled, --net-relay to the relay, --allow-network-mods, a developer save; ffxmp-bot --presence-sim in the same
   Wander room near the save's start. Wait on exact PIDs ($!, tail --pid), never pgrep -f; stop relay, bot and player
   by PID on every exit path (trap). Verdict: PASS when the bot's JSON shows our Poses arriving with caps = caps2 = 0
   and the player's log shows the bot's figure shown; FAIL with the first missing step otherwise. Logs in one run
   folder. Test: tools/tests/mp_pair_tests.sh drives the script's parts that do not need a player (port pick, refusals,
   PID clean-up on a killed child, verdict parsing from canned logs).
2. tools/mp-pair.sh --two: two FFXU players (x-left, then the second on x-left too if its slots allow, else x-boss), each
   with its own data folder and name, the first creates a Wander room and the second joins by code (read how the lobby
   takes a code: if it needs a click, use the mod's test seam or ffxu eval; say which). PASS when each player's log shows
   the other's figure. If the lobby cannot be driven headless, stop at item 1 and list this in items_not_done.
3. docs/dev-tools.md: what it runs, the flags, what PASS means, where the logs go, that it never contacts the public
   relay.
This is mp-pair's first real run: say which box ran each player, the room id, and how long each step took.
Tests: bash -n tools/mp-pair.sh; tools/tests/mp_pair_tests.sh; one live --bot run (PASS or FAIL with the reason).
First edit within 15 tool calls; first commit (item 1) within 45 minutes.
