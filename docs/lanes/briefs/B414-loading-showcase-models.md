# B414 loading-showcase-models: aeons and party members on the loading screen, in random poses

Owner request 2026-12-15: "the loading screens should include stuff we always have loaded, like the aeons and
character models (use different poses at random)."

## What is known

- The loading screen's turning model is picked in `Runtime/Setup/LoadingView.cs`: `Choose` and `WantSpare` take
  `ShowcaseMemory.PickHeld(library)` (`Runtime/Setup/LoadingModel.cs`, about line 280). `ShowcaseMemory.Note` keeps
  only weapons and objects (model names starting `w` / `f`) seen in shown rooms, 16 at most. So today the screen
  only ever turns a weapon or an object.
- The rule that must stay: **the showcase never adds load during a wait.** It only uses what is already held
  (`library.Held("chr", model)`), and a spare is instantiated ahead of time (`MaintainSpare`, never while a screen is
  up or in the second after). `--no-showcase` and `--no-showcase-spare` keep working; `--loading-check` is the
  self-test.
- **Aeons are always resident:** `Runtime/Debug/EnemyEditor/AeonModelCache.cs` stages all ten aeons (s001-s011) in the
  background, each a `StagedEntry` with its own pivot, bone driver and battle idle `ReserveIdle.Clip`. Use it by
  `HasReady(model)`, `TryBorrow(model, borrower, out entry)` and `Return(entry, borrower)`; never call `Prioritize`
  or start a load from the loading screen. Read how `EnemyModelPreview` borrows and draws an entry and follow it
  (the borrower type may need a small interface so the loading view can borrow too).
- **Party members:** `c001`-`c007` (Tidus, Yuna, Auron, Kimahri, Wakka, Lulu, Rikku) are usually held by the
  library while in play. `ReserveIdle` (`Runtime/ReserveIdle.cs`) knows each one's battle idle (`BattleIdle`,
  `IdleOf`) and plays a `Clip` read with `ffxu_classic_motion_clip`; `PartyPickerStage` and `RagdollModels` also pose
  party models. Find which clips are already read and kept for the session; only those count as "always loaded".

## Do

1. Let `ShowcaseMemory` / `LoadingView` choose among three pools: held weapons/objects (as now), ready aeons
   (`AeonModelCache.HasReady`) and held party models. Pick at random between pools and within a pool, never the
   same model twice in a row.
2. Pose: a random clip from what is already resident for that model (battle idle, other kept motions), started at
   a random frame, blended between frames by real time (no 30 Hz steps). If only one clip is resident, a random
   start frame is the "different pose". If none is resident, the bind pose is allowed but prefer a clip.
3. Frame each model so it fits (aeons are big: Bahamut, Anima); reuse `EnemyModelPreview.CameraFrame` or the
   showcase's own fit.
4. An aeon borrowed by the loading screen goes back (`Return`) when the screen hides; the Aeons page or enemy
   editor borrowing the same aeon must still work (a busy aeon is skipped, not stolen).
5. Nothing allocates per frame; spare logic and the 30 fps showcase draw stay as they are.
6. Tests first where they can fail: pool choice (no repeat, skips unready aeons and busy borrows, `--no-showcase`
   empty), clip/frame choice from a seeded random, borrow/return pairing.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "LoadingScreen|LoadingView|Showcase|AeonModelCache|ReserveIdle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live: `--loading-check` on a developer save that has aeons (post-Valefor), with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/loading-showcase-models`; at least 6 loading screens; log which model, pool,
  clip and frame each showed, and the screen's main-thread and GPU cost against `ffxu-dev`. Save stills of an aeon,
  a party member and a weapon showcase and list their paths (the lead looks at the pictures).

## Not this lane

- Loading models that are not resident, or warming new ones for the screen.
- New loading-screen layout or text.
