// FFXU (lane R1, fx-remaster): the recreated effects' seam without a game.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

public sealed class EffectReplacementTests
{
    private sealed class Probe : EffectReplacement
    {
        public readonly List<string> Calls = new();
        public bool Refuse;
        public int Kills, Disposals;
        public Vector3 LastAnchor;
        public override bool Accepts(in FxEvent e) => !Refuse;
        public override void OnEvent(in FxEvent e, in EffectContext c) => Calls.Add("event " + e.Serial);
        public override void OnStart(string id, in EffectContext c) { Calls.Add("start " + id); LastAnchor = c.Anchor.GetColumn(3); }
        public override void OnStop(string id, in EffectContext c) => Calls.Add("stop " + id);
        public override void Tick(string id, in EffectContext c) { Calls.Add("tick " + (id ?? "-")); if (id != null) LastAnchor = c.Anchor.GetColumn(3); }
        public override void Kill() => Kills++;
        public override void Dispose() => Disposals++;
    }

    private const string Beach = "/map/bsil/bsil00/";

    [SetUp] public void SetUp() { EffectReplacements.Reset(); FootSurfaces.Reset(); }
    [TearDown] public void TearDown() { EffectReplacements.Reset(); FootSurfaces.Reset(); }

    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BitConverter.GetBytes(words[i]).CopyTo(bytes, i * 4);
        return bytes;
    }
    private static uint Bits(float f) => (uint)BitConverter.SingleToInt32Bits(f);
    private static byte[] Footstep(uint serial, uint table = 2, uint update = 67) =>
        Words(1, update, 0, 1, 1, 0x115d7, 0xfffe0800, table | 1u << 8, Bits(-303.5f), Bits(-8.5f), Bits(-461.75f), serial);
    private static byte[] Death(uint serial, uint actor = 0x14) =>
        Words(2, 609, 10, 0x1044, actor, 3, 0x10414, 0x2a, Bits(10), Bits(0), Bits(-40), serial);
    private static FxEvent One(byte[] bytes)
    {
        var list = new List<FxEvent>();
        Assert.That(FxEvent.Decode(bytes, list), Is.True);
        Assert.That(list, Has.Count.EqualTo(1));
        return list[0];
    }
    /// <summary>The native side's owner word of a draw (native/include/ffx_unity_fx.h).</summary>
    private static uint OwnerWord(uint kind, uint serial, uint n) => kind << 24 | (serial & 0xffff) << 8 | (n & 0xff);
    private static EffectContext Context(float dt = 0) => new(dt, 0, null, null, true, null, Matrix4x4.identity);

    [Test]
    public void DecodesAFootstepAndADeath()
    {
        var bytes = new byte[FxEvent.Size * 2];
        Footstep(44).CopyTo(bytes, 0);
        Death(45).CopyTo(bytes, FxEvent.Size);
        var list = new List<FxEvent>();
        Assert.That(FxEvent.Decode(bytes, list), Is.True);
        Assert.That(list, Has.Count.EqualTo(2));

        var step = list[0];
        Assert.That(step.Kind, Is.EqualTo(FxEvent.Footstep));
        Assert.That(step.Update, Is.EqualTo(67u));
        Assert.That(step.Slot, Is.EqualTo(0));
        Assert.That(step.Id, Is.EqualTo(1u));
        Assert.That(step.SoundKind, Is.EqualTo(1));
        Assert.That(step.SoundId, Is.EqualTo(0x115d7u));
        Assert.That(step.Ground, Is.EqualTo(0xfffe0800u));
        Assert.That(step.GroundEffect, Is.EqualTo(2));
        Assert.That(step.Serial, Is.EqualTo(44u));
        Assert.That(step.Position, Is.EqualTo(GameStateView.FieldPoint(new Vector3(-303.5f, -8.5f, -461.75f))));

        var death = list[1];
        Assert.That(death.Kind, Is.EqualTo(FxEvent.Death));
        Assert.That(death.Slot, Is.EqualTo(10));
        Assert.That(death.BattleActor, Is.EqualTo(0x14));
        Assert.That(death.DeathKind, Is.EqualTo(3));
        Assert.That(death.C, Is.EqualTo(0x10414u));
        Assert.That(death.Serial, Is.EqualTo(45u));
    }

    [Test]
    public void DecodeRefusesPartEventsAndDropsUnknownOnes()
    {
        var list = new List<FxEvent>();
        Assert.That(FxEvent.Decode(new byte[FxEvent.Size - 1], list), Is.False);
        Assert.That(list, Is.Empty);

        var unknown = Footstep(1);
        BitConverter.GetBytes(9u).CopyTo(unknown, 0);
        Assert.That(FxEvent.Decode(unknown, list), Is.True);
        Assert.That(list, Is.Empty, "an event kind this build does not know");

        var broken = Footstep(2);
        BitConverter.GetBytes(Bits(float.NaN)).CopyTo(broken, 8 * 4);
        Assert.That(FxEvent.Decode(broken, list), Is.True);
        Assert.That(list, Is.Empty, "a position that is not a number");

        Assert.That(FxEvent.Decode(ReadOnlySpan<byte>.Empty, list), Is.True);
    }

    [Test]
    public void AnEventsOwnerKeyIsItsDrawsOwnerWordWithoutTheSlot()
    {
        var step = One(Footstep(0x10044));
        Assert.That(FxEvent.OwnerKeyOfWord(OwnerWord(3, 0x10044, 0)), Is.EqualTo(step.OwnerKey), "the serial's low 16 bits");
        Assert.That(FxEvent.OwnerKeyOfWord(OwnerWord(3, 0x10044, 7)), Is.EqualTo(step.OwnerKey), "whatever the slot byte");
        Assert.That(FxEvent.OwnerKeyOfWord(OwnerWord(4, 0x10044, 0)), Is.Not.EqualTo(step.OwnerKey), "a death's draws are another kind");
        Assert.That(FxEvent.OwnerKeyOfWord(OwnerWord(3, 0x10045, 0)), Is.Not.EqualTo(step.OwnerKey));
        Assert.That(FxEvent.OwnerKeyOfWord(0), Is.EqualTo(0u));

        var death = One(Death(0x2c));
        Assert.That(FxEvent.OwnerKeyOfWord(0x4002c14), Is.EqualTo(death.OwnerKey), "the word seen on the real game");
    }

    [Test]
    public void SurfacesNameTheGroundsEffectTableEntry()
    {
        Assert.That(FootSurfaces.Of(One(Footstep(1)), Beach), Is.EqualTo(FootSurfaces.Sand));
        Assert.That(FootSurfaces.Of(One(Footstep(1, table: 8)), Beach), Is.Null, "a battle's steps");
        Assert.That(FootSurfaces.Of(One(Footstep(1, table: 200)), Beach), Is.Null);
        Assert.That(FootSurfaces.ShortLevel(Beach), Is.EqualTo("bsil00"));
        Assert.That(FootSurfaces.ShortLevel(""), Is.EqualTo(""));

        FootSurfaces.Map(5, "snow");
        Assert.That(FootSurfaces.Of(One(Footstep(1, table: 5)), Beach), Is.EqualTo("snow"));
        FootSurfaces.MapLevel("bsil00", 2, "");
        Assert.That(FootSurfaces.Of(One(Footstep(1)), Beach), Is.Null, "a level can take a surface away");
        Assert.That(FootSurfaces.Of(One(Footstep(1)), "/map/kino/kino00/"), Is.EqualTo(FootSurfaces.Sand));
    }

    [Test]
    public void TheRegistryKeepsOneReplacementPerKey()
    {
        var first = new Probe();
        var second = new Probe();
        Assert.That(EffectReplacements.IsRegistered("magic-01e1"), Is.False);
        Assert.Throws<ArgumentException>(() => EffectReplacements.Register("", first));
        Assert.Throws<ArgumentNullException>(() => EffectReplacements.Register("magic-01e1", null));

        EffectReplacements.Register("magic-01e1", first);
        Assert.That(EffectReplacements.Find("magic-01e1"), Is.SameAs(first));
        EffectReplacements.Register("magic-01e1", second);
        Assert.That(EffectReplacements.Find("magic-01e1"), Is.SameAs(second));
        Assert.That(first.Kills, Is.EqualTo(1));
        Assert.That(first.Disposals, Is.EqualTo(1), "the replaced one is disposed");

        Assert.That(EffectReplacements.Unregister("magic-01e1"), Is.True);
        Assert.That(EffectReplacements.Unregister("magic-01e1"), Is.False);
        Assert.That(EffectReplacements.Find("magic-01e1"), Is.Null);
        Assert.That(second.Disposals, Is.EqualTo(1));
    }

    [Test]
    public void AReplacementUnderTwoKeysIsDisposedWithItsLastKey()
    {
        var shared = new Probe();
        EffectReplacements.Register("bsil00-fp15", shared);
        EffectReplacements.Register("bsil00-fp16", shared);
        EffectReplacements.Unregister("bsil00-fp15");
        Assert.That(shared.Disposals, Is.EqualTo(0));
        EffectReplacements.Unregister("bsil00-fp16");
        Assert.That(shared.Disposals, Is.EqualTo(1));
    }

    [Test]
    public void AnEffectIdsClassicDrawsAreSkippedWhileItsReplacementIsOn()
    {
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.False, "nothing registered: classic");
        EffectReplacements.Register("bsil00-fp15", new Probe(), "glow");
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.True);
        Assert.That(EffectReplacements.Skips("bsil00-fp16", 0), Is.False, "another effect");
        Assert.That(EffectReplacements.Skips(null, 0), Is.False, "a draw without an id");
        Assert.That(EffectReplacements.SkippedDraws, Is.EqualTo(1));
    }

    [Test]
    public void AnEventsClassicDrawsAreSkippedOnceAReplacementTookIt()
    {
        var step = One(Footstep(44));
        uint word = OwnerWord(3, 44, 0);
        Assert.That(EffectReplacements.Take(step, Beach), Is.Null, "nothing registered");
        Assert.That(EffectReplacements.Skips(null, word), Is.False);

        var sand = new Probe();
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), sand);
        Assert.That(EffectReplacements.KeyOf(step, Beach), Is.EqualTo("event-footstep-sand"));
        Assert.That(EffectReplacements.Skips(null, word), Is.False, "registered, but this step was not taken");
        Assert.That(EffectReplacements.Take(step, Beach), Is.SameAs(sand));
        Assert.That(EffectReplacements.Skips(null, word), Is.True);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(3, 45, 0)), Is.False, "the next step, not taken yet");
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 44, 0x14)), Is.False, "a death with the same serial bits");
        Assert.That(EffectReplacements.Skips("bsil00-fp15", word), Is.True, "the owner decides, whatever the id");
    }

    [Test]
    public void AStepOnAnUnnamedSurfaceOrARefusedEventStaysClassic()
    {
        var sand = new Probe();
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), sand);
        var battleStep = One(Footstep(50, table: 8));
        Assert.That(EffectReplacements.KeyOf(battleStep, "/btlmap/bsil/bsil00/"), Is.Null);
        Assert.That(EffectReplacements.Take(battleStep, "/btlmap/bsil/bsil00/"), Is.Null);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(3, 50, 0)), Is.False);

        sand.Refuse = true;
        var step = One(Footstep(51));
        Assert.That(EffectReplacements.Take(step, Beach), Is.Null);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(3, 51, 0)), Is.False);

        var death = One(Death(52));
        Assert.That(EffectReplacements.KeyOf(death, Beach), Is.EqualTo(EffectReplacements.DeathKey));
        Assert.That(EffectReplacements.Take(death, Beach), Is.Null, "no death replacement registered");
    }

    [Test]
    public void TheMasterSwitchAndEachEffectsSwitchGiveTheClassicEffectBack()
    {
        var glow = new Probe();
        var pyreflies = new Probe();
        EffectReplacements.Register("bsil00-fp15", glow, "glow");
        EffectReplacements.Register(EffectReplacements.DeathKey, pyreflies, "pyreflies");
        Assert.That(EffectReplacements.IsEnabled("pyreflies"), Is.True, "on unless switched off");

        EffectReplacements.SetEnabled("pyreflies", false);
        Assert.That(pyreflies.Kills, Is.EqualTo(1), "what is showing goes at once");
        Assert.That(EffectReplacements.Take(One(Death(60)), Beach), Is.Null);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 60, 0x14)), Is.False);
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.True, "the other effect is untouched");

        EffectReplacements.SetEnabled("pyreflies", true);
        Assert.That(EffectReplacements.Take(One(Death(61)), Beach), Is.SameAs(pyreflies));
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 61, 0x14)), Is.True);

        EffectReplacements.Master = false;
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.False, "Effects: Classic");
        Assert.That(EffectReplacements.Take(One(Death(62)), Beach), Is.Null);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 62, 0x14)), Is.False);
        EffectReplacements.Master = true;
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.True);
    }

    [Test]
    public void WhatIsActiveIsReportedAndTheClassicLookForcesEverythingOff()
    {
        Assert.That(EffectReplacements.AnyOn, Is.False, "nothing registered");
        Assert.That(EffectReplacements.Describe(), Is.EqualTo("classic"));
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), new Probe(), RemasterRuntime.FootstepsSetting);
        EffectReplacements.Register(EffectReplacements.DeathKey, new Probe(), RemasterRuntime.PyrefliesSetting);
        Assert.That(EffectReplacements.AnyOn, Is.True);
        Assert.That(EffectReplacements.Describe(), Is.EqualTo("remastered (event-footstep-sand, event-death)"));

        EffectReplacements.SetEnabled(RemasterRuntime.FootstepsSetting, false);
        Assert.That(EffectReplacements.Describe(), Is.EqualTo("remastered (event-death)"));
        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
        Assert.That(EffectReplacements.AnyOn, Is.False, "every effect switched off is Classic");

        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
        EffectReplacements.Master = false;
        Assert.That(EffectReplacements.AnyOn, Is.False);
        Assert.That(EffectReplacements.Describe(), Is.EqualTo("classic"));

        // --look=classic wins over each setting
        Assert.That(RemasterRuntime.Effective(true, forceClassic: true), Is.False);
        Assert.That(RemasterRuntime.Effective(true, forceClassic: false), Is.True);
        Assert.That(RemasterRuntime.Effective(false, forceClassic: false), Is.False);
    }

    [Test]
    public void DrawOwnersAreNeededOnlyWhileATakenEventsEffectMayBeDrawn()
    {
        Assert.That(EffectReplacements.NeedsOwners(100), Is.False, "nothing taken: the classic path is as it was");
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), new Probe());
        Assert.That(EffectReplacements.NeedsOwners(100), Is.False, "registered, nothing taken yet");
        EffectReplacements.Take(One(Footstep(1, update: 67)), Beach);
        Assert.That(EffectReplacements.NeedsOwners(67), Is.True);
        Assert.That(EffectReplacements.NeedsOwners(68), Is.True);
        Assert.That(EffectReplacements.NeedsOwners(666), Is.True);
        Assert.That(EffectReplacements.NeedsOwners(667), Is.False, "long after: the effect is over");
        Assert.That(EffectReplacements.NeedsOwners(3), Is.False, "a loaded save restarted the update count");
        EffectReplacements.Master = false;
        Assert.That(EffectReplacements.NeedsOwners(68), Is.False, "Effects: Classic");
    }

    [Test]
    public void ADrawOfAnEventNotYetOfferedIsTold()
    {
        uint Word(uint kind, uint serial) => kind << 24 | (serial & 0xffff) << 8 | 1;
        Assert.That(EffectReplacements.Offered(Word(3, 1)), Is.False, "no event yet");
        Assert.That(EffectReplacements.Offered(0), Is.False);
        // offered and left to the classic effect (nothing registered) counts as offered
        EffectReplacements.Take(One(Footstep(5, update: 67)), Beach);
        Assert.That(EffectReplacements.Offered(Word(3, 5)), Is.True);
        Assert.That(EffectReplacements.Offered(Word(3, 4)), Is.True, "an older event's draws");
        Assert.That(EffectReplacements.Offered(Word(3, 6)), Is.False, "the game is one event ahead of the poll");
        Assert.That(EffectReplacements.Offered(Word(4, 5)), Is.False, "deaths count on their own");
        EffectReplacements.Take(One(Footstep(0x10002, update: 70)), Beach);
        Assert.That(EffectReplacements.Offered(Word(3, 0xffff)), Is.True, "the serial's low 16 bits wrap");
        Assert.That(EffectReplacements.Offered(Word(3, 3)), Is.False);
    }

    [Test]
    public void OnlyTheNewestEventsAreRemembered()
    {
        EffectReplacements.Register(EffectReplacements.DeathKey, new Probe());
        for (uint serial = 1; serial <= 300; serial++) Assert.That(EffectReplacements.Take(One(Death(serial)), Beach), Is.Not.Null);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 300, 0x14)), Is.True);
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 45, 0x14)), Is.True, "within the newest 256");
        Assert.That(EffectReplacements.Skips(null, OwnerWord(4, 44, 0x14)), Is.False, "forgotten");
    }

    [Test]
    public void AnEffectIdsReplacementStartsFollowsAndStopsWithTheClassicDraws()
    {
        var glow = new Probe();
        EffectReplacements.Register("bsil00-fp15", glow);
        var positions = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 4, 0), new Vector3(0, 4, 0), new Vector3(10, 4, 0), new Vector3(12, 4, 0) };

        EffectReplacements.BeginCapture();
        EffectReplacements.Tick(Context(), 1);
        Assert.That(glow.Calls, Is.EqualTo(new[] { "tick -" }), "not drawn: only the idle tick");

        glow.Calls.Clear();
        EffectReplacements.BeginCapture();
        Assert.That(EffectReplacements.Skips("bsil00-fp15", 0), Is.True);
        EffectReplacements.NoteSkipped("bsil00-fp15", positions, 0, 4);
        EffectReplacements.Tick(Context(), 0);
        Assert.That(glow.Calls, Is.EqualTo(new[] { "start bsil00-fp15", "tick bsil00-fp15" }));
        Assert.That(glow.LastAnchor, Is.EqualTo(new Vector3(1, 2, 0)), "the centre of the skipped draws");

        // the next capture's draws are elsewhere: the anchor moves there over the frames between
        glow.Calls.Clear();
        EffectReplacements.BeginCapture();
        EffectReplacements.NoteSkipped("bsil00-fp15", positions, 4, 2);
        EffectReplacements.Tick(Context(), 0.5f);
        Assert.That(glow.Calls, Is.EqualTo(new[] { "tick bsil00-fp15" }));
        Assert.That(glow.LastAnchor, Is.EqualTo(new Vector3(6, 3, 0)));
        EffectReplacements.Tick(Context(), 1);
        Assert.That(glow.LastAnchor, Is.EqualTo(new Vector3(11, 4, 0)));

        glow.Calls.Clear();
        EffectReplacements.BeginCapture();
        EffectReplacements.Tick(Context(), 1);
        Assert.That(glow.Calls, Is.EqualTo(new[] { "stop bsil00-fp15", "tick -" }));
    }

    [Test]
    public void AReplacementUnderSeveralKeysTicksOnceAFrame()
    {
        var steps = new Probe();
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), steps);
        EffectReplacements.Register(EffectReplacements.FootstepKey("snow"), steps);
        EffectReplacements.Register(EffectReplacements.DeathKey, new Probe());
        EffectReplacements.Tick(Context(), 1);
        Assert.That(steps.Calls, Is.EqualTo(new[] { "tick -" }));
    }

    [Test]
    public void KillAllEndsWhatIsShowing()
    {
        var glow = new Probe();
        EffectReplacements.Register("bsil00-fp15", glow);
        EffectReplacements.BeginCapture();
        EffectReplacements.NoteSkipped("bsil00-fp15", new[] { Vector3.one }, 0, 1);
        EffectReplacements.Tick(Context(), 1);
        EffectReplacements.KillAll();
        Assert.That(glow.Kills, Is.EqualTo(1));
        glow.Calls.Clear();
        // still drawn by the game: it starts again rather than carrying on
        EffectReplacements.BeginCapture();
        EffectReplacements.NoteSkipped("bsil00-fp15", new[] { Vector3.one }, 0, 1);
        EffectReplacements.Tick(Context(), 1);
        Assert.That(glow.Calls[0], Is.EqualTo("start bsil00-fp15"));
    }

    [Test]
    public void TheEffectClockFollowsTheGamesUpdatesAtAnyFrameRate()
    {
        // one second of game time (30 updates) in 30 frames, and in 240 frames
        foreach (int frames in new[] { 30, 240 })
        {
            var clock = new EffectClock();
            clock.Advance(100, 1); // the frames stand on update 100
            double total = 0;
            for (int f = 1; f <= frames; f++)
            {
                double at = 30.0 * f / frames;
                long update = 100 + (long)Math.Ceiling(at - 1e-9);
                float alpha = (float)(at - (update - 100 - 1));
                total += clock.Advance(update, alpha);
            }
            Assert.That(total, Is.EqualTo(1).Within(1e-4), $"{frames} frames");
            Assert.That(clock.Now, Is.EqualTo(1).Within(1e-4));
        }
    }

    /// <summary>Runs <paramref name="body"/> once (the first call of a method may allocate), then requires it to allocate nothing.</summary>
    private static void NoAllocation(string what, Action body)
    {
        body();
        Assert.That(() => body(), Is.Not.AllocatingGCMemory(), what);
    }

    [Test]
    public void TheSeamsPerFrameCallsDoNotAllocate()
    {
        // (GC.GetAllocatedBytesForCurrentThread reads 0 in the players: this is the check that counts)
        var glow = new Quiet();
        EffectReplacements.Register("bsil00-fp15", glow);
        EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), new Quiet());
        EffectReplacements.Register(EffectReplacements.DeathKey, new Quiet());
        var positions = new[] { Vector3.zero, Vector3.one, Vector3.up, Vector3.right };
        var context = Context(1f / 60);
        var clock = new EffectClock();
        uint serial = 1;
        long update = 10;
        // warm: more events than are remembered, so the set of taken events is full and turning over
        for (int i = 0; i < 300; i++)
        {
            EffectReplacements.Take(new FxEvent(FxEvent.Footstep, 1, 0, 1, 1, 0, 0, 2, Vector3.zero, serial++), Beach);
            EffectReplacements.Take(new FxEvent(FxEvent.Death, 1, 10, 1, 0x14, 3, 0, 0x2a, Vector3.zero, serial++), Beach);
        }

        NoAllocation("taking events", () =>
        {
            for (int k = 0; k < 600; k++)
            {
                EffectReplacements.Take(new FxEvent(FxEvent.Footstep, 1, 0, 1, 1, 0, 0, 2, Vector3.zero, serial++), Beach);
                EffectReplacements.Take(new FxEvent(FxEvent.Death, 1, 10, 1, 0x14, 3, 0, 0x2a, Vector3.zero, serial++), Beach);
            }
        });
        NoAllocation("a capture's draws", () =>
        {
            for (int k = 0; k < 600; k++)
            {
                EffectReplacements.BeginCapture();
                for (uint draw = 0; draw < 40; draw++)
                {
                    string id = draw % 4 == 0 ? "bsil00-fp15" : null;
                    if (EffectReplacements.Skips(id, draw % 4 == 1 ? OwnerWord(3, serial - 2, 0) : 0))
                        EffectReplacements.NoteSkipped(id, positions, 0, 4);
                }
            }
        });
        NoAllocation("the clock", () =>
        {
            for (int k = 0; k < 600; k++) clock.Advance(++update, 0.5f);
        });
        NoAllocation("the frame's tick", () =>
        {
            for (int k = 0; k < 600; k++) EffectReplacements.Tick(context, 0.5f);
        });
        var step = new FxEvent(FxEvent.Footstep, 1, 0, 1, 1, 0, 0, 2, Vector3.zero, 7);
        FootSurfaces.MapLevel("kino00", 2, "");
        NoAllocation("naming a surface", () =>
        {
            for (int k = 0; k < 600; k++) { FootSurfaces.Of(step, Beach); EffectReplacements.KeyOf(step, Beach); }
        });
        Assert.That(EffectReplacements.SkippedDraws, Is.GreaterThan(600 * 10));
        Assert.That(glow.Ticks, Is.GreaterThan(600));

        // decoding into a list that has grown allocates nothing either
        var bytes = new byte[FxEvent.Size * 2];
        Footstep(1).CopyTo(bytes, 0);
        Death(2).CopyTo(bytes, FxEvent.Size);
        var decoded = new List<FxEvent>(64);
        NoAllocation("decoding events", () =>
        {
            for (int k = 0; k < 200; k++) { decoded.Clear(); FxEvent.Decode(bytes, decoded); }
        });
        Assert.That(decoded, Has.Count.EqualTo(2));
    }

    private sealed class Quiet : EffectReplacement
    {
        public int Ticks;
        public override void Tick(string id, in EffectContext c) => Ticks++;
    }

    [Test]
    public void TheEffectClockStopsWithTheGame()
    {
        var clock = new EffectClock();
        Assert.That(clock.Advance(50, 0.5f), Is.EqualTo(0), "the first frame only places it");
        Assert.That(clock.Advance(50, 1), Is.EqualTo(0.5f / 30).Within(1e-6));
        // no new update (paused, a menu holding the game): the frames keep coming, time does not
        for (int i = 0; i < 10; i++) Assert.That(clock.Advance(50, 1), Is.EqualTo(0));
        Assert.That(clock.Advance(51, 0.5f, frozen: true), Is.EqualTo(0), "frozen by the game's own pause");
        Assert.That(clock.Advance(51, 1), Is.EqualTo(0.5f / 30).Within(1e-6), "and on from where the frames are");
        double before = clock.Now;
        Assert.That(clock.Advance(3, 0.5f), Is.EqualTo(0), "a loaded save restarts the update count");
        Assert.That(clock.Advance(900, 1), Is.EqualTo(1f / 30).Within(1e-6), "a jump ahead is one step, not a burst");
        Assert.That(clock.Now, Is.EqualTo(before + 1.0 / 30).Within(1e-6));
    }
}
