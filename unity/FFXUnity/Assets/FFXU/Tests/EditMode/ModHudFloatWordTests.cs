// FFXU (lane B412, capture-float): EditMode tests for float words in the HUD view (mod API 32): the word condenses over
// the middle of its battler, follows it, holds its place when the battler is gone, ends on time and when its mod
// stops; the three styles draw what they should; nothing allocates while none plays or while one does.
// Lane B452: through the runtime, a word over a battler that left the screen within the last second starts where the
// battler was last drawn, and is dropped after that. The place is the battler's own: not another kind of fiend listed
// under its number since, and nothing once a new battle begins or the room changes (its review).
// Lane B478: a word outlives its battle (it plays on over the results, and one is taken for 2.5 s after battle_end),
// and a battle that ends keeps its places.
// Lane B472: the next battle ends that word, with or without a frame out of battle between the two, and another
// monster in a word's slot ends it too.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public class ModHudFloatWordTests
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

        private const float W = 1280f, H = 720f;
        /// <summary>The game's safe area, one of UiOrder's two game-UI anchors (SafeArea.Name).</summary>
        private const string GameUiLayer = "ui-safe";
        private ModState _hostState;
        /// <summary>The HUD's scale at 720 px high (its reference is 1080p).</summary>
        private const float S = 720f / 1080f;
        private const float HeadY = 300f, CentreX = 640f, CentreY = 420f, Reach = 120f;

        private string _tempDir, _modsDir, _bundledDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-float-word-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_tempDir, "mods");
            _bundledDir = Path.Combine(_tempDir, "bundled");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_bundledDir);
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        /// <summary>
        /// A host whose one mod (API 32) counts its updates in <c>n</c> and runs <paramref name="body"/> on each.
        /// </summary>
        private ModHost HostWith(string body)
        {
            string dir = Path.Combine(_modsDir, "words");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"), "id = \"words\"\nname = \"words\"\nversion = \"1.0.0\"\napi = 32\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"),
                "local n = 0\nffxu.on('update', function()\n  n = n + 1\n  " + body + "\nend)\n");
            // In a battle: a word plays over a battler in one, and ffxu.float_word answers false outside one
            _hostState = new ModState { Battle = true };
            var host = new ModHost(new FakeServices(), _hostState);
            host.LoadAll(_modsDir, _bundledDir);
            Assert.That(host.Find("words").Running, Is.True, host.Find("words").Error);
            return host;
        }

        /// <summary><paramref name="calls"/> on the mod's first update only.</summary>
        private static string Once(string calls) => "if n == 1 then " + calls + " end";

        private const string Hold = "{ duration = 6 }";

        /// <summary>
        /// A view over one such mod, on a 1280x720 canvas, with every battler drawn where <see cref="Point"/> says
        /// (<see cref="OnScreen"/> false: not drawn). Its first update has run and the frame after it has been drawn, so
        /// a word the mod floated then has just started (age 0).
        /// </summary>
        private sealed class Rig : IDisposable
        {
            internal readonly ModHost Host;
            internal readonly ModHudView View;
            internal HudBattlerPoints Point = new HudBattlerPoints
            { HeadX = CentreX, HeadY = HeadY, CentreX = CentreX, CentreY = CentreY, Reach = Reach, Depth = 10f };
            internal bool OnScreen;
            internal double T = 1.0, Start;
            /// <summary>Where each battler is drawn, when not the one <see cref="Point"/>.</summary>
            internal Func<int, HudBattlerPoints> Place;

            internal Rig(ModHudFloatWordTests test, string body, bool onScreen = true, VisualElement root = null)
            {
                OnScreen = onScreen;
                Host = test.HostWith(body);
                View = new ModHudView(Host);
                View.AttachForTest(root ?? new VisualElement(), W, H);
                View.BattlerPointsForTest = (int b, float w, float h, out HudBattlerPoints pt) =>
                {
                    pt = Place != null ? Place(b) : Point;
                    return OnScreen;
                };
                Host.Fire(ModEvent.Update);
                Tick();
                Start = T;
            }

            /// <summary>One frame (1/60 s later by default).</summary>
            internal void Tick(double dt = 1.0 / 60.0, bool battle = true)
            {
                T += dt;
                View.TickDrawForTest(T, W, H, battle);
            }

            /// <summary>Draws to <paramref name="age"/> seconds after the rig's first frame.</summary>
            internal void To(double age)
            {
                while (T < Start + age - 1e-9) Tick();
            }

            /// <summary>The mod's next update.</summary>
            internal void Update() => Host.Fire(ModEvent.Update);

            internal bool Letter(char c, out Label fill, out VisualElement box) =>
                View.TryGetActiveLabelForTest(c.ToString(), false, out _, out fill, out box);

            /// <summary>How many different letters of <paramref name="word"/> are down this frame.</summary>
            internal int Letters(string word)
            {
                int n = 0;
                foreach (char c in word) if (View.TryGetActiveLabelForTest(c.ToString(), false, out _, out _, out _)) n++;
                return n;
            }

            public void Dispose() => View.Dispose();
        }

        private static float X(VisualElement box) => box.style.translate.value.x.value;
        private static float Y(VisualElement box) => box.style.translate.value.y.value;

        /// <summary>Where the first letter of a settled word starts: the word is centred on <paramref name="cx"/>.</summary>
        private static float LeftOf(string word, float size, float spacing, float unit, float cx)
        {
            int n = word.Length;
            var em = new float[n];
            var xs = new float[n];
            for (int i = 0; i < n; i++) em[i] = HudGeom.CinzelAdvanceEm(word[i]);
            float font = size * unit;
            return cx - HudWordLayout.Layout(em, n, font, 1f, spacing * font, xs) * 0.5f;
        }

        private const float Settled = HudFloatWordAnim.WordInAt + HudFloatWordAnim.WordInSec + 0.05f;

        // ---- where the word is, and how long it lasts ----------------------------------------------------------------

        [Test]
        public void FloatWordCondensesOverTheMiddleOfItsBattlerAndEnds()
        {
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'Captured', { duration = 1.0 })"));
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1));
            Assert.That(rig.Host.HudWords.Count, Is.EqualTo(0), "the view took the queued word");
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(0), "nothing is drawn before the word starts to condense");
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var info), Is.True);
            Assert.That(info.Text, Is.EqualTo("CAPTURED"), "upper case as given to the canvas");
            Assert.That((info.X, info.Y, info.Reach), Is.EqualTo((CentreX, CentreY, Reach)), "over the fiend's middle");

            rig.To(Settled);
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(8), "every letter of the word is down");
            Assert.That(rig.Letter('C', out _, out var first), Is.True);
            Assert.That(rig.Letter('D', out _, out var last), Is.True);
            Assert.That(X(first), Is.EqualTo(LeftOf("CAPTURED", 30f, 0.18f, S, CentreX)).Within(0.05f), "the word is centred on the fiend");
            Assert.That(X(last), Is.GreaterThan(X(first)), "letters run left to right");
            Assert.That(Y(first), Is.EqualTo(CentreY - 0.57f * 30f * S).Within(0.05f), "the capitals' middle is the fiend's middle");

            rig.To(HudFloatWordAnim.TotalSec(1.0f) + 0.1);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0), "the word is gone when its time is up");
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(0));
        }

        [Test]
        public void FloatWordIsDroppedWhenItsBattlerIsNotOnScreen()
        {
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")"), onScreen: false);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0), "there is nothing to float over");
            Assert.That(rig.Host.HudWords.Count, Is.EqualTo(0), "and the word is not kept for later");
            Assert.That((rig.View.FloatWordsStarted, rig.View.FloatWordsDropped), Is.EqualTo((0, 1)), "counted as dropped, for the live check");
            rig.OnScreen = true;
            rig.To(1.0);
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(0));
        }

        [Test]
        public void WordCountsTellAStartedWordFromADroppedOne()
        {
            string body = "if n <= 2 then ffxu.float_word(20, 'CAPTURED', " + Hold + ") elseif n == 3 then ffxu.float_word(21, 'CAPTURED', " + Hold + ") end";
            using (var rig = new Rig(this, body))
            {
                Assert.That((rig.View.FloatWordsStarted, rig.View.FloatWordsDropped), Is.EqualTo((1, 0)));
                rig.Update();
                rig.Tick(); // the same mod's word for the same battler starts again in its old slot
                Assert.That((rig.View.FloatWordsStarted, rig.View.FloatWordsDropped, rig.View.LiveFloatWordCount), Is.EqualTo((2, 0, 1)));
                rig.OnScreen = false;
                rig.Update();
                rig.Tick(); // battler 21 is not drawn now: its word is dropped
                Assert.That((rig.View.FloatWordsStarted, rig.View.FloatWordsDropped, rig.View.LiveFloatWordCount), Is.EqualTo((2, 1, 1)), "a dropped word ends nothing that plays");
            }
            using (var later = new Rig(this, body))
                Assert.That((later.View.FloatWordsStarted, later.View.FloatWordsDropped), Is.EqualTo((1, 0)), "a new view counts from zero");
        }

        [Test]
        public void HudViewStaysWhileAnythingNeedsItAndAWordsOnlyViewGoesAfterTheLastWord()
        {
            // Anything a mod shows, or a word waiting, asks for the view
            Assert.That(ModRuntime.HudViewWanted(0, 0, 0), Is.False, "nothing: no view");
            Assert.That(ModRuntime.HudViewWanted(1, 0, 0), Is.True, "a HUD group");
            Assert.That(ModRuntime.HudViewWanted(0, 1, 0), Is.True, "a badge");
            Assert.That(ModRuntime.HudViewWanted(0, 0, 1), Is.True, "a word waiting");

            // The words-only view: it goes when nothing waits and nothing is on screen, and never before
            Assert.That(ModRuntime.HudViewForWordsMayGo(0, 0, 0, transient: false), Is.True);
            Assert.That(ModRuntime.HudViewForWordsMayGo(0, 0, 1, transient: false), Is.False, "a word still waiting");
            Assert.That(ModRuntime.HudViewForWordsMayGo(0, 0, 0, transient: true), Is.False, "a word playing, a float outliving its bar, a fading group");
            // A group or a badge that arrived since keeps the view, like any other's
            Assert.That(ModRuntime.HudViewForWordsMayGo(1, 0, 0, transient: false), Is.False);
            Assert.That(ModRuntime.HudViewForWordsMayGo(0, 1, 0, transient: false), Is.False);
        }

        [Test]
        public void AHudViewMadeForWordsStaysOnceAGroupOrABadgeHasUsedIt()
        {
            // A view made only for float words goes once nothing needs it
            bool forWords = true;
            Assert.That(ModRuntime.HudViewGoes(true, ref forWords, 0, 0, 0, transient: true), Is.False, "a word playing");
            Assert.That(ModRuntime.HudViewGoes(true, ref forWords, 0, 0, 1, transient: false), Is.False, "a word waiting");
            Assert.That(forWords, Is.True, "nothing else has used the view yet");

            // Once a HUD group or a badge has used it, it is a view like any other's: it stays, as before float words
            Assert.That(ModRuntime.HudViewGoes(true, ref forWords, 1, 0, 0, transient: false), Is.False);
            Assert.That(ModRuntime.HudViewGoes(true, ref forWords, 0, 1, 0, transient: false), Is.False);
            Assert.That(ModRuntime.HudViewGoes(true, ref forWords, 0, 0, 0, transient: false), Is.False,
                "not thrown away when the group and the badge are gone, to be made again for the next");
            Assert.That(forWords, Is.False);

            // Only a view there is, and only one made for words alone, can go
            bool plain = false;
            Assert.That(ModRuntime.HudViewGoes(true, ref plain, 0, 0, 0, transient: false), Is.False, "never made for words only");
            bool gone = true;
            Assert.That(ModRuntime.HudViewGoes(false, ref gone, 0, 0, 0, transient: false), Is.False, "no view to go");
            bool words = true;
            Assert.That(ModRuntime.HudViewGoes(true, ref words, 0, 0, 0, transient: false), Is.True, "nothing needs it: it goes");
        }

        [Test]
        public void FloatWordFollowsItsBattlerWhileItIsDrawnThenHoldsItsLastPlace()
        {
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")"));
            rig.To(0.20);
            rig.Point = new HudBattlerPoints { HeadX = 760f, HeadY = HeadY, CentreX = 760f, CentreY = CentreY, Reach = Reach, Depth = 10f };
            rig.To(0.50);
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var moved), Is.True);
            Assert.That(moved.X, Is.GreaterThan(CentreX + 40f).And.LessThan(760f), "the word eases after its battler, a step behind");
            Assert.That(moved.Y, Is.EqualTo(CentreY).Within(0.01f));

            // The battler is gone (its death is over): the word stays where it last was
            rig.OnScreen = false;
            float held = moved.X;
            rig.To(1.5);
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var still), Is.True);
            Assert.That(still.X, Is.EqualTo(held).Within(0.01f), "no jump when the battler vanishes");
        }

        [Test]
        public void FloatWordHeadAnchorAndOffsetsMoveTheWord()
        {
            using (var head = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { anchor = 'head' })")))
            {
                Assert.That(head.View.TryGetLiveFloatWord("words", 20, head.T, out var atHead), Is.True);
                Assert.That((atHead.X, atHead.Y), Is.EqualTo((CentreX, HeadY)), "over the fiend's head instead");
            }
            using (var off = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { x = 100, y = -50, scale = 2 })")))
            {
                off.To(Settled);
                float unit = S * 2f;
                float cx = CentreX + 100f * unit, cy = CentreY - 50f * unit;
                Assert.That(off.Letter('C', out _, out var first), Is.True);
                Assert.That(X(first), Is.EqualTo(LeftOf("CAPTURED", 30f, 0.18f, unit, cx)).Within(0.05f), "the offset moves the word, the scale grows it");
                Assert.That(Y(first), Is.EqualTo(cy - 0.57f * 30f * unit).Within(0.05f));
            }
        }

        [Test]
        public void FloatWordRisesAsItFades()
        {
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { duration = 0.5, rise = 100 })"));
            rig.To(Settled);
            Assert.That(rig.Letter('C', out _, out var before), Is.True);
            float y0 = Y(before);
            Assert.That(before.style.opacity.value, Is.EqualTo(1f).Within(0.01f));
            rig.To(HudFloatWordAnim.HoldEnd(0.5f) + HudFloatWordAnim.FadeSec * 0.5);
            Assert.That(rig.Letter('C', out _, out var after), Is.True);
            Assert.That(Y(after), Is.LessThan(y0 - 20f), "the word lifts as it goes");
            Assert.That(after.style.opacity.value, Is.InRange(0.3f, 0.7f), "half way through its rise it is half faded");
            rig.To(HudFloatWordAnim.TotalSec(0.5f) + 0.05);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0));
        }

        [Test]
        public void TwoWordsAtOnceKeepTheirOwnLettersAndANewOneForABattlerReplacesTheOld()
        {
            string body = "if n == 1 then ffxu.float_word(20, 'CAPTURED', " + Hold + ") ffxu.float_word(21, 'STOLEN', " + Hold + ")"
                + " elseif n == 2 then ffxu.float_word(20, 'TAKEN', " + Hold + ") end";
            using var rig = new Rig(this, body);
            rig.Place = b => new HudBattlerPoints
            { HeadX = b == 20 ? 420f : 860f, HeadY = HeadY, CentreX = b == 20 ? 420f : 860f, CentreY = CentreY, Reach = Reach, Depth = 10f };
            // The words started over the default point; while their fiends are drawn they follow them
            rig.To(HudFloatWordAnim.TrackSec + 0.1);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(2));
            Assert.That(rig.View.TryGetLiveFloatWord("words", 21, rig.T, out var stolen), Is.True);
            Assert.That(stolen.Text, Is.EqualTo("STOLEN"));
            Assert.That(rig.Letter('C', out _, out var c), Is.True);
            Assert.That(X(c), Is.EqualTo(LeftOf("CAPTURED", 30f, 0.18f, S, 420f)).Within(0.5f), "CAPTURED over its fiend");
            Assert.That(rig.Letter('S', out _, out var s), Is.True);
            Assert.That(X(s), Is.EqualTo(LeftOf("STOLEN", 30f, 0.18f, S, 860f)).Within(0.5f), "STOLEN over the other");

            rig.Update();
            rig.To(rig.T - rig.Start + 0.5);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(2), "the new word for battler 20 took the old one's place");
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var taken), Is.True);
            Assert.That(taken.Text, Is.EqualTo("TAKEN"));
            Assert.That(rig.Letters("TAKEN"), Is.EqualTo(5));
            Assert.That(rig.Letters("STOLEN"), Is.EqualTo(6));
        }

        [Test]
        public void AWordOutlivesItsBattleAndEndsWhenItsModStopsOrClears()
        {
            using (var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")")))
            {
                rig.To(0.5);
                Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1));
                rig.Host.Fire(ModEvent.BattleEnd);
                rig.Tick(battle: false);
                Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1), "lane B478: a word outlives its battle");
            }
            using (var stopped = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")")))
            {
                stopped.Host.SetEnabled("words", false);
                stopped.Tick();
                Assert.That(stopped.View.LiveFloatWordCount, Is.EqualTo(0), "a stopped mod's word goes with it");
            }
            using (var cleared = new Rig(this, "if n == 1 then ffxu.float_word(20, 'CAPTURED', " + Hold + ") elseif n == 2 then ffxu.draw.clear() end"))
            {
                cleared.To(0.5);
                Assert.That(cleared.View.LiveFloatWordCount, Is.EqualTo(1));
                cleared.Update();
                cleared.Tick();
                Assert.That(cleared.View.LiveFloatWordCount, Is.EqualTo(0), "ffxu.draw.clear() takes the word with the rest of the mod's HUD");
            }
        }

        [Test]
        public void FloatWordEndsWhenItsModIsReloadedAndTheNewModFloatsItsOwn()
        {
            // A reload mid-float: the old mod's word goes with it, and the mod, run from its start, floats a new one
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")"));
            rig.To(0.5);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1));
            var again = rig.Host.Reload("words");
            Assert.That(again.Running, Is.True, again.Error);
            rig.Tick();
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0), "the reloaded mod is a new mod: the old word was not its");
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(0), "and nothing of the old word is drawn");
            rig.Update();
            rig.Tick();
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var word), Is.True, "the new mod floats its own word");
            Assert.That(word.Text, Is.EqualTo("CAPTURED"));
        }

        // ---- the styles ----------------------------------------------------------------------------------------------

        [Test]
        public void RingNetAndPlainDrawTheirOwnGeometry()
        {
            // 0.20 s in the seal is closing and the word has begun to condense, so its glow (one 32-segment fan) is
            // behind it in every style. Plain draws that and nothing else before the seal.
            using (var plain = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { style = 'plain' })")))
            {
                plain.To(0.20);
                Assert.That((plain.View.MainVertexCount, plain.View.FrontVertexCount), Is.EqualTo((33, 0)), "plain: the word's glow, no ring, no net");
                plain.To(HudFloatWordAnim.SealSec + 0.05);
                Assert.That(plain.View.FrontVertexCount, Is.EqualTo(3 * 9), "then the first three motes rise off the seal's rim");
                Assert.That(plain.View.MainVertexCount, Is.EqualTo(66), "and its bloom joins the glow behind the word");
            }
            using (var ring = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED')")))
            {
                ring.To(0.20);
                Assert.That(ring.View.MainVertexCount, Is.EqualTo(33 + 2 * 48 * 4), "the ring closes behind the word: two 48-segment ellipses and the glow");
                Assert.That(ring.View.FrontVertexCount, Is.EqualTo(0), "the ring draws nothing in front of the labels");
            }
            using (var net = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { style = 'net' })")))
            {
                net.To(0.20);
                Assert.That(net.View.FrontVertexCount, Is.EqualTo(14 * 4), "the lattice is 14 lines over the fiend, in front of the labels");
                Assert.That(net.View.MainVertexCount, Is.EqualTo(33), "behind the word only its glow: the net has no ring");
            }
        }

        [Test]
        public void GlowOffLeavesOnlyTheWord()
        {
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', { glow = 0 })"));
            rig.To(HudFloatWordAnim.SealSec + 0.1);
            Assert.That((rig.View.MainVertexCount, rig.View.FrontVertexCount), Is.EqualTo((0, 0)), "no ring, no glow, no motes");
            rig.To(Settled);
            Assert.That((rig.View.MainVertexCount, rig.View.FrontVertexCount), Is.EqualTo((0, 0)));
            Assert.That(rig.Letters("CAPTURED"), Is.EqualTo(8), "the word itself still plays");
        }

        // ---- no allocation -------------------------------------------------------------------------------------------

        [Test]
        public void FloatWordsAllocateNothingWhileIdleOrPlaying()
        {
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            using (var idle = new Rig(this, Once("")))
            {
                idle.To(0.2);
                long idleAlloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++) idle.Tick();
                    return AllocCounter.Since(before);
                });
                Assert.That(idleAlloc, Is.EqualTo(0), $"120 frames with no word must allocate 0 bytes (allocated {idleAlloc} B)");
            }

            // The mod floats a word on every odd update. Each window: two updates (one of them floats), then 120 frames
            // (2 s) of a 6 s word from its first frame: the ring closing, the seal, the motes, the word condensing, its hold.
            string body = "if n % 2 == 1 then ffxu.float_word(20, 'CAPTURED', " + Hold + ") end";
            // LeastBytes counts whatever a lazy path first used inside the window takes, so what a view's first word costs
            // it once is read in a window of its own (logged, not judged) before the windows that must read 0.
            // The two updates are the setup, outside the gate (lane B562 review): inside the window's lambda before the
            // counter is read, whatever they make is this thread's allocation there, and another thread's bytes inside
            // the window are then answered as its own.
            long Window(Rig rig) => Allocations.LeastBytes(() => { rig.Update(); rig.Update(); }, () =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 120; f++) rig.Tick();
                return AllocCounter.Since(before);
            });
            using var play = new Rig(this, body);
            long firstWord = Window(play);
            using (var other = new Rig(this, body))
                TestContext.WriteLine($"float word: the first view's first word took {firstWord} B in its first 120 frames; "
                    + $"a second view's first word, after that, took {Window(other)} B");
            long playAlloc = Allocations.LeastBytes(() => { play.Update(); play.Update(); }, () =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 120; f++) play.Tick();
                return AllocCounter.Since(before);
            });
            Assert.That(play.View.LiveFloatWordCount, Is.EqualTo(1));
            Assert.That(playAlloc, Is.EqualTo(0), $"120 frames with a word playing must allocate 0 bytes (allocated {playAlloc} B)");
            Assert.That(play.View.LiveFloatWordCount, Is.EqualTo(1), "the word is still playing after the window");
        }

        [Test]
        public void AWholeShortWordAllocatesNothingOnAViewThatHasPlayedOne()
        {
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            // The window above is a long word's first 2 s. This one is a whole word each time, on a view that has played
            // it before: the seal, the hold, the fade and the rise, the frame its last letter goes, then idle frames.
            const string body = "if n % 2 == 1 then ffxu.float_word(20, 'CAPTURED', { duration = 0.2, style = 'net' }) end";
            long Window(Rig rig) => Allocations.LeastBytes(() => { rig.Update(); rig.Update(); }, () =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 120; f++) rig.Tick();
                return AllocCounter.Since(before);
            });
            using var play = new Rig(this, body);
            TestContext.WriteLine($"float word: a short word's first 120 frames on a new view took {Window(play)} B");
            int before = play.View.FloatWordsStarted;
            long whole = Window(play);
            Assert.That(play.View.FloatWordsStarted, Is.GreaterThan(before), "each window played a word");
            Assert.That(play.View.LiveFloatWordCount, Is.EqualTo(0), "and the word has ended in the window");
            Assert.That(whole, Is.EqualTo(0), $"a whole word from its start past its end must allocate 0 bytes (allocated {whole} B)");
        }

        [Test]
        public void AWordWhoseBattlerVanishesMidPlayKeepsItsPlaceAndAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            // A captured fiend leaves the list while its word still plays: from then on the follow finds nothing
            using var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED', " + Hold + ")"));
            rig.To(0.3);
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var followed), Is.True);
            rig.OnScreen = false;
            long gone = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 120; f++) rig.Tick();
                return AllocCounter.Since(before);
            });
            Assert.That(rig.View.TryGetLiveFloatWord("words", 20, rig.T, out var held), Is.True, "the word plays on");
            Assert.That((held.X, held.Y), Is.EqualTo((followed.X, followed.Y)), "where its battler last was: no jump");
            Assert.That(gone, Is.EqualTo(0), $"120 frames with the battler gone must allocate 0 bytes (allocated {gone} B)");
        }

        // ---- the pieces ----------------------------------------------------------------------------------------------

        [Test]
        public void TrackedWordLayoutSpacesLettersByTheirAdvances()
        {
            // OVERKILL's own advances (B338): the layout is the one its word always had
            const string word = "OVERKILL";
            var em = new float[word.Length];
            var xs = new float[word.Length];
            for (int i = 0; i < word.Length; i++) em[i] = HudGeom.CinzelAdvanceEm(word[i]);
            float width = HudWordLayout.Layout(em, word.Length, 30f, 1f, 2f, xs);
            Assert.That(xs[0], Is.EqualTo(0f));
            Assert.That(width, Is.EqualTo(xs[word.Length - 1] + em[word.Length - 1] * 30f).Within(1e-4f), "no tracking after the last letter");
            for (int i = 1; i < word.Length; i++)
                Assert.That(xs[i] - xs[i - 1], Is.EqualTo(em[i - 1] * 30f + 2f).Within(1e-4f), $"letter {i}");

            Assert.That(HudGeom.CinzelAdvanceEm('W'), Is.EqualTo(0.97f), "the measured table");
            Assert.That(HudGeom.CinzelAdvanceEm('I'), Is.EqualTo(0.39f));
            Assert.That(HudGeom.CinzelAdvanceEm(' '), Is.EqualTo(0.25f));
            Assert.That(HudGeom.CinzelAdvanceEm('a'), Is.EqualTo(0.72f * 0.92f).Within(1e-6f), "lower case is the capital's, a little narrower");
            Assert.That(ReferenceEquals(HudWordLayout.Glyph('A'), HudWordLayout.Glyph('A')), Is.True, "a letter's string is kept, not made again");
        }

        [Test]
        public void FloatWordTimingClosesAtBothEndsAndOnlyDims()
        {
            foreach (float duration in new[] { 0.2f, 0.9f, 6f })
            {
                void At(float t, out float a, out float k, out float spread, out float heat, out float rise) =>
                    HudFloatWordAnim.Word(t, duration, out a, out k, out spread, out heat, out rise);

                At(-1f, out var a, out var k, out var spread, out var heat, out var rise);
                Assert.That((a, k, spread, heat, rise), Is.EqualTo((0f, 1.30f, 2.30f, 1f, 0f)), "before the word starts");
                At(HudFloatWordAnim.WordInAt + HudFloatWordAnim.WordInSec - 0.001f, out a, out k, out spread, out heat, out rise);
                Assert.That((k, spread, rise), Is.EqualTo((1f, 1f, 0f)), "settled and holding");
                Assert.That(a, Is.EqualTo(1f).Within(1e-4f), "full");
                Assert.That(heat, Is.EqualTo(0f).Within(1e-4f), "cooled to its colour");

                float last = 1f;
                for (float t = HudFloatWordAnim.HoldEnd(duration); t < HudFloatWordAnim.TotalSec(duration); t += 1f / 240f)
                {
                    At(t, out a, out k, out spread, out heat, out rise);
                    Assert.That(a, Is.LessThanOrEqualTo(last + 1e-5f), $"t={t}: the fade only ever dims");
                    Assert.That(rise, Is.InRange(0f, 1f));
                    last = a;
                }
                At(HudFloatWordAnim.TotalSec(duration), out a, out k, out spread, out heat, out rise);
                Assert.That((a, rise), Is.EqualTo((0f, 1f)), "gone at the end");
                foreach (float t in new[] { -100f, 0f, 0.05f, 0.3f, 1000f })
                {
                    At(t, out a, out k, out spread, out heat, out rise);
                    Assert.That(float.IsNaN(a) || float.IsNaN(k) || float.IsNaN(spread) || float.IsNaN(heat) || float.IsNaN(rise), Is.False, $"t={t}");
                }
            }
            Assert.That(HudFloatWordAnim.Bloom(0f), Is.EqualTo(0f));
            Assert.That(HudFloatWordAnim.Bloom(HudFloatWordAnim.SealSec), Is.InRange(0.7f, 0.9f), "rising as the seal lands");
            Assert.That(HudFloatWordAnim.Bloom(HudFloatWordAnim.SealSec + 0.04f), Is.GreaterThan(0.98f), "at its most just after");
            Assert.That(HudFloatWordAnim.Bloom(HudFloatWordAnim.SealSec + 0.95f), Is.EqualTo(0f));
            Assert.That(HudFloatWordAnim.Closing(0f), Is.EqualTo(0f));
            Assert.That(HudFloatWordAnim.Closing(HudFloatWordAnim.SealSec * 0.5f), Is.EqualTo(0.5f));
        }

        [Test]
        public void BattlerCentreSitsALittleBelowHalfWayAndFallsBackToTheHead()
        {
            ModRuntime.BattlerCentre(600f, 200f, true, 640f, 500f, out float x, out float y, out float reach);
            Assert.That(x, Is.EqualTo(620f));
            Assert.That(y, Is.EqualTo(200f + 300f * 0.56f).Within(1e-3f), "56% of the way from the head to the feet");
            Assert.That(reach, Is.EqualTo(150f), "half the drawn height");
            ModRuntime.BattlerCentre(600f, 200f, false, 640f, 500f, out x, out y, out reach);
            Assert.That((x, y, reach), Is.EqualTo((600f, 200f, 0f)), "no root drawn: the head, and the caller's default reach");
            ModRuntime.BattlerCentre(600f, 200f, true, 640f, 190f, out x, out y, out reach);
            Assert.That((x, y, reach), Is.EqualTo((600f, 200f, 0f)), "a root that is not below the head is no body to measure");
        }

        // ---- lane B452: a word over a battler that has just left the screen ----------------------------------------

        /// <summary>Where battler 20 was last drawn on the test canvas: its head at (700, 240), its feet at (700, 600).</summary>
        private static ModRuntime.SmoothHeadCache LastPlace() => new ModRuntime.SmoothHeadCache
        {
            Valid = true, X = 700f / W, Y = 240f / H, Depth = 39.6f, HasBody = true, BodyX = 700f / W, BodyY = (H - 600f) / H,
        };

        /// <summary>
        /// The runtime with no game behind it (made as ModdingApi16Tests' runtime test makes one), and the time its
        /// lookup for a word is asked at.
        /// </summary>
        private sealed class RuntimeRig : IDisposable
        {
            internal readonly ModRuntime Runtime;
            internal double Now = 100.0;
            internal RuntimeRig() => Runtime = new GameObject("mod runtime, last drawn place test").AddComponent<ModRuntime>();
            /// <summary>Where a word over <paramref name="battler"/> goes now: the runtime's own lookup.</summary>
            internal bool Points(int battler, float w, float h, out HudBattlerPoints pt) => Runtime.TryGetBattlerPointsForTest(battler, w, h, Now, out pt);
            /// <summary>Battler <paramref name="battler"/> was last drawn at <paramref name="now"/> at <paramref name="head"/>: as <see cref="ModRuntime.Screen2"/> keeps it, for the fiend listed under that number (its kind with it).</summary>
            internal void Remember(int battler, double now, in ModRuntime.SmoothHeadCache head) => Runtime.RememberDrawnHeadForTest(battler, now, head);
            /// <summary>A frame in (or out of) a battle, in room <paramref name="map"/>: the rule the runtime runs before it keeps any place.</summary>
            internal void Frame(bool inBattle, int map) => Runtime.BattlePlaceFrameForTest(inBattle, map);
            public void Dispose()
            {
                // as that test cleans up: the runtime's own host is unloaded by nothing here, and the cleanup must not
                // hide a failure above
                typeof(ModRuntime).GetField("_host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(Runtime, null);
                UnityEngine.Object.DestroyImmediate(Runtime.gameObject);
                FFXU.Runtime.UI.ModActions.ResetForTest();
            }
        }

        /// <summary>
        /// One mod that floats CAPTURED 1/10 over battler 20 on its first update, and a view over it that asks the
        /// runtime where battlers are. Its first update has run and the frame of it has been drawn.
        /// </summary>
        private ModHudView WordOverTheRuntime(RuntimeRig runtime)
        {
            var host = HostWith(Once("ffxu.float_word(20, 'CAPTURED 1/10', " + Hold + ")"));
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), W, H);
            view.BattlerPointsForTest = runtime.Points;
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(runtime.Now, W, H);
            return view;
        }

        [Test]
        public void LastDrawnHeadsKeepEachBattlersPlaceForTheGraceAndNoLonger()
        {
            var last = new LastDrawnHeads();
            Assert.That(last.TryGet(20, 10.0, 0, out _), Is.False, "nothing was drawn yet");
            last.Remember(20, 10.0, LastPlace(), 0);
            last.Remember(21, 10.4, new ModRuntime.SmoothHeadCache { Valid = true, X = 0.1f, Y = 0.9f }, 0);
            Assert.That(last.TryGet(20, 10.0 + LastDrawnHeads.GraceSeconds, 0, out var head), Is.True, "the last moment of the grace");
            Assert.That((head.X, head.Y, head.HasBody), Is.EqualTo((700f / W, 240f / H, true)), "the place it was drawn at, feet and all");
            Assert.That(last.TryGet(20, 10.0 + LastDrawnHeads.GraceSeconds + 0.001, 0, out _), Is.False, "after that there is nothing to float over");
            Assert.That(last.TryGet(21, 10.0 + LastDrawnHeads.GraceSeconds, 0, out var other), Is.True, "each battler has its own last frame");
            Assert.That(other.X, Is.EqualTo(0.1f), "and its own place");
            Assert.That(last.Age(20, 10.5), Is.EqualTo(0.5).Within(1e-9));
            last.Remember(20, 12.0, LastPlace(), 0);
            Assert.That(last.TryGet(20, 12.9, 0, out _), Is.True, "drawn again: the grace starts over");
            last.Clear();
            Assert.That(last.TryGet(20, 12.9, 0, out _), Is.False, "the battle or the room changed: nothing is kept");
            Assert.That(double.IsNaN(last.Age(20, 12.9)), Is.True, "and nothing says when it was drawn");
        }

        /// <summary>Two kinds of fiend as the runtime lists them (<see cref="ModBattler.MonsterId"/>).</summary>
        private const int KindA = 0x1000 + 59, KindB = 0x1000 + 77;

        [Test]
        public void AKeptPlaceAnswersForTheFiendDrawnThereAndNotForAnotherKindListedUnderItsNumberSince()
        {
            // Review of lane B452: within the grace, a fiend of another kind listed in a dead fiend's number and not
            // drawn yet was given the dead fiend's place, and a word for it started there.
            var last = new LastDrawnHeads();
            last.Remember(20, 10.0, LastPlace(), KindA);
            Assert.That(last.TryGet(20, 10.5, 0, out _), Is.True, "nothing is listed there (the fiend is gone): its place is what a word starts on");
            Assert.That(last.TryGet(20, 10.5, KindA, out _), Is.True, "a fiend of the same kind is listed there (it dies listed, not drawn): its own place");
            Assert.That(last.TryGet(20, 10.5, KindB, out _), Is.False, "a fiend of another kind is listed there, not drawn yet: the place is not its");
            // No kind read on one side says nothing either way
            last.Remember(20, 10.0, LastPlace(), 0);
            Assert.That(last.TryGet(20, 10.5, KindB, out _), Is.True, "no kind was read when the place was kept");
            last.Remember(20, 10.0, LastPlace(), KindA);
            last.Remember(21, 10.0, LastPlace(), KindA);
            Assert.That(last.TryGet(21, 10.5, KindB, out _), Is.False, "each number is asked on its own");
            Assert.That(last.TryGet(21, 10.5, 0, out _), Is.True);
        }

        [Test]
        public void LastDrawnHeadsIgnoreANumberWithNoSlotAndATimeThatIsNotOne()
        {
            var last = new LastDrawnHeads();
            Assert.That(() => last.Remember(OverheadAnchorSmoother.MaxBattlers, 1.0, LastPlace(), 0), Throws.Nothing);
            Assert.That(() => last.Remember(-1, 1.0, LastPlace(), 0), Throws.Nothing);
            Assert.That(last.TryGet(OverheadAnchorSmoother.MaxBattlers, 1.0, 0, out _), Is.False);
            Assert.That(last.TryGet(-1, 1.0, 0, out _), Is.False);
            last.Remember(20, 1.0, LastPlace(), 0);
            Assert.That(last.TryGet(20, double.NaN, 0, out _), Is.False, "no time to measure the grace by");
        }

        [Test]
        public void AWordForAFiendThatLeftTheScreenAFrameAgoStartsWhereItWasLastDrawn()
        {
            // Measured live (windowed test-box, developer save 7): the hit's frame ran long (its sound banks load), the
            // captured fiend was gone from the battler list by the next frame, and CAPTURED was dropped.
            using var runtime = new RuntimeRig();
            // the fiend's middle: 56% of the way from its head to its feet, and half its height around
            var middle = (X: 700f, Y: 240f + 360f * 0.56f, Reach: 180f);
            runtime.Remember(20, runtime.Now - 1.0 / 60.0, LastPlace());
            var view = WordOverTheRuntime(runtime);
            try
            {
                Assert.That((view.FloatWordsStarted, view.FloatWordsDropped), Is.EqualTo((1, 0)), "started, not dropped");
                Assert.That(view.TryGetLiveFloatWord("words", 20, runtime.Now, out var info), Is.True);
                Assert.That((info.X, info.Y, info.Reach), Is.EqualTo(middle), "over the fiend's middle where it was last drawn");
                runtime.Now += 2.0;
                view.TickDrawForTest(runtime.Now, W, H);
                Assert.That(view.TryGetLiveFloatWord("words", 20, runtime.Now, out info), Is.True, "it plays on");
                Assert.That((info.X, info.Y), Is.EqualTo((middle.X, middle.Y)), "and stays where the fiend was: nothing is drawn there to follow");
            }
            finally { view.Dispose(); }
        }

        [Test]
        public void AWordIsDroppedOnceItsBattlerHasBeenOffTheScreenLongerThanTheGrace()
        {
            using var runtime = new RuntimeRig();
            runtime.Remember(20, runtime.Now, LastPlace());
            // a second and a half of ordinary frames pass without the fiend being drawn
            bool kept = true;
            for (int f = 0; f < 90 && kept; f++) { runtime.Now += 1.0 / 60.0; kept = runtime.Points(20, W, H, out _); }
            Assert.That(runtime.Points(20, W, H, out _), Is.False, "the grace is over: there is nothing to float over");
            Assert.That(runtime.Points(21, W, H, out _), Is.False, "never drawn in this battle");
            var view = WordOverTheRuntime(runtime);
            try
            {
                Assert.That((view.FloatWordsStarted, view.FloatWordsDropped), Is.EqualTo((0, 1)), "dropped, as before");
                Assert.That(view.LiveFloatWordCount, Is.EqualTo(0));
            }
            finally { view.Dispose(); }
        }

        // ---- lane B452 review: whose place a kept place is -----------------------------------------------------------

        /// <summary>Slot 20 as the runtime lists a fiend: the monster <paramref name="kind"/> (0: none read), drawn or not.</summary>
        private static ModBattler Slot20(int kind, bool onScreen = false) =>
            new ModBattler { Index = 20, Enemy = true, MonsterId = kind, OnScreen = onScreen };

        /// <summary>The runtime's battler list becomes exactly <paramref name="battlers"/> (as a new game update lists them).</summary>
        private static void List(RuntimeRig runtime, params ModBattler[] battlers)
        {
            runtime.Runtime.State.Battlers.Clear();
            foreach (var b in battlers) runtime.Runtime.State.Battlers.Add(b);
        }

        /// <summary>Where the fiend of <see cref="LastPlace"/> has its middle: 56% of the way from its head to its feet.</summary>
        private static readonly (float X, float Y) LastMiddle = (700f, 240f + 360f * 0.56f);

        [Test]
        public void AKeptPlaceOutlivesTheBattleUntilTheRoomChangesOrANewBattleBegins()
        {
            // The rule the runtime runs each frame (Screen2), through the runtime itself: a place kept in one battle
            // and room is not answered in another, however soon that one asks. Outside a battle ffxu.float_word
            // answers false anyway, so nothing starts on a place that outlives its battle.
            using var runtime = new RuntimeRig();
            runtime.Frame(inBattle: true, map: 5);
            runtime.Remember(20, runtime.Now, LastPlace());
            runtime.Frame(inBattle: true, map: 5);
            Assert.That(runtime.Points(20, W, H, out _), Is.True, "the next frame of the same battle in the same room keeps it");

            runtime.Frame(inBattle: true, map: 6);
            Assert.That(runtime.Points(20, W, H, out _), Is.False, "the room changed");

            runtime.Remember(20, runtime.Now, LastPlace());
            runtime.Frame(inBattle: false, map: 6);
            Assert.That(runtime.Points(20, W, H, out _), Is.True,
                "lane B478: the battle ended, and its places stay until its last words have been worded");

            runtime.Remember(20, runtime.Now, LastPlace());
            runtime.Frame(inBattle: true, map: 6);
            Assert.That(runtime.Points(20, W, H, out _), Is.False, "a new battle began, in the room the last one was in");
        }

        [Test]
        public void AWordForAFiendNewInASlotIsNotFloatedWhereTheLastOneStood()
        {
            // Slot 20's fiend was drawn a frame ago and left (a capture), and within the same second another kind of
            // fiend is listed in slot 20, not drawn yet. A word asked over slot 20 now is for the new fiend: it has no
            // place of its own yet, and the old fiend's place is not one to give it. Before the review it started there.
            using var runtime = new RuntimeRig();
            List(runtime, Slot20(0x1000 + 59, onScreen: true));
            runtime.Remember(20, runtime.Now - 1.0 / 60.0, LastPlace());
            List(runtime, Slot20(0x1000 + 77));
            Assert.That(runtime.Points(20, W, H, out _), Is.False, "the new fiend was never drawn: nothing to float over");
            var view = WordOverTheRuntime(runtime);
            try
            {
                Assert.That((view.FloatWordsStarted, view.FloatWordsDropped), Is.EqualTo((0, 1)), "dropped, as before the lane");
                Assert.That(view.LiveFloatWordCount, Is.EqualTo(0));
            }
            finally { view.Dispose(); }
        }

        [Test]
        public void AWordForAFiendStillListedAsItDiesAndNotDrawnStartsWhereItWasLastDrawn()
        {
            // How the game shows a dying fiend too (measured live, lane B412): still listed, alive but off the arena's
            // list. Not drawn then, it is the fiend whose place was kept, and the word is its own. A kind of 0 (none
            // read, as from an older library) says nothing either way: the place answers as it does with nothing listed.
            foreach (int kind in new[] { 0x1000 + 59, 0 })
            {
                using var runtime = new RuntimeRig();
                List(runtime, Slot20(0x1000 + 59, onScreen: true));
                runtime.Remember(20, runtime.Now - 1.0 / 60.0, LastPlace());
                List(runtime, Slot20(kind));
                Assert.That(runtime.Points(20, W, H, out var pt), Is.True, $"the slot is listed with kind {kind}");
                Assert.That((pt.CentreX, pt.CentreY), Is.EqualTo(LastMiddle), $"kind {kind}: the fiend's own kept place");
            }
        }

        [Test]
        public void KeepingAndReadingTheLastDrawnPlacesAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            using var runtime = new RuntimeRig();
            var head = LastPlace();
            List(runtime, Slot20(0x1000 + 59, onScreen: true));
            // A second of what each frame does for a drawn battler (Screen2 keeps one copy) and of what a word's
            // start asks (the lookup), twenty battlers each way
            long Second() => Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 60; f++)
                {
                    for (int b = 0; b < 20; b++) runtime.Remember(b, runtime.Now, head);
                    for (int b = 0; b < 20; b++) runtime.Points(b, W, H, out _);
                    runtime.Now += 1.0 / 60.0;
                }
                return AllocCounter.Since(before);
            });
            long bytes = Second();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            const int keeps = 200000;
            for (int i = 0; i < keeps; i++) runtime.Remember(20, runtime.Now + i * 0.016, head);
            watch.Stop();
            TestContext.WriteLine($"last drawn places: keeping and reading 20 places a frame for 60 frames took {bytes} B; "
                + $"one keep takes {watch.Elapsed.TotalMilliseconds * 1e6 / keeps:F0} ns");
            Assert.That(bytes, Is.EqualTo(0), $"60 frames of keeping and reading 20 places must allocate 0 bytes (allocated {bytes} B)");
        }
        // ---- lane B478: a word outlives its battle ----------------------------------------------------------------

        /// <summary>One word over battler 20 started in a battle (the default duration), the battle ending at <paramref name="at"/>.</summary>
        private Rig WordPastTheBattle(double at, VisualElement root = null)
        {
            var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED')"), root: root);
            rig.To(at);
            rig.Host.Fire(ModEvent.BattleEnd);
            rig.Tick(battle: false);
            return rig;
        }

        private static bool LiveAndDrawn(Rig rig)
        {
            var live = new List<ModHudView.HudFloatWordInfo>();
            rig.View.CopyLiveFloatWords(null, rig.View.AnimNow, live);
            return live.Count == 1 && live[0].Drawn;
        }

        [Test]
        public void AWordPlaysToTheEndOfItsTimeOverTheResultsAfterItsBattleEnds()
        {
            // The last capture of a battle is worded shortly before the battle ends; at x4 the word was cleared with
            // the battle's flag before it had been read. The results' glass sits over everything under the game's UI
            // tier, so the word is drawn just over it.
            const string backdrop = "battle-results-backdrop"; // UiOrder's first game-UI anchor
            var root = new VisualElement();
            using (var rig = WordPastTheBattle(0.5, root))
            {
                // The game's results backdrop and safe area are over a mod HUD: UiOrder keeps the HUD under the game's UI
                root.Add(new VisualElement { name = backdrop });
                root.Add(new VisualElement { name = GameUiLayer });
                Assert.That(root.IndexOf(rig.View.RootLayerForTest), Is.EqualTo(0), "under the game's UI tier in the battle");
                Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1), "still playing once the battle's flag is down");
                rig.Tick(battle: false); // the results' backdrop comes up a few frames after the battle's flag
                Assert.That(root.IndexOf(rig.View.RootLayerForTest), Is.EqualTo(1), "over the results' backdrop, under the game's own screens");
                double total = HudFloatWordAnim.TotalSec(0.9f);
                bool drawnAll = true;
                for (int f = 0; f < 300 && drawnAll; f++)
                {
                    var live = new List<ModHudView.HudFloatWordInfo>();
                    rig.View.CopyLiveFloatWords(null, rig.View.AnimNow, live);
                    if (live.Count != 1) { drawnAll = false; break; }
                    if (live[0].Age + 1.0 / 60.0 >= total) break; // the next frame is the last of its time
                    rig.Tick(battle: false);
                    drawnAll = LiveAndDrawn(rig);
                }
                Assert.That(drawnAll, Is.True, "cut before the end of its time");
                for (int f = 0; f < 4; f++) rig.Tick(battle: false);
                Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0), "its time is up");
                rig.Tick(battle: false);
                Assert.That(root.IndexOf(rig.View.RootLayerForTest), Is.EqualTo(0), "the mod HUD is under the game's UI tier again");
            }
        }

        [Test]
        public void OnlyTheWordIsDrawnOverTheResultsAndAModsFieldHudStaysUnderThem()
        {
            // A mod's field HUD (a counter, a timer) shares the mod HUD layer with the words. Over the results' glass it
            // showed for the last moments of a word that outlived its battle and dropped back under the glass when the
            // word ended (at x2 and faster). While the layer is over the results only the words are drawn.
            const string backdrop = "battle-results-backdrop", fieldHud = "FIELDHUD";
            bool fieldHudShown(Rig rig) => rig.View.TryGetActiveLabelForTest(fieldHud, false, out _, out _, out _);
            var root = new VisualElement();
            using (var rig = new Rig(this, Once(
                "ffxu.draw.group('counter', { anchor = 'top', show = 'field', width = 200, height = 40 })\n" +
                "    ffxu.draw.text('label', { group = 'counter', text = '" + fieldHud + "', font = 'cinzel', size = 24 })\n" +
                "    ffxu.float_word(20, 'CAPTURED')"), root: root))
            {
                rig.To(0.5);
                Assert.That(fieldHudShown(rig), Is.False, "in a battle a field HUD is not shown");
                rig.Host.Fire(ModEvent.BattleEnd);
                for (int f = 0; f < 30; f++) rig.Tick(battle: false); // the battle's flag is down and the results are not up yet
                Assert.That(LiveAndDrawn(rig), Is.True, "the word plays on");
                Assert.That(fieldHudShown(rig), Is.True, "in the field the mod's HUD shows");

                root.Add(new VisualElement { name = backdrop }); // the results come up a few frames after the flag
                rig.Tick(battle: false);
                Assert.That(root.IndexOf(rig.View.RootLayerForTest), Is.EqualTo(1), "the layer is over the results");
                Assert.That(LiveAndDrawn(rig), Is.True, "and the word is drawn over them");
                Assert.That(fieldHudShown(rig), Is.False, "the rest of the mod HUD is not: it stays under the results' glass");
                int frames = 0;
                while (rig.View.LiveFloatWordCount == 1 && frames++ < 240)
                {
                    rig.Tick(battle: false);
                    if (root.IndexOf(rig.View.RootLayerForTest) == 1)
                        Assert.That(fieldHudShown(rig), Is.False, "not while the layer is over the results");
                }
                Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(0), "the word's time is up");
                rig.Tick(battle: false);
                Assert.That(root.IndexOf(rig.View.RootLayerForTest), Is.EqualTo(0), "the layer is under the game's UI tier again");
                Assert.That(fieldHudShown(rig), Is.True, "the mod's HUD is drawn again, under the results");
            }
        }

        [Test]
        public void AWordQueuedAsItsBattleEndsIsStartedAndPlaysOn()
        {
            // A mod words the battle's last capture in battle_end, with the battle's flag already down
            var rig = new Rig(this, "if n == 2 then ffxu.log(tostring(ffxu.float_word(20, 'CAPTURED'))) end");
            rig.Host.Fire(ModEvent.BattleEnd);
            rig.Update();
            rig.Tick(battle: false);
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1), "started after the battle's flag went down");
            Assert.That(LiveAndDrawn(rig), Is.True, "and drawn");
            for (int f = 0; f < 72; f++) rig.Tick(battle: false); // 1.2 s, the battle's flag still down
            Assert.That(rig.View.LiveFloatWordCount, Is.EqualTo(1), "it plays on");
        }

        [Test]
        public void AWordAfterItsBattleIsNotCutByALongHitch()
        {
            // One long frame right after the battle ends (the field loads) is not time the word was seen for
            var rig = WordPastTheBattle(0.5);
            double before = rig.View.AnimNow;
            rig.Tick(3.0, battle: false);
            Assert.That(rig.View.AnimNow - before, Is.LessThanOrEqualTo(0.25 + 1e-9), "a frame longer than a quarter second counts as that");
            Assert.That(LiveAndDrawn(rig), Is.True, "still live and drawn after it");
        }

        [Test]
        public void AKeptPlaceIsKeptOverALongHitch()
        {
            // The frame that ends a battle can be a long one; it is not a second of the fiend being gone
            using var runtime = new RuntimeRig();
            runtime.Frame(inBattle: true, map: 5);
            runtime.Remember(20, runtime.Now, LastPlace());
            runtime.Now += 3.0;
            Assert.That(runtime.Points(20, W, H, out _), Is.True, "one 3 s frame after the fiend was last drawn");
            bool kept = true;
            for (int f = 0; f < 40 && kept; f++) { runtime.Now += 1.0 / 60.0; kept = runtime.Points(20, W, H, out _); }
            Assert.That(kept, Is.True, "and 0.67 s of frames after it");
            for (int f = 0; f < 40 && kept; f++) { runtime.Now += 1.0 / 60.0; kept = runtime.Points(20, W, H, out _); }
            Assert.That(kept, Is.False, "the grace ran out: a hitch-free second after the fiend was last drawn");
        }

        // ---- lane B472: another battle, another monster in a slot --------------------------------------------------

        [Test]
        public void ANewBattleEndsTheLastBattlesWordWithOrWithoutAFrameOutOfBattle()
        {
            // Lane B478: the word plays on after its battle. Lane B472: the next battle ends it, also when no frame
            // out of battle reached the view (two battles with the field's frames folded away); its own battle's end
            // does not
            using (var jumped = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED')")))
            {
                jumped.To(0.5);
                Assert.That(LiveAndDrawn(jumped), Is.True);
                jumped.View.SyncAndConsumeForTest(jumped.T, battle: true, map: -1, battleStarted: true);
                Assert.That(jumped.View.LiveFloatWordCount, Is.Zero, "another battle began: the word goes");
                jumped.Tick();
                Assert.That(jumped.Letters("CAPTURED"), Is.Zero, "and nothing of it is drawn");
            }
            using (var between = WordPastTheBattle(0.5))
            {
                Assert.That(LiveAndDrawn(between), Is.True, "a battle's end does not end it (lane B478)");
                between.Tick(battle: false); // a frame out of battle
                Assert.That(LiveAndDrawn(between), Is.True, "nor does the next one");
                between.Tick(battle: true); // then the next battle's first
                Assert.That(between.View.LiveFloatWordCount, Is.Zero, "another battle began: the word goes");
            }
        }

        [Test]
        public void AWordOverASlotEndsWhenAnotherMonsterTakesIt()
        {
            // Lane B472: a float can outlive a death at x3, so a reinforcement can stand under it. What followed the
            // slot's last holder goes when another monster is listed there; a word follows the same rule.
            using (var rig = new Rig(this, Once("ffxu.float_word(20, 'CAPTURED')")))
            {
                rig.To(0.5);
                Assert.That(LiveAndDrawn(rig), Is.True);
                rig.View.BattlerReplaced(21);
                rig.Tick();
                Assert.That(LiveAndDrawn(rig), Is.True, "another slot's holder changed: the word stays");
                rig.View.BattlerReplaced(20);
                Assert.That(rig.View.LiveFloatWordCount, Is.Zero, "another monster in its slot: the word goes");
                rig.Tick();
                Assert.That(rig.Letters("CAPTURED"), Is.Zero, "and nothing of it is drawn");
            }
        }
    }
}
