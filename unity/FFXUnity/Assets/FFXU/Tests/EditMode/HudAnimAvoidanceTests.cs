// FFXU (lane B349, hud-overlaps): EditMode tests for smooth HUD keep-out avoidance (zero far, monotone, continuous,
// zero frame-to-frame oscillation), no overlap across aspect ratios (16:9, 21:9, 4:3, 16:10), and non-overlapping
// left-side placement of the bundled encounters and capture-helper mods.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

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
        public void BundledCaptureHelperUsesLeftSideBattlePanelInsteadOfOverlappingFiendBars()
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

            Assert.That(mod.OpenWindows.Count, Is.EqualTo(1), "capture helper must use a single left-side panel instead of floating windows over fiend bars");
            var w = mod.OpenWindows[0];
            Assert.That(w.Follow, Is.EqualTo(-1), "capture helper must not follow enemy heads on top of boss-bars fiend plates");
            Assert.That(w.Anchor, Is.EqualTo(ModAnchor.TopLeft).Or.EqualTo(ModAnchor.Left),
                $"capture helper must anchor on the left side (got {w.Anchor})");
            Assert.That(w.Show, Is.EqualTo(ModShow.Battle));
            Assert.That(w.Count, Is.EqualTo(2), "duplicate Exoray A/B collapse to one species row alongside Adamantoise");
            Assert.That(w.Items[0].Text, Is.EqualTo("Adamantoise"));
            Assert.That(w.Items[0].Value, Is.EqualTo("0/10"));
            Assert.That(w.Items[1].Text, Is.EqualTo("Exoray"));
            Assert.That(w.Items[1].Value, Is.EqualTo("3/10"));
        }

        [Test]
        public void CaptureHelperUpdatesRowWhenEnemyNameResolvesAfterBattleStart()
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

            Assert.That(mod.OpenWindows[0].Items[0].Text, Is.EqualTo("?"));

            // BattleData finishes decoding the monster's name on a later update: RonsoTracker fires EnemiesChanged
            var e0 = _state.Battlers[0];
            e0.Name = "Skoll";
            _state.Battlers[0] = e0;
            _state.Update = 2;
            tracker.Update(_state, false, host);

            Assert.That(mod.OpenWindows[0].Items[0].Text, Is.EqualTo("Skoll"),
                "capture panel must refresh from '?' to the decoded enemy name");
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

            long before = AllocCounter.TotalBytes();
            for (int i = 0; i < 120; i++)
                HudAvoidance.Resolve(baseRect, keepOuts, viewport, 8f, 24f, -10f, true);
            long alloc = AllocCounter.TotalBytes() - before;
            Assert.That(alloc, Is.EqualTo(0), $"HudAvoidance.Resolve must allocate 0 bytes in steady state (allocated {alloc} B)");
        }
    }
}
