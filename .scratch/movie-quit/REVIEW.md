review movie-quit: land with follow-ups
reviewed head a3e722937

**Fixes** (a commit and a test each):
- 88cdbbbd0 native test: a panicking read frees its file and wakes the waiter (`classic.rs:1541`).
- 699a08e63 a stop with a seek unlanded for over 1 s was not noted for the settle, unlike the quit's wait: a quit from outside within 0.25 s went at once, B226's hang on a slow machine (`MovieView.cs:1761`).
- 6aef20427 `_quitThrough` stayed set after a quit over a movie; harmless without another hook (`MovieView.cs:478`).
- a3e722937 `IsFailVerdict` knew one spelling, unused by 53 of the 107 raw-quit files (`ffx map: FAIL`): a failing one ended 0 over a movie. Now: a message naming the player whose first verdict word is FAIL (`MovieView.cs:2042`).

**Checks on a3e722937**: clippy clean; native build, install OK; native 542/0/4 (was 541/0/4); `unity.sh check` ok; EditMode filter 256/256 (was 253); build 0 errors; sweep 7 15 27 3/3; x-boss (devsaves 22, 7): close over a movie 3/3, gone 0.87-0.99 s; seek in flight 1/1, 1.30 s; no movie, SIGTERM, SIGINT, menu quit 1/1 each; raw quit after FAIL: exit 1; unlanded seek 3.25 s.

**From code only**: the 3.35 s bound; hook registered once, removed on destroy, not in Editor; `SelfTestExit.Quit` is the raw quit with no movie; landing is a fixed timer from the seek's ask; registry mutexes never held together; ABI and 14 exports unchanged; the 4 native tests run concurrently. Signals: no handler of FFXU's own (Unity's behaviour, live runs).
**Exit code lost**: a raw quit over a movie with no verdict line (`Quit(1)` ends 0); the stall watchdog's `Environment.Exit`.
**Follow-ups**: the unwatched native wait has no timeout or cancel; IL2CPP player not run (StackTrace in the hook); minimized-window close not run; one log line per quit with no movie (lead's call).
