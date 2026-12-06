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

How much CPU that cost was smaller than the counts suggest. A futile wake takes the lock, checks a hash map and sleeps
again: a few microseconds. Lane B69 had put the whole ~33% of a core that `game thread 0x1*` uses while minimized down
to these wake-ups. The numbers below show that most of it is the game's real job work (four job workers running about
40 jobs a second each). The wake-ups were a few points of a core.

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

The tests never judge after a fixed sleep alone: they poll (at most 5 s) until a thread blocks, sleeps again or ends.
A waiter's 50 ms slice can take a handle before its wake does, so where that's allowed they assert at most one wake,
not exactly one. Under load (four to six busy loops beside them, inside the 3-core cap), all 15 `sync` tests passed
40 runs out of 40.

Upstream's own `the_main_thread_entering_a_failed_threads_section_ends` sleeps 30 ms and assumes the thread it spawned
has blocked by then. Under the same load it failed once in 200 runs on the **unpatched** code, and 0 in 200 with the
patch. It's left unchanged here; a fix upstream would poll `blocked(5)` instead of sleeping.

With all four carried patches applied (`.build/ffx-rust-patched/0bdfabe4005b-d3968d42ccb2`):
- `cargo test -p ffx-host --no-default-features`: 165 lib tests passed (15 in `sync`), plus 9 integration tests; 0
  failed;
- `cargo clippy -p ffx-host --no-default-features --lib --tests` (ffx-rust's pedantic lints): no warnings in `sync.rs`;
- `rustfmt --check` clean;
- FFXU's `tools/native.sh test`: 288 passed, 0 failed, 2 ignored. `tools/native.sh clippy`: clean.

## Numbers

Before is the same commit without this patch. The plug-in is the only difference between the two players.

**Wake-ups per game thread**, from a scratch build that counts them (never committed). Each side ran the same
instrumentation, hidden on local-box, Besaid (save 7), the 30 s unfocused phase of `--selftest-background`; per thread:

| thread (waits on) | before: woken for nothing / s | after | CPU before → after (% of a core) |
|---|---|---|---|
| 0x1008, 0x1024, 0x1030 (idle) | 262-264 | 0 | 0.1-0.3 → 0.0-0.1 |
| 0x100c | 231 | 0 | 1.5 → 2.7 |
| 0x1010-0x101c (job workers, one semaphore) | 165-168 each | 0 | 2.4-2.5 → 2.4-3.0 each |
| 0x102c, 0x1034 | 223-262 | 0 | 0.4-0.5 → 0.2-0.4 |
| 0x1004 (the game's main thread) | 0 | 0 | 20.8 → 19.8 |

About 2,000 futile wake-ups a second went to 0. The job workers' CPU follows their real jobs (30 → 41 a second in
these two windows, which aren't the same seconds of play), not the wake-ups.

**Minimized** (test-box, windowed on OpenGL so the window manager really iconifies it; `--selftest-background
--background-seconds=60`, Save power; % of a core over the 60 s phase):

| run | whole process | `game thread 0x1*` | `ffx-game` | box CPU |
|---|---|---|---|---|
| before 1 / 2 | 86.6 / 88.3 | 32.2 / 32.7 | 45.1 / 46.0 | 28% / 18% |
| after 1 / 2 | 85.3 / 83.6 | 29.2 / 30.1 | 46.8 / 44.6 | 25% / 40% |

So 2-4 points of a core less while minimized. Focused in the same runs (90 fps cap), `game thread 0x1*` went from 74.0 /
76.5% to 66.5 / 67.5%. The floor that is left is the game's own job work and the update (`ffx-game`), not wake-ups.

**Focused**, test-box `--exclusive`, Classic Besaid (`--bench=besaid --bench-seconds=30 --look=classic`, 1861×1024,
Vulkan, RX 5700 XT). Others' GPU share was 0.5-0.7% in every run. The table keeps only the runs with the box's CPU at
22-27% (three other runs were at 40-41% and slower on both sides). Main-thread work (less its waits), render thread,
GPU, in ms, mean/p95/p99:

| run | work | render | GPU | fps (beside it only) |
|---|---|---|---|---|
| before (3 runs) | 3.41-3.42 / 7.36-7.41 / 7.97-8.01 | 0.72-0.73 / 0.96-0.97 / 1.03-1.06 | 1.84-1.85 / 1.86-1.87 / 1.87-1.89 | 270-271 |
| after (4 runs) | 3.40 / 7.23-7.39 / 7.87-7.90 | 0.72-0.74 / 0.96-0.97 / 1.05 | 1.83-1.85 / 1.85-1.88 / 1.86-1.89 | 272 |

About 0.1 ms off the work p99, nothing measurable on the mean, render or GPU. **The game's update** (`--selftest-host-cost=7@1
--host-cost-seconds=60`, test-box exclusive) is unchanged: `update_ms` mean 13.2-13.5 both ways, p95 17.4-18.0 before and
17.5-17.9 after; the main thread's CPU per frame 17.1-17.4 ms before and 16.9-17.1 after.

## Dropping it

Drop it once upstream `ffx-host` wakes per object (any design where a signal doesn't wake waits on other handles).
Nothing in FFXU calls the patch's code directly: `native/` uses `ffx_host` only through the executor. Remove the line
from `carried-patches.txt` and follow "Dropping a carried patch" in `README.md`. Then check that the minimized CPU
(`--selftest-background`, docs/dev-tools.md) stays at the figure above.
