# Carried ffx-host change: wake only the waits a signal can satisfy

`ffx-host-targeted-wakes.patch` applies to the pinned ffx-rust revision (`0bdfabe`), after the other three carried
patches (it touches only `crates/ffx-host/src/sync.rs`). Written by lane B82 (host-wakes), 2026-12-06, with the
owner's approval of the "native thread-wake fix". FFXU carries it (`carried-patches.txt`); no change has been applied
to the submodule. Whether to offer it upstream is the owner's call.

## Why

`ffx_host::sync::Objects` runs the game's Win32 sync objects (events, semaphores, mutexes, thread handles, critical
sections) on host primitives: one `Mutex<Inner>` and one `Condvar` for all of them. Every `SetEvent`,
`ReleaseSemaphore`, `ReleaseMutex` and `LeaveCriticalSection` that some thread waited on called
`notify_all()` on that one `Condvar`. So each signal woke **every** blocked game thread. Each one took the lock,
found its own handles still unsignalled, and went back to sleep.

The game's job threads (`game thread 0x1*`: cloth, `JobSchedule_*` workers, the loader, FMOD's threads) block on
their own semaphores and events all the time. Main-thread job kicks signal those many times a frame. A scratch build
with wake counters (Besaid, save 7, local-box hidden, 10 s windows) measured:

- about 480 `notify_all` a second while shown, 270-340 while minimized;
- about ten blocked game threads. Each was woken 200-430 times a second, and 75-100% of those wake-ups found nothing
  ready. Four job workers share one semaphore (handle `0x1bc`); the other threads each wait on their own handle.

## What the patch does

- **One condition variable per blocked wait.** A wait that blocks makes a `Waiter` (the thread, whether it waits for
  all, a `woken` flag, its own `Condvar`). It sits on `Inner::waiting[handle]` for each of its handles, or on
  `Inner::section_waiting[address]` for `EnterCriticalSection`, oldest first, and sleeps on its own `Condvar` under the
  same one lock. These lists replace the old per-handle wait counts.
- **A signal wakes what it can satisfy (`Inner::wake_ready`).** A set auto-reset event, or a mutex freed to no owner,
  wakes one waiter. A semaphore release wakes as many waiters as the new count. A set manual-reset event or an ended
  thread wakes all of them. A wait-for-all on the handle is always woken: it re-checks its whole set. A reset, a
  partial mutex release (recursion count still above 0) or a semaphore release past its maximum wakes nobody. A
  critical section leave that frees the section wakes one of that section's waiters.
- **A waiter woken and not yet back counts toward the number woken** (`pick`). Two quick sets of an auto-reset event
  wake two different waiters, not the same one twice.
- **A woken wait that leaves without what woke it passes the wake on.** It may have taken another of its handles,
  timed out, or seen its thread terminated or the run end. Its handles are then re-offered with `wake_ready` (or the
  section with `wake_section`), so no signal is lost while another thread could take it.
- **Rare events still wake everyone:** `stop`, `kill`, `thread_failed` and `thread_done`. The main thread's dead-wait
  checks (`dead_handle`, an ended or killed section owner) depend on those.

Unchanged, and why:

- **The semantics.** `ready`, `consume` and the order a wait checks its handles in are untouched, and each wait still
  re-checks everything under the lock after it wakes. A missed wake would cost at most one `SLICE` (50 ms), as before.
  No extra wake can change a result.
- **Timeouts, `stopping` and the 50 ms slices.** The slice still bounds every sleep. `stop` takes the lock before it
  wakes everyone, so a wait that saw the flag clear is already listed.
- **The hang watchdog's view.** `blocked`, `blocked_text` and `section_holder` read the same `blocked` map, written
  at the same places.
- **The dead-wait detection** for the main thread (`any_failed`, `DEAD_MIN_MS`, `take_dead`): `thread_failed`,
  `kill` and `thread_done` still wake every wait.
- **WaitAll.** Its waiter is woken by any change to any of its handles, re-checks them all, and takes them all at once,
  as before.
- **`WAIT_ABANDONED`** doesn't exist in ffx-host (a terminated owner's mutex is never released); nothing changes.

## Tests

`sync::tests` keeps its seven tests unchanged and adds eight. `Objects::wakes(id)` (test builds only) counts how often
a thread's waits were woken by a change, not by their slices.

- `a_signal_on_one_handle_wakes_no_wait_on_another`: 20 semaphore releases; the wait on the event: 0 wakes.
- `an_auto_reset_set_wakes_exactly_one_of_two_waits`: plus a manual-reset set waking all three of its waits.
- `a_semaphore_release_wakes_as_many_as_its_count_and_a_mutex_one_when_free`: a release by 2 wakes 2 of 3. A
  recursive mutex wakes nobody until it is free. The new owner holds it recursively.
- `a_wait_for_all_wakes_at_each_and_returns_with_both`: it wakes at each set, sleeps on while one handle is
  missing, and takes both (the auto-reset one is reset).
- `a_woken_wait_that_takes_another_handle_passes_the_wake_on`.
- `a_section_leave_wakes_only_that_sections_wait`: plus two waits on one section, one leave each.
- `stop_wakes_every_wait`: event, wait-for-all, timed semaphore and section waits all end; `blocked` is clear.
- `timeouts_still_time_out_while_other_handles_are_signalled`.

NUMBERS_TESTS

## Numbers

NUMBERS_RUNTIME

## Dropping it

Drop it once upstream `ffx-host` wakes per object (any design where a signal doesn't wake waits on other handles).
Nothing in FFXU calls the patch's code directly: `native/` uses `ffx_host` only through the executor. Remove the line
from `carried-patches.txt` and follow "Dropping a carried patch" in `README.md`. Then check that the minimized CPU
(`--selftest-background`, docs/dev-tools.md) stays at the figure above.
