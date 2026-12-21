// FFXU (lane B197 field-pyreflies): EditMode tests for the field pyreflies: which draws are pyrefly art (by full
// path, never by a bare file name), one Remastered fly per game card, only the cards' own draws hidden (a mixed
// program keeps its other draws), cards past the capacity left to the game, the opening's programs left to B79,
// and the switches (Classic, pyreflies Classic) giving the game's cards back.
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Fire;
using FFXU.Tests;
using NUnit.Framework;
using UnityEngine;

public sealed class FieldPyrefliesTests
{
    private const string Genk01Wisp = "../../../FFX_Data/GameData/PS3Data/map/genk/genk01/fp/tex/D3D11/14336_19_0_0_512_256.dds.phyre";
    private const string Genk01Core = "../../../FFX_Data/GameData/PS3Data/map/genk/genk01/fp/tex/D3D11/14944_19_0_0_128_64.dds.phyre";
    private const string Genk01Orb = "../../../FFX_Data/GameData/PS3Data/map/genk/genk01/fp/tex/D3D11/13888_19_0_0_128_128.dds.phyre";
    private const string SharedWisp = "../../../FFX_Data/GameData/PS3Data/yonishi_data/dat_et/bat_eff/et_tex/tex/D3D11/16032_19_0_0_256_64.dds.phyre";
    private const string SharedCore = "../../../FFX_Data/GameData/PS3Data/yonishi_data/dat_et/bat_eff/et_tex/tex/D3D11/15456_19_0_0_256_1024.dds.phyre";

    [SetUp]
    public void SetUp() { LiveLook.ResetForTest(classic: false, pinned: false); EffectReplacements.Reset(); }

    [TearDown]
    public void TearDown() { EffectReplacements.Reset(); LiveLook.ForgetForTest(); }

    [Test]
    public void PyreflyArtIsMatchedByFolderAndSheetNeverByABareName()
    {
        Assert.That(FieldPyreflyArt.Classify("genk01", Genk01Wisp), Is.EqualTo(FieldPyreflyArt.Kind.Wisp));
        Assert.That(FieldPyreflyArt.Classify("genk01", Genk01Core), Is.EqualTo(FieldPyreflyArt.Kind.Core));
        Assert.That(FieldPyreflyArt.Classify("genk01", Genk01Orb), Is.EqualTo(FieldPyreflyArt.Kind.Other), "genk01's pink orbs stay the game's");
        // the same file name in another room is another picture: kino07's and mihn00's 14336 are white glints
        Assert.That(FieldPyreflyArt.ClassifyUncached("kino07", Genk01Wisp.Replace("genk/genk01", "kino/kino07")), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.ClassifyUncached("mihn00", Genk01Wisp.Replace("genk/genk01", "mihn/mihn00")), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        // a bare stem, or 14592 outside the three rooms that ship it as a wisp, is not a pyrefly
        Assert.That(FieldPyreflyArt.ClassifyUncached("znkd06", "14592_19_0_0_512_256.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.ClassifyUncached("sins05", "map/sins/sins05/fp/tex/d3d11/14592_19_0_0_128_128.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.ClassifyUncached("bsil00", "map/bsil/bsil00/fp/tex/d3d11/14592_19_0_0_512_256.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.ClassifyUncached("zkrn00", "map/zkrn/zkrn00/fp/tex/d3d11/14592_19_0_0_512_256.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Wisp));
        // the shared sheet in any field room, by its folder; the battle-only copy is not a field program's
        Assert.That(FieldPyreflyArt.ClassifyUncached("dome00", SharedWisp), Is.EqualTo(FieldPyreflyArt.Kind.Wisp));
        Assert.That(FieldPyreflyArt.ClassifyUncached("dome00", SharedCore), Is.EqualTo(FieldPyreflyArt.Kind.Core));
        Assert.That(FieldPyreflyArt.ClassifyUncached("dome00", SharedWisp.Replace("/et_tex/", "/et_battle_tex/")), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        // the follow-ups stay the game's: Macalania's motes, Guadosalam's orbs
        Assert.That(FieldPyreflyArt.ClassifyUncached("mcfr04", "map/mcfr/mcfr04/fp/tex/d3d11/13824_19_0_0_256_256.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.ClassifyUncached("guad01", "map/guad/guad01/fp/tex/d3d11/13824_19_0_0_128_64.dds.phyre"), Is.EqualTo(FieldPyreflyArt.Kind.Other));
        Assert.That(FieldPyreflyArt.MapCodeOf("/map/genk/genk01/"), Is.EqualTo("genk01"));
        Assert.That(FieldPyreflyArt.MapCodeOf("/btlmap/genk/genk01/"), Is.Null, "battles are not field rooms");
        Assert.That(FieldPyreflyArt.IsFieldProgram("genk01-fp9"), Is.True);
        Assert.That(FieldPyreflyArt.IsFieldProgram("magic-0252"), Is.False);
    }

    // genk01's cutscene: fp7 draws pure pyreflies (core + wisp); fp9 draws a wisp card beside a pink orb in one program
    private static (EffectDrawView.Frame Frame, List<string> Ids) Genk01Capture(Vector3 offset, int extraFlies = 0)
    {
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp7", (0x101uL << 32) | 1u, Genk01Core, new Vector3(-1100f, 20f, -650f) + offset, 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        for (int q = 0; q < 5; q++)
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp7", (0x101uL << 32) | 2u, Genk01Wisp, new Vector3(-1100f - q * 0.3f, 20f - q * 0.2f, -650f) + offset, 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f), appendToLastDraw: q > 0);
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp9", (0x202uL << 32) | 1u, Genk01Orb, new Vector3(-1095f, 18f, -640f) + offset, 1.2f, new Color(0.9f, 0.3f, 0.6f, 0.8f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp9", (0x203uL << 32) | 1u, Genk01Wisp, new Vector3(-1090f, 22f, -645f) + offset, 0.9f, new Color(0.3f, 0.9f, 0.7f, 0.6f));
        for (int k = 0; k < extraFlies; k++)
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp7", ((ulong)(0x400 + k) << 32) | 1u, Genk01Core, new Vector3(-1000f + k * 4f, 30f, -600f) + offset, 0.6f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        return (frame, ids);
    }

    [Test]
    public void EachCardGetsOneFlyAndOnlyTheCardsDrawsAreHidden()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        var (frame, ids) = Genk01Capture(Vector3.zero);
        System.Func<int, string> idOf = i => ids[i];
        EffectReplacements.CaptureDraws(frame, idOf, "/map/genk/genk01/");
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        // fp7's one pyrefly (core + wisp grouped by key) and fp9's wisp card: two cards, two tracked flies
        Assert.That(field.LiveCardCount, Is.EqualTo(2));
        Assert.That(field.ActiveFlyCount, Is.EqualTo(2));
        Assert.That(EffectReplacements.SkipsDraw(0), Is.True, "fp7's glow core hidden");
        Assert.That(EffectReplacements.SkipsDraw(1), Is.True, "fp7's wisp trail hidden");
        Assert.That(EffectReplacements.SkipsDraw(2), Is.False, "fp9's pink orb stays the game's");
        Assert.That(EffectReplacements.SkipsDraw(3), Is.True, "fp9's wisp card hidden");
        Assert.That(EffectReplacements.Skips("genk01-fp9", 0), Is.False, "no whole-effect skip: the mixed program keeps its orbs");
        // the flies are placed on the frame's tick
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2), "one placed fly per card");
        Assert.That(smoke.Started, Is.EqualTo(0), "no death bursts");
    }

    [Test]
    public void FliesFollowTheirCardsSmoothlyBetweenUpdates()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var a = Genk01Capture(Vector3.zero);
        var b = Genk01Capture(new Vector3(0.6f, 0.3f, 0f));
        var snap = new PyreflyCardTracker.TrackedSnapshot[8];
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        field.EnterLevel("/map/genk/genk01/", smoke);
        field.Step(a.Frame, i => a.Ids[i], 100u, 0f, false, smoke);
        field.Place(smoke, 1f, in ctx);
        field.Step(b.Frame, i => b.Ids[i], 101u, 0f, false, smoke);
        // a quarter, a half, the whole way to the new update: the fly moves a share of the card's step each frame
        float last = -1f;
        foreach (float alpha in new[] { 0.25f, 0.5f, 1f })
        {
            field.Place(smoke, alpha, in ctx);
            int n = field.CopyTrackedSnapshot(snap);
            Assert.That(n, Is.EqualTo(2));
            for (int i = 0; i < n; i++)
            {
                float moved = (snap[i].FlyPos - (snap[i].CardPos - new Vector3(0.6f, 0.3f, 0f))).magnitude;
                float step = new Vector3(0.6f, 0.3f, 0f).magnitude;
                Assert.That(moved, Is.EqualTo(step * alpha).Within(0.02f), $"fly {i} at {alpha}");
                if (i == 0) { Assert.That(moved, Is.GreaterThan(last)); last = moved; }
            }
        }
        // steady state allocates nothing
        uint u = 102;
        System.Func<int, string> idOfA = i => a.Ids[i], idOfB = i => b.Ids[i];
        Allocations.None("field pyreflies steady state", () =>
        {
            for (int k = 0; k < 8; k++)
            {
                bool even = (k & 1) == 0;
                field.Step(even ? a.Frame : b.Frame, even ? idOfA : idOfB, u++, 0f, false, smoke);
                field.Place(smoke, 0.5f, in ctx);
            }
        });
        Assert.That(field.ActiveFlyCount, Is.EqualTo(2), "the same two flies throughout");
    }

