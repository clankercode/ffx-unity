---
name: unblock-me-extra
description: "Additional instructions for the /unblock-me skill in ffx-unity (FFXU): when to include the status sections, and the Tasklist Status lists (progress builds, landing pipeline, lanes, reviews, backlog, agent cap)"
---

# When to include it

Add the `# Tasklist Status` section and the `# Unblock Me | Questions` section only when something changed since
the last time you wrote them. Changes that count:
- a slice landed;
- a progress build was published;
- a lane started, finished or failed;
- a review verdict came in;
- a new blocker or question appeared;
- the owner gave a new request.

If nothing changed, skip both sections and end with your normal short status line. Whenever there is news, the
next stop includes both sections, in this order: `# Tasklist Status`, then `# Unblock Me | Questions`.

# Tasklist Status

Read the real state before you write. Never write the lists from memory. Each item is a dot point of about 5 to 10
words. Leave out a list that's empty.

The pipeline: lane branch (worktree) → review-and-fix → `tools/wt.sh land <lane> <commit>` into `ffxu-dev` → the
hourly Linux progress build → the owner tries it in `/data/progress/ffxu/`.

1. **Latest progress build:** its number and slug, its commit, and the build time.
   Source: the newest `/data/progress/ffxu/NNN-*/README.md` and `.scratch/release-NNN-commit`.
2. **Landed since that build:** the `land lane/...` commits on `ffxu-dev` after the build's commit, one line each,
   and when the next hourly check runs. The cron fires at :17 every hour, and the scheduler may run it up to 30
   minutes late.
   Source: `git log --oneline <build commit>..ffxu-dev`, and CronList.
3. **Review / fix round:** each lane under review, its reviewer's agent name and its current step (static
   review, fixer, re-review, checks), plus the last verdict.
   Source: ListAgents and the reviewers' last messages.
4. **Implementation in progress:** each lane being built, its agent name, its last landed slice and its current
   step.
   Source: ListAgents, `tools/wt.sh list`, and `docs/lanes/briefs/`.
5. **Pending / queued:** open TaskList items and `docs/lanes/BACKLOG.md` entries not yet started, the most
   important first. Mark the ones waiting for room under the agent cap.
6. **Gates and the machine:** anything that changes how work runs right now:
   - a red gate on `ffxu-dev` (clippy, native tests, the Unity check);
   - the sweep's latest pass count (the target is 100/110 before remaster lighting);
   - memory (`free -g` available) when it's under 12 GB;
   - who holds the shared Unity lock, if a job has waited a long time.

After the lists, show the agents running against the owner's cap of 8, e.g. `agents 7/8`. Count lane agents and
reviewers. Don't count this session, short-lived Explore agents, or a reviewer's own sub-agents.

# Unblock Me | Questions

Follow the /unblock-me skill. List only things the owner can act on, each with the exact action to take:
- a choice;
- a decision on an upstream write-up in `docs/upstream/`;
- a login.

Things to try in a build don't get listed one by one (the owner, 2026-12-05). They go in
`docs/lanes/OWNER-CHECKS.md`, and Unblock Me gives one line with the count of open items there, e.g. "6 things to
try in `docs/lanes/OWNER-CHECKS.md`". When a build's README gains a "Please try" item, or a lane can't check
something itself, add it to that file the same turn. When the owner reports a result, write it in.

Write "Nothing blocking." when that's true. The progress bar covers every TaskList item, with `█` for done, `⋇`
for blocked, `▓` for in progress and `░` for pending.

Paths are relative to the repository root unless they start with `/` or `~`.
