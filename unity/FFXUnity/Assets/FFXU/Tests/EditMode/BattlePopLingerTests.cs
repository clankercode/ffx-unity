using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B330: a damage number stays on screen for at least the real time it has at ×1, at every game speed. The
    /// checks drive <see cref="BattleHudView.Render"/> with the snapshots a game at a speed hands over (30 × speed
    /// updates a second; a number ages one an update until the game drops it at its life of 30) and tick the clock of
    /// its frames (<see cref="BattleHudView.TickPops"/>), 60 a second. Above ×1 the view keeps its own copy of a number
    /// the game dropped until the clock reaches the number's life: the 29 ticks (0.97 s) it is drawn at ×1.
    /// </summary>
    public sealed class BattlePopLingerTests
    {
        private const int Foe = 0x14, Life = 30;
        private const float FrameTime = 1f / 60f;
        /// <summary>A number's time at ×1: its 29 drawn updates, ages 1 to 29.</summary>
        private const float X1Time = (Life - 1) / 30f;

        /// <summary>One number the game puts: on its list from the update it is born in, aging one an update.</summary>
        private sealed class Hit
        {
            private readonly BattleNumber _number = new BattleNumber { Style = 0, Life = Life };
            private readonly uint _born;
            private readonly int _firstAge;

            internal Hit(uint born, int battler, int value, int firstAge = 1, int word = 0, byte colour = 0)
            {
                _born = born;
                _firstAge = firstAge;
                _number.Battler = (byte)battler;
                _number.Word = (byte)word;
                _number.Colour = colour;
                bool digits = word == 0 || word == 0x3a;   // a value alone, or a value and "MP"
                _number.Value = digits ? value : -1;
                _number.Digits = digits ? (byte)Math.Max(1, value.ToString().Length) : (byte)0;
            }

            /// <summary>The number as the game lists it after <paramref name="update"/>: null once the game dropped it.</summary>
            internal BattleNumber At(uint update)
            {
                int age = _firstAge + (int)(update - _born);
                if (age < 1 || age >= Life) return null;
                _number.Age = (byte)age;
                return _number;
            }
        }

        /// <summary>A view fed the snapshots of a game at a speed.</summary>
        private sealed class Rig
        {
            internal readonly BattleHudView Hud = new BattleHudView(new VisualElement());
            internal readonly UiText Text = new UiText();
            internal readonly Snapshot Snap = new Snapshot { Update = 1000 };
            internal readonly List<Hit> Hits = new List<Hit>();
            /// <summary>The real time run so far, in seconds.</summary>
            internal float Time { get; private set; }
            private float _speed;
            private double _due;

            internal Rig(float speed)
            {
                Snap.World.Battle = true;
                Speed = speed;
                // lane B472: as in the game, the battle's first read lists no number (one listed there is the last
                // battle's); the hits a test adds are born after it
                Update();
            }

            /// <summary>The game's speed: 30 × it updates a second.</summary>
            internal float Speed
            {
                get => _speed;
                set { _speed = value; Hud.SpeedForTest = value; }
            }

            internal uint Next => Snap.Update + 1;

            /// <summary>
            /// The game's next frame with its numbers, read by the view; with <paramref name="read"/> false not read, for
            /// a frame of the game that runs several of its ticks before the view reads it (<see cref="RunInFrames"/>).
            /// </summary>
            internal void Update(bool read = true)
            {
                Snap.Update++;
                Snap.Effects.Numbers.Clear();
                foreach (var hit in Hits) if (hit.At(Snap.Update) is { } n) Snap.Effects.Numbers.Add(n);
                if (read) Hud.Render(Snap, Text);
            }

            /// <summary>The view reads the game's numbers as they are listed now.</summary>
            internal void Read() => Hud.Render(Snap, Text);

            /// <summary>One 60 fps frame: the updates that fall in it, then the frame's clock.</summary>
            internal void Frame()
            {
                _due += FrameTime * 30f * _speed;
                while (_due >= 1d) { _due -= 1d; Update(); }
                Frame(FrameTime);
            }

            /// <summary>One drawn frame of <paramref name="dt"/> seconds: only the frame's clock.</summary>
            internal void Frame(float dt)
            {
                Hud.TickPops(Snap.Update, dt);
                Time += dt;
            }

            /// <summary>One frame of a game that gives no update (paused, loading): only the frame's clock.</summary>
            internal void StillFrame()
            {
                Hud.TickPops(Snap.Update, FrameTime);
                Time += FrameTime;
            }

            /// <summary>Frames to <paramref name="time"/> seconds of real time.</summary>
            internal void RunTo(float time)
            {
                while (Time < time - 1e-4f) Frame();
            }

            /// <summary>Frames until <paramref name="condition"/> holds (at once when it does), false after <paramref name="limit"/> seconds.</summary>
            internal bool RunUntil(Func<bool> condition, float limit = 5f)
            {
                while (!condition() && Time < limit) Frame();
                return condition();
            }

            /// <summary>The text of number <paramref name="index"/> in draw order (the oldest first); null where none is drawn.</summary>
            internal string TextAt(int index) =>
                Hud.PopInfo(index, out _, out string text, out _, out _, out _, out _) ? text : null;
        }

        [TestCase(2f, TestName = "ANumberTheGameDroppedAtX2StaysForItsX1Time")]
        [TestCase(4f, TestName = "ANumberTheGameDroppedAtX4StaysForItsX1Time")]
        [TestCase(8f, TestName = "ANumberTheGameDroppedAtX8StaysForItsX1Time")]
        public void ANumberTheGameDroppedAtSpeedStaysForItsX1Time(float speed)
        {
            var rig = new Rig(speed);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "drawn from its first drawn update, as at ×1");
            Assert.That(rig.Hud.PopLive(0), Is.True);

            // the game's number is on screen 29 updates: 29 / (30 × speed) seconds
            float gameDrop = X1Time / speed;
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "the game drops the number at its life");
            Assert.That(rig.Time, Is.LessThan(gameDrop + 3 * FrameTime), "the game's number lasted its game ticks");
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "the game dropped it: FFXU's copy stays");
            Assert.That(rig.Hud.PopLive(0), Is.False, "it is FFXU's copy now");
            if (speed >= 4f)
                Assert.That(rig.Time + 0.05f, Is.LessThan(X1Time), "well before the number's time at ×1");

            rig.RunTo(X1Time - 0.05f);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "still on screen just short of its time at ×1");
            Assert.That(rig.Hud.PopAge(0), Is.InRange(X1Time * 30f - 2.5f, X1Time * 30f), "aged by the real clock, 30 ticks a second");
            rig.RunTo(X1Time + 4 * FrameTime);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "gone at its time at ×1, as then");
            Assert.That(rig.Hud.PopAge(0), Is.EqualTo(-1f));
        }

        [TestCase(0x3a, 24, "24 MP", TestName = "AMpNumberDroppedAtX4StaysForItsX1Time")]
        [TestCase(0x3b, -1, "Miss", TestName = "AMissDroppedAtX4StaysForItsX1Time")]
        [TestCase(0x3c, -1, "Immune", TestName = "AnImmuneDroppedAtX4StaysForItsX1Time")]
        [TestCase(0x3d, -1, "Overkill", TestName = "AnOverkillDroppedAtX4StaysForItsX1Time")]
        public void TheWordsStayToo(int word, int value, string text)
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, value, word: word, colour: (byte)(word == 0x3d ? 2 : word == 0x3a ? 1 : 0)));
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo(text));
            rig.RunTo(X1Time / 4f + 4 * FrameTime);
            Assert.That(rig.Snap.Effects.Numbers.Count, Is.Zero, "the game dropped it");
            Assert.That(rig.TextAt(0), Is.EqualTo(text), "FFXU's copy stays");
            rig.RunTo(X1Time - 0.05f);
            Assert.That(rig.TextAt(0), Is.EqualTo(text), "until its time at ×1");
            rig.RunTo(X1Time + 4 * FrameTime);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero);
        }

        [TestCase(1f, TestName = "AtX1ANumberIsTheGamesOwn")]
        [TestCase(0.5f, TestName = "BelowX1ANumberIsTheGamesOwn")]
        public void AtX1AndBelowANumberIsTheGamesOwn(float speed)
        {
            var rig = new Rig(speed);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321, firstAge: 0));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "the game's first update of a number (age 0) is not drawn, as before");
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
            Assert.That(rig.Hud.PopLive(0), Is.True);

            rig.RunTo(0.4f);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
            Assert.That(rig.Hud.PopLive(0), Is.True, "still the game's own");
            Assert.That(rig.Hud.PopAge(0), Is.EqualTo(rig.Snap.Effects.Numbers[0].Age),
                "aged by the game alone: the real clock (12 ticks by now) does not touch a number at ×1");

            // the game's number goes at its life: gone the update the game drops it
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "gone the update the game drops it: no copy at ×1");
            rig.RunTo(rig.Time + 0.5f);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero);
        }

        [TestCase(1f, TestName = "AtX1TheGamesEdgesAreNotDrawn")]
        [TestCase(4f, TestName = "AtX4TheGamesEdgesAreNotDrawn")]
        public void ANumberPastItsLifeOrNeverDrawnIsNotDrawn(float speed)
        {
            var rig = new Rig(speed);
            // a number first met at its life (the game drops it in the same update) is never drawn
            rig.Hits.Add(new Hit(rig.Next, Foe, 11, firstAge: Life));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "a number at its life is not drawn");
            // one first met one short of it is drawn for that update, then goes
            rig.Hits.Clear();
            rig.Hits.Add(new Hit(rig.Next, Foe, 12, firstAge: Life - 1));
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("12"));
            rig.Update();
            if (speed > 1f) Assert.That(rig.TextAt(0), Is.EqualTo("12"), "above ×1 a number the game dropped stays as FFXU's copy");
            else Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "at ×1 it went with the game's");
        }

        [TestCase(1f, TestName = "AtX1ANumberTheGameStillListsAtItsLifeIsNotDrawn")]
        [TestCase(0.5f, TestName = "BelowX1ANumberTheGameStillListsAtItsLifeIsNotDrawn")]
        public void ANumberTheGameStillListsAtItsLifeIsNotDrawn(float speed)
        {
            // The game unlinks a record past its life (age over life, not at it): it lists a number once more, at
            // its life. Before lane B330 that update was not drawn; at ×1 and below it still is not
            var rig = new Rig(speed);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321, firstAge: Life - 2));
            rig.Update();
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "drawn at 29, its last drawn age");
            rig.Hits.Clear();
            rig.Snap.Effects.Numbers.Clear();
            rig.Snap.Effects.Numbers.Add(new BattleNumber { Battler = Foe, Value = 321, Digits = 3, Life = Life, Age = Life });
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "not drawn at its life, as before lane B330");
        }

        [Test]
        public void ANewNumberOfTheSameTextIsAnotherNumberAndStacksOverTheCopy()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True);
            Assert.That(rig.TextAt(0), Is.EqualTo("123"), "the first is FFXU's copy");
            Assert.That(rig.Hud.PopLive(0), Is.False);

            // the same text, the same battler, a moment later: another hit, not the copy come back
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2), "two numbers: the copy and the new one");
            Assert.That(rig.TextAt(0), Is.EqualTo("123"));
            Assert.That(rig.Hud.PopLive(0), Is.False, "the oldest first: the copy");
            Assert.That(rig.Hud.PopAbove(0), Is.Zero, "the copy keeps its place");
            Assert.That(rig.TextAt(1), Is.EqualTo("123"));
            Assert.That(rig.Hud.PopLive(1), Is.True, "the new one is the game's");
            Assert.That(rig.Hud.PopAbove(1), Is.EqualTo(1), "the new one stacks over the copy");

            // the copy goes at its own time; the new one (by then a copy too) takes its place
            float born = rig.Time;
            Assert.That(rig.RunUntil(() => rig.Hud.VisibleNumbers == 1), Is.True, "the first goes at its time at ×1");
            Assert.That(rig.Hud.PopAbove(0), Is.Zero, "the second sits where the first was");
            Assert.That(rig.TextAt(0), Is.EqualTo("123"));
            Assert.That(rig.Hud.PopLive(0), Is.False, "the game dropped the second meanwhile: its copy stays");
            rig.RunTo(born + X1Time + 4 * FrameTime);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "the second went at its own time at ×1");
        }

        [Test]
        public void TheOldestOfTwoNumbersOfOneTextKeepsItsOwnClock()
        {
            // The game's list is the oldest first. Between two reads at a speed the game runs several ticks: the
            // first number is 7 and a second of the same text, put an update after it, is 6: the second is a new one,
            // whatever the first one's clock is by then
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            rig.Update();
            Assert.That(rig.Hud.PopAge(0), Is.EqualTo(1f), "the first number, age 1: its clock starts");
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            for (int i = 0; i < 6; i++) rig.Update(read: false);     // six updates of the game before the view reads
            for (int i = 0; i < 3; i++) rig.Frame(FrameTime);        // the clock's 1.5 ticks meanwhile
            rig.Read();

            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2), "two numbers: the first, and the new one over it");
            Assert.That(rig.Hud.PopAbove(0), Is.Zero);
            Assert.That(rig.Hud.PopAbove(1), Is.EqualTo(1), "the new number stacks over the first");
            Assert.That(rig.Hud.PopAge(0), Is.InRange(2.45f, 2.55f),
                "the oldest drawn is the first number, on its own clock (1 tick and the 1.5 since)");
            Assert.That(rig.Hud.PopAge(1), Is.EqualTo(1f), "the new one starts its own clock");
        }

        [Test]
        public void CopiesAreCappedWithTheOldestGoingFirst()
        {
            var rig = new Rig(4f);
            // a hit every update for 97 updates: 29 of the game's numbers and 68 dropped ones
            uint first = rig.Next;
            for (int i = 0; i <= 96; i++) rig.Hits.Add(new Hit(first + (uint)i, Foe, 1000 + i));
            Assert.That(rig.RunUntil(() => rig.Snap.Update >= first + 96), Is.True);
            // a frame holds two updates at x4, so the run may stop one update past the 97th
            int past = (int)(rig.Snap.Update - (first + 96));
            int live = 29 - past, cap = BattleHudView.MaxLingering;
            Assert.That(past, Is.InRange(0, 1));
            Assert.That(rig.Snap.Effects.Numbers.Count, Is.EqualTo(live), "the game's numbers: 29, one fewer at each end for an update past");

            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(cap + live), "the game's numbers and at most the cap of copies");
            Assert.That(rig.TextAt(0), Is.EqualTo((1036 + past).ToString()), "the oldest copy kept is the 32nd youngest: the older ones went first");
            Assert.That(rig.Hud.PopLive(0), Is.False);
            Assert.That(rig.TextAt(cap - 1), Is.EqualTo((1067 + past).ToString()), "the youngest copy: the one the game just dropped");
            Assert.That(rig.TextAt(cap), Is.EqualTo((1068 + past).ToString()), "then the game's oldest number");
            Assert.That(rig.Hud.PopLive(cap), Is.True);
            Assert.That(rig.TextAt(cap + live - 1), Is.EqualTo("1096"), "the game's newest, last");
            Assert.That(rig.Hud.PopAbove(cap + live - 1), Is.EqualTo(cap + live - 1),
                "it stacks over every older number of its battler");
        }

        [TestCase(false, TestName = "TheFieldAgainClearsEveryNumber")]
        [TestCase(true, TestName = "TheBattleResultsClearEveryNumber")]
        public void TheBattlesEndClearsEveryNumber(bool results)
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
            rig.Hits.Add(new Hit(rig.Next, Foe, 555));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2), "a copy and the game's number");

            if (results) rig.Snap.Menus.BattleEnd.Open = true;
            else rig.Snap.World.Battle = false;
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "the battle's end clears the copy and the game's number alike");

            // a battle in the same room after it starts clean: the game lists none of the last battle's numbers
            rig.Hits.Clear();
            rig.Snap.Menus.BattleEnd.Open = false;
            rig.Snap.World.Battle = true;
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "no number of the last battle returns");
        }

        /// <summary>
        /// Lane B472 (a grey old number under a foe nothing had hit): a number alive when the last battle's updates
        /// stopped may be listed again in the next battle's first updates, old and faded (a battle begun from the field
        /// empties the game's list; an event battle following one may not). The next battle draws none of it, at any
        /// age; its own numbers it draws.
        /// </summary>
        [TestCase(25, TestName = "AnOldNumberOfTheLastBattleIsNotDrawnInTheNext")]
        [TestCase(2, TestName = "AYoungNumberOfTheLastBattleIsNotDrawnInTheNext")]
        public void ANumberOfTheLastBattleIsNotDrawnInTheNext(int carriedAge)
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 9999));
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("9999"), "the hit shows in its battle");

            // the battle's updates stop with the number on screen; the field, then the next battle lists it again
            var carried = new BattleNumber { Style = 0, Life = Life, Battler = Foe, Value = 9999, Digits = 4, Age = (byte)carriedAge };
            rig.Snap.World.Battle = false;
            rig.Update();
            rig.Snap.World.Battle = true;
            rig.Snap.Effects.Numbers.Add(carried);
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "a number of the last battle is not this battle's");
            carried.Age++;
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "still the last battle's while the game lists it");

            // this battle's own blow shows, the same text or not
            // the last battle's numbers age out as the game ages them, one an update; then a blow of this battle lands
            for (int i = 0; i < Life; i++) rig.Update();
            rig.Hits.Add(new Hit(rig.Snap.Update, Foe, 9999));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1), "the last battle's numbers are gone, this battle's is drawn");
            Assert.That(rig.TextAt(0), Is.EqualTo("9999"), "a new number is drawn");
        }

        [TestCase(false, TestName = "ARealBlowIsDrawnWhileTheLastBattlesNumberIsStillListed")]
        [TestCase(true, TestName = "ARealBlowListedBeforeTheLastBattlesNumberIsDrawn")]
        public void ABlowOfTheNewBattleIsDrawnWhileTheLastBattlesNumberIsStillListed(bool newestFirst)
        {
            // Lane B472's review: the ghost read is the battle's first read only. A blow of the new battle, of the same
            // text over the same battler, is drawn at once while the last battle's number is still listed beside it,
            // whichever of the two the game lists first
            var rig = new Rig(4f);
            rig.Snap.World.Battle = false;
            rig.Update();
            var carried = new BattleNumber { Style = 0, Life = Life, Battler = Foe, Value = 9999, Digits = 4, Age = 2 };
            rig.Snap.World.Battle = true;
            rig.Snap.Effects.Numbers.Add(carried);
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "a number of the last battle is not this battle's");

            // the next update: the last battle's number, older, and a real 9,999 on the same foe
            var blow = new Hit(rig.Snap.Update, Foe, 9999);
            carried.Age++;
            rig.Snap.Update++;
            rig.Snap.Effects.Numbers.Clear();
            if (newestFirst)
            {
                rig.Snap.Effects.Numbers.Add(blow.At(rig.Snap.Update));
                rig.Snap.Effects.Numbers.Add(carried);
            }
            else
            {
                rig.Snap.Effects.Numbers.Add(carried);
                rig.Snap.Effects.Numbers.Add(blow.At(rig.Snap.Update));
            }
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1), "only the blow of this battle is drawn");
            Assert.That(rig.TextAt(0), Is.EqualTo("9999"));
            Assert.That(rig.Hud.PopLive(0), Is.True, "and it is the game's own number, no copy");
            var label = rig.Hud.PopLabel(0);

            // the update after: the blow goes on as the same number, the last battle's is still not drawn
            carried.Age++;
            rig.Snap.Update++;
            rig.Snap.Effects.Numbers.Clear();
            rig.Snap.Effects.Numbers.Add(carried);
            rig.Snap.Effects.Numbers.Add(blow.At(rig.Snap.Update));
            rig.Read();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1), "one number: the blow an update on, no copy under it");
            Assert.That(rig.Hud.PopLive(0), Is.True);
            Assert.That(rig.Hud.PopLabel(0), Is.SameAs(label), "the same number, grown older");
        }

        [TestCase("map", TestName = "AnotherMapClearsEveryNumber")]
        [TestCase("level", TestName = "AnotherLevelClearsEveryNumber")]
        public void ARoomChangeClearsEveryNumber(string what)
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 123));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
            rig.Hits.Add(new Hit(rig.Next, Foe, 555));
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2));

            if (what == "map") rig.Snap.World.Map++;
            else rig.Snap.World.Level = "/btlmap/other/";
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("555"), "the copy went; the game's own number, still listed, is drawn");
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1));
            Assert.That(rig.Hud.PopLive(0), Is.True);
        }

        [Test]
        public void ALookChangeEndsTheCopiesAndKeepsTheGamesNumbers()
        {
            var rig = new Rig(4f);
            try
            {
                LiveLook.ResetForTest(false, false);
                rig.Hits.Add(new Hit(rig.Next, Foe, 123));
                rig.Update();
                Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
                rig.Hits.Add(new Hit(rig.Next, Foe, 555));
                rig.Update();
                Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2));

                Assert.That(LiveLook.Toggle("test"), Is.True, "the Classic/Remastered switch");
                rig.Update();
                Assert.That(rig.TextAt(0), Is.EqualTo("555"), "the copy went; the game's own number stays");
                Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1));
            }
            finally { LiveLook.ForgetForTest(); }
        }

        [Test]
        public void AGameThatStopsUpdatingHoldsItsNumbers()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
            float age = rig.Hud.PopAge(0);
            // two seconds of frames and no update (the game paused, a load): the clock holds after a short grace
            for (int i = 0; i < 120; i++) rig.StillFrame();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "still on screen");
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age - 0.01f, age + 2.1f), "held: at most the clock's grace of 0.05 s, not 2 s");
            // the game back: the copy goes at its time, counted without the hold
            Assert.That(rig.RunUntil(() => rig.Hud.VisibleNumbers == 0), Is.True);
        }

        [Test]
        public void UnderTheGamesOwnMenuTheNumbersHold()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
            float age = rig.Hud.PopAge(0);
            rig.Snap.Menus.EscMenu = true;
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "the game's menu: no number drawn, as before");
            // half a second of drawn frames: the game goes on handing its frames with its menu open
            rig.RunTo(rig.Time + 0.5f);
            rig.Snap.Menus.EscMenu = false;
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "the menu closed: the number is back");
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age - 0.01f, age + 1.6f),
                "it held while the menu was open, as the game's own numbers do: at most the clock's grace of 0.05 s, not half a second");
        }

        /// <summary>
        /// ×8 as the host hands it over in a battle (measured on test-box, lane B330: 20 frames of the game in the 1.17 s
        /// of a number's life): the game's frames (<see cref="Snapshot.Update"/>) 57 ms apart, each running about 14 of
        /// its ticks, and Unity drawing 134 frames a second.
        /// </summary>
        private const float X8GameFrame = 0.057f, DrawFrame = 1f / 134f;

        /// <summary>
        /// Runs <paramref name="rig"/> to <paramref name="seconds"/> of drawn frames (<see cref="DrawFrame"/>), or
        /// until <paramref name="until"/> holds, with the game handing a frame over at once and then every
        /// <see cref="X8GameFrame"/> seconds, each running its share of ×8's 240 ticks a second, read by the view;
        /// with <paramref name="gameRuns"/> false the game gives no frame (stopped).
        /// </summary>
        private static void RunInFrames(Rig rig, float seconds, bool gameRuns = true, Func<bool> until = null)
        {
            const float ticks = X8GameFrame * 30f * 8f;
            float owed = 0f, next = rig.Time;
            while (rig.Time < seconds - 1e-5f && (until == null || !until()))
            {
                if (gameRuns && rig.Time >= next - 1e-6f)
                {
                    owed += ticks;
                    int whole = (int)owed;
                    owed -= whole;
                    for (int t = 0; t < whole; t++) rig.Update(read: false);
                    rig.Read();
                    next += X8GameFrame;
                }
                rig.Frame(DrawFrame);
            }
        }

        [Test]
        public void AtX8TheGamesSlowFramesDoNotHoldTheNumbers()
        {
            // A frame of the game 57 ms apart is over the hold of 0.05 s, and is the game running at ×8, not stopped:
            // the number's clock goes at real time, as at ×1
            var rig = new Rig(8f);
            RunInFrames(rig, 0.3f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            RunInFrames(rig, rig.Time + 0.2f, until: () => rig.Hud.PopLive(0));
            Assert.That(rig.Hud.PopLive(0), Is.True, "the frame the game hands the number over");
            float born = rig.Hud.PopAge(0);
            // 0.8 s of drawn frames, 108 of them (the loop's last one may run past the mark)
            RunInFrames(rig, rig.Time + 0.8f);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "on screen, by then FFXU's copy");
            Assert.That(rig.Hud.PopLive(0), Is.False);
            Assert.That(rig.Hud.PopAge(0) - born, Is.InRange(24f, 24.4f),
                "the 108 drawn frames are 24.2 ticks of the real clock: not held back by the game's frames");
        }

        [Test]
        public void AtX8ABurstOfUpdatesDoesNotMakeTheClockHoldTheFramesAfterIt()
        {
            // The host catching up after a hitch hands several frames over in a row, each its own update: the gap the
            // clock remembers gives way slowly then, so the frames of ×8's usual pace after it still run the clock
            var rig = new Rig(8f);
            RunInFrames(rig, 0.3f);
            for (int i = 0; i < 5; i++) { rig.Update(); rig.Read(); rig.Frame(DrawFrame); }
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            RunInFrames(rig, rig.Time + 0.2f, until: () => rig.Hud.PopLive(0));
            Assert.That(rig.Hud.PopLive(0), Is.True, "the frame the game hands the number over");
            float born = rig.Hud.PopAge(0);
            RunInFrames(rig, rig.Time + 0.8f);
            Assert.That(rig.Hud.PopAge(0) - born, Is.InRange(24f, 24.4f),
                "0.8 s of drawn frames are 24.2 ticks of the real clock: none held back after the burst");
        }

        [Test]
        public void AtX8AStoppedGameStillHoldsItsNumbers()
        {
            // The hold that lets ×8's frames through must still know a game that stopped: a grace of at most twice its
            // frame, then the numbers hold
            var rig = new Rig(8f);
            RunInFrames(rig, 0.3f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            RunInFrames(rig, rig.Time + 0.2f);
            Assert.That(rig.Hud.PopLive(0), Is.False, "FFXU's copy");
            float age = rig.Hud.PopAge(0);
            // the game stops (a pause, a load): a second of drawn frames without one of the game's
            RunInFrames(rig, rig.Time + 1f, gameRuns: false);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "still on screen");
            Assert.That(rig.Hud.PopAge(0) - age, Is.InRange(0f, 3.6f),
                "held after a grace of at most twice the game's frame (0.114 s, 3.4 ticks), not a second");
            float held = rig.Hud.PopAge(0);
            RunInFrames(rig, rig.Time + 0.5f, gameRuns: false);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "still on screen, half a second later");
            Assert.That(rig.Hud.PopAge(0), Is.InRange(held - 0.01f, held + 0.01f), "and not a tick older");
        }

        [Test]
        public void ANumberKeepsItsAgeWhenTheSpeedRises()
        {
            var rig = new Rig(1f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            rig.RunTo(0.4f);
            float age = rig.Hud.PopAge(0);
            Assert.That(age, Is.InRange(10f, 13f), "aged 0.4 s at ×1");

            rig.Speed = 4f;
            rig.Frame();
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age - 0.01f, age + 0.51f),
                "the switch to ×4 keeps the number's age (no jump to the game's next one); the real clock goes on from it");
            Assert.That(rig.Hud.PopLive(0), Is.True);
            // from age 12 it has 18 ticks (0.6 s) left, whatever the game's pace
            float then = rig.Time;
            rig.RunTo(then + (Life - age) / 30f - 0.05f);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
            rig.RunTo(then + (Life - age) / 30f + 4 * FrameTime);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "gone 18 real ticks after the switch");
        }

        [Test]
        public void ANumberKeepsItsAgeWhenTheSpeedFallsBack()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            rig.RunTo(0.2f);
            Assert.That(rig.Hud.PopLive(0), Is.True);
            rig.Frame();
            float age = rig.Hud.PopAge(0);
            Assert.That(age, Is.InRange(6.4f, 8.1f), "at x4 after 0.2 s the number is 7 real ticks old, not the game's 27");

            rig.Speed = 1f;
            rig.RunTo(rig.Time + 1f / 30f);
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age + 0.49f, age + 1.1f), "its age goes on by the real time, not the game's next step");
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
        }

        [Test]
        public void ANumberOnTheClockKeepsTheClocksTicksWhenTheSpeedRisesAgain()
        {
            // ×4, then ×1, then ×4 while one number lives. At ×1 it stays on the real clock, so the second switch
            // must not take the clock's ticks since the last read from it (it takes them only from the game's numbers)
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            rig.RunTo(0.2f);
            Assert.That(rig.Hud.PopLive(0), Is.True);
            rig.Speed = 1f;
            rig.Update();
            float age = rig.Hud.PopAge(0);
            Assert.That(age, Is.InRange(6.9f, 7.6f), "born at age 1, then 0.2 s (6 ticks) on the real clock at ×4, and on it still at ×1");

            rig.Hud.TickPops(rig.Snap.Update, 0.1f); // a long frame with no read: the clock's 3 ticks
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age + 2.9f, age + 3.1f));
            rig.Speed = 4f;
            rig.Update();
            Assert.That(rig.Hud.PopAge(0), Is.InRange(age + 2.9f, age + 3.1f), "the clock's 3 ticks are still the number's at the switch");
            Assert.That(rig.Hud.PopLive(0), Is.True);

            // it goes at its real time: 30 - (age + 3) ticks from now
            float then = rig.Time;
            rig.RunTo(then + (Life - age - 3f) / 30f - 0.05f);
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
            rig.RunTo(then + (Life - age - 3f) / 30f + 4 * FrameTime);
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "gone at its time at ×1, counted through both switches");
        }

        [Test]
        public void UnderTheGamesOwnMenuNothingIsDrawnAndTheNumbersWait()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"));
            rig.Snap.Menus.EscMenu = true;
            rig.Update();
            Assert.That(rig.Hud.VisibleNumbers, Is.Zero, "the game's menu: no number drawn, as before");
            rig.Snap.Menus.EscMenu = false;
            rig.Update();
            Assert.That(rig.TextAt(0), Is.EqualTo("321"), "the menu closed: the number is back");
            Assert.That(rig.Hud.PopLive(0), Is.True);
        }

        [Test]
        public void SteadyFramesAllocateNothing()
        {
            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen");
            rig.Hits.Add(new Hit(rig.Next, Foe, 555));
            rig.Update();
            rig.RunTo(rig.Time + 0.1f);
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(2), "a copy and the game's number, both built");
            Allocations.None("a frame with the game's numbers (one aging, one a copy)", () =>
            {
                rig.Update();
                rig.Hud.TickPops(rig.Snap.Update, FrameTime);
            });
        }

        [Test]
        public void ThePlayersAllocationCounterSeesTheNumbersCodeAllocateNothingOnceBuilt()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            long planted = AllocCounter.TotalBytes();
            var block = new byte[256 * 1024];
            Assert.That(AllocCounter.Since(planted), Is.GreaterThan(0), "the counter counts here, so a zero below is a real one");
            GC.KeepAlive(block);

            var rig = new Rig(4f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            Assert.That(rig.RunUntil(() => rig.Snap.Effects.Numbers.Count == 0), Is.True, "a copy on screen, its label built");
            rig.Hud.CountAllocations = true;
            var before = rig.Hud.Tally;
            rig.RunTo(rig.Time + 0.5f);
            var after = rig.Hud.Tally;
            Assert.That(rig.Hud.VisibleNumbers, Is.EqualTo(1), "the copy still on screen");
            int changed = after.ChangedFrames - before.ChangedFrames, steady = after.SteadyFrames - before.SteadyFrames, busy = after.Busy - before.Busy;
            long bytes = after.SteadyBytes - before.SteadyBytes;
            Assert.That(steady, Is.GreaterThanOrEqualTo(20), "the frames were counted, so the rest is not empty");
            Assert.That(changed, Is.Zero, "no label was made, written or hidden: nothing was born or gone");
            // the counter covers every thread of the editor: Mono's finalizer thread allocates a burst when a collection
            // finishes (B367), and it can land in one frame. Code that allocates in a steady frame fills them all, so at
            // most one busy frame still proves the numbers' code allocates nothing (release 188: 96 B in 1 of 29).
            Assert.That(busy, Is.LessThanOrEqualTo(1), "every steady frame but one stray empty, by the collector's own count (" + bytes + " B in " + busy + " of " + steady
                + " frames); the numbers' code allocating in a steady frame would fill them all");
        }

        [Test]
        public void ANewLabelsFirstPlacingAllocatesNothing()
        {
            // UI Toolkit builds a label's inline style at its first style write, and the first write of its place
            // costs another: in the player at ×8 the second landed in the frame after the one that made the label
            // (240 B in a steady frame). Both are paid where the label is made
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var rig = new Rig(8f);
            rig.Hits.Add(new Hit(rig.Next, Foe, 321));
            rig.Update();
            var label = rig.Hud.PopLabel(0);
            Assert.That(label, Is.Not.Null, "the number's label, made in the frame that read it");
            int placed = Allocations.OnThisThread(() => { label.style.opacity = 1f; label.style.left = 12f; label.style.top = 34f; });
            Assert.That(placed, Is.Zero, "its first placing allocates nothing: paid where the label was made");
        }
    }
}
