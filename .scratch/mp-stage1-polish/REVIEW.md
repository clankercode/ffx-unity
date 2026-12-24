land
Reviewed at 4bb0a185b (Opus 5.6 xhigh independent review 1)

0 blockers, 0 majors, 4 minors. None of the minors has to hold the landing.

Paths below are under `unity/FFXUnity/Assets/FFXU/` unless they start with `docs/` or `native/`.

## Findings

| # | Class | Where | What |
|---|---|---|---|
| 1 | Minor | `Runtime/UI/OptionsPanel.cs:2705`, `:2721` (the cancel is at `:1229`) | A click on a mod card leaves the relay field open |
| 2 | Minor | `Runtime/Modding/ModHost.Api37.cs:195`; `Tests/EditMode/ModWorldMarksTests.cs:310` | A huge finite coordinate still passes and can hide its neighbours on the map |
| 3 | Minor | `docs/modding.md:3584-3593`, `:3265` | Two statements are not quite true |
| 4 | Minor | `Runtime/Modding/ModRuntime.cs:2527` | Two dev probe runs do not count as automated for the network |

### 1. A click on a mod card leaves the relay field open

- **Evidence (from the code, not reproduced live):** `FocusRow` cancels the open field when another row is clicked. The
  mod cards do not go through it: `OnModCardToggle`, `SetModCardExpanded`, `OnModSettingStep` and `OnModSettingPick` call
  `FocusModCardHeader` or `FocusModSetting`, which set `_row` themselves and never call `_relay?.Cancel()`.
- **Effect:** open the relay field, type part of an address, click a mod's checkbox or header. The highlight moves to the
  card, the field stays open without the keyboard, and `EntryEditing` stays true. `PauseView.HandleOpenInput` then drops
  the arrows, and the next Enter saves the typed address if it parses. Esc recovers.
- **Fix:** call `_relay?.Cancel()` in both methods, and add a card click to `SettingsModsTakesARelayAddress`.

### 2. A huge finite coordinate still passes and can hide its neighbours on the map

- **What is right:** `1e39`, `-1e39`, `1e308`, NaN and both infinities are refused, for markers and labels. That is what
  follow-up (b) asked for.
- **What is left:** `3e38` is accepted, and the new test pins it as `taken`. `MapProjector.Project` can overflow on it, and
  `MapMarkers.Part` (`Runtime/Map/MapMarkers.cs:416`) then writes the NaN into the other marker of the pair.
- **Evidence:** a float32 port of `Project`, `PlaceInCircle` and `Part` in Python, not Unity itself. A star at
  `(-3e38, 1, 3e38)` turned an exit and a chest beside it to NaN at 2 of 5 camera angles. A pinned star at `(3e38, 0, 0)`
  did the same to an exit on the minimap. `1e38` and below did no harm in the cases tried.
- **Why minor:** this was so before the lane, only that room's map is affected, and it needs a peer that sends such numbers
  through a mod that does not check them.
- **Fix:** refuse beyond a limit, as `RemoteFigurePlayout.MaxPosition` (1e5) does for poses, and change the `3e38` case.

### 3. Two statements in `docs/modding.md` are not quite true

- **`:3584-3593`, `scene.bits`:** it says the byte differs from the desktop's in three ways, "each a bit that is set in more
  cases here". Two bits can also be set in fewer cases. I compared `ModScene.Bits` with the desktop's `FieldFacts.State`:
  - `cutscene` is left out while `menu` is set, and `menu` is wider here. On a save screen without player control FFXU
    gives 2, where the desktop's rule gives 4 if its menu mask is clear there.
  - `dialog` is left out on the battle results page here. The desktop's rule has no such exception, so it adds 8 while a
    message window is up.
  - **Fix:** say that `cutscene` and `dialog` give way to the wider `menu`.
- **`:3265`, reconnects:** "A link that was up for 5 s is dialled again at once" holds only when the relay gives a grace
  time. With none, the first wait is 1 s (`WithoutAGraceTimeTheWaitsGrowToo`). **Fix:** add that case.

### 4. Two dev probe runs do not count as automated for the network

- **Evidence:** `--farplane-probe=DIR` and `--falling-water-probe=DIR` end themselves through `SelfTestExit.Quit`, but
  neither is in `Boot.SelfEndingFlags`, `FpsHud.IsAutomated` or `LoadingScreen.PictureFlags`. With `--loadpack=` instead of
  `--devsave=`, `NetRunAutomated` is false.
- **Effect:** the comment in `NetGate.cs` says no test run can ever touch a public relay. Such a run could, if the saved
  settings also have mods and network mods on and a `net = true` mod connects. It needs a dev build and a data folder with
  those settings; `tools/xleft.sh` runs start with a fresh one, where network mods are off.
