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
        // a refused card is one draw here except fp7's (core + wisp): either way every refused card stays drawn
        Assert.That(shown, Is.InRange(field.RefusedCards, field.RefusedCards + 1), "every refused card is drawn by the game: none goes missing");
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
}
