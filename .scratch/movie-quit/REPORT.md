ready f63851962

# B229 movie-quit

Final player: C# c43c076e4, native 017441a2a (later: comments, docs, and the ffxu-dev merge, hair code only). x-boss
hidden runs, developer save 22; evidence in `runs/`.

**(g) window close.** The first quit over a movie is refused and the pause menu's quit runs; a second ask is left to
it, after two the next goes through (bound 3.35 s); with no movie, at once (5 of 5). Live, all exit 0, gone in about a
second:
- window manager's close: 10 of 10 (h1-close); with a real seek in flight 3 of 3 (h6-seek-close);
- plain runs without a self-test: close 3 of 3, SIGTERM 2 of 2, SIGINT 2 of 2 (n-close, n-term, n-int).
A direct `WM_DELETE_WINDOW` message went unseen.

**(g) signals.** SIGTERM and SIGINT raise the same hook as a script's `Application.Quit` (hook off: it hung over a
seek 2 of 2, e1b-raw-nothing). Both now end the player: 5 of 5 each (h2-term, h3-int).

**(g) self-test exits.** `SelfTestExit.Quit(code)` (new) in 32 files, 38 sites. A raw `Application.Quit(1)` over a movie
loses its code, so a hook-begun quit ends with 1 when the run logged `ffx selftest: FAIL` (h7-raw-fail: 1, h7-raw-0: 0).
The other 107 files (110 sites): appendix.

**(h) slow seeks.** Longest real seek 0.07–0.19 s; 0.97 s under 16 spinning threads on x-left. The quit now waits up
to 3 s for the seek (bound 3.35 s); one that never lands is given up at 3.00 s, the player ends 0.25 s later
(h8-unlanded: exit 0). Tests: :877, :896.

**(k) one read per file.** Every stock movie read is registered by its file: a watched ask for a busy file is refused,
an unwatched one waits. 4 native tests, led by `two_reads_of_one_file_never_run_together`.

**Checks.** Native clippy/build/install-unity/test: 4 STEP OK, 541 passed, 0 failed, 4 ignored. `unity.sh check` ok;
EditMode Movie|CutsceneSkip|SkipFmv|Focus|NoPicture|Quit 253/253; build 0 errors; sweep 7 15 27 3/3 exact; pause-menu
quit 8 of 8 (h4-menu, g4-menu). Merged tree: check ok, same filter 253/253 (`unity6`).

**Changes.** `MovieView.cs` :384, :502, :1930-2115, :2168; `SelfTestExit.cs` (new); `MovieCloseTest.cs` :219-220, :564,
:654, :1073; `MovieNoPictureWatchTests.cs` :877-1039 (6 tests); `classic.rs` :233-336, :689 and its header, ABI, C#
docs; `dev-tools.md` :167-190.

**Owner check.** B229: close the window (and `kill -TERM` the player) while a movie plays: it ends within about a second
and logs `quit asked from outside ... refused`, then `quitting over NAME`. Outside a movie, quitting is as before.

## Appendix: the 107 files (110 sites) that keep a raw `Application.Quit`

MovieView's and MovieCloseTest's are the real quit itself and the check's deliberate raw one.

Boot, ClassicFrameTimes, AllocCounterSelfTest, AtelBreaksSelfTest, AtelViewSelfTest, KernelTextEditorSelfTest,
EnemyEditorSelfTest, ModelCloseupSelfTest, LauncherSelfTest, RoomGraphSelfTest, RoomWarpSelfTest, GameFramesTest,
FxSandbox, FxSelfTest, ClickPropsSelfTest, ClickToMoveSelfTest, GameHost, SsaoSelfTest, AntiAliasingSelfTest,
FallingWaterProbe, FallingWaterSelfTest, FieldPyreflySelfTest, FireCensusSelfTest, IntroFireSelfTest, TorchBobSelfTest,
FoliageSelfTest, GroundShadowSelfTest, PartyHairSelfTest, DreamSelfTest, ScreenBench, ShatterSelfTest,
CharShadowCensusTest, ShadowSelfTest, UnderwaterSelfTest, WaterSelfTest, MapSelfTest, MovieView, ModsSelfTest,
Rooms3DSelfTest, RoomShadowSelfTest, AbilitiesPageSelfTest, AeonKoSelfTest, AeonPagesSelfTest, AlBhedTest,
AnimReadersSelfTest, AutosaveChocoboSelfTest, BesaidTest, BlitzSelfTest, BootSelfTest, BugReportOverlaysTest,
CameraCullTest, ControlsTest, DevSavesTest, DisplaySelfTest, EffectsTest, EquipmentPageSelfTest, FormationSelfTest,
FxReflectionsSelfTest, HdFacesSelfTest, HdSleevesSelfTest, HostCostTest, HotkeyCaptureTest, ItemsPageSelfTest,
LoadHoldTest, LookSwitchMeshSelfTest, MenuOverTest, MessageFadeTest, MinigameSelfTest, MissingGeometrySelfTest,
ModelDetailSelfTest, MotionBlendSelfTest, MovieCloseTest, MsgSkipTest, OpsCamerasQuickTest, OpsLayoutTest,
PartyPickerSelfTest, PcMenuBench, PetrifySelfTest, PickupSelfTest, PopInTest, RagdollSelfTest, ResizeSelfTest,
ResultsLoadFlashTest, RoomAnimTest, SaveBooksTest, SaveGuardTest, SavesMenuTest, SaveTest, ShopSelfTest,
SkyToggleSelfTest, StatusPageSelfTest, TutorialTextTest, UiSelfTest, SetupFlow, SetupSea, ShadowHarness,
AeonPreviewSelfTest, BattleCameraSelfTest, BattleUiSelfTest, OverdriveSelfTest, PortraitSelfTest, ResultsGlassSelfTest,
ReviveTargetSelfTest, SensorSelfTest, Spoils3DSelfTest, WeaponGroupSelfTest, CloisterManualSelfTest
