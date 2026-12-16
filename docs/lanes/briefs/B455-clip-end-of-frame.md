# B455 clip-end-of-frame: self-test clips record the drawn frame, never a half-drawn one

Found by the lead while landing B451 navmap-radar-smooth (2026-12-16): every `--airship-clip` frame is near black
(mean ~8/255, only the probe HUD drawn) for the fixed build and the baseline alike, so the clip evidence was useless
while the CSVs and full-screen stills were fine. Evidence: `.scratch/landed/navmap-radar-smooth/retake/` (fixed,
fixed2, baseline; `fixed2-pixels.txt`).

## What is known

- `Runtime/UI/Battle/Overdrive/FrameClip.cs` captures with `ScreenCapture.CaptureScreenshotIntoRenderTexture`; its
  summary says "Call Frame after the frame is drawn (at the end of the frame)".
- `AirshipLanguageSelfTest.cs` calls `_radarClip?.Frame(...)` from `LateUpdate` (l.485), before the frame is drawn.
  The clips that work (BenchTest `RecordClip`, HostCostTest, HoldRepeat, Cloister, DesertSand, ModelDetail,
  AutosaveChocobo, ResultsLoadFlash) call it after `yield return new WaitForEndOfFrame()`.
- 18 call sites use `FrameClip` (grep `new FrameClip`, `.Frame(`); `BossBarsSelfTest.cs` has its own nested
  `FrameClip` class.

## Do

1. Fix the class, not the airship instance: make a wrong-time call impossible or loud. E.g. `FrameClip` records
   only from its own end-of-frame hook (a coroutine or `RenderPipelineManager.endContextRendering`) and callers just
   start/stop it with the update number to log; or `Frame()` refuses (one warning, counted in the CSV) when called
   outside end of frame. Move every caller to the safe form, including the airship radar clip.
2. Fold BossBars' private copy into the shared class if it is the same thing.
3. Tests that fail first: an EditMode test that pins the rule (a source scan that every `FrameClip` use goes through
   the end-of-frame path, comments read as prose like `SafeScrollTests`), and a unit test for the refuse/count path.
4. Live: one airship radar clip on x-left (`--selftest-airship ... --airship-clip`, developer save the B451 lane
   used; see `.scratch/landed/navmap-radar-smooth/REPORT.md`) whose frames are not black (mean brightness in the
   report), and one other clip (e.g. hold-repeat) unchanged.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FrameClip|Airship|BossBars|HoldRepeat|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/clip-end-of-frame`, developer saves only; fetch every run into a
  fresh folder (`rsync -a` without `--delete` merged two runs in B451).

Runner: glm54 (test tooling).
