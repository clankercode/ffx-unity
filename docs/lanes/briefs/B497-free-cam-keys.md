# B497 free-cam-keys: F toggles the free camera (field and battle), P pauses the game in Free

Owner requests (2026-12-17, in chat), two parts. Land them as two slices if that is easier (A first).

A. "when out and about in the world, 'F' should toggle the free camera (as though the user went into Operations menu
   and changed it). When in this freecam mode (either via [F] or operations menu), [P] should pause/unpause the game.
   While paused, a persistent warning toast should say like '[P] game backend paused' type of thing (where [P] is ofc
   a nicely rendered button)."
B. "for battle camera controls, we should add a freecam option that includes an easy to access toggle for camera
   control. when on, mouse and wasdqe move the camera and a persistent warning toast should show indicating battle
   free cam controls are on (visible only while free cam control on); the warning should include the key binding so
   the user knows how to toggle if they accidentally pressed F or something to activate it. when off, it just keeps
   the camera in place and the UI/controls work like normal. 'F' to toggle."

## What is known

- Runtime/Cameras/CameraModes.cs (lanes B26/B41/B110/B458): modes Game, Free, Third, First; `Asked` vs `Drawn`;
  Operations › Cameras rows (Runtime/Operations/BuiltInRows.cs) set the mode. Free today ALWAYS holds the game at its
  frame boundary (`host.HoldPause(_pauseOwner, true)`, ~543) and `GameInput.HoldAll`; leaving Free releases both.
  `CameraMath.Effective` (Runtime/Cameras/CameraMath.cs ~74) makes every own mode give way to the game's camera in a
  battle, menu, movie, 2D room or loading.
- Keys: Runtime/FfxuKeys.cs (`FfxuAction`, `FfxuScope` Always/OwnModes/Free/Cameras, rebindable on Settings ›
  Controls; `PressedFree`/`HeldFree` respect `HotkeysFree`). No FFXU action uses F or P today; check the game's own
  keyboard map (Runtime/ScanCode.cs, the game's key config) so F/P don't also reach the game, and that F is not a
  battle key.
- Battle cameras: Runtime/UI/Battle/BattleCameras.cs + BattleCameraBar.cs + BattleCameras.md (lane B52): setting
  "Battle camera controls" (`UserSettings.BattleCameras`), the top-middle indicator/bar, picks a game camera through
  native (pick -1 = auto). KoFraming.cs adjusts the drawn camera in battle. The bar's `Cap` draws key caps
  (`cam-cap`).
- Toasts: Runtime/UI/LookToast.cs is the allocation-free top-centre toast pattern (pre-built strings, translate
  off-screen). Key caps with nicely rendered keys: B403/B465 key icons (game-text and plain-label key icons) and the
  `cam-cap` style; use the shared key-icon rendering, showing the CURRENT binding (rebinding updates the toast).

## Do

A (field):
1. New rebindable action "Free camera" (default F), scope Always outside battle: toggles `Asked` between Free and the
   mode it came from (Game, or Third/First if that was asked), exactly as the Operations row does (one code path).
   Not while another screen holds the keys (`HasInput`), and not in text fields.
2. New rebindable action "Pause game" (default P), active only while Free is drawn (field). Free no longer always
   holds the game: entering Free keeps today's behaviour (held), P releases the hold so the game runs on (input still
   held from the game: `GameInput.HoldAll` stays), P again holds it. Leaving Free always releases.
3. While Free holds the game, a persistent toast: "[P] Game paused" style with the bound key as a key cap (e.g.
   `[P] game backend paused: press P to resume`; keep it short). Shown only while held, gone the frame it is released
   or Free is left. Top-centre, out of the way of the existing Free help line (CameraModes ~231: update that line to
   mention F and P).
B (battle):
4. A "Battle free camera" option under the battle camera controls (setting row next to "Battle camera controls"; on
   needs the battle camera controls on, or make it independent: your call, say which). When the option is on, F in a
   battle toggles "free camera control":
   - control ON: the drawn battle camera becomes a free camera starting at the current battle camera's pose; mouse
     looks, WASD moves, Q/E down/up, Shift faster (same feel and code as field Free; share it). Those keys and the
     mouse do not reach the battle menu or the game while on. The battle is NOT held (it runs; menus wait for input
     as usual). A persistent warning toast: "Battle free camera controls on: [F] to turn off" with the bound key cap,
     visible only while control is on.
   - control OFF: the camera stays exactly where it was left (not snapped back), the battle UI and controls work as
     normal, no toast. The indicator/bar shows "free" as its pick; picking a camera or Auto in the bar (or the step
     key) returns to the game's cameras.
   - The battle's end, a game over, or leaving the battle drops the free camera (next battle starts on the game's).
   - Option off: F does nothing in battle; nothing of this runs (no per-frame cost).
5. Make sure the free camera in battle also does what Free does for drawing: cull bypass (CameraModes'
   `SyncVfxCullBypass`), KO framing not fighting it, effects/billboards following the drawn camera.
6. Tests that fail first (EditMode): F toggles Asked the same as the Operations row; P only in Free; hold/release
   state and the toast's visibility rule; battle: control on/off/battle-end transitions and that input is withheld
   only while control is on; F/P rebinding changes the toast text; no allocation per frame while a toast shows.
7. Docs: docs/dev-tools.md or the cameras doc, BattleCameras.md, Settings › Controls descriptions.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "OpsCameras|CameraModes|CameraMath|FreeCamera|BattleCamera|FfxuKeys|GameInput|LookToast|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you add or touch), and `python3 -I tools/check-test-filter.py` on that filter.
- Live, hidden on x-boss via tools/xleft.sh, developer saves only: extend the ops-cameras self-test (OpsCamerasTest /
  OpsCamerasQuickTest) or add one that presses F, moves, presses P twice (game update counter stops/advances), F
  again; and a battle one (`--devsave=7 --battle=...` as BattleCameraSelfTest does) that turns control on, moves,
  turns it off and opens the battle menu. Pictures of both toasts and of the battle free camera for the lead
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/free-cam-keys`). Cost: battle with the option on but control off ≈ 0.