    [Test]
    public void CardsPastTheCapacityStayTheGames()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        int extra = FieldPyreflies.Capacity + 5;
        var (frame, ids) = Genk01Capture(Vector3.zero, extra);
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        Assert.That(field.ActiveFlyCount, Is.EqualTo(FieldPyreflies.Capacity));
        Assert.That(field.RefusedCards, Is.EqualTo(2 + extra - FieldPyreflies.Capacity));
        int hidden = 0, shown = 0;
        for (int i = 0; i < frame.Draws.Count; i++)
        {
            if (ids[i] == "genk01-fp9" && frame.Draws[i].Texture == Genk01Orb) continue;
            if (EffectReplacements.SkipsDraw(i)) hidden++; else shown++;
        }
        // exact count: fp7's initial card has 2 draws (core + wisp) and every other card has 1 draw;
        // refused cards stay drawn, tracked cards are hidden
        int expectedHidden = 0, expectedShown = 0;
        for (int i = 0; i < frame.Draws.Count; i++)
        {
            if (ids[i] == "genk01-fp9" && frame.Draws[i].Texture == Genk01Orb) continue;
            if (field.SkipsDrawQuiet(i)) expectedHidden++; else expectedShown++;
        }
        Assert.That(hidden, Is.EqualTo(expectedHidden));
        Assert.That(shown, Is.EqualTo(expectedShown));
        // only the last refused cards (1 draw each) are left drawn; fp7's first card (2 draws) was accepted first
        Assert.That(shown, Is.EqualTo(field.RefusedCards), "every refused card stays drawn: exact match");
        Assert.That(hidden + shown, Is.EqualTo(frame.Draws.Count - 1));
        Assert.That(PyreSmoke.MaxPlaced, Is.GreaterThanOrEqualTo(FieldPyreflies.Capacity + PyreflyCardTracker.MaxTracked), "the opening and the field fit in the pool together");
    }

    [Test]
    public void TheOpeningStaysWithB79AndTheSwitchesGiveTheCardsBack()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var opening = new OpeningPyreflies(smoke, () => false);
        OpeningPyreflies.Register(opening);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        const string Core = "../../../FFX_Data/GameData/PS3Data/map/znkd/znkd06/fp/tex/D3D11/14496_19_0_0_128_64.dds.phyre";
        const string Wisp = "../../../FFX_Data/GameData/PS3Data/map/znkd/znkd06/fp/tex/D3D11/14592_19_0_0_512_256.dds.phyre";
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0x11uL << 32) | 1u, Core, new Vector3(40f, 15f, 10f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp12", (0x12uL << 32) | 1u, Core, new Vector3(45f, 15f, 10f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        // fp12's wisp (a pyrefly program draws both; a core alone is another effect's glow)
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp12", (0x12uL << 32) | 2u, Wisp, new Vector3(45.3f, 15.2f, 10f), 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f));
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/znkd/znkd06/");
        Assert.That(field.LiveCardCount, Is.EqualTo(1), "only fp12: fp5 is B79's");
        Assert.That(EffectReplacements.SkipsDraw(0), Is.False, "fp5 is skipped whole by B79, not per draw here");
        Assert.That(EffectReplacements.SkipsDraw(1), Is.True);

        // pyreflies Classic (or the Classic look) gives every card back and clears the flies
        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
        Assert.That(EffectReplacements.SkipsDraw(1), Is.False);
        Assert.That(field.ActiveFlyCount, Is.EqualTo(0));
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/znkd/znkd06/");
        Assert.That(field.LiveCardCount, Is.EqualTo(0), "no work while switched off");
        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/znkd/znkd06/");
        Assert.That(EffectReplacements.SkipsDraw(1), Is.True, "back on: the card is ours again");
        EffectReplacements.Master = false;
        Assert.That(EffectReplacements.SkipsDraw(1), Is.False, "Effects: Classic draws the game's cards");
    }

    [Test]
    public void ARoomChangeOrACutClearsTheFlies()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        bool cut = false;
        var field = new FieldPyreflies(smoke, () => cut);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var (frame, ids) = Genk01Capture(Vector3.zero);
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
        // the same cards in another room are new flies; the old ones go at once
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk02/");
        Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "the room change cleared genk01's flies");
        Assert.That(field.LiveCardCount, Is.EqualTo(0), "genk02 ships no genk01 sheet");
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
        // a camera cut: the flies start over where the cards are, no trail across the cut
        cut = true;
        field.Step(frame, i => ids[i], frame.Update + 1, 1f, true, smoke);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "a cut clears the placed flies before the cards are read again");
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
    }

    [Test]
    public void ACoreSheetInAProgramThatNeverDrawsTheWispStaysTheGames()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        // bvyt05 / maca04: the shared core sheet as another effect's glow, no wisp in its program; fp7 a pyrefly
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "bvyt05-fp0", (0x31uL << 32) | 1u, SharedCore, new Vector3(10f, 5f, 0f), 0.8f, new Color(0.6f, 0.5f, 0.4f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "bvyt05-fp1", (0x32uL << 32) | 1u, SharedCore, new Vector3(14f, 5f, 0f), 0.8f, new Color(0.6f, 0.5f, 0.4f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "bvyt05-fp7", (0x37uL << 32) | 1u, SharedCore, new Vector3(20f, 5f, 0f), 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "bvyt05-fp7", (0x37uL << 32) | 2u, SharedWisp, new Vector3(20.3f, 5.2f, 0f), 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f));
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/bvyt/bvyt05/");
        Assert.That(field.DrewWisp("bvyt05-fp0"), Is.False);
        Assert.That(field.DrewWisp("bvyt05-fp7"), Is.True);
        Assert.That(EffectReplacements.SkipsDraw(0), Is.False, "fp0's glow is not a pyrefly");
        Assert.That(EffectReplacements.SkipsDraw(1), Is.False, "fp1's glow is not a pyrefly");
        Assert.That(EffectReplacements.SkipsDraw(2), Is.True, "fp7's core beside its wisp is");
        Assert.That(EffectReplacements.SkipsDraw(3), Is.True);
        Assert.That(field.LiveCardCount, Is.EqualTo(1));
    }

    [Test]
    public void TheHostsMapChangeKillKeepsTheNewRoomsFlies()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var (frame, ids) = Genk01Capture(Vector3.zero);
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        // the draw view reads the new room's capture first, then the remaster tick sees the level change
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
        EffectReplacements.KillAll("/map/genk/genk01/");
        Assert.That(field.LiveCardCount, Is.EqualTo(2), "the room's own cards stay tracked");
        Assert.That(EffectReplacements.SkipsDraw(0), Is.True, "no frame of the game's cards");
        // the smoke's own kill dropped every placed fly; the same tick's Place starts the room's again
        field.Place(smoke, 1f, in ctx);
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
        // a kill for another level (the capture not read yet), or the master switch, clears them
        EffectReplacements.KillAll("/map/genk/genk02/");
        Assert.That(field.LiveCardCount, Is.EqualTo(0));
        Assert.That(EffectReplacements.SkipsDraw(0), Is.False);
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        Assert.That(field.LiveCardCount, Is.EqualTo(2), "read again after the kill");
        EffectReplacements.KillAll();
        Assert.That(field.LiveCardCount, Is.EqualTo(0));
    }

    [Test]
    public void SameUpdateRereadRemapsHiddenDrawIndicesWithoutAdvancingMotion()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");

        var snap = new PyreflyCardTracker.TrackedSnapshot[8];
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        field.EnterLevel("/map/genk/genk01/", smoke);

        // Update 100 then 101: establishes PrevPos -> CurPos interpolation step
        var f100 = Genk01Capture(Vector3.zero);
        var f101a = Genk01Capture(new Vector3(1.0f, 0f, 0f));
        field.Step(f100.Frame, i => f100.Ids[i], 100u, 0f, false, smoke, drawRevision: 1);
        field.Place(smoke, 1f, in ctx);
        field.Step(f101a.Frame, i => f101a.Ids[i], 101u, 0f, false, smoke, drawRevision: 2);
        field.Place(smoke, 0.5f, in ctx);
        Assert.That(field.SkipsDrawQuiet(0), Is.True, "initial read: draw 0 is fp7 core");
        Assert.That(field.SkipsDrawQuiet(1), Is.True, "initial read: draw 1 is fp7 wisp");
        Assert.That(field.SkipsDrawQuiet(2), Is.False, "initial read: draw 2 is fp9 pink orb");
        Assert.That(field.SkipsDrawQuiet(3), Is.True, "initial read: draw 3 is fp9 wisp");

        // Re-read of the SAME update 101 (drawRevision 3) with draw order shifted: orb first, then fp7, then fp9 wisp
        var f101b = new EffectDrawView.Frame();
        var ids101b = new List<string>();
        Vector3 off = new Vector3(1.0f, 0f, 0f);
        IntroFireTests.AddSyntheticPyreflyQuad(f101b, ids101b, "genk01-fp9", (0x202uL << 32) | 1u, Genk01Orb, new Vector3(-1095f, 18f, -640f) + off, 1.2f, new Color(0.9f, 0.3f, 0.6f, 0.8f));
        IntroFireTests.AddSyntheticPyreflyQuad(f101b, ids101b, "genk01-fp7", (0x101uL << 32) | 1u, Genk01Core, new Vector3(-1100f, 20f, -650f) + off, 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(f101b, ids101b, "genk01-fp7", (0x101uL << 32) | 2u, Genk01Wisp, new Vector3(-1100f, 20f, -650f) + off, 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f));
        IntroFireTests.AddSyntheticPyreflyQuad(f101b, ids101b, "genk01-fp9", (0x203uL << 32) | 1u, Genk01Wisp, new Vector3(-1090f, 22f, -645f) + off, 0.9f, new Color(0.3f, 0.9f, 0.7f, 0.6f));

        field.Step(f101b, i => ids101b[i], 101u, 0f, false, smoke, drawRevision: 3);
        Assert.That(field.SkipsDrawQuiet(0), Is.False, "reread: draw 0 is now the pink orb and must NOT be hidden");
        Assert.That(field.SkipsDrawQuiet(1), Is.True, "reread: draw 1 is now fp7 core");
        Assert.That(field.SkipsDrawQuiet(2), Is.True, "reread: draw 2 is now fp7 wisp");
        Assert.That(field.SkipsDrawQuiet(3), Is.True, "reread: draw 3 is fp9 wisp");

        // Motion history (PrevPos -> CurPos) was NOT overwritten by the same-update reread
        int n = field.CopyTrackedSnapshot(snap);
        Assert.That(n, Is.EqualTo(2));
        for (int i = 0; i < n; i++)
            Assert.That((snap[i].CardPos - snap[i].CardPrevPos).magnitude, Is.EqualTo(1.0f).Within(0.01f), "reread must keep PrevPos");
    }

    [Test]
    public void UnkeyedFieldDrawsAreNotTrackedAndTruncatedUnkeyedDrawsAreNeverHidden()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");

        // Unkeyed (Key == 0) draw in FieldPyreflies: never tracked or hidden (would otherwise make one fly per quad)
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        for (int q = 0; q < 6; q++)
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "genk01-fp7", 0uL, Genk01Wisp, new Vector3(q * 2f, 10f, 0f), 0.6f, new Color(0.3f, 0.9f, 0.7f, 0.6f), appendToLastDraw: q > 0);
        EffectReplacements.CaptureDraws(frame, i => ids[i], "/map/genk/genk01/");
        Assert.That(field.LiveCardCount, Is.EqualTo(0), "unkeyed field draw spawns no flies");
        Assert.That(EffectReplacements.SkipsDraw(0), Is.False, "unkeyed field draw stays drawn by the game");

        // Tracker with allowUnkeyed=true hitting _maxObserved part-way through a multi-quad draw must NOT hide that draw
        var tracker = new PyreflyCardTracker(capacity: 4, maxObserved: 4, evictWhenFull: false,
            id => id == "genk01-fp7" ? 0 : -1, (_, _) => PyreflyCardTracker.DrawKind.Trail, 0x197u, allowUnkeyed: true);
        tracker.Ingest(frame, i => ids[i], 10u, cut: false);
        Assert.That(tracker.ObservedCount, Is.EqualTo(4), "capped at maxObserved");
        Assert.That(tracker.DrawTracked(0), Is.False, "truncated unkeyed draw must NOT be hidden whole");
    }

    [Test]
    public void BuildHidesExactlyTheTrackedDrawsAndMasterSwitchRequestsRebuild()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        EffectReplacements.RegisterDrawFilter(field, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");

        var view = new EffectDrawView();
        var dummyTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            var ids = new List<string>();
            // draw 0: fp7 core (tracked -> hidden)
            IntroFireTests.AddSyntheticPyreflyQuad(view.Capture, ids, "genk01-fp7", (0x101uL << 32) | 1u, Genk01Core, new Vector3(-1100f, 20f, -650f), 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
            // draw 1: fp7 wisp, 3 quads = 18 indices (tracked -> hidden)
            for (int q = 0; q < 3; q++)
                IntroFireTests.AddSyntheticPyreflyQuad(view.Capture, ids, "genk01-fp7", (0x101uL << 32) | 2u, Genk01Wisp, new Vector3(-1100f - q * 0.3f, 20f, -650f), 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f), appendToLastDraw: q > 0);
            // draw 2: fp9 pink orb, 1 quad = 6 indices (non-pyrefly -> KEPT)
            IntroFireTests.AddSyntheticPyreflyQuad(view.Capture, ids, "genk01-fp9", (0x202uL << 32) | 1u, Genk01Orb, new Vector3(-1095f, 18f, -640f), 1.2f, new Color(0.9f, 0.3f, 0.6f, 0.8f));
            // draw 3: fp9 wisp, 1 quad = 6 indices (tracked -> hidden)
            IntroFireTests.AddSyntheticPyreflyQuad(view.Capture, ids, "genk01-fp9", (0x203uL << 32) | 1u, Genk01Wisp, new Vector3(-1090f, 22f, -645f), 0.9f, new Color(0.3f, 0.9f, 0.7f, 0.6f));
            // draw 4: fp3 core-only glow, 1 quad = 6 indices (no wisp in fp3 -> KEPT)
            IntroFireTests.AddSyntheticPyreflyQuad(view.Capture, ids, "genk01-fp3", (0x301uL << 32) | 1u, SharedCore, new Vector3(-1085f, 19f, -642f), 0.7f, new Color(0.8f, 0.7f, 0.4f, 0.8f));

            uint[] owners = { (1u << 24) | 7u, (1u << 24) | 7u, (1u << 24) | 9u, (1u << 24) | 9u, (1u << 24) | 3u };

            // Remastered: draws 0, 1, 3 hidden; draws 2 (fp9 orb) and 4 (fp3 glow) kept = 2 draws, 12 indices
            view.BuildForTest("/map/genk/genk01/", owners, dummyTex);
            Assert.That(view.Shown.Draws, Is.EqualTo(2), "Build keeps only the 2 non-pyrefly draws");
            Assert.That(view.BuiltIndicesForTest, Is.EqualTo(12), "2 quads = 12 triangle indices uploaded");
            Assert.That(view.Ids.Contains("genk01-fp7"), Is.False, "fp7 had only pyrefly draws: none shown");
            Assert.That(view.Ids.Contains("genk01-fp9"), Is.True, "fp9's pink orb stays shown");
            Assert.That(view.Ids.Contains("genk01-fp3"), Is.True, "fp3's core-only glow stays shown");
            Assert.That(field.SkippedDraws, Is.EqualTo(0), "SkippedDraws lags by one Build (previous capture)");

            // Effects: Classic (Master = false): all 5 draws restored = 7 quads = 42 indices
            EffectReplacements.Master = false;
            view.BuildForTest("/map/genk/genk01/", owners, dummyTex, bumpRevision: false);
            Assert.That(view.Shown.Draws, Is.EqualTo(5), "Master off restores all 5 classic draws");
            Assert.That(view.BuiltIndicesForTest, Is.EqualTo(42), "all 7 quads = 42 indices uploaded");
            Assert.That(view.Ids.Contains("genk01-fp7"), Is.True);

            // Effects: Remastered again (Master = true): pyrefly draws hidden again
            EffectReplacements.Master = true;
            view.BuildForTest("/map/genk/genk01/", owners, dummyTex, bumpRevision: false);
            Assert.That(view.Shown.Draws, Is.EqualTo(2), "Master back on hides exactly the 3 tracked draws again");
            Assert.That(view.BuiltIndicesForTest, Is.EqualTo(12));
        }
        finally
        {
            view.DisposeForTest();
            Object.DestroyImmediate(dummyTex);
        }
    }

    [Test]
    public void MotionStaysBoundedAndMonotonicAcrossAlternatingHighSpeedAlphas()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");

        var snap = new PyreflyCardTracker.TrackedSnapshot[8];
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        field.EnterLevel("/map/genk/genk01/", smoke);

        // Simulate ×2 / ×4 bursts: update steps by 1 or 2 each frame, viewAlpha alternating
        float[] alphas = { 0.15f, 0.85f, 0.25f, 0.90f, 0.10f, 0.75f };
        uint update = 100u;
        float prevX = float.NegativeInfinity;
        for (int step = 0; step < alphas.Length; step++)
        {
            update += (step & 1) == 0 ? 1u : 2u;
            var cap = Genk01Capture(new Vector3(step * 0.8f, 0f, 0f));
            field.Step(cap.Frame, i => cap.Ids[i], update, alphas[step], false, smoke, drawRevision: step + 1);
            field.Place(smoke, alphas[step], in ctx);
            int n = field.CopyTrackedSnapshot(snap);
            Assert.That(n, Is.EqualTo(2));
            // Fly position must lie on the segment [CardPrevPos, CardPos] and advance monotonically along +X
            for (int i = 0; i < n; i++)
            {
                float minX = Mathf.Min(snap[i].CardPrevPos.x, snap[i].CardPos.x) - 1e-4f;
                float maxX = Mathf.Max(snap[i].CardPrevPos.x, snap[i].CardPos.x) + 1e-4f;
                Assert.That(snap[i].FlyPos.x, Is.InRange(minX, maxX), $"step {step} fly {i} on segment");
            }
            if (step > 0) Assert.That(snap[0].FlyPos.x, Is.GreaterThanOrEqualTo(prevX - 1e-4f), $"step {step} moves forward");
            prevX = snap[0].FlyPos.x;
        }
    }

    [Test]
    public void NonPyreflyRoomsAndNonPyreflyDrawsSkipIdLookupsAndPass2MatchesKeyChange()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        var field = new FieldPyreflies(smoke, () => false);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");

        // Non-pyrefly room (bsil00): no wisps -> idOf is never called and ProgramCount stays 0
        var emptyRoom = new EffectDrawView.Frame();
        var emptyIds = new List<string>();
        IntroFireTests.AddSyntheticPyreflyQuad(emptyRoom, emptyIds, "bsil00-fp1", (0x11uL << 32) | 1u, Genk01Orb, Vector3.zero, 1f, Color.white);
        IntroFireTests.AddSyntheticPyreflyQuad(emptyRoom, emptyIds, "bsil00-fp2", (0x12uL << 32) | 1u, SharedCore, Vector3.right, 1f, Color.white);
        int idCalls = 0;
        field.EnterLevel("/map/bsil/bsil00/", smoke);
        field.Step(emptyRoom, i => { idCalls++; return emptyIds[i]; }, 10u, 1f, false, smoke, drawRevision: 1);
        Assert.That(idCalls, Is.EqualTo(0), "non-pyrefly room skips idOf completely");
        Assert.That(field.ProgramCount, Is.EqualTo(0));

        // Pyrefly room: Pass 2 matches a fly whose Hi32 key changed within the nearest-centre gate, keeping StableId/continuity
        field.EnterLevel("/map/genk/genk01/", smoke);
        var f1 = Genk01Capture(Vector3.zero);
        field.Step(f1.Frame, i => f1.Ids[i], 20u, 0f, false, smoke, drawRevision: 2);
        Assert.That(field.ActiveFlyCount, Is.EqualTo(2));

        var f2 = new EffectDrawView.Frame();
        var ids2 = new List<string>();
        // Same positions + small step, DIFFERENT Hi32 keys so Pass 1 misses and Pass 2 compact list must match both
        IntroFireTests.AddSyntheticPyreflyQuad(f2, ids2, "genk01-fp7", (0x901uL << 32) | 1u, Genk01Core, new Vector3(-1099.6f, 20.1f, -650f), 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(f2, ids2, "genk01-fp7", (0x901uL << 32) | 2u, Genk01Wisp, new Vector3(-1099.6f, 20.1f, -650f), 0.5f, new Color(0.2f, 0.8f, 0.6f, 0.4f));
        IntroFireTests.AddSyntheticPyreflyQuad(f2, ids2, "genk01-fp9", (0x903uL << 32) | 1u, Genk01Wisp, new Vector3(-1089.6f, 22.1f, -645f), 0.9f, new Color(0.3f, 0.9f, 0.7f, 0.6f));
        IntroFireTests.AddSyntheticPyreflyQuad(f2, ids2, "genk01-fp9", (0x902uL << 32) | 1u, Genk01Orb, new Vector3(-1095f, 18f, -640f), 1.2f, new Color(0.9f, 0.3f, 0.6f, 0.8f));
        int orbIdCalls = 0;
        field.Step(f2, i => { if (i == 3) orbIdCalls++; return ids2[i]; }, 21u, 0f, false, smoke, drawRevision: 3);
        Assert.That(orbIdCalls, Is.EqualTo(0), "non-pyrefly orb texture never invokes idOf");
        Assert.That(field.ActiveFlyCount, Is.EqualTo(2), "Pass 2 matched both flies without spawning duplicates");
        var snap = new PyreflyCardTracker.TrackedSnapshot[8];
        Assert.That(field.CopyTrackedSnapshot(snap), Is.EqualTo(2));
        for (int i = 0; i < 2; i++)
            Assert.That((snap[i].CardPos - snap[i].CardPrevPos).magnitude, Is.GreaterThan(0.3f), "Pass 2 preserved PrevPos continuity");
    }
    [Test]
    public void AKeyWhoseHeadsAreScatteredGlintsIsLeftToTheGame()
    {
        // lane B249 (ikai06, the owner's 2328 report): fp10 key 00D1E068 draws one big glow and six small glints over
        // Chappu's body under one key with no trail. Averaged into one fly its centre jumped about; the game's own
        // glints are drawn instead. A real fly's heads (core and glow share a centre) stay one tracked fly.
        const string Core = "../../../FFX_Data/GameData/PS3Data/map/ikai/ikai06/fp/tex/D3D11/14944_19_0_0_128_64.dds.phyre";
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        const ulong Glints = (0xD1E068uL << 32) | 1u, Fly = (0xD1E070uL << 32) | 1u;
        var body = new Vector3(-104f, 16f, 46f);
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "ikai06-fp10", Glints, Core, body, 4.5f, new Color(0.5f, 0.45f, 0.3f, 0.3f));
        for (int q = 0; q < 6; q++)
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "ikai06-fp10", Glints, Core, body + new Vector3((q % 3 - 1) * 1.5f, (q / 3) * 2.5f - 1.5f, 0f), 0.4f,
                new Color(0.6f, 0.55f, 0.4f, 0.6f), appendToLastDraw: true);
        var fly = new Vector3(-90f, 18f, 40f);
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "ikai06-fp10", Fly, Core, fly, 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "ikai06-fp10", Fly, Core, fly + new Vector3(0.02f, 0.01f, 0f), 0.4f, new Color(0.6f, 0.55f, 0.4f, 0.6f), appendToLastDraw: true);
        IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "ikai06-fp10", Fly, Core, fly + new Vector3(-0.02f, 0f, 0.01f), 2.5f, new Color(0.4f, 0.4f, 0.3f, 0.2f), appendToLastDraw: true);
        var tracker = new PyreflyCardTracker(capacity: 8, maxObserved: 8, evictWhenFull: false,
            id => id == "ikai06-fp10" ? 0 : -1, (_, _) => PyreflyCardTracker.DrawKind.Head, 0x249u, allowUnkeyed: false);
        tracker.Ingest(frame, i => ids[i], 10u, cut: false);
        Assert.That(tracker.ObservedCount, Is.EqualTo(1), "the scattered glints are not a card; the real fly is");
        Assert.That(tracker.ScatteredGroups, Is.EqualTo(1));
        Assert.That(tracker.DrawTracked(0), Is.False, "the glints' draw stays the game's");
        Assert.That(tracker.DrawTracked(1), Is.True, "the real fly's draw is hidden behind its tracked fly");
        // ikai06 measured: real flies spread at most 0.0102 of their widest head, glint groups at least 0.1
        Assert.That(PyreflyCardTracker.ScatteredHeads(new Vector3(0.08f, 0f, 0f), 8f), Is.False, "a fly's heads share a centre");
        Assert.That(PyreflyCardTracker.ScatteredHeads(new Vector3(0.8f, 0f, 0f), 8f), Is.True, "glints a tenth of the glow apart");
        // the widest head decides: a zero-width glint in the group (seen at ikai06 every other update) changes nothing
        Assert.That(PyreflyCardTracker.ScatteredHeads(new Vector3(3f, 2f, 0f), 8f), Is.True, "glints over the body");
    }

    // ---- lane B428: Belgemine's farewell in lmyt01 (owner report 0218): denser, gathered lower ------------------------

    private const string Lmyt01Core = "../../../FFX_Data/GameData/PS3Data/yonishi_data/dat_et/bat_eff/et_tex/tex/D3D11/15456_19_0_0_256_1024.dds.phyre";

    [Test]
    public void OnlyTheFarewellRoomIsBoosted()
    {
        Assert.That(FieldPyreflies.BoostIndex("lmyt01"), Is.GreaterThanOrEqualTo(0));
        foreach (var other in new[] { "genk01", "znkd06", "zkrn00", "bvyt00", "lmyt00", "dome00", null })
            Assert.That(FieldPyreflies.BoostIndex(other), Is.EqualTo(-1), $"{other ?? "no room"} keeps one fly per card");
        var b = FieldPyreflies.Boosts[FieldPyreflies.BoostIndex("lmyt01")];
        Assert.That(b.Extra, Is.InRange(1, 4), "denser, within the field's places");
        // at the most cards seen live (12 per update), the flies and companions fit the field's places
        Assert.That(12 * (1 + b.Extra), Is.LessThanOrEqualTo(FieldPyreflies.Capacity));
    }

    [Test]
    public void CompanionsFlyLowerAndCloserToTheSwarmsMiddle()
    {
        var b = FieldPyreflies.Boosts[FieldPyreflies.BoostIndex("lmyt01")];
        // the live farewell swarm: cards from 0.2 to 13 units up, centred near (164, 6, 1)
        var centre = new Vector3(164f, 6f, 1f);
        const float floor = 0.2f;
        var cards = new[] { new Vector3(161.2f, 7.8f, 4.6f), new Vector3(167.6f, 9.9f, 2.3f), new Vector3(161.7f, 12.6f, -3.4f),
            new Vector3(166.2f, 0.2f, 0.9f), new Vector3(168.9f, 2.0f, -2.2f) };
        float cardHeight = 0, compHeight = 0, cardSpread = 0, compSpread = 0;
        int n = 0;
        for (int c = 0; c < cards.Length; c++)
            for (int k = 0; k < b.Extra; k++)
                for (float age = 0f; age < 6f; age += 0.5f)
                {
                    var p = FieldPyreflies.CompanionPlace(in b, cards[c], centre, floor, (uint)(c * 977 + 13), k, age);
                    Assert.That(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z), Is.False);
                    Assert.That(p.y, Is.GreaterThanOrEqualTo(floor - b.Spread * 0.4f), "never far under the floor");
                    compHeight += p.y - floor; cardHeight += cards[c].y - floor;
                    compSpread += new Vector2(p.x - centre.x, p.z - centre.z).magnitude;
                    cardSpread += new Vector2(cards[c].x - centre.x, cards[c].z - centre.z).magnitude;
                    n++;
                }
        Assert.That(compHeight / n, Is.LessThan(cardHeight / n * 0.7f), "gathered lower than the game's cards");
        Assert.That(compSpread / n, Is.LessThan(cardSpread / n * 1.05f), "no wider than the swarm");
        // each companion keeps its own path: two of one fly are apart
        var a0 = FieldPyreflies.CompanionPlace(in b, cards[0], centre, floor, 5u, 0, 1f);
        var a1 = FieldPyreflies.CompanionPlace(in b, cards[0], centre, floor, 5u, 1, 1f);
        Assert.That((a0 - a1).magnitude, Is.GreaterThan(0.05f));
        // and moves smoothly: a 60th of a second moves it a little
        var s0 = FieldPyreflies.CompanionPlace(in b, cards[0], centre, floor, 5u, 0, 1f);
        var s1 = FieldPyreflies.CompanionPlace(in b, cards[0], centre, floor, 5u, 0, 1f + 1f / 60f);
        Assert.That((s0 - s1).magnitude, Is.LessThan(0.2f));
    }

    [Test]
    public void TheFarewellRoomPlacesCompanionsBesideEachCardsFlyAndGenk01DoesNot()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var ctx = new EffectContext(1f / 60f, 0.0, null, null, true, null, Matrix4x4.identity);
        // genk01: one placed fly per card, as before
        var genk = new FieldPyreflies(smoke, () => false);
        var g = Genk01Capture(Vector3.zero);
        genk.EnterLevel("/map/genk/genk01/", smoke);
        genk.Step(g.Frame, i => g.Ids[i], 100u, 1f, false, smoke);
        genk.Place(smoke, 1f, in ctx);
        Assert.That(genk.CompanionCount, Is.EqualTo(0));
        Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
        genk.Kill();
        // lmyt01: 4 cards (the shared sheets), each fly with its companions
        var field = new FieldPyreflies(smoke, () => false);
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        for (int c = 0; c < 4; c++)
        {
            ulong key = ((ulong)(0x500 + c) << 32) | 1u;
            var at = new Vector3(160f + c * 2f, 6f + c * 2f, c);
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "lmyt01-fp5", key, Lmyt01Core, at, 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
            for (int q = 0; q < 4; q++)
                IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "lmyt01-fp5", key | 2u, SharedWisp, at - new Vector3(0f, q * 0.3f, 0f), 0.5f,
                    new Color(0.2f, 0.8f, 0.6f, 0.4f), appendToLastDraw: q > 0);
        }
        field.EnterLevel("/map/lmyt/lmyt01/", smoke);
        field.Step(frame, i => ids[i], 200u, 1f, false, smoke);
        field.Place(smoke, 1f, in ctx);
        var b = FieldPyreflies.Boosts[FieldPyreflies.BoostIndex("lmyt01")];
        Assert.That(field.ActiveFlyCount, Is.EqualTo(4), "one tracked fly per card, as everywhere");
        Assert.That(field.CompanionCount, Is.EqualTo(4 * b.Extra));
        Assert.That(smoke.PlacedShowing, Is.EqualTo(4 * (1 + b.Extra)));
        // a frame later the same handles move (no respawn)
        field.Place(smoke, 1f, in ctx);
        Assert.That(field.CompanionCount, Is.EqualTo(4 * b.Extra));
        Assert.That(smoke.PlacedShowing, Is.EqualTo(4 * (1 + b.Extra)));
        // the cards gone: the companions go with them
        field.Step(new EffectDrawView.Frame(), _ => null, 260u, 1f, false, smoke);
        field.Tick("lmyt01-fp5", in ctx);
        field.Kill();
        Assert.That(field.CompanionCount, Is.EqualTo(0));
    }

    // lane B584 (owner report 2026-12-21, sins06 farewell, EventFrame 2270): the shot's own camera and Auron's own flies,
    // from the test-box probe (FarplaneProbe at 2268). The game circles its 8 flies round Auron's root about 10 units out,
    // while the cutscene poses his body towards the camera; the 17.8-degree close-up holds none of them
    private static readonly Vector3[] Sins06Flies =
    {
        new(6.038f, 21.496f, -124.547f), new(-2.302f, 16.475f, -135.701f), new(0.652f, 13.694f, -133.888f),
        new(4.622f, 12.435f, -133.944f), new(1.327f, 11.770f, -131.403f), new(6.284f, 13.558f, -128.816f),
        new(7.517f, 21.359f, -136.121f), new(0.691f, 18.453f, -136.278f),
    };
    private static readonly Vector3 Sins06AuronRoot = new(2.710f, 0f, -131.721f);
    // his drawn body, posed towards the camera: head at viewport (0.45, 0.62), 12 units deep
    private static readonly Bounds Sins06AuronBody = new(new Vector3(3.67f, 9.36f, -113.94f), new Vector3(4f, 20f, 4f));

    private static Camera Sins06Camera(GameObject go)
    {
        var camera = go.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(14.816f, 15.700f, -109.781f), Quaternion.Euler(354.223f, 251.138f, 0f));
        camera.fieldOfView = 17.83f;
        camera.nearClipPlane = 1f;
        camera.farClipPlane = 65536f;
        camera.aspect = 16f / 9f;
        return camera;
    }

    private static (EffectDrawView.Frame Frame, List<string> Ids) Sins06Capture(Vector3 offset)
    {
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        for (int c = 0; c < Sins06Flies.Length; c++)
        {
            ulong key = ((ulong)(0x600 + c) << 32) | 1u;
            var at = Sins06Flies[c] + offset;
            IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "sins06-fp23", key, SharedCore, at, 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
            for (int q = 0; q < 4; q++)
                IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "sins06-fp23", key | 2u, SharedWisp, at - new Vector3(0f, q * 0.3f, 0f), 0.5f,
                    new Color(0.2f, 0.8f, 0.6f, 0.4f), appendToLastDraw: q > 0);
        }
        return (frame, ids);
    }

    [Test]
    public void ACloseUpOfAPersonTheSwarmCirclesKeepsSmallDimFliesOnThePicture()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var go = new GameObject("FieldPyrefliesTests sins06 close-up");
        try
        {
            var camera = Sins06Camera(go);
            bool cutscene = true;
            var people = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, Sins06AuronBody) };
            var field = new FieldPyreflies(smoke, () => false, into =>
            {
                if (!cutscene) return false;
                into.AddRange(people);
                return true;
            });
            var ctx = new EffectContext(1f / 60f, 0.0, null, camera, true, null, Matrix4x4.identity);
            var cap = Sins06Capture(Vector3.zero);
            field.EnterLevel("/map/sins/sins06/", smoke);
            field.Step(cap.Frame, i => cap.Ids[i], 2268u, 1f, false, smoke);
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.ActiveFlyCount, Is.EqualTo(Sins06Flies.Length), "one tracked fly per card, as everywhere");
            for (int c = 0; c < Sins06Flies.Length; c++)
                Assert.That(FieldPyreflies.OnPicture(camera, Sins06Flies[c], 0.05f), Is.False, $"the game's fly {c} is off the picture (the report)");

            // the class: a close-up of the person the swarm circles keeps flies on the picture, small and dimmer
            Assert.That(field.KeeperCount, Is.GreaterThan(0), "the close-up keeps flies on the picture");
            Assert.That(field.KeeperCount, Is.LessThanOrEqualTo(FieldPyreflies.MaxKeepers));
            Assert.That(smoke.PlacedShowing, Is.EqualTo(Sins06Flies.Length + field.KeeperCount));
            var pos = new List<Vector3>();
            var width = new List<float>();
            field.KeepersForTest(pos, width);
            float pxPerDist = PyreSmoke.ViewHeight(camera) / 540f;
            var eye = camera.transform.position;
            for (int k = 0; k < pos.Count; k++)
            {
                Assert.That(FieldPyreflies.OnPicture(camera, pos[k], 0f), Is.True, $"keeper {k} at {pos[k]} is on the picture");
                float depth = Vector3.Dot(pos[k] - eye, camera.transform.forward);
                Assert.That(depth, Is.GreaterThan(camera.nearClipPlane * 2f), $"keeper {k} is well past the near plane");
                float halfPx = width[k] / (depth * pxPerDist);
                Assert.That(halfPx, Is.LessThanOrEqualTo(FieldPyreflies.KeeperMaxHalfPx * 1.001f), $"keeper {k}'s head on the screen");
            }

            // the same handles a frame later (no respawn, no growth)
            int kept = field.KeeperCount;
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.KeeperCount, Is.EqualTo(kept));
            Assert.That(smoke.PlacedShowing, Is.EqualTo(Sins06Flies.Length + kept));

            // the player has control again (or a battle): the keepers go, the room's own flies stay
            cutscene = false;
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.KeeperCount, Is.EqualTo(0), "no keepers outside a cutscene");
            cutscene = true;

            // a wide shot that holds the room's own flies: no keepers
            camera.transform.SetPositionAndRotation(new Vector3(40f, 20f, -132f), Quaternion.LookRotation(new Vector3(3f, 16f, -132f) - new Vector3(40f, 20f, -132f)));
            camera.fieldOfView = 50f;
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.KeeperCount, Is.EqualTo(0), "the swarm is in view: nothing added");

            // the close-up of someone the swarm does not circle (Tidus, 20 units away): no keepers
            var tidus = Sins06Camera(new GameObject("FieldPyrefliesTests tidus"));
            try
            {
                var ctx2 = new EffectContext(1f / 60f, 0.0, null, tidus, true, null, Matrix4x4.identity);
                people.Clear();
                people.Add(new FieldPyreflies.SceneBody(new Vector3(6.45f, 0f, -114.89f), Sins06AuronBody));
                field.Place(smoke, 1f, in ctx2);
                Assert.That(field.KeeperCount, Is.EqualTo(0), "the swarm is round someone else");
            }
            finally { Object.DestroyImmediate(tidus.gameObject); }
            field.Kill();
            Assert.That(field.KeeperCount, Is.EqualTo(0));
        }
        finally { Object.DestroyImmediate(go); }
    }

    // review of B584: the keepers fly round the body, at and behind its middle depth, so the body hides the ones behind
    // it and none is drawn over the face (the lane's keepers sat at 0.35 of the depth, on Auron's forehead and glasses)
    [Test]
    public void KeepersNeverComeNearerThanTheBodysMiddle()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var go = new GameObject("FieldPyrefliesTests sins06 keeper depth");
        try
        {
            var camera = Sins06Camera(go);
            var people = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, Sins06AuronBody) };
            var field = new FieldPyreflies(smoke, () => false, into => { into.AddRange(people); return true; });
            var ctx = new EffectContext(1f / 60f, 0.0, null, camera, true, null, Matrix4x4.identity);
            var cap = Sins06Capture(Vector3.zero);
            field.EnterLevel("/map/sins/sins06/", smoke);
            field.Step(cap.Frame, i => cap.Ids[i], 2268u, 1f, false, smoke);
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.KeeperCount, Is.GreaterThan(0), "the close-up keeps flies on the picture");
            // the body's middle depth: its box's nearest and farthest corners along the view
            var box = Sins06AuronBody;
            float z0 = float.MaxValue, z1 = float.MinValue;
            for (int c = 0; c < 8; c++)
            {
                var corner = box.center + Vector3.Scale(box.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                float z = camera.WorldToViewportPoint(corner).z;
                z0 = Mathf.Min(z0, z);
                z1 = Mathf.Max(z1, z);
            }
            float middle = 0.5f * (z0 + z1);
            var pos = new List<Vector3>();
            var width = new List<float>();
            field.KeepersForTest(pos, width);
            for (int k = 0; k < pos.Count; k++)
                Assert.That(camera.WorldToViewportPoint(pos[k]).z, Is.GreaterThanOrEqualTo(middle - 1e-2f),
                    $"keeper {k} at {pos[k]} is nearer the camera than the body's middle ({middle:F2})");
            field.Kill();
        }
        finally { Object.DestroyImmediate(go); }
    }

    // review of B584: a room's ambient flies spread over the whole room (Macalania, the Farplane, Guadosalam) are no one's
    // swarm: a cutscene close-up of anyone there adds no keepers. The lane's gate took any swarm whose middle lay within
    // its own reach of the person, so a wide enough swarm claimed every close-up in the room
    [Test]
    public void ARoomWideSwarmIsNoOnesAndKeepsNoFlies()
    {
        var smoke = new PyreSmoke(null);
        EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
        if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
        var go = new GameObject("FieldPyrefliesTests ambient swarm");
        try
        {
            var camera = Sins06Camera(go);
            var people = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, Sins06AuronBody) };
            var field = new FieldPyreflies(smoke, () => false, into => { into.AddRange(people); return true; });
            var ctx = new EffectContext(1f / 60f, 0.0, null, camera, true, null, Matrix4x4.identity);
            // the sins06 flies and four more spread across the room behind the camera (all off the picture)
            var frame = new EffectDrawView.Frame();
            var ids = new List<string>();
            var spread = new List<Vector3>(Sins06Flies)
            {
                Sins06AuronRoot + new Vector3(60f, 14f, 0f), Sins06AuronRoot + new Vector3(42f, 18f, 42f),
                Sins06AuronRoot + new Vector3(60f, 20f, 30f), Sins06AuronRoot + new Vector3(42f, 12f, -42f),
            };
            for (int c = 0; c < spread.Count; c++)
            {
                ulong key = ((ulong)(0x700 + c) << 32) | 1u;
                IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "sins06-fp23", key, SharedCore, spread[c], 0.8f, new Color(0.5f, 0.45f, 0.3f, 0.7f));
                for (int q = 0; q < 4; q++)
                    IntroFireTests.AddSyntheticPyreflyQuad(frame, ids, "sins06-fp23", key | 2u, SharedWisp, spread[c] - new Vector3(0f, q * 0.3f, 0f), 0.5f,
                        new Color(0.2f, 0.8f, 0.6f, 0.4f), appendToLastDraw: q > 0);
            }
            field.EnterLevel("/map/sins/sins06/", smoke);
            field.Step(frame, i => ids[i], 2268u, 1f, false, smoke);
            field.Place(smoke, 1f, in ctx);
            Assert.That(field.ActiveFlyCount, Is.EqualTo(spread.Count), "one tracked fly per card");
            for (int c = 0; c < spread.Count; c++)
                Assert.That(FieldPyreflies.OnPicture(camera, spread[c], 0.05f), Is.False, $"fly {c} is off the picture");
            Assert.That(field.KeeperCount, Is.EqualTo(0), "a swarm spread over the room is no one's: no keepers");
            // the same gate, directly: the swarm's reach above its person's drawn height refuses the close-up
            Assert.That(FieldPyreflies.CloseUpFrame(camera, people, new Vector3(3.1f, 16.16f, -132.59f), Sins06AuronBody.size.y * 1.5f,
                out _, out _, out _), Is.False);
            field.Kill();
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void CloseUpFrameRefusesFarShotsAndBadInput()
    {
        var go = new GameObject("FieldPyrefliesTests frame");
        try
        {
            var camera = Sins06Camera(go);
            var centre = new Vector3(3.1f, 16.16f, -132.59f);
            var people = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, Sins06AuronBody) };
            Assert.That(FieldPyreflies.CloseUpFrame(camera, people, centre, 10.1f, out var anchor, out float scale, out float maxWidth), Is.True);
            Assert.That(scale, Is.GreaterThan(0f).And.LessThanOrEqualTo(1f));
            Assert.That(maxWidth, Is.GreaterThan(0f));
            var v = camera.WorldToViewportPoint(anchor);
            // the anchor is clamped to these bands; allow float round-off from the projection round trip
            Assert.That(v.x, Is.InRange(0.3f - 1e-3f, 0.7f + 1e-3f));
            Assert.That(v.y, Is.InRange(0.35f - 1e-3f, 0.7f + 1e-3f));
            // the same body far away fills little of the picture: not a close-up
            var far = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, new Bounds(Sins06AuronBody.center + camera.transform.forward * 300f, Sins06AuronBody.size)) };
            Assert.That(FieldPyreflies.CloseUpFrame(camera, far, centre, 10.1f, out _, out _, out _), Is.False);
            // behind the camera
            var behind = new List<FieldPyreflies.SceneBody> { new(Sins06AuronRoot, new Bounds(camera.transform.position - camera.transform.forward * 10f, Sins06AuronBody.size)) };
            Assert.That(FieldPyreflies.CloseUpFrame(camera, behind, centre, 10.1f, out _, out _, out _), Is.False);
            Assert.That(FieldPyreflies.CloseUpFrame(camera, people, new Vector3(float.NaN, 0f, 0f), 10f, out _, out _, out _), Is.False);
            Assert.That(FieldPyreflies.CloseUpFrame(camera, people, centre, float.NaN, out _, out _, out _), Is.False);
            Assert.That(FieldPyreflies.CloseUpFrame(camera, new List<FieldPyreflies.SceneBody>(), centre, 10f, out _, out _, out _), Is.False);
        }
        finally { Object.DestroyImmediate(go); }
    }
}