- **Fix:** add both flags to what `NetRunAutomated` reads, with two test cases.

## What I checked, by item

**1. C smoke test in its own process: good.** `alone()` waits for the child with `status()`, so none is left behind, and it
asserts the exit code. The log shows the child ran exactly 1 test. I ran it beside the archive tests 25 times with 8
threads: 25 passed, no process left. Older than the lane: `alone()` would also pass if its name string matched no test
(0 tests run, exit 0), so a rename must change the string too.

**2. Borrow waits: good.** The core's frame counter goes up once, after each `animate` returns (`clock.rs:743`). The draw's
look and the next update's look therefore share a number, which gives one count an update. The counter only rises while the
process lives, so a reload or a new game cannot turn it back, and a new hold starts with `counted: None`.

**3. Relay: good.**
- **Backoff:** the waits come from the `now` passed in, with no wall clock in the session. Tests pin 0, 250, 500, 1000,
  2000 ms, and 4,999 ms against 5,000 ms up. A new `connect` makes a new session, so it starts clean. The only zero wait is
  the first after a link that held, so there is no busy loop. Real waits vary by 20% either way.
- **Gate:** a flag beats the saved address, which beats the public relay; a bad one is an error, never a fallback.
  Automated runs get only a loopback `--net-relay`. In the editor's tests `NetDialer` also throws for any other relay.
  `AllowNetworkMods` is still false by default. The GUID of `NetAddress.cs` is unchanged (`74070086...`).
- **`ffxu.net.relay()`:** the table is read-only and is added only for API 56 and newer. It returns `Display`, which is host
  and port alone. User names, queries and fragments are refused by the parser, a path is never shown, `[::1]` keeps its
  brackets, and an empty setting is the public relay.
- **Fields:** in the pictures the typed relay address, its refusal and the slider's value are all easy to read. Text on the
  box is 10.2:1 by my calculation, and 4.9:1 on selected text. `pc-menu.uss` has no rules that depend on the look, so
  Classic should be the same, but there is no Classic picture of the open field.

**4. `leader.speed`: good.** It is set to 0 each frame while `Paused`, before mods run, and on a read while held. It is one
field write and allocates nothing. The `room.id` text agrees with the code; its "about 12 updates" was not measured.

**5. B602 follow-ups: good.**
- (a) Labels are scaled by the same cover rule as the name tags, at order 165, after what it reads. The last cover is kept
  until the new one is known, so there is no flash.
- (b) See finding 2.
- (c) The limit of 24 names and their order match `MapView`: exits first, then mod markers in the order added.
- (d) `DynamicTransform` is on each label's root.
- (e) The ping ring is the minimap's size on both maps. Ping and Creatures are told apart in both legend pictures.

**Scope: clean.** No change under `Settings/`, `ProjectSettings/`, `Packages/` or `upstream/`. No machine path was added,
and `git diff --check` is clean.

## Checks run

| Check | Result |
|---|---|
| `git status --short` | clean, before and after |
| `python3 -I tools/check-privacy.py` | clean, exit 0 |
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux --lib -- c_header_calls_the_library classic save_borrow` | 48 passed, 0 failed, 0 ignored |
| Smoke test beside the archive tests, 8 threads, 25 runs | 25 of 25 passed |
| `check-test-filter.py` with the brief's filter | ok, selects all 11 |
| EditMode, the brief's filter | 646 run: 634 passed, 0 failed, 12 skipped (all need the test relay) |
| `tools/tests/net_relay_tests.sh "ModNet"`, relay on loopback | 193 run: 193 passed, 0 failed, 0 skipped (covers those 12) |
| EditMode, wider filter (menus, keys, figures, `ModdingTests`, fog, settings) | 1,076 run: 1,074 passed, 0 failed, 2 skipped |
| `git merge-tree --write-tree ffxu-dev HEAD`, `ffxu-dev` at `0ac05e973` | exit 0, no conflicts, tree `94543b0c3` |

- **Overlap with `ffxu-dev`:** two files, `docs/modding.md` and `ModRuntime.cs`. Both merge by themselves.
- **One editor crash, not counted above:** my first try at the wider filter ended in a SIGSEGV in
  `DisplayServerTests.WithADisplayTheGuardAsksUnity`, inside Unity's `GetDisplayLayout`. My shell had no `DISPLAY` but had
  `WAYLAND_DISPLAY`. The lane changes no display file, and the rerun without that class passed. I did not run that test at
  the base commit.

## Not verified

- The merged tree was not compiled or tested; only the text merge was checked.
- No player was run. The live evidence is the lane's own pictures and logs.
- Findings 1 and 4 come from reading the code, and finding 2 from a simulation.
- A pad or a real keyboard on the relay row, and the label fade after a real load.

My logs are `.scratch/mp-stage1-polish/r1-*`.
