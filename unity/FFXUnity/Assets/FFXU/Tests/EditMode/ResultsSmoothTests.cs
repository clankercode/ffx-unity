#nullable enable
using System;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B314: EditMode tests for <see cref="ResultsSizeAnimator"/> — single ease-in-out curve, mid-way retargeting
    /// without a jump or overshoot, exact settlement, frame-rate drop protection, and zero per-frame allocations.
    /// </summary>
    public sealed class ResultsSmoothTests
    {
        [Test]
        public void EasesSmoothlyToTargetAndSettlesExactly()
        {
            var anim = new ResultsSizeAnimator();
            anim.Snap(0f);
            anim.SetTarget(46f, 0.28f);
            Assert.That(anim.Active, Is.True);
            Assert.That(anim.Value, Is.EqualTo(0f));

            const float dt = 1f / 60f;
            float prev = anim.Value;
            float maxStep = 0f;
            int frames = 0;
            while (anim.Active && frames < 120)
            {
                bool changed = anim.Step(dt);
                Assert.That(changed, Is.True);
                Assert.That(anim.Value, Is.GreaterThanOrEqualTo(prev), "strictly monotonic rise");
                Assert.That(anim.Value, Is.LessThanOrEqualTo(46f), "no overshoot");
                float step = anim.Value - prev;
                if (step > maxStep) maxStep = step;
                prev = anim.Value;
                frames++;
            }

            Assert.That(anim.Active, Is.False, "settled within duration");
            Assert.That(anim.Value, Is.EqualTo(46f), "settled exactly on target");
            Assert.That(frames, Is.InRange(15, 20), "0.28s at 60 fps is ~17 frames");
            Assert.That(maxStep, Is.LessThan(ResultsSmoothSelfTest.BaseStepLimit),
                $"a 46 px row step ({maxStep:F2} px) stays under 1/8 of row height ({ResultsSmoothSelfTest.BaseStepLimit:F2} px)");
            Assert.That(anim.Step(dt), Is.False, "settled animator returns false (no layout rebuilds)");
            Assert.That(anim.Velocity, Is.EqualTo(0f));
        }

        [Test]
        public void RetargetingMidWaySameDirectionHasNoJumpOrOvershoot()
        {
            var anim = new ResultsSizeAnimator();
            anim.Snap(0f);
            anim.SetTarget(46f, 0.28f);

            const float dt = 1f / 60f;
            for (int i = 0; i < 8; i++) anim.Step(dt);
            float beforeRetarget = anim.Value;
            float velBefore = anim.Velocity;
            Assert.That(beforeRetarget, Is.GreaterThan(10f).And.LessThan(36f));
            Assert.That(velBefore, Is.GreaterThan(0f));

            // Retarget further upward mid-way (e.g. a second row joins while the first is still opening).
            anim.SetTarget(92f, 0.28f);
            Assert.That(anim.Value, Is.EqualTo(beforeRetarget), "retarget must never jump on the call itself");
            Assert.That(anim.Active, Is.True);

            float prev = anim.Value;
            for (int i = 0; i < 60 && anim.Active; i++)
            {
                float allowed = anim.MaxCurveStep(dt) + 0.01f;
                anim.Step(dt);
                float step = anim.Value - prev;
                Assert.That(step, Is.GreaterThanOrEqualTo(0f), "stays monotonic after same-direction retarget");
                Assert.That(step, Is.LessThanOrEqualTo(allowed), "never exceeds curve max step");
                Assert.That(anim.Value, Is.LessThanOrEqualTo(92f), "never overshoots new target");
                prev = anim.Value;
            }
            Assert.That(anim.Active, Is.False);
            Assert.That(anim.Value, Is.EqualTo(92f));
        }

        [Test]
        public void RetargetingMidWayOppositeDirectionReversesSmoothlyWithoutJump()
        {
            var anim = new ResultsSizeAnimator();
            anim.Snap(0f);
            anim.SetTarget(46f, 0.28f);

            const float dt = 1f / 60f;
            for (int i = 0; i < 8; i++) anim.Step(dt);
            float peak = anim.Value;

            // Member leaves while still animating in: smoothly reverses back to 0 without jumping or going negative.
            anim.SetTarget(0f, 0.28f);
            Assert.That(anim.Value, Is.EqualTo(peak), "no jump on reverse retarget");
            float prev = anim.Value;
            for (int i = 0; i < 60 && anim.Active; i++)
            {
                anim.Step(dt);
                Assert.That(anim.Value, Is.LessThanOrEqualTo(prev), "monotonic decrease toward 0");
                Assert.That(anim.Value, Is.GreaterThanOrEqualTo(0f), "never undershoots 0");
                Assert.That(prev - anim.Value, Is.LessThanOrEqualTo(ResultsSmoothSelfTest.BaseStepLimit));
                prev = anim.Value;
            }
            Assert.That(anim.Active, Is.False);
            Assert.That(anim.Value, Is.EqualTo(0f));
        }

        [Test]
        public void FrameRateDropClampsStepSoItNeverJumpsInOneFrame()
        {
            var anim = new ResultsSizeAnimator();
            anim.Snap(0f);
            anim.SetTarget(46f, 0.28f);

            // Simulate a 250 ms hitch (4 fps spike): must advance by at most MaxStepDt (1/30 s), not snap to 46.
            anim.Step(0.25f);
            Assert.That(anim.Active, Is.True, "hitch must not snap animation to completion in 1 frame");
            Assert.That(anim.Value, Is.LessThan(10f), "bounded advance during a 250 ms stall");

            // Invalid/negative dt is ignored safely.
            float held = anim.Value;
            Assert.That(anim.Step(0f), Is.False);
            Assert.That(anim.Step(-0.1f), Is.False);
            Assert.That(anim.Step(float.NaN), Is.False);
            Assert.That(anim.Step(float.PositiveInfinity), Is.False);
            Assert.That(anim.Value, Is.EqualTo(held));
        }

        [Test]
        public void CurveDerivativeStaysBoundedAcrossAllValidSlopes()
        {
            for (int ki = 0; ki <= 15; ki++)
            {
                float k = ki * 0.1f;
                float prev = ResultsSizeAnimator.EvalCurve(0f, k);
                Assert.That(prev, Is.EqualTo(0f));
                const int n = 200;
                for (int i = 1; i <= n; i++)
                {
                    float t = i / (float)n;
                    float cur = ResultsSizeAnimator.EvalCurve(t, k);
                    Assert.That(cur, Is.GreaterThanOrEqualTo(prev - 1e-6f), $"monotonic for k={k:F1} at t={t:F3}");
                    Assert.That(cur, Is.LessThanOrEqualTo(1f + 1e-6f), $"no overshoot for k={k:F1}");
                    float slope = (cur - prev) * n;
                    Assert.That(slope, Is.LessThanOrEqualTo(ResultsSizeAnimator.MaxNormSlope + 0.02f),
                        $"bounded slope for k={k:F1} at t={t:F3}");
                    prev = cur;
                }
                Assert.That(prev, Is.EqualTo(1f));
            }
        }

        [Test]
        public void SameTargetDoesNotRestartRunningAnimationAndAllocatesNothing()
        {
            var anim = new ResultsSizeAnimator();
            anim.Snap(0f);
            anim.SetTarget(46f, 0.28f);
            anim.Step(0.05f);
            float mid = anim.Value;

            // Calling SetTarget every frame with the same target must not reset progress.
            anim.SetTarget(46f, 0.28f);
            anim.Step(0.05f);
            Assert.That(anim.Value, Is.GreaterThan(mid));

            // Zero heap allocations while stepping and retargeting.
            Assert.That(Allocations.Least(() =>
            {
                anim.SetTarget(92f, 0.28f);
                anim.Step(1f / 60f);
                anim.SetTarget(92f, 0.28f);
                anim.Step(1f / 60f);
            }), Is.EqualTo(0), "ResultsSizeAnimator allocates 0 bytes");
        }

        [Test]
        public void StylesheetUsesFixedNumericWidthsAndNoHardExchangeDisplaySnap()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-battle-results.uss");
            Assert.That(uss, Does.Contain(".br-level { width: 78px;"), "sphere level keeps a fixed width");
            Assert.That(uss, Does.Contain(".br-next { width: 138px;"), "to-next count keeps a fixed width");
            Assert.That(uss, Does.Contain(".br-ap-cell { min-width: 152px;"), "AP cell keeps a stable min width without clipping 7-digit AP");
            Assert.That(uss, Does.Contain(".br-full {\n    position: absolute; left: 0; right: 0; top: 0;"),
                "gear-full label sits absolute inside its clip box so Yoga measures its full wrapped height");
            Assert.That(uss, Does.Contain(".br-party-value { min-width: 112px;"), "party gil keeps a right-aligned min width");
            Assert.That(uss, Does.Contain(".br-col-gear > * { flex-shrink: 0; }"), "gear column keeps its rows above the tray");
            Assert.That(uss, Does.Not.Contain(".br-exchange .br-col-gil, .br-exchange .br-col-items { display: none; }"),
                "exchange column swap is animated smoothly in BattleEndView, never snapped by display:none");
            Assert.That(uss, Does.Contain("min-height: 44px;"), "hint bar keeps a steady height when Done/Back appear");
            Assert.That(uss, Does.Contain(".br-member-body"), "member rows keep an unclipped absolute body");
            Assert.That(uss, Does.Contain(".br-spoils-left"), "exchange swaps inside a left pane without crushing columns");
        }

        [Test]
        public void RowContentOpacityStaysHiddenUntilSlotFitsAndFullAcrossDenseSwitch()
        {
            Assert.That(ResultsSizeAnimator.RowContentOpacity(0f, 22f, 32f), Is.EqualTo(0f));
            Assert.That(ResultsSizeAnimator.RowContentOpacity(22f, 22f, 32f), Is.EqualTo(0f));
            float prev = 0f;
            for (int h = 23; h <= 32; h++)
            {
                float o = ResultsSizeAnimator.RowContentOpacity(h, 22f, 32f);
                Assert.That(o, Is.GreaterThanOrEqualTo(prev), $"monotonic at h={h}");
                prev = o;
            }
            Assert.That(prev, Is.EqualTo(1f));
            Assert.That(ResultsSizeAnimator.RowContentOpacity(46f, 22f, 32f), Is.EqualTo(1f),
                "normal <-> dense height transition stays fully opaque");
            Assert.That(Allocations.Least(() => ResultsSizeAnimator.RowContentOpacity(27f, 22f, 32f)), Is.EqualTo(0));
        }

        [Test]
        public void CloseFadeStartMatchesAppearOpacityWithoutUpwardFlash()
        {
            foreach (float appear in new[] { 0f, 0.15f, 0.4f, 0.72f, 1f })
            {
                float start = BattleEndView.CloseFadeStart(appear, 1f);
                Assert.That(PcMenuBackdrop.Ease(start), Is.EqualTo(appear).Within(0.005f),
                    $"closing at appear={appear:F2} must start from exact current opacity");
            }
            Assert.That(BattleEndView.CloseFadeStart(0.9f, 0.2f), Is.EqualTo(0.2f),
                "already-lower fadeOut must never jump upward");
            // Lane B504's review: while the opening runs the root is drawn at 1 (only the content fades in), so a
            // close that starts inside the fade-in keeps the whole fade (starts from Ease(1) = 1, no downward jump)
            Assert.That(BattleEndView.CloseFadeStart(1f, 1f), Is.EqualTo(1f),
                "a close over a whole root starts the fade from whole, never from the content's appear value");
        }

        [Test]
        public void ComputeInsertIndexHandlesForwardAndBackwardReorderWithoutOffByOne()
        {
            // Moving child 0 to right after child 2 (target=3) in a 4-child list lands at index 2 after removal.
            Assert.That(BattleEndView.ComputeInsertIndex(0, 3, 4), Is.EqualTo(2));
            // Moving child 3 to right after child 1 (target=2) lands at index 2.
            Assert.That(BattleEndView.ComputeInsertIndex(3, 2, 4), Is.EqualTo(2));
            // Already at target or immediately before target (no-op after removal).
            Assert.That(BattleEndView.ComputeInsertIndex(2, 2, 4), Is.EqualTo(-1));
            Assert.That(BattleEndView.ComputeInsertIndex(1, 2, 4), Is.EqualTo(-1));
            Assert.That(BattleEndView.ComputeInsertIndex(0, 0, 4), Is.EqualTo(-1));
        }

        [Test]
        public void ApCrossFadeReversalPreservesExactOpacityContinuity()
        {
            foreach (float t in new[] { 0.05f, 0.2f, 0.35f })
            {
                float before = BattleEndView.ComputeApFadeOpacity(t);
                float reversed = BattleEndView.ReverseApFadePhase(t, alreadySwapped: false);
                float after = BattleEndView.ComputeApFadeOpacity(reversed);
                Assert.That(after, Is.EqualTo(before).Within(0.001f), $"pre-swap reversal at t={t:F2}");
            }
            foreach (float t in new[] { 0.45f, 0.7f, 0.92f })
            {
                float before = BattleEndView.ComputeApFadeOpacity(t);
                float reversed = BattleEndView.ReverseApFadePhase(t, alreadySwapped: true);
                float after = BattleEndView.ComputeApFadeOpacity(reversed);
                Assert.That(after, Is.EqualTo(before).Within(0.001f), $"post-swap reversal at t={t:F2}");
            }
        }
    }
}
