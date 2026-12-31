// FFXU (lane B602, mp-world-marks): mod API 62's world labels (ffxu.world.label) — when and where one is drawn, what the
// view builds, and the calls.
using System;
using System.IO;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModWorldMarksLabelTests
    {
        private static readonly HudKeepOut[] Nothing = new HudKeepOut[0];
        private static readonly Vector2 Screen = new Vector2(1000, 500);

        // ---- when -------------------------------------------------------------------------------------------------

        [Test]
        public void LabelsAreHiddenAtOnceInBattleUnderAMenuAndWhileLoading()
        {
            Assert.That(ModWorldLabelRules.NextAlpha(1, new ModWorldLabelScene { Control = true }, .016f), Is.EqualTo(1));
            Assert.That(ModWorldLabelRules.NextAlpha(1, new ModWorldLabelScene { Control = true, Battle = true }, .016f), Is.EqualTo(0));
            Assert.That(ModWorldLabelRules.NextAlpha(1, new ModWorldLabelScene { Control = true, Covered = true }, .016f), Is.EqualTo(0));
            Assert.That(ModWorldLabelRules.NextAlpha(1, new ModWorldLabelScene { Control = true, Loading = true }, .016f), Is.EqualTo(0));
        }

        [Test]
        public void TheRoomLeftIsStillDrawnWhileTheNextOneLoads()
        {
            const string Left = "/map/bsil/bsil00/", Next = "/map/bsvr/bsvr00/";
            // seen live (room 70 to 17): the game is in the next room with control, no load flag is set, the old picture stands
            var w = new World { Map = 17, Level = Next, PlayerControl = true };
            Assert.That(ModWorldLabelRules.IsLoading(w, false, 17, Left), Is.True, "the room left is on the screen");
            Assert.That(ModWorldLabelRules.IsLoading(w, false, 17, ""), Is.True, "no room is on the screen yet");
            Assert.That(ModWorldLabelRules.IsLoading(w, false, 17, Next), Is.False);
            Assert.That(ModWorldLabelRules.IsLoading(w, false, 17, null), Is.False, "no 3D view to ask");
            Assert.That(ModWorldLabelRules.IsLoading(w, false, 70, Next), Is.True, "the mods still hold the room left");
            Assert.That(ModWorldLabelRules.IsLoading(w, true, 17, Next), Is.True, "the loading screen");
            Assert.That(ModWorldLabelRules.IsLoading(new World { Map = 17, Level = Next, MapChange = true }, false, 17, Next), Is.True);
            Assert.That(ModWorldLabelRules.IsLoading(new World { Map = 17, Level = Next, MapLoading = true }, false, 17, Next), Is.True);
        }

        [Test]
        public void ACutsceneFadesThemOutAndControlFadesThemIn()
        {
            float alpha = 1;
            alpha = ModWorldLabelRules.NextAlpha(alpha, new ModWorldLabelScene(), ModWorldLabelRules.FadeSeconds / 2);
            Assert.That(alpha, Is.EqualTo(.5f).Within(.001f));
            alpha = ModWorldLabelRules.NextAlpha(alpha, new ModWorldLabelScene(), ModWorldLabelRules.FadeSeconds);
            Assert.That(alpha, Is.EqualTo(0));
            alpha = ModWorldLabelRules.NextAlpha(alpha, new ModWorldLabelScene { Control = true }, ModWorldLabelRules.FadeSeconds / 4);
            Assert.That(alpha, Is.EqualTo(.25f).Within(.001f));
            Assert.That(ModWorldLabelRules.NextAlpha(alpha, new ModWorldLabelScene { Control = true }, 10), Is.EqualTo(1));
        }

        /// <summary>After a load the game fades in from black: the labels come with the picture, not before it.</summary>
        [Test]
        public void TheLabelsAreSeenAsFarAsThePictureIs()
        {
            Assert.That(ModWorldLabelRules.DrawnAlpha(1, 0), Is.EqualTo(1));
            Assert.That(ModWorldLabelRules.DrawnAlpha(1, 1), Is.Zero);
            Assert.That(ModWorldLabelRules.DrawnAlpha(.5f, .5f), Is.EqualTo(.25f).Within(1e-5f));
            Assert.That(ModWorldLabelRules.DrawnAlpha(1, 3), Is.Zero);
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            host.WorldLabels.Add(Label("Lulu"));
            float Seen() => view.LayerForTest.style.opacity.value;
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            view.Cover(1);
            Assert.That(Seen(), Is.Zero, "under the black");
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            Assert.That(Seen(), Is.Zero, "and no flash before this frame's cover is known");
            float last = 0;
            for (float black = .8f; black > -.1f; black -= .2f)
            {
                view.Draw(1, 1, p => p, Screen, Nothing, 0);
                view.Cover(black);
                Assert.That(Seen(), Is.EqualTo(1 - Mathf.Max(0, black)).Within(1e-4f));
                Assert.That(Seen(), Is.GreaterThan(last));
                last = Seen();
            }
            Assert.That(view.ShownLabels, Is.EqualTo(1));
        }

        [Test]
        public void TheCoverIsReadAfterEverythingThatDecidesIt()
        {
            static int OrderOf(Type t) => ((DefaultExecutionOrder)Attribute.GetCustomAttribute(t, typeof(DefaultExecutionOrder))).order;
            int cover = OrderOf(typeof(ModWorldLabelsCover));
            Assert.That(cover, Is.GreaterThan(OrderOf(typeof(ModRuntime))), "after the labels were placed");
            Assert.That(cover, Is.GreaterThan(OrderOf(typeof(FFXU.Runtime.Looks.Foliage.FoliageRuntime))), "after the room's black was decided");
        }

        // ---- where ------------------------------------------------------------------------------------------------

        [Test]
        public void ALabelStandsCentredOverItsPoint()
        {
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.5f, .5f, 100), new Vector2(80, 20), 1, Screen, Nothing, 0, out var at), Is.True);
            Assert.That(at.center.x, Is.EqualTo(500).Within(.01f));
            Assert.That(at.yMax, Is.EqualTo(250 - ModWorldLabelRules.Lift).Within(.01f), "its lower edge just over the point");
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.5f, .5f, 100), new Vector2(80, 20), .5f, Screen, Nothing, 0, out var half), Is.True);
            Assert.That(half.size, Is.EqualTo(new Vector2(40, 10)));
            Assert.That(half.center.x, Is.EqualTo(500).Within(.01f));
        }

        /// <summary>Lane B617: the label's place in the window's pixels does not depend on the UI scale (the report ran at 0.68).</summary>
        [TestCase(.68f)]
        [TestCase(.8f)]
        [TestCase(1.3f)]
        public void ALabelIsOverTheSamePixelAtEveryUiScale(float panel)
        {
            var window = new Vector2(2629, 1356);
            float unit = panel * window.y / 720;
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.398f, .496f, 91), new Vector2(80, 20), 1, window / unit, Nothing, 0, out var at), Is.True);
            Assert.That(at.center.x * unit, Is.EqualTo(.398f * window.x).Within(.1f));
            Assert.That((at.yMax + ModWorldLabelRules.Lift) * unit, Is.EqualTo((1 - .496f) * window.y).Within(.1f));
        }

        [TestCase(.5f, .5f, -1f, TestName = "BehindTheCamera")]
        [TestCase(-.01f, .5f, 100f, TestName = "OffTheLeft")]
        [TestCase(1.01f, .5f, 100f, TestName = "OffTheRight")]
        [TestCase(.5f, 1.01f, 100f, TestName = "OverTheTop")]
        [TestCase(.5f, -.01f, 100f, TestName = "UnderTheBottom")]
        [TestCase(float.NaN, .5f, 100f, TestName = "NoPlace")]
        public void APointOffThePictureHasNoLabel(float x, float y, float z) =>
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(x, y, z), new Vector2(80, 20), 1, Screen, Nothing, 0, out _), Is.False);

        [Test]
        public void ALabelIsNeverDrawnOverTheHud()
        {
            var minimap = new[] { new HudKeepOut(new Rect(800, 0, 200, 200), HudAvoidDir.Down) };
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.9f, .8f, 100), new Vector2(80, 20), 1, Screen, minimap, 1, out _), Is.False);
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.77f, .8f, 100), new Vector2(80, 20), 1, Screen, minimap, 1, out _), Is.False, "its edge under it");
            Assert.That(ModWorldLabelRules.TryPlace(new Vector3(.5f, .8f, 100), new Vector2(80, 20), 1, Screen, minimap, 1, out _), Is.True);
        }

        [Test]
        public void ALabelGetsSmallerWithTheDistanceButStaysReadable()
        {
            Assert.That(ModWorldLabelRules.ScaleAt(10), Is.EqualTo(1));
            Assert.That(ModWorldLabelRules.ScaleAt(ModWorldLabelRules.FullSizeDepth), Is.EqualTo(1));
            Assert.That(ModWorldLabelRules.ScaleAt(ModWorldLabelRules.FullSizeDepth * 1.25f), Is.EqualTo(.8f).Within(.001f));
            Assert.That(ModWorldLabelRules.ScaleAt(100000), Is.EqualTo(ModWorldLabelRules.SmallestScale));
        }

        // ---- the view ---------------------------------------------------------------------------------------------

        private static ModWorldLabel Label(string text, int room = 1, float x = .5f) =>
            new ModWorldLabel { ModId = "m", Room = room, World = new Vector3(x, .5f, 100), Text = text };

        [Test]
        public void TheViewDrawsTheRoomsLabelsAndForgetsRemovedOnes()
        {
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            var here = Label("Lulu"); var there = Label("Wakka", room: 2); var off = Label("Rikku", x: 3);
            host.WorldLabels.Add(here); host.WorldLabels.Add(there); host.WorldLabels.Add(off);
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            Assert.That(view.ShownLabels, Is.EqualTo(1));
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Lulu" }));
            view.Draw(2, 1, p => p, Screen, Nothing, 0);
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Wakka" }));
            view.Draw(1, 0, p => p, Screen, Nothing, 0);
            Assert.That(view.ShownLabels, Is.EqualTo(0), "none while the scene hides them");
            here.Text = "<b>Lulu</b>"; here.Look++;
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "<b>Lulu</b>" }), "a peer's name is text, not markup");
            host.WorldLabels.ClearMod("m");
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            Assert.That(view.ShownLabels, Is.EqualTo(0));
        }

        [TestCase("MAXWELL WOODWARD")]
        [TestCase("MOMMA")]
        [TestCase("iiiiiiii")]
        public void ALabelBesideTheHudDoesNotFlicker(string text)
        {
            // its real width is not the guess made before its first layout; at the HUD's edge the two disagree (review 1)
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            var label = Label(text);
            host.WorldLabels.Add(label);
            var hud = new[] { new HudKeepOut(new Rect(1000, 0, 280, 720), HudAvoidDir.Down) };
            var size = new Vector2(1280, 720);
            view.Draw(1, 1, p => p, size, hud, 1);
            panel.Root.Add(view.LayerForTest);
            int shownAt = 0, hiddenAt = 0;
            for (float x = 860; x <= 1000; x += 4)
            {
                label.World = new Vector3(x / size.x, .5f, 100);
                view.Draw(1, 1, p => p, size, hud, 1);
                panel.LayoutAt(1280, 720, 1);
                view.Draw(1, 1, p => p, size, hud, 1);
                int first = view.ShownLabels;
                for (int frame = 0; frame < 10; frame++)
                {
                    panel.LayoutAt(1280, 720, 1);
                    view.Draw(1, 1, p => p, size, hud, 1);
                    Assert.That(view.ShownLabels, Is.EqualTo(first), $"centre {x}, frame {frame}");
                }
                if (first == 1) shownAt++; else hiddenAt++;
            }
            Assert.That(shownAt, Is.GreaterThan(0));
            Assert.That(hiddenAt, Is.GreaterThan(0));
        }

        [Test]
        public void AHiddenLabelComesBackOnlyFourUnitsClearOfTheHud()
        {
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            var label = Label("Lulu");
            host.WorldLabels.Add(label);
            var hud = new[] { new HudKeepOut(new Rect(700, 0, 300, 500), HudAvoidDir.Down) };
            bool ShownAt(float x) { label.World = new Vector3(x / Screen.x, .5f, 100); view.Draw(1, 1, p => p, Screen, hud, 1); return view.ShownLabels == 1; }
            float edge = 0;
            for (float x = 600; x < 700 && ShownAt(x); x += .25f) edge = x; // the last place it is still shown at
            Assert.That(edge, Is.InRange(650, 699));
            Assert.That(ShownAt(edge), Is.False, "hidden: the place it was shown at is too near");
            Assert.That(ShownAt(edge - 3), Is.False);
            Assert.That(ShownAt(edge - 5), Is.True);
            Assert.That(ShownAt(edge), Is.True, "shown: it stays until it touches");
        }

        [Test]
        public void AChangedOrRemovedNeighbourDoesNotBlinkALabel()
        {
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            var first = Label("Lulu"); var second = Label("Wakka", x: .3f);
            host.WorldLabels.Add(first); host.WorldLabels.Add(second);
            var size = new Vector2(1280, 720);
            void Frame() { panel.LayoutAt(1280, 720, 1); view.Draw(1, 1, p => p, size, Nothing, 0); }
            view.Draw(1, 1, p => p, size, Nothing, 0);
            panel.Root.Add(view.LayerForTest);
            Frame(); Frame();
            Assert.That(view.ShownLabels, Is.EqualTo(2));
            second.Text = "Wakka 99"; second.Look++;
            Frame();
            Assert.That(view.ShownLabels, Is.EqualTo(2), "a new text is drawn at once");
            host.WorldLabels.Remove(first);
            Frame();
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Wakka 99" }), "it keeps its element when one before it goes");
        }

        /// <summary>Lane B617: a ping on one's own waypoint: both labels stand over the spot and can be read, the later one on top.</summary>
        [TestCase(.5f)]
        [TestCase(.505f)]
        public void LabelsOfOneSpotStandOverOneAnother(float x)
        {
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            host.WorldLabels.Add(Label("Your waypoint")); host.WorldLabels.Add(Label("Your ping", x: x)); host.WorldLabels.Add(Label("Lulu", x: .2f));
            var size = new Vector2(1280, 720);
            view.Draw(1, 1, p => p, size, Nothing, 0);
            panel.Root.Add(view.LayerForTest);
            for (int i = 0; i < 3; i++) { panel.LayoutAt(1280, 720, 1); view.Draw(1, 1, p => p, size, Nothing, 0); }
            Rect At(int i)
            {
                var root = view.LayerForTest[i];
                return new Rect(root.style.translate.value.x.value, root.style.translate.value.y.value, root.layout.width, root.layout.height);
            }
            Assert.That(view.ShownLabels, Is.EqualTo(3));
            Assert.That(At(0).yMax, Is.EqualTo(360 - ModWorldLabelRules.Lift).Within(.2f), "the first stays just over the spot");
            Assert.That(At(1).Overlaps(At(0)), Is.False, At(0) + " " + At(1));
            Assert.That(At(1).center.x, Is.EqualTo(x * size.x).Within(.2f), "over its own point, never beside it");
            Assert.That(At(0).yMin - At(1).yMax, Is.InRange(0f, 4f), "right on top of the first");
            Assert.That(At(2).yMax, Is.EqualTo(At(0).yMax).Within(.2f), "one that is clear of them is not moved");
        }

        /// <summary>Lane B617: a label that would only be raised into the HUD is not drawn; the one it stood on stays,
        /// and it comes back over its own point when that one goes.</summary>
        [Test]
        public void ALabelRaisedIntoTheHudIsNotDrawn()
        {
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            var waypoint = Label("Your waypoint");
            host.WorldLabels.Add(waypoint); host.WorldLabels.Add(Label("Your ping")); host.WorldLabels.Add(Label("Lulu", x: .2f));
            var size = new Vector2(1280, 720);
            var hud = Nothing;
            void Frame() { panel.LayoutAt(1280, 720, 1); view.Draw(1, 1, p => p, size, hud, hud.Length); }
            Rect At(int i)
            {
                var root = view.LayerForTest[i];
                return new Rect(root.style.translate.value.x.value, root.style.translate.value.y.value, root.layout.width, root.layout.height);
            }
            view.Draw(1, 1, p => p, size, hud, 0);
            panel.Root.Add(view.LayerForTest);
            Frame(); Frame(); Frame();
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Your waypoint", "Your ping", "Lulu" }));
            Rect low = At(0), raised = At(1);
            Assert.That(raised.yMax, Is.LessThan(low.yMin), "raised over the first");

            // a part of the HUD that the raised label lies half in, well clear of the first one
            hud = new[] { new HudKeepOut(new Rect(raised.x - 20, raised.yMin - 60, raised.width + 40, 60 + raised.height * .5f), HudAvoidDir.Down) };
            Assert.That(low.yMin - hud[0].Bounds.yMax, Is.GreaterThan(ModWorldLabelRules.HudHysteresis));
            for (int frame = 0; frame < 10; frame++)
            {
                Frame();
                Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Your waypoint", "Lulu" }), $"frame {frame}");
                Assert.That(view.ShownLabels, Is.EqualTo(2));
                Assert.That(view.LayerForTest[1].style.visibility.value, Is.EqualTo(Visibility.Hidden));
                Assert.That(At(0), Is.EqualTo(low), "the first does not move");
            }

            host.WorldLabels.Remove(waypoint);
            Frame();
            Assert.That(view.TextsForTest(), Is.EqualTo(new[] { "Your ping", "Lulu" }), "nothing raises it now");
        }

        /// <summary>A label moves nearly every frame: its element says so, or each move lays its vertices out again.</summary>
        [Test]
        public void ALabelsElementIsMadeToMove()
        {
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            host.WorldLabels.Add(Label("Lulu")); host.WorldLabels.Add(Label("Wakka"));
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            Assert.That(view.LayerForTest.childCount, Is.EqualTo(2));
            foreach (var root in view.LayerForTest.Children())
                Assert.That(root.usageHints & UsageHints.DynamicTransform, Is.EqualTo(UsageHints.DynamicTransform));
        }

        [Test]
        public void TheViewTakesNoPointer()
        {
            var host = new ModHost(null, new ModState(), null, () => 0);
            using var view = new ModWorldLabelsView(host);
            host.WorldLabels.Add(Label("Lulu"));
            view.Draw(1, 1, p => p, Screen, Nothing, 0);
            int seen = 0;
            void Walk(VisualElement e)
            {
                seen++;
                Assert.That(e.pickingMode, Is.EqualTo(PickingMode.Ignore), e.GetType().Name);
                if (e is Label l) Assert.That(l.enableRichText, Is.False);
                foreach (var c in e.Children()) Walk(c);
            }
            Walk(view.LayerForTest);
            Assert.That(seen, Is.GreaterThanOrEqualTo(4));
        }
    }

    public sealed partial class ModdingTests
    {
        [Test]
        public void Api62WorldLabelsAreMadeChangedAndRemoved()
        {
            _state.Map = 7;
            Write("labels", @"
                local l = ffxu.world.label{ x = 1, y = -2, z = 3, text = 'A name much longer than twenty-four letters', icon = 'player', color = 0x112233 }
                local other = ffxu.world.label{ x = 0, y = 0, z = 0, room = 9, icon = 'ping' }
                ffxu.on('update', function()
                    ffxu.log(l:set{ x = 5, text = ' two\nlines ', icon = false }, pcall(l.set, l, { x = 6, text = {} }), l:set{ size = 9 })
                end)
                ffxu.on('frame', function() ffxu.log(l:remove(), l:remove(), l:set{ x = 1 }) end)
            ", Toml("labels", 62));
            var host = Load();
            Assert.That(host.Find("labels").Running, Is.True, host.Find("labels").Error);
            Assert.That(host.WorldLabels.Labels.Count, Is.EqualTo(2));
            var l = host.WorldLabels.Labels[0];
            Assert.That(l.Text.Length, Is.EqualTo(ModHost.WorldLabelMaxLength));
            Assert.That(l.Text, Does.StartWith("A name much longer"));
            Assert.That((l.Icon, l.Rgb, l.Room, l.Field), Is.EqualTo((MarkerKind.OtherPlayer, 0x112233u, 7, new Vector3(1, -2, 3))));
            Assert.That(l.World, Is.EqualTo(GameStateView.FieldPoint(new Vector3(1, -2, 3))));
            Assert.That((host.WorldLabels.Labels[1].Room, host.WorldLabels.Labels[1].Text), Is.EqualTo((9, "")));

            host.Fire(ModEvent.Update);
            Assert.That((l.Text, l.Icon, l.Rgb, l.Size), Is.EqualTo(("two lines", MarkerKind.None, 0x112233u, 2f)), "what set names, and the rest kept");
            Assert.That(l.Field, Is.EqualTo(new Vector3(5, -2, 3)), "a spec with a mistake changed nothing");
            host.Fire(ModEvent.Frame, .016);
            Assert.That(LastLine(_services, "labels"), Does.StartWith("true").And.Contain("false").And.Contain("removed"));
            Assert.That(host.WorldLabels.Labels.Count, Is.EqualTo(1));
            host.UnloadAll();
            Assert.That(host.WorldLabels.Labels, Is.Empty, "a stopped mod's labels go");
        }

        [Test]
        public void Api62WorldLabelsAreThirtyTwoAModAndNoneForOlderMods()
        {
            _state.Map = 7;
            Write("many", @"
                local first, made, why = nil, 0, nil
                for i = 1, 33 do
                    local l, said = ffxu.world.label{ x = i, y = 0, z = 0, text = i }
                    if l then made = made + 1; first = first or l else why = said end
                end
                local freed = first:remove()
                ffxu.log(made, string.find(why, 'at most 32', 1, true) ~= nil, freed, ffxu.world.label{ x = 0, y = 0, z = 0, text = 'x' } ~= false)
            ", Toml("many", 62));
            Write("older", "ffxu.log(tostring(ffxu.world))", Toml("older", 57));
            var host = Load();
            Assert.That(host.Find("many").Running, Is.True, host.Find("many").Error);
            Assert.That(LastLine(_services, "many").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries), Is.EqualTo(new[] { "32", "true", "true", "true" }));
            Assert.That(host.WorldLabels.CountForMod("many"), Is.EqualTo(32));
            Assert.That(LastLine(_services, "older"), Is.EqualTo("nil"));
            host.UnloadAll();
        }

        [TestCase(-1)]
        [TestCase(0)]
        public void Api62ALabelWithoutARoomIsRefusedWhileNoRoomIsKnown(int map)
        {
            _state.Map = map;
            Write("early", @"
                local l, why = ffxu.world.label{ x = 0, y = 0, z = 0, text = 'x' }
                local named = ffxu.world.label{ x = 0, y = 0, z = 0, text = 'x', room = 7 }
                ffxu.log(tostring(l), string.find(tostring(why), ""room not known yet"", 1, true) ~= nil, named ~= false)
            ", Toml("early", 62));
            var host = Load();
            Assert.That(host.Find("early").Running, Is.True, host.Find("early").Error);
            Assert.That(LastLine(_services, "early").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries), Is.EqualTo(new[] { "false", "true", "true" }));
            Assert.That(host.WorldLabels.Labels.Count, Is.EqualTo(1), "it takes none of the mod's 32");
            host.UnloadAll();
        }

        [Test]
        public void Api62WorldLabelsRefuseABadSpec()
        {
            _state.Map = 7;
            Write("bad", @"
                local base = { x = 0, y = 0, z = 0, text = 'x' }
                local n = 0
                local function bad(key, value)
                    local s = {}
                    for k, v in pairs(base) do s[k] = v end
                    s[key] = value
                    local ok, why = pcall(ffxu.world.label, s)
                    if not ok and string.find(why, ""'"" .. key .. ""'"", 1, true) then n = n + 1 end
                end
                bad('x', 0/0) bad('x', 1e39) bad('z', -1e39) bad('y', '1') bad('z', false) bad('room', 1.5) bad('room', 70000) bad('text', {}) bad('text', '') bad('icon', 'sword') bad('size', 1/0) bad('color', -1)
                ffxu.log(n, pcall(ffxu.world.label), pcall(ffxu.world.label, 'x'))
            ", Toml("bad", 62));
            var host = Load();
            Assert.That(host.Find("bad").Running, Is.True, host.Find("bad").Error);
            Assert.That(LastLine(_services, "bad"), Does.StartWith("12").And.Contain("false"));
            Assert.That(host.WorldLabels.Labels, Is.Empty);
            host.UnloadAll();
        }

        [Test]
        public void Api62ALabelKeepsClearOfAModsHudGroup()
        {
            _state.Battle = true; // the group shows in a battle; only its rect matters here
            Write("hud", @"
                ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 900, height = 120, visible = true })
                ffxu.draw.bar('b', { group = 'g', y = 40, height = 22, hp = 5, max_hp = 6, value = 0.5 })
            ", Toml("hud", 62));
            var host = Load();
            Assert.That(host.Find("hud").Running, Is.True, host.Find("hud").Error);
            var hud = new ModHudView(host);
            hud.AttachForTest(new VisualElement(), 1280, 720);
            hud.SyncAndConsumeForTest(1, true);
            for (int f = 1; f <= 10; f++) hud.TickDrawForTest(1 + f * .2, 1280, 720, true);

            using var view = new ModWorldLabelsView(host);
            Assert.That(view.CollectKeepOuts(hud.RootLayerForTest, null, null), Is.EqualTo(0));
            int keep = view.CollectKeepOuts(hud.RootLayerForTest, null, hud);
            Assert.That(keep, Is.GreaterThanOrEqualTo(1), "the group's rect");
            var over = view.KeepOutsForTest[0].Bounds.center;
            var size = new Vector2(1280, 720);
            host.WorldLabels.Add(new ModWorldLabel { ModId = "hud", Room = 1, World = new Vector3(over.x / size.x, 0, 100), Text = "Lulu" });
            view.Draw(1, 1, p => new Vector3(p.x, 1 - over.y / size.y, p.z), size, view.KeepOutsForTest, keep);
            Assert.That(view.ShownLabels, Is.EqualTo(0), "over the group");
            view.Draw(1, 1, p => new Vector3(p.x, .1f, p.z), size, view.KeepOutsForTest, keep);
            Assert.That(view.ShownLabels, Is.EqualTo(1), "well below it");
            host.UnloadAll();
        }

        [Test]
        public void Api62TheDocsExampleRuns()
        {
            string docs = "";
            // tools/unity.sh runs the tests in a mirror under .scratch, so the repository's root is at no fixed depth
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null && docs == ""; dir = dir.Parent)
            {
                string file = Path.Combine(dir.FullName, "docs", "modding.md");
                if (File.Exists(file)) docs = File.ReadAllText(file).Replace("\r\n", "\n");
            }
            int at = docs.IndexOf("<!-- ModWorldMarks tests run this block", StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThan(0), "docs/modding.md lost the marks example");
            int from = docs.IndexOf("```lua\n", at, StringComparison.Ordinal) + 7;
            _state.Map = -1; // as at a normal start: mods load before the game was read
            Write("docs62", docs.Substring(from, docs.IndexOf("\n```", from, StringComparison.Ordinal) - from), Toml("docs62", 62));
            var host = Load();
            Assert.That(host.Find("docs62").Running, Is.True, host.Find("docs62").Error);
            _state.Map = 69;
            host.Fire(ModEvent.RoomEnter, 69, 0, "Besaid");
            Assert.That(host.Find("docs62").Running, Is.True, host.Find("docs62").Error);
            Assert.That(host.Markers.CountForMod("docs62"), Is.EqualTo(2));
            Assert.That(host.WorldLabels.CountForMod("docs62"), Is.EqualTo(1));
            Assert.That(host.WorldLabels.Labels[0].Room, Is.EqualTo(69));
            host.UnloadAll();
        }
    }
}
