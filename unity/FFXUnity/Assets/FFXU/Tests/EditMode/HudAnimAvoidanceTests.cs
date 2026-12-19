// FFXU (lane B349, hud-overlaps): EditMode tests for smooth HUD keep-out avoidance (zero far, monotone, continuous,
// zero frame-to-frame oscillation), no overlap across aspect ratios (16:9, 21:9, 4:3, 16:10), and non-overlapping
// left-side placement of the bundled encounters and capture-helper mods.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public class HudAnimAvoidanceTests
    {
        private sealed class FakeServices : IModServices
        {
            public void Log(string modId, string message, bool error) { }
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string ReadKernelJson(string table, int id, out string error) { error = "n/a"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "n/a"; return null; }
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "n/a"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "n/a"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "n/a"; return false; }
        }

        private string _tempDir;
        private FakeServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-hud-avoid-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _services = new FakeServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        // Report 2147: "when in this position, the 'Exoray A' fiend health bar jitters because it is conflicting with
        // the command menu." A stationary fiend near the command menu boundary must settle smoothly with zero oscillation.
        [Test]
        public void FiendBarNearCommandMenuDoesNotOscillateOverFrames()
        {
            var hud = new[] { new Rect(24f, 520f, 320f, 380f) }; // command menu + help box
            var inputs = new HudFollowLayout.Input[1];
            var outputs = new HudFollowLayout.Output[1];
            float motion = HudFollowLayout.EaseAlpha(1.0 / 60.0);

            // Head positioned so un-pushed plate bottom (HeadY - 8 = 522) barely enters command menu top (520)
            float prevOffset = 0f;
            bool wasPlaced = false;
            float prevY = 0f;
            int reversals = 0;
            float prevDy = 0f;
            float maxLateDelta = 0f;

            for (int f = 0; f < 90; f++)
            {
                inputs[0] = new HudFollowLayout.Input
                {
                    Slot = 0, HeadX = 320f, HeadY = 530f, Width = 200f, Height = 26f, Depth = 10f,
                    PrevOffset = prevOffset, WasPlaced = wasPlaced,
                };
                int n = HudFollowLayout.Place(inputs, 1, hud, 1, false, default, 1920f, 1080f, 8f, 8f,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, motion, outputs);
                Assert.That(n, Is.EqualTo(1));
                float y = outputs[0].Rect.y;
                Assert.That(outputs[0].Rect.Overlaps(hud[0]), Is.False, $"frame {f}: must not overlap command menu");

                if (f > 0)
                {
                    float dy = y - prevY;
                    if (Mathf.Abs(dy) > 0.05f && Mathf.Abs(prevDy) > 0.05f && Mathf.Sign(dy) != Mathf.Sign(prevDy))
                        reversals++;
                    if (Mathf.Abs(dy) > 0.05f) prevDy = dy;
                    if (f >= 30) maxLateDelta = Mathf.Max(maxLateDelta, Mathf.Abs(dy));
                }
                prevY = y;
                prevOffset = outputs[0].Offset;
                wasPlaced = true;
            }

            Assert.That(reversals, Is.EqualTo(0), "stationary fiend bar near command menu must never reverse direction / oscillate");
            Assert.That(maxLateDelta, Is.LessThan(0.05f), $"stationary fiend bar must be settled after 30 frames (max delta {maxLateDelta:F3} px)");
        }

        // Report 2147: "perhaps a smooth adjustment that is 0 far away and ramps up as you get closer would prevent this."
        [Test]
        public void FiendBarPushIsZeroFarMonotoneAndContinuousOnVerticalAndHorizontalApproach()
        {
            var hud = new[] { new Rect(24f, 520f, 320f, 380f) }; // command menu + help box
            var inputs = new HudFollowLayout.Input[1];
            var outputs = new HudFollowLayout.Output[1];

            // 1. Vertical approach from far above (HeadY = 420 -> 580 in 0.5 px steps)
            float prevPush = -1f;
            float maxStepJump = 0f;
            for (float headY = 420f; headY <= 580f; headY += 0.5f)
            {
                inputs[0] = new HudFollowLayout.Input
                {
                    Slot = 0, HeadX = 200f, HeadY = headY, Width = 200f, Height = 26f, Depth = 10f,
                };
                int n = HudFollowLayout.Place(inputs, 1, hud, 1, false, default, 1920f, 1080f, 8f, 8f,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);
                Assert.That(n, Is.EqualTo(1));
                float push = -outputs[0].Offset; // upward push is positive
                if (headY <= 480f)
                    Assert.That(push, Is.EqualTo(0f).Within(1e-4f), $"far above menu (headY={headY}): push must be 0");
                if (prevPush >= 0f)
                {
                    Assert.That(push, Is.GreaterThanOrEqualTo(prevPush - 1e-4f), $"vertical push must be monotone at headY={headY}");
                    maxStepJump = Mathf.Max(maxStepJump, Mathf.Abs(push - prevPush));
                }
                Assert.That(outputs[0].Rect.Overlaps(hud[0]), Is.False, $"no overlap at headY={headY}");
                prevPush = push;
            }
            Assert.That(maxStepJump, Is.LessThan(1.5f), $"vertical approach must be continuous with no snap (max jump {maxStepJump:F2} px per 0.5 px step)");

            // 2. Horizontal approach from the right (HeadX = 520 -> 300 in 0.5 px steps) at menu top edge
            prevPush = -1f;
            maxStepJump = 0f;
            for (float headX = 520f; headX >= 300f; headX -= 0.5f)
            {
                inputs[0] = new HudFollowLayout.Input
                {
                    Slot = 0, HeadX = headX, HeadY = 540f, Width = 200f, Height = 26f, Depth = 10f,
                };
                int n = HudFollowLayout.Place(inputs, 1, hud, 1, false, default, 1920f, 1080f, 8f, 8f,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);
                Assert.That(n, Is.EqualTo(1));
                float push = -outputs[0].Offset;
                if (headX >= 500f)
                    Assert.That(push, Is.EqualTo(0f).Within(1e-4f), $"far right of menu (headX={headX}): push must be 0");
                if (prevPush >= 0f)
                {
                    Assert.That(push, Is.GreaterThanOrEqualTo(prevPush - 1e-4f), $"horizontal push must be monotone at headX={headX}");
                    maxStepJump = Mathf.Max(maxStepJump, Mathf.Abs(push - prevPush));
                }
                Assert.That(outputs[0].Rect.Overlaps(hud[0]), Is.False, $"no overlap at headX={headX}");
                prevPush = push;
            }
            Assert.That(maxStepJump, Is.LessThan(2.5f), $"horizontal approach must be continuous with no snap (max jump {maxStepJump:F2} px per 0.5 px step)");
        }

        [Test]
        public void TwoFiendBarsApproachingOverFramesDoNotOscillateOrSnap()
        {
            var inputs = new HudFollowLayout.Input[2];
            var outputs = new HudFollowLayout.Output[2];
            float motion = HudFollowLayout.EaseAlpha(1.0 / 60.0);
            float[] prevOff = new float[2];
            bool[] placed = new bool[2];
            float prevY1 = 0f;
            float maxFrameJump = 0f;
            int settleReversals = 0;
            float prevDy = 0f;

            // Fiend 0 stands still at (600, 400). Fiend 1 glides down from y=320 to y=396 over 60 frames,
            // then holds steady for 60 frames.
            for (int f = 0; f < 120; f++)
            {
                float headY1 = f < 60 ? Mathf.Lerp(320f, 396f, f / 59f) : 396f;
                inputs[0] = new HudFollowLayout.Input
                {
                    Slot = 0, HeadX = 600f, HeadY = 400f, Width = 200f, Height = 26f, Depth = 10f,
                    PrevOffset = prevOff[0], WasPlaced = placed[0],
                };
                inputs[1] = new HudFollowLayout.Input
                {
                    Slot = 1, HeadX = 610f, HeadY = headY1, Width = 200f, Height = 26f, Depth = 20f,
                    PrevOffset = prevOff[1], WasPlaced = placed[1],
                };
                int n = HudFollowLayout.Place(inputs, 2, Array.Empty<Rect>(), 0, false, default, 1920f, 1080f, 8f, 8f,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, motion, outputs);
                Assert.That(n, Is.EqualTo(2));

                Rect r0 = default, r1 = default;
                for (int i = 0; i < n; i++)
                {
                    prevOff[outputs[i].Slot] = outputs[i].Offset;
                    placed[outputs[i].Slot] = true;
                    if (outputs[i].Slot == 0) r0 = outputs[i].Rect;
                    else r1 = outputs[i].Rect;
                }
                Assert.That(r0.Overlaps(r1), Is.False, $"frame {f}: fiend plates must not overlap");

                if (f > 0)
                {
                    float dy = r1.y - prevY1;
                    maxFrameJump = Mathf.Max(maxFrameJump, Mathf.Abs(dy));
                    if (f >= 65)
                    {
                        if (Mathf.Abs(dy) > 0.05f && Mathf.Abs(prevDy) > 0.05f && Mathf.Sign(dy) != Mathf.Sign(prevDy))
                            settleReversals++;
                        if (Mathf.Abs(dy) > 0.05f) prevDy = dy;
                    }
                }
                prevY1 = r1.y;
            }

            Assert.That(maxFrameJump, Is.LessThan(4f), $"approaching fiend plates must glide without snapping (max jump {maxFrameJump:F2} px/frame)");
            Assert.That(settleReversals, Is.EqualTo(0), "two adjacent fiend plates must not oscillate");
        }

        [Test]
        public void BundledEncountersCounterUsesLeftSideClearOfMinimap()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "encounters"))) Assert.Ignore("encounters mod missing");
            var host = new ModHost(_services, _state, id => id == "encounters" ? true : (bool?)false, () => 0);
            host.LoadAll(_tempDir, bundledRoot);
            var mod = host.Find("encounters");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            ModWindow counter = null;
            foreach (var w in mod.OpenWindows) if (w.Id == "counter") counter = w;
            Assert.That(counter, Is.Not.Null, "counter window must open on field");
            Assert.That(counter.Anchor, Is.EqualTo(ModAnchor.TopLeft).Or.EqualTo(ModAnchor.Left),
                $"encounter counter must sit on the left side away from the top-right minimap (got {counter.Anchor})");
        }

        [Test]
        public void BundledCaptureHelperUsesSharedOverheadBadgeRegistryInsteadOfSeparateWindows()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))) Assert.Ignore("capture-helper mod missing");
            var host = new ModHost(_services, _state, id => id == "capture-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_tempDir, bundledRoot);
            var mod = host.Find("capture-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Adamantoise", Enemy = true, ArenaId = 10, Captures = 0 });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "Exoray A", Letter = "A", Enemy = true, ArenaId = 11, Captures = 3 });
            _state.Battlers.Add(new ModBattler { Index = 22, Name = "Exoray B", Letter = "B", Enemy = true, ArenaId = 11, Captures = 3 });
            _state.Update = 1;
            host.Fire(ModEvent.Update);

            Assert.That(mod.OpenWindows.Count, Is.EqualTo(0), "capture helper must use the shared badge registry, not separate windows");
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(3));
            Assert.That(host.Badges.Find("capture-helper", 20, "capture")?.Text, Is.EqualTo("C 0/10"));
            Assert.That(host.Badges.Find("capture-helper", 21, "capture")?.Text, Is.EqualTo("C 3/10"));
            Assert.That(host.Badges.Find("capture-helper", 22, "capture")?.Text, Is.EqualTo("C 3/10"));
        }

        [Test]
        public void CaptureHelperUpdatesBadgeWhenCapturesIncreaseMidBattle()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))) Assert.Ignore("capture-helper mod missing");
            var host = new ModHost(_services, _state, id => id == "capture-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_tempDir, bundledRoot);
            var mod = host.Find("capture-helper");
            Assert.That(mod.Running, Is.True, mod.Error);

            var tracker = new RonsoTracker();
            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "?", Enemy = true, ArenaId = 13, Captures = 0 });
            _state.Update = 1;
            tracker.Update(_state, true, host);
            host.Fire(ModEvent.Update);

            Assert.That(host.Badges.Find("capture-helper", 20, "capture")?.Text, Is.EqualTo("C 0/10"));

            var e0 = _state.Battlers[0];
            e0.Name = "Skoll";
            e0.Captures = 7;
            _state.Battlers[0] = e0;
            _state.Update = 2;
            tracker.Update(_state, false, host);

            Assert.That(host.Badges.Find("capture-helper", 20, "capture")?.Text, Is.EqualTo("C 7/10"),
                "capture badge must refresh as capture count increases");
        }

        [Test]
        public void SmoothPushCurveIsZeroFarMonotoneContinuousWithExactClearance()
        {
            foreach (float gap in new[] { 6f, 8f, 12f })
            foreach (float mult in new[] { 2f, 2.5f, 3f, 4f })
            {
                float margin = gap * mult;
                Assert.That(HudAvoidance.SmoothPush(-10f, gap, margin), Is.EqualTo(0f));
                Assert.That(HudAvoidance.SmoothPush(0f, gap, margin), Is.EqualTo(0f));

                float prev = 0f;
                const float step = 0.25f;
                for (float p = step; p <= margin + 40f; p += step)
                {
                    float v = HudAvoidance.SmoothPush(p, gap, margin);
                    Assert.That(v, Is.GreaterThanOrEqualTo(prev - 1e-5f), $"monotone at p={p}, gap={gap}, margin={margin}");
                    float slope = (v - prev) / step;
                    Assert.That(slope, Is.LessThanOrEqualTo(1.01f), $"contractive slope <= 1 at p={p}, gap={gap}, margin={margin}");
                    prev = v;
                }
                Assert.That(HudAvoidance.SmoothPush(margin, gap, margin), Is.EqualTo(gap).Within(1e-4f), "exact gap at contact");
                Assert.That(HudAvoidance.SmoothPush(margin + 15f, gap, margin), Is.EqualTo(gap + 15f).Within(1e-4f), "exact clearance past contact");
            }
        }

        [Test]
        public void SmoothProximityIsZeroBeyondMarginOneAtOverlapAndMonotone()
        {
            const float margin = 24f;
            Assert.That(HudAvoidance.SmoothProximity(margin, margin), Is.EqualTo(0f));
            Assert.That(HudAvoidance.SmoothProximity(margin + 10f, margin), Is.EqualTo(0f));
            Assert.That(HudAvoidance.SmoothProximity(0f, margin), Is.EqualTo(1f));
            Assert.That(HudAvoidance.SmoothProximity(-5f, margin), Is.EqualTo(1f));

            float prev = 1f;
            for (float sep = 0.25f; sep <= margin; sep += 0.25f)
            {
                float w = HudAvoidance.SmoothProximity(sep, margin);
                Assert.That(w, Is.LessThanOrEqualTo(prev + 1e-5f), $"monotone decreasing at sep={sep}");
                Assert.That(prev - w, Is.LessThan(0.05f), $"continuous at sep={sep}");
                prev = w;
            }
        }

        [Test]
        public void NoOverlapAcrossHudScreenSizesInBattleAndField()
        {
            var sizes = new[] { (1280f, 720f), (1920f, 1080f), (2560f, 1080f), (1440f, 1080f), (1280f, 800f) };
            foreach (var (w, h) in sizes)
            {
                float s = Mathf.Max(0.35f, h / 1080f);
                float gap = 8f * s;
                float inset = 8f * s;
                float margin = HudAvoidance.DefaultMargin(gap);
                var viewport = new Rect(inset, inset, w - 2f * inset, h - 2f * inset);

                // --- Battle: command menu + help box, party HP, CTB bar, camera bar, left capture panel, boss band ---
                var cmdMenu = new Rect(24f * s, h - 260f * s, 300f * s, 236f * s);
                var helpBox = new Rect(24f * s, h - 320f * s, 300f * s, 52f * s);
                var partyHp = new Rect(w - 380f * s, h - 180f * s, 356f * s, 156f * s);
                var ctbBar = new Rect(w - 170f * s, 24f * s, 146f * s, h - 220f * s);
                var camBar = new Rect(w * 0.5f - 70f * s, 4f * s, 140f * s, 24f * s);
                var capPanel = new Rect(16f * s, 84f * s, 230f * s, 120f * s);
                var bossBand = new Rect(w * 0.5f - 360f * s, 116f * s, 720f * s, 104f * s);

                var battleKeepOuts = new[]
                {
                    new HudKeepOut(cmdMenu, HudAvoidDir.Up, true),
                    new HudKeepOut(helpBox, HudAvoidDir.Up, true),
                    new HudKeepOut(partyHp, HudAvoidDir.Up, true),
                    new HudKeepOut(ctbBar, HudAvoidDir.Left, true),
                    new HudKeepOut(camBar, HudAvoidDir.Down, true),
                    new HudKeepOut(capPanel, HudAvoidDir.Right, true),
                };

                // Fiends placed directly on top of command menu, CTB bar, party HP, capture panel, and boss band
                var inputs = new[]
                {
                    new HudFollowLayout.Input { Slot = 0, HeadX = cmdMenu.center.x, HeadY = helpBox.yMin + 10f * s, Width = 200f * s, Height = 26f * s, Depth = 10f },
                    new HudFollowLayout.Input { Slot = 1, HeadX = ctbBar.xMin + 20f * s, HeadY = h * 0.45f, Width = 200f * s, Height = 26f * s, Depth = 12f },
                    new HudFollowLayout.Input { Slot = 2, HeadX = partyHp.xMin + 80f * s, HeadY = partyHp.yMin + 12f * s, Width = 200f * s, Height = 26f * s, Depth = 14f },
                    new HudFollowLayout.Input { Slot = 3, HeadX = capPanel.xMax - 20f * s, HeadY = capPanel.center.y, Width = 200f * s, Height = 26f * s, Depth = 16f },
                    new HudFollowLayout.Input { Slot = 4, HeadX = bossBand.center.x, HeadY = bossBand.yMax + 10f * s, Width = 200f * s, Height = 26f * s, Depth = 18f },
                };
                var outputs = new HudFollowLayout.Output[inputs.Length];
                int n = HudFollowLayout.Place(inputs, inputs.Length, battleKeepOuts, true, bossBand, w, h, gap, inset,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);

                Assert.That(n, Is.EqualTo(inputs.Length), $"all {inputs.Length} fiends placed at {w}x{h} (none dropped behind CTB bar)");
                for (int i = 0; i < n; i++)
                {
                    var r = outputs[i].Rect;
                    Assert.That(r.xMin, Is.GreaterThanOrEqualTo(inset - 0.5f), $"fiend {i} inside left at {w}x{h}");
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(w - inset + 0.5f), $"fiend {i} inside right at {w}x{h}");
                    Assert.That(r.yMin, Is.GreaterThanOrEqualTo(inset - 0.5f), $"fiend {i} inside top at {w}x{h}");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(h - inset + 0.5f), $"fiend {i} inside bottom at {w}x{h}");
                    for (int k = 0; k < battleKeepOuts.Length; k++)
                        Assert.That(HudAvoidance.Intersects(r, battleKeepOuts[k].Bounds), Is.False,
                            $"fiend {i} overlaps battle HUD {k} at {w}x{h}");
                    Assert.That(HudAvoidance.Intersects(r, bossBand), Is.False, $"fiend {i} overlaps boss band at {w}x{h}");
                    for (int j = i + 1; j < n; j++)
                        Assert.That(HudAvoidance.Intersects(r, outputs[j].Rect), Is.False,
                            $"fiends {i} and {j} overlap at {w}x{h}");
                }

                // FollowPlacement mod window (e.g. ronso-hint) over fiend 0 also clears fiend 0's plate & battle HUD
                var followKeepOuts = new HudKeepOut[battleKeepOuts.Length + n + 1];
                Array.Copy(battleKeepOuts, followKeepOuts, battleKeepOuts.Length);
                followKeepOuts[battleKeepOuts.Length] = new HudKeepOut(bossBand, HudAvoidDir.Vertical, false);
                for (int i = 0; i < n; i++)
                    followKeepOuts[battleKeepOuts.Length + 1 + i] = new HudKeepOut(outputs[i].Rect, HudAvoidDir.Vertical, false);
                var fp = FollowPlacement.Place(true, outputs[0].Rect.center.x, outputs[0].Rect.yMax,
                    outputs[0].Rect.center.x / w, outputs[0].Rect.yMax / h, 40f * s, 36f * s, w, h,
                    followKeepOuts, default, false, 1f, out _);
                Assert.That(fp.Shown, Is.True);
                var fpRect = new Rect(fp.X, fp.Y, 40f * s, 36f * s);
                Assert.That(HudAvoidance.Intersects(fpRect, outputs[0].Rect), Is.False,
                    $"follow window must clear fiend plate at {w}x{h}");

                // --- Field: minimap + caption (top-right), FPS HUD + booster badges (top-left), counter (left) ---
                var minimap = new Rect(w - 220f * s, 22f * s, 198f * s, 228f * s);
                var fpsHud = new Rect(8f * s, 8f * s, 107f * s, 32f * s);
                var boosters = new Rect(30f * s, 46f * s, 220f * s, 32f * s);
                var fieldKeepOuts = new[]
                {
                    new HudKeepOut(minimap, HudAvoidDir.Down, true),
                    new HudKeepOut(fpsHud, HudAvoidDir.Down, true),
                    new HudKeepOut(boosters, HudAvoidDir.Down, true),
                };

                // Left-side encounter counter smoothly clears FPS HUD and booster badges and stays far from minimap
                var counterBase = new Rect(16f * s, 72f * s, 230f * s, 180f * s);
                var counterOff = HudAvoidance.Resolve(counterBase, fieldKeepOuts, viewport, gap, margin);
                var counterFinal = new Rect(counterBase.x + counterOff.x, counterBase.y + counterOff.y, counterBase.width, counterBase.height);
                Assert.That(HudAvoidance.Intersects(counterFinal, minimap), Is.False, $"counter overlaps minimap at {w}x{h}");
                Assert.That(HudAvoidance.Intersects(counterFinal, fpsHud), Is.False, $"counter overlaps FPS HUD at {w}x{h}");
                Assert.That(HudAvoidance.Intersects(counterFinal, boosters), Is.False, $"counter overlaps boosters at {w}x{h}");

                // Even a third-party top-right mod window clears the minimap cleanly
                var rightModBase = new Rect(w - 246f * s, 76f * s, 230f * s, 120f * s);
                var rightModOff = HudAvoidance.Resolve(rightModBase, fieldKeepOuts, viewport, gap, margin);
                var rightModFinal = new Rect(rightModBase.x + rightModOff.x, rightModBase.y + rightModOff.y, rightModBase.width, rightModBase.height);
                Assert.That(HudAvoidance.Intersects(rightModFinal, minimap), Is.False, $"top-right mod window overlaps minimap at {w}x{h}");
            }
        }

        [Test]
        public void HudAvoidanceResolveAllocatesZeroBytesInSteadyState()
        {
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            var keepOuts = new[]
            {
                new HudKeepOut(new Rect(24, 520, 320, 380), HudAvoidDir.Up, true),
                new HudKeepOut(new Rect(1700, 24, 196, 800), HudAvoidDir.Left, true),
                new HudKeepOut(new Rect(500, 116, 800, 104), HudAvoidDir.Vertical, false),
            };
            var viewport = new Rect(8, 8, 1904, 1064);
            var baseRect = new Rect(300, 500, 200, 26);

            // Warm up JIT
            for (int i = 0; i < 8; i++)
                HudAvoidance.Resolve(baseRect, keepOuts, viewport, 8f, 24f, -10f, true);

            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 120; i++)
                    HudAvoidance.Resolve(baseRect, keepOuts, viewport, 8f, 24f, -10f, true);
                return AllocCounter.Since(before);
            });
            Assert.That(alloc, Is.EqualTo(0), $"HudAvoidance.Resolve must allocate 0 bytes in steady state (allocated {alloc} B)");
        }

        [Test]
        public void ResolveClearsTwoSimultaneousKeepOutsAcrossAxesAndVerticalStacks()
        {
            var viewport = new Rect(8f, 8f, 1584f, 884f);
            const float gap = 8f, margin = 24f;

            // 1. Left keep-out pushes piece horizontally into Up keep-out's X span -> must clear BOTH
            var leftAndUp = new[]
            {
                new HudKeepOut(new Rect(24f, 440f, 600f, 260f), HudAvoidDir.Up, true),
                new HudKeepOut(new Rect(800f, 24f, 150f, 576f), HudAvoidDir.Left, true),
            };
            var baseLU = new Rect(630f, 460f, 200f, 26f);
            var offLU = HudAvoidance.Resolve(baseLU, leftAndUp, viewport, gap, margin);
            var resLU = new Rect(baseLU.x + offLU.x, baseLU.y + offLU.y, baseLU.width, baseLU.height);
            Assert.That(HudAvoidance.Intersects(resLU, leftAndUp[0].Bounds), Is.False, $"must clear Up keep-out after Left push (got {resLU})");
            Assert.That(HudAvoidance.Intersects(resLU, leftAndUp[1].Bounds), Is.False, $"must clear Left keep-out (got {resLU})");

            // 2. Right keep-out pushes piece horizontally into Up keep-out's X span -> must clear BOTH
            var rightAndUp = new[]
            {
                new HudKeepOut(new Rect(16f, 72f, 230f, 448f), HudAvoidDir.Right, true),
                new HudKeepOut(new Rect(260f, 440f, 360f, 260f), HudAvoidDir.Up, true),
            };
            var baseRU = new Rect(50f, 460f, 200f, 26f);
            var offRU = HudAvoidance.Resolve(baseRU, rightAndUp, viewport, gap, margin);
            var resRU = new Rect(baseRU.x + offRU.x, baseRU.y + offRU.y, baseRU.width, baseRU.height);
            Assert.That(HudAvoidance.Intersects(resRU, rightAndUp[0].Bounds), Is.False, $"must clear Right keep-out (got {resRU})");
            Assert.That(HudAvoidance.Intersects(resRU, rightAndUp[1].Bounds), Is.False, $"must clear Up keep-out after Right push (got {resRU})");

            // 3. Two Vertical keep-outs stacked at top of viewport -> upper forces down, must cascade past lower too
            var topStack = new[]
            {
                new HudKeepOut(new Rect(500f, 8f, 200f, 26f), HudAvoidDir.Vertical, false),
                new HudKeepOut(new Rect(500f, 42f, 200f, 26f), HudAvoidDir.Vertical, false),
            };
            var baseTop = new Rect(500f, 10f, 200f, 26f);
            var offTop = HudAvoidance.Resolve(baseTop, topStack, viewport, gap, margin);
            var resTop = new Rect(baseTop.x + offTop.x, baseTop.y + offTop.y, baseTop.width, baseTop.height);
            Assert.That(HudAvoidance.Intersects(resTop, topStack[0].Bounds), Is.False, $"must clear top Vertical keep-out (got {resTop})");
            Assert.That(HudAvoidance.Intersects(resTop, topStack[1].Bounds), Is.False, $"must cascade past second Vertical keep-out (got {resTop})");

            // 4. Boss band + fiend below boss band -> fiend near bottom of boss band pushed down must clear fiend below
            var bossAndFiend = new[]
            {
                new HudKeepOut(new Rect(400f, 100f, 720f, 100f), HudAvoidDir.Vertical, false),
                new HudKeepOut(new Rect(660f, 208f, 200f, 26f), HudAvoidDir.Vertical, false),
            };
            var baseBF = new Rect(660f, 180f, 200f, 26f);
            var offBF = HudAvoidance.Resolve(baseBF, bossAndFiend, viewport, gap, margin);
            var resBF = new Rect(baseBF.x + offBF.x, baseBF.y + offBF.y, baseBF.width, baseBF.height);
            Assert.That(HudAvoidance.Intersects(resBF, bossAndFiend[0].Bounds), Is.False, $"must clear boss band (got {resBF})");
            Assert.That(HudAvoidance.Intersects(resBF, bossAndFiend[1].Bounds), Is.False, $"must clear fiend below boss band (got {resBF})");
        }

        [Test]
        public void FloatingFarSideAndTopBlockedVerticalApproachesDoNotSnap()
        {
            var viewport = new Rect(8f, 8f, 1584f, 884f);
            const float gap = 8f, margin = 24f;

            // 1. ScreenEdge == false Down keep-out: a piece sitting cleanly ABOVE it (no overlap) must stay above it
            // with zero push rather than jumping 170+ px through it at yMax = k.yMin - margin.
            var floatingDown = new[] { new HudKeepOut(new Rect(100f, 200f, 200f, 120f), HudAvoidDir.Down, screenEdge: false) };
            for (float y = 120f; y <= 174f; y += 0.5f) // yMax = 146..200 (strictly above k.yMin = 200)
            {
                var r = new Rect(100f, y, 200f, 26f);
                var off = HudAvoidance.Resolve(r, floatingDown, viewport, gap, margin);
                Assert.That(off.y, Is.EqualTo(0f).Within(1e-4f), $"piece cleanly above floating Down keep-out must not jump into it at y={y}");
            }

            // 2. Top-blocked Vertical keep-out (Down blocker above it so canUp == false): approaching from above
            // while still strictly clear (sepAbove > 0) must not teleport downward across k before contact.
            var topBlocked = new[]
            {
                new HudKeepOut(new Rect(100f, 8f, 200f, 40f), HudAvoidDir.Down, screenEdge: true),
                new HudKeepOut(new Rect(100f, 70f, 200f, 40f), HudAvoidDir.Vertical, screenEdge: false),
            };
            float prevY = float.NaN;
            float maxJump = 0f;
            for (float y = 30f; y <= 43.5f; y += 0.5f) // yMax = 56..69.5 (sepAbove = 14..0.5 > 0)
            {
                var r = new Rect(100f, y, 200f, 26f);
                var off = HudAvoidance.Resolve(r, topBlocked, viewport, gap, margin);
                float finalY = y + off.y;
                if (!float.IsNaN(prevY)) maxJump = Mathf.Max(maxJump, Mathf.Abs(finalY - prevY));
                prevY = finalY;
            }
            Assert.That(maxJump, Is.LessThan(4f), $"top-blocked Vertical approach above k must not teleport across k (max jump {maxJump:F2} px)");
        }

        [Test]
        public void NoPiecePushedOffScreenAt720p21x9And2625x1347PanelScale080()
        {
            var cases = new[]
            {
                (1280, 720, 0.80f),
                (2560, 1080, 0.80f),
                (2625, 1347, 0.80f),
                (1280, 720, 1.00f),
            };
            foreach (var (physW, physH, panelScale) in cases)
            {
                float ppu = InterfaceScale.PixelsPerUnit(physW, physH) * panelScale;
                float w = physW / ppu;
                float h = physH / ppu;
                float s = Mathf.Max(0.35f, h / 1080f);
                float gap = 8f * s;
                float inset = 8f * s;
                var viewport = new Rect(inset, inset, w - 2f * inset, h - 2f * inset);

                var cmdMenu = new Rect(24f, h - 260f, 340f, 236f);
                var helpBox = new Rect(24f, h - 320f, 340f, 52f);
                var partyHp = new Rect(w - 380f, h - 180f, 356f, 156f);
                var ctbBar = new Rect(w - 170f, 24f, 146f, h - 220f);
                var camBar = new Rect(w * 0.5f - 70f, 4f, 140f, 24f);
                var capPanel = new Rect(16f, 72f, 230f, 120f);
                var bossBand = new Rect(w * 0.5f - 300f * s, 116f * s, 600f * s, 104f * s);
                var keepOuts = new[]
                {
                    new HudKeepOut(cmdMenu, HudAvoidDir.Up, true),
                    new HudKeepOut(helpBox, HudAvoidDir.Up, true),
                    new HudKeepOut(partyHp, HudAvoidDir.Up, true),
                    new HudKeepOut(ctbBar, HudAvoidDir.Left, true),
                    new HudKeepOut(camBar, HudAvoidDir.Down, true),
                    new HudKeepOut(capPanel, HudAvoidDir.Right, true),
                };

                var inputs = new[]
                {
                    new HudFollowLayout.Input { Slot = 0, HeadX = 120f, HeadY = h - 200f, Width = 200f * s, Height = 26f * s, Depth = 10f },
                    new HudFollowLayout.Input { Slot = 1, HeadX = w - 60f, HeadY = h - 100f, Width = 200f * s, Height = 26f * s, Depth = 12f },
                    new HudFollowLayout.Input { Slot = 2, HeadX = 80f, HeadY = 120f, Width = 200f * s, Height = 26f * s, Depth = 14f },
                    new HudFollowLayout.Input { Slot = 3, HeadX = w * 0.5f, HeadY = 12f, Width = 200f * s, Height = 26f * s, Depth = 16f },
                    new HudFollowLayout.Input { Slot = 4, HeadX = w * 0.5f, HeadY = 180f * s, Width = 200f * s, Height = 26f * s, Depth = 18f },
                };
                var outputs = new HudFollowLayout.Output[inputs.Length];
                int n = HudFollowLayout.Place(inputs, inputs.Length, keepOuts, true, bossBand, w, h, gap, inset,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);

                Assert.That(n, Is.EqualTo(inputs.Length), $"all fiends placed at {physW}x{physH}@{panelScale:F2} (logical {w:F0}x{h:F0})");
                for (int i = 0; i < n; i++)
                {
                    var r = outputs[i].Rect;
                    Assert.That(r.xMin, Is.GreaterThanOrEqualTo(inset - 0.5f), $"fiend {i} off left at {physW}x{physH}@{panelScale:F2}");
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(w - inset + 0.5f), $"fiend {i} off right at {physW}x{physH}@{panelScale:F2}");
                    Assert.That(r.yMin, Is.GreaterThanOrEqualTo(inset - 0.5f), $"fiend {i} off top at {physW}x{physH}@{panelScale:F2}");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(h - inset + 0.5f), $"fiend {i} off bottom at {physW}x{physH}@{panelScale:F2}");
                    for (int k = 0; k < keepOuts.Length; k++)
                        Assert.That(HudAvoidance.Intersects(r, keepOuts[k].Bounds), Is.False,
                            $"fiend {i} overlaps keep-out {k} at {physW}x{physH}@{panelScale:F2}");
                    Assert.That(HudAvoidance.Intersects(r, bossBand), Is.False,
                        $"fiend {i} overlaps boss band at {physW}x{physH}@{panelScale:F2}");
                }
            }
        }

        private sealed class TestUiPanel : IDisposable
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            internal readonly VisualElement Root;

            internal TestUiPanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                _panel = create.Invoke(null, new object[] { _owner });
                var panelAsm = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null);
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");
                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any).GetValue(_panel);
                Root.style.width = width;
                Root.style.height = height;
            }

            internal void Layout()
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        [Test]
        public void HiddenElementsAncestorsAndSameFrameHidesEmitNoKeepOut()
        {
            using var panel = new TestUiPanel(1600, 900);
            var layer = new VisualElement();
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            panel.Root.Add(layer);

            var cmdPanel = new VisualElement();
            cmdPanel.style.position = Position.Absolute;
            cmdPanel.style.left = 24; cmdPanel.style.bottom = 24; cmdPanel.style.width = 340; cmdPanel.style.height = 220;
            var tabs = new VisualElement();
            tabs.style.width = 240; tabs.style.height = 28;
            cmdPanel.Add(tabs);
            layer.Add(cmdPanel);

            var helpBox = new VisualElement();
            helpBox.style.position = Position.Absolute;
            helpBox.style.left = 24; helpBox.style.bottom = 250; helpBox.style.width = 340; helpBox.style.height = 48;
            layer.Add(helpBox);

            panel.Layout();
            Assert.That(HudAvoidance.TryElementRect(tabs, layer, out _), Is.True, "visible tabs emit a keep-out");
            Assert.That(HudAvoidance.TryElementRect(helpBox, layer, out _), Is.True, "visible help box emits a keep-out");

            // 1. Same-frame visibility: Hidden on helpBox (before UI Toolkit Styles pass runs) must immediately return false
            helpBox.style.visibility = Visibility.Hidden;
            Assert.That(HudAvoidance.TryElementRect(helpBox, layer, out _), Is.False,
                "help box hidden via inline visibility must emit no keep-out on the same frame");

            // 2. Same-frame display: None on parent cmdPanel must immediately suppress child tabs (no 1-frame ghost)
            cmdPanel.style.display = DisplayStyle.None;
            Assert.That(HudAvoidance.TryElementRect(tabs, layer, out _), Is.False,
                "tabs inside hidden command panel must emit no keep-out on the same frame");

            // 3. Ancestor opacity == 0 after layout must suppress child tabs even though child's own opacity is 1
            cmdPanel.style.display = DisplayStyle.Flex;
            cmdPanel.style.opacity = 0f;
            panel.Layout();
            Assert.That(HudAvoidance.TryElementRect(tabs, layer, out _), Is.False,
                "tabs inside transparent ancestor must emit no keep-out");

            // 4. Steady-state TryElementRect allocates 0 bytes
            cmdPanel.style.opacity = 1f;
            panel.Layout();
            if (AllocCounter.Available)
            {
                for (int i = 0; i < 4; i++) HudAvoidance.TryElementRect(tabs, layer, out _);
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 120; i++) HudAvoidance.TryElementRect(tabs, layer, out _);
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0), $"TryElementRect must allocate 0 bytes (allocated {alloc} B)");
            }
        }

        [Test]
        public void OffMinimapCornerPlaceholderEmitsNoKeepOut()
        {
            using var panel = new TestUiPanel(1600, 900);
            var layer = new VisualElement();
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            panel.Root.Add(layer);

            // Mirror MapView.BuildUi: _corner stays display:flex/opacity:1 while _picture is hidden (minimap off).
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var corner = new VisualElement();
            corner.style.position = Position.Absolute;
            corner.style.right = 22; corner.style.top = 22; corner.style.width = 180; corner.style.height = 180;
            var pictureType = typeof(MapView).GetNestedType("Picture", any);
            var picture = (VisualElement)Activator.CreateInstance(pictureType, nonPublic: true);
            picture.style.display = DisplayStyle.None;
            layer.Add(corner);
            layer.Add(picture);
            panel.Layout();

            var go = new GameObject("MapViewTest");
            var prevInstance = MapView.Instance;
            try
            {
                var mv = go.AddComponent<MapView>();
                typeof(MapView).GetProperty("Instance", any).SetValue(null, mv);
                typeof(MapView).GetField("_corner", any).SetValue(mv, corner);
                typeof(MapView).GetField("_picture", any).SetValue(mv, picture);
                typeof(MapView).GetField("_shown", any).SetValue(mv, 0f);

                var keepOuts = new List<HudKeepOut>();
                HudAvoidance.CollectChromeKeepOuts(layer, battle: false, includeMinimap: true, keepOuts);
                Assert.That(keepOuts.Count, Is.EqualTo(0),
                    "minimap corner placeholder must emit no keep-out when the minimap is off (_shown == 0)");

                // When minimap IS shown, CollectChromeKeepOuts emits the minimap keep-out
                picture.style.display = DisplayStyle.Flex;
                panel.Layout();
                typeof(MapView).GetField("_shown", any).SetValue(mv, 1f);
                HudAvoidance.CollectChromeKeepOuts(layer, battle: false, includeMinimap: true, keepOuts);
                Assert.That(keepOuts.Count, Is.EqualTo(1),
                    "visible minimap must emit a keep-out when includeMinimap is true");
            }
            finally
            {
                typeof(MapView).GetProperty("Instance", any).SetValue(null, prevInstance);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CaptureHelperCompactBadgeWorksEvenBeforeNameDecodes()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))) Assert.Ignore("capture-helper mod missing");
            var host = new ModHost(_services, _state, id => id == "capture-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_tempDir, bundledRoot);
            var mod = host.Find("capture-helper");
            Assert.That(mod.Running, Is.True, mod.Error);

            var tracker = new RonsoTracker();
            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "", Enemy = true, ArenaId = 13, Captures = 0 });
            _state.Update = 1;
            tracker.Update(_state, true, host);
            host.Fire(ModEvent.Update);

            Assert.That(host.Badges.Find("capture-helper", 20, "capture")?.Text, Is.EqualTo("C 0/10"),
                "compact over-head capture badge does not depend on name decode");
        }

        [Test]
        public void FixedAnchorUserModStaysPutAndAvoidAnchoredRightAnchorDoesNotDiverge()
        {
            using var panel = new TestUiPanel(1600, 900);
            var layer = new VisualElement();
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            panel.Root.Add(layer);

            // Visible minimap at top-right (180x180 at right:22, top:22)
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var corner = new VisualElement();
            corner.style.position = Position.Absolute;
            corner.style.right = 22; corner.style.top = 22; corner.style.width = 180; corner.style.height = 180;
            var pictureType = typeof(MapView).GetNestedType("Picture", any);
            var picture = (VisualElement)Activator.CreateInstance(pictureType, nonPublic: true);
            picture.style.display = DisplayStyle.Flex;
            layer.Add(corner);
            layer.Add(picture);
            panel.Layout();

            // Write a user mod with a fixed top_right anchor (never asked for avoid_hud) and an opt-in right-edge window
            string userModDir = Path.Combine(_tempDir, "user-fixed");
            Directory.CreateDirectory(userModDir);
            File.WriteAllText(Path.Combine(userModDir, "mod.toml"),
                "id = \"user-fixed\"\nname = \"User Fixed\"\nversion = \"1.0.0\"\napi = 11\nenabled = true\n");
            File.WriteAllText(Path.Combine(userModDir, "main.lua"),
                "ffxu.ui.window('fixed', { anchor = 'top_right', x = 0, y = 0, width = 200, show = 'field', items = { {'text', 'Fixed'} } })\n" +
                "ffxu.ui.window('opt_right', { anchor = 'right', x = 0, y = 0, width = 200, show = 'field', avoid_hud = true, items = { {'text', 'Opt'} } })\n");

            var host = new ModHost(_services, _state, _ => true, () => 0);
            host.LoadAll(_tempDir, Path.Combine(_tempDir, "empty-bundled"));
            var mod = host.Find("user-fixed");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            var modWindowsType = typeof(ModHost).Assembly.GetType("FFXU.Modding.ModWindows");
            var windows = Activator.CreateInstance(modWindowsType, any, null, new object[] { host }, null);
            modWindowsType.GetField("_safe", any).SetValue(windows, layer);
            modWindowsType.GetField("_full", any).SetValue(windows, layer);
            var tickAnchored = modWindowsType.GetMethod("TickAnchored", any);
            var snapDefault = Activator.CreateInstance(tickAnchored.GetParameters()[0].ParameterType);

            var go = new GameObject("MapViewFixedTest");
            var prevInstance = MapView.Instance;
            try
            {
                var mv = go.AddComponent<MapView>();
                typeof(MapView).GetProperty("Instance", any).SetValue(null, mv);
                typeof(MapView).GetField("_corner", any).SetValue(mv, corner);
                typeof(MapView).GetField("_picture", any).SetValue(mv, picture);
                typeof(MapView).GetField("_shown", any).SetValue(mv, 1f);

                // Also place a tall top-right minimap obstacle overlapping y=450 so 'right' anchor gets pushed
                corner.style.height = 500;
                panel.Layout();

                for (int f = 0; f < 30; f++)
                {
                    tickAnchored.Invoke(windows, new[] { snapDefault, (object)false, false, false, 1.0 + f / 60.0, false });
                    panel.Layout();
                }

                // Inspect the views' live worldBounds
                var viewsField = modWindowsType.GetField("_views", any).GetValue(windows);
                var tryGet = viewsField.GetType().GetMethod("TryGetValue");
                ModWindow fixedW = null, rightW = null;
                foreach (var w in host.Windows)
                {
                    if (w.Id == "fixed") fixedW = w;
                    if (w.Id == "opt_right") rightW = w;
                }
                Assert.That(fixedW, Is.Not.Null);
                Assert.That(rightW, Is.Not.Null);
                Assert.That(fixedW.AvoidHud, Is.False, "anchored window without avoid_hud must default to false");
                Assert.That(rightW.AvoidHud, Is.True, "anchored window with avoid_hud = true must opt in");

                var argsFixed = new object[] { fixedW, null };
                tryGet.Invoke(viewsField, argsFixed);
                var fixedRoot = (VisualElement)argsFixed[1].GetType().GetField("Root", any).GetValue(argsFixed[1]);
                // Fixed-anchor user mod that never asked for avoid_hud MUST stay at top = 16 with zero translate
                Assert.That(fixedRoot.style.translate.value.y.value, Is.EqualTo(0f).Within(1e-3f),
                    "fixed-anchor user mod must not be translated");
                Assert.That(fixedRoot.worldBound.y, Is.EqualTo(16f).Within(1f),
                    $"user mod with fixed top_right anchor must sit at y=16 without avoid_hud (got {fixedRoot.worldBound})");

                // Opt-in right-edge window must clear the obstacle without runaway AvoidOffset drift and without marginLeft mutation
                var argsRight = new object[] { rightW, null };
                tryGet.Invoke(viewsField, argsRight);
                var rightRoot = (VisualElement)argsRight[1].GetType().GetField("Root", any).GetValue(argsRight[1]);
                var rightOff = (Vector2)argsRight[1].GetType().GetField("AvoidOffset", any).GetValue(argsRight[1]);
                Assert.That(HudAvoidance.Intersects(rightRoot.worldBound, corner.worldBound), Is.False,
                    $"opt-in right anchor must clear obstacle (window={rightRoot.worldBound}, obstacle={corner.worldBound})");
                Assert.That(Mathf.Abs(rightOff.x), Is.LessThan(600f), $"AvoidOffset.x must not diverge (got {rightOff})");
                Assert.That(Mathf.Abs(rightOff.y), Is.LessThan(600f), $"AvoidOffset.y must not diverge (got {rightOff})");
                Assert.That(rightRoot.style.marginLeft.value.value, Is.EqualTo(0f).Within(1e-3f),
                    "avoidance must use translate, never marginLeft (no layout rebuilds)");
                Assert.That(rightRoot.style.marginTop.value.value, Is.EqualTo(0f).Within(1e-3f),
                    "avoidance must use translate, never marginTop (no layout rebuilds)");
            }
            finally
            {
                typeof(MapView).GetProperty("Instance", any).SetValue(null, prevInstance);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PerGroupAvoidHudNoneStaysUnpushedBesideMoveUpGroup()
        {
            var hud = new[] { new HudKeepOut(new Rect(24f, 520f, 580f, 380f), HudAvoidDir.Up, true) };
            var inputs = new[]
            {
                new HudFollowLayout.Input
                {
                    Slot = 0, HeadX = 150f, HeadY = 560f, Width = 180f, Height = 26f, Depth = 10f,
                    AvoidHud = ModHudAvoidHud.MoveUp, HasAvoidHud = true,
                },
                new HudFollowLayout.Input
                {
                    Slot = 1, HeadX = 460f, HeadY = 560f, Width = 180f, Height = 26f, Depth = 20f,
                    AvoidHud = ModHudAvoidHud.None, HasAvoidHud = true,
                },
            };
            var outputs = new HudFollowLayout.Output[2];
            int n = HudFollowLayout.Place(inputs, 2, hud, false, default, 1600f, 900f, 8f, 8f,
                ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(HudAvoidance.Intersects(outputs[0].Rect, hud[0].Bounds), Is.False,
                "MoveUp group must clear the command menu");
            // Group 1 opted out of HUD avoidance (avoid_hud = none), so its rect stays at its exact base head position (560 - 8 - 26 = 526)
            Assert.That(outputs[1].Rect.y, Is.EqualTo(526f).Within(1e-3f),
                $"AvoidHud.None group must not be pushed by HUD keep-outs (got {outputs[1].Rect})");
        }

        [Test]
        public void BattleAvoidanceCostAndAllocationsWithBossBars()
        {
            var keepOuts = new[]
            {
                new HudKeepOut(new Rect(24f, 640f, 340f, 236f), HudAvoidDir.Up, true),    // command menu
                new HudKeepOut(new Rect(24f, 580f, 340f, 52f), HudAvoidDir.Up, true),     // help box
                new HudKeepOut(new Rect(1220f, 720f, 356f, 156f), HudAvoidDir.Up, true),  // party HP
                new HudKeepOut(new Rect(1430f, 24f, 146f, 680f), HudAvoidDir.Left, true), // CTB bar
                new HudKeepOut(new Rect(730f, 4f, 140f, 24f), HudAvoidDir.Down, true),    // camera bar
                new HudKeepOut(new Rect(16f, 72f, 230f, 120f), HudAvoidDir.Right, true),  // capture panel
                new HudKeepOut(new Rect(10f, 10f, 134f, 40f), HudAvoidDir.Down, true),    // FPS HUD
            };
            var bossBand = new Rect(440f, 96f, 720f, 86f);
            var inputs = new[]
            {
                new HudFollowLayout.Input { Slot = 0, HeadX = 180f, HeadY = 590f, Width = 180f, Height = 22f, Depth = 10f, WasPlaced = true, AvoidHud = ModHudAvoidHud.MoveUp, HasAvoidHud = true },
                new HudFollowLayout.Input { Slot = 1, HeadX = 760f, HeadY = 480f, Width = 180f, Height = 22f, Depth = 12f, WasPlaced = true, AvoidHud = ModHudAvoidHud.MoveUp, HasAvoidHud = true },
                new HudFollowLayout.Input { Slot = 2, HeadX = 1400f, HeadY = 420f, Width = 180f, Height = 22f, Depth = 14f, WasPlaced = true, AvoidHud = ModHudAvoidHud.MoveUp, HasAvoidHud = true },
                new HudFollowLayout.Input { Slot = 3, HeadX = 780f, HeadY = 160f, Width = 180f, Height = 22f, Depth = 16f, WasPlaced = true, AvoidHud = ModHudAvoidHud.MoveUp, HasAvoidHud = true },
            };
            var outputs = new HudFollowLayout.Output[4];
            float motion = HudFollowLayout.EaseAlpha(1.0 / 60.0);

            for (int i = 0; i < 16; i++)
                HudFollowLayout.Place(inputs, 4, keepOuts, true, bossBand, 1600f, 900f, 6.7f, 6.7f,
                    ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, motion, outputs);

            const int frames = 1000;
            long alloc = AllocCounter.Available ? Allocations.LeastBytes(() =>
            {
                long beforeAlloc = AllocCounter.TotalBytes();
                for (int i = 0; i < frames; i++)
                    HudFollowLayout.Place(inputs, 4, keepOuts, true, bossBand, 1600f, 900f, 6.7f, 6.7f,
                        ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, motion, outputs);
                return AllocCounter.Since(beforeAlloc);
            }) : 0;
            // The cost against the machine's speed at the moment (LoadFreeTiming, lane B557): 0.0008-0.0011 of the
            // machine loop a frame on an idle box (2.4-3.5 ms for 1000 against 3.2 ms), 0.00135 with a busy loop
            // pinned to every logical CPU (review of B557: the highest of ten loaded runs, 0.00137). The old limit of
            // 200 us a frame was 57x the idle figure and measured the box. The limit is 1.9x the idle figure most
            // runs read and under 3x the lowest idle reading, so a busy loop planted in the timed work (a 3x
            // slowdown) is over it (0.0026).
            const double FramePerMachineMs = 0.0021;
            var least = LoadFreeTiming.Least(() =>
            {
                for (int i = 0; i < frames; i++)
                    HudFollowLayout.Place(inputs, 4, keepOuts, true, bossBand, 1600f, 900f, 6.7f, 6.7f,
                        ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, motion, outputs);
            });
            double usPerFrame = least.WorkMs * 1000.0 / frames;
            string cost = $"{usPerFrame:F2} us/frame ({least.WorkMs:0.00} ms for {frames} with the machine loop at "
                + $"{least.MachineMs:0.00} ms, {least.Ratio / frames:F5} of it a frame; "
                + $"an idle box gives 0.0008 to 0.0011, the limit {FramePerMachineMs})";
            UnityEngine.Debug.Log("[HudAvoidance bench] 4 fiends + boss band + 7 keep-outs: " + cost
                + $", {alloc} B over {frames} frames");
            TestContext.WriteLine("[HudAvoidance bench] " + cost);
            if (AllocCounter.Available)
                Assert.That(alloc, Is.EqualTo(0), $"HudFollowLayout.Place must allocate 0 bytes in steady state (allocated {alloc} B)");
            Assert.That(least.Ratio / frames, Is.LessThan(FramePerMachineMs),
                "HudFollowLayout.Place should stay quick: " + cost);
        }
    }
}
