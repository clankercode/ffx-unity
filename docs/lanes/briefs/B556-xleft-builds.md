# B556 xleft-builds: Unity builds and EditMode runs on x-left

Owner, 2026-12-18: "make sure agents are using x-left too (for builds and runs)", then "set it up" for Unity on x-left.
x-boss (this machine) is overloaded (load ~58, lanes queue 15-20 min for the Unity lock); x-left has 16 cores, 30 GB,
227 GB free on `/data`, and runs most players already.

## State when this lane starts (lead set-up, 2026-12-18)

- x-left: Ubuntu 26.04, passwordless sudo, Unity Hub 4.0.3 + the `unity` CLI (`/usr/local/bin/unity`), editor
  **6000.3.29f1** in the same editor folder as here (see `unity editors --installed --long`) (modules `linux-il2cpp`, `windows-mono`), the same version
  and path as here. `~/.cargo` and `~/.dotnet` exist; check their versions against this machine's.
- Unity sign-in / licence on x-left is the **owner's** step (`unity auth login`, then
  `unity license activate --personal --accept-eula`); the lead tells you when it is done. Until then you can build
  everything except the editor run; never sign in or activate anything yourself, never read `~/.unity.txt`.
- Players already go to x-left through `tools/xleft.sh --host x-left` (`sync`, `run`, run folders under
  `/data/shared/ffxu-runs/<lane>`).

## Do

1. **A remote editor host for `tools/unity.sh`**: `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64` (and `check`,
   `test EditMode <filter>`) runs the editor on x-left instead of here:
   - send the sources the run needs (the same set the mirror sync copies: `Assets/`, `Packages/`, `ProjectSettings/`,
     the native plug-in under `Assets/FFXU/Plugins/`) with rsync to a per-checkout folder on x-left, keeping its
     `Library/` there warm between runs (one folder per lane/checkout, like the mirror);
   - one Unity job at a time on x-left (its own lock there; never more than one editor, and never touch other users'
     processes on x-left: Trackmania instances run there);
   - bring back what callers read: the player folder (`$FFXU_PLAYER_DIR/linux64`, or leave it on x-left and hand
     `tools/xleft.sh` its path so `sync` is a no-op), the Editor log, the test result XML, and the exit code;
   - keep every existing behaviour of `unity.sh` when the variable is unset (local builds stay the default until the
     owner says otherwise).
2. **Release builds**: `tools/release.sh` takes the same switch (`FFXU_UNITY_HOST=x-left`), so the hourly build's
   linux64 + EditMode can run on x-left; the checks already run there. Measure one release both ways.
3. **The native plug-in**: x-left builds use the `.so` built here (the remote run copies the installed plug-in); do
   not build Rust on x-left in this lane.
4. **Docs**: `docs/dev-tools.md` and RULES's build section: how a lane builds on x-left, when to fall back here.

## Checks

- Tests that fail first for the new paths (the rsync file list matches the mirror's; the remote lock; unset = local).
  Shell tests under `tools/tests/` like the existing ones.
- After the owner's sign-in: one `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64` from a clean worktree, the
  player run on x-left with `--fresh` (smoke: developer save 7), and one `test EditMode` with a small filter; timings
  next to the same steps here.
- `tools/unity.sh check` and the shell tests locally.

## Not this lane

- Rust/native builds on x-left; Windows builds; moving the Unity lock for local builds.
