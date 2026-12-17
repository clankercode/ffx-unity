// FFXU (lane C1, shadow-harness): the shadow report and the checkpoints' comparisons, with synthetic values only.
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Game.Saves;
using FFXU.Interop;
using FFXU.Runtime.DebugTools;
using FFXU.Shadow;
using NUnit.Framework;

public sealed class ShadowTests
{
    private static readonly ShadowSample At = new(120, "saveLoad", "savesforviewer/7");

    [Test]
    public void TheReportCountsAndKeepsTheFirstMismatchOfAField()
    {
        var r = new ShadowReport { Replay = "--shadow --devsave=7" };
        Assert.That(r.Compare(At, "gil", 100u, 100u), Is.True);
        Assert.That(r.Compare(At, "party.hp", 5u, 6u, "party[3].hp"), Is.False);
        Assert.That(r.Compare(new ShadowSample(121, "saveLoad", "x"), "party.hp", 1u, 2u, "party[4].hp"), Is.False);
        r.MissingSample(At, "map", "never settled");
        r.NotComparable("saveLoad", "previousMap", "rewritten");
        Assert.That((r.Checks, r.Matches, r.Mismatches, r.Missing, r.Unsupported), Is.EqualTo((3, 1, 2, 1, 1)));
        string json = r.ToJson();
        Assert.That(json, Does.Contain("\"saveLoad.party.hp\":{\"checks\":2,\"match\":0,\"mismatch\":2,\"missing\":0,"
            + "\"firstMismatch\":{\"update\":120,\"checkpoint\":\"saveLoad\",\"resource\":\"savesforviewer/7\","
            + "\"field\":\"saveLoad.party[3].hp\",\"csharp\":\"5\",\"native\":\"6\",\"replay\":\"--shadow --devsave=7\"}}"));
        Assert.That(json, Does.Contain("\"firstMissing\":{\"update\":120,\"checkpoint\":\"saveLoad\",\"resource\":\"savesforviewer/7\","
            + "\"field\":\"saveLoad.map\",\"reason\":\"never settled\""));
        Assert.That(json, Does.Contain("\"unsupported\":{\"saveLoad.previousMap\":{\"count\":1,\"reason\":\"rewritten\"}}"));
        Assert.That(json, Does.StartWith("{\"replay\":\"--shadow --devsave=7\",\"run\":{},\"summary\":{\"checks\":3,"));
        Assert.That(r.SummaryLine("/r.json"), Does.StartWith("ffx shadow: 3 checks, 1 match, 2 mismatch, 1 missing, 1 unsupported"));
        Assert.That(r.SummaryLine("/r.json"), Does.EndWith("; report /r.json"));
    }

    [Test]
    public void BytesCompareAsHexAndNumbersInvariantly()
    {
        Assert.That(ShadowReport.Text(new byte[] { 0, 0xab, 0x10 }), Is.EqualTo("00ab10"));
        Assert.That(ShadowReport.Text(1.5), Is.EqualTo("1.5"));
        Assert.That(ShadowReport.Text<string?>(null), Is.EqualTo("null"));
        var r = new ShadowReport();
        Assert.That(r.CompareWithin(At, "playTime", 100, 130, 0, 60), Is.True);
        Assert.That(r.CompareWithin(At, "playTime", 100, 99, 0, 60), Is.False);
    }

    [Test]
    public void TheReportEscapesTextInJson()
    {
        var r = new ShadowReport();
        r.Compare(new ShadowSample(1, "message", "w"), "text", "a\"b\\c\nd\u0001", "x");
        Assert.That(r.ToJson(), Does.Contain("\"csharp\":\"a\\\"b\\\\c\\nd\\u0001\""));
    }

    [Test]
    public void CostIsKeptPerCheckpointActiveAndIdle()
    {
        var r = new ShadowReport();
        r.Cost("roomScript", false, 0.01);
        r.Cost("roomScript", false, 0.03);
        r.Cost("roomScript", true, 2.5);
        var c = r.Checkpoints["roomScript"];
        Assert.That((c.IdleCalls, c.ActiveCalls), Is.EqualTo((2, 1)));
        Assert.That(c.IdleMaxMs, Is.EqualTo(0.03).Within(1e-9));
        Assert.That(c.ActiveMs, Is.EqualTo(2.5).Within(1e-9));
    }

    private static byte[] Block()
    {
        var b = new byte[SaveState.ViewerSize];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(SaveState.ScenarioOffset), 0x0110);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(SaveFile.ScriptStorageOffset + SaveFields.StoryProgress), 0x0110);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(SaveState.GilOffset), 1234);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(SaveState.TimeOffset), 600);
        b[SaveState.FrontlineOffset] = 0; b[SaveState.FrontlineOffset + 1] = 1; b[SaveState.FrontlineOffset + 2] = 0xff;
        for (int i = 0; i < SaveState.BacklineLength; i++) b[SaveState.BacklineOffset + i] = 0xff;
        b[SaveState.KeyItemsOffset] = 0x81;
        b[SaveState.SharedCommandsOffset + 3] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(SaveState.ItemIdsOffset + 2 * 2), 0x2001);
        b[SaveState.ItemCountsOffset + 2] = 9;
        int ply = SaveState.PlyOffset + SaveState.PlySize * 1;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ply + 0x1c), 520);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ply + 0x24), 600);
        b[ply + 0x2c] = 1;
        b[ply + 0x2f] = 15;
        Encoding.ASCII.GetBytes("ab").CopyTo(b, SaveState.NamesOffset + SaveState.NameSize * 1);
        return b;
    }

    private static Snapshot Matching(byte[] block)
    {
        var cs = new SaveState(block);
        var s = new Snapshot { Update = 120 };
        s.World.Story = cs.Scenario;
        s.Save.Valid = true;
        s.Save.Gil = cs.Gil;
        s.Save.PlayTime = cs.PlayTime + 3;
        s.Save.Frontline = cs.Frontline.ToArray();
        s.Save.Backline = cs.Backline.ToArray();
        s.Save.KeyItems = cs.KeyItems.ToArray();
        s.Save.SharedCommands = cs.SharedCommands.ToArray();
        s.Save.Items.Add(new ItemStack { Slot = 2, Id = 0x2001, Count = 9 });
        for (int i = 0; i < SaveState.PlyCount; i++)
        {
            var p = cs.Character(i);
            s.Save.Members.Add(new PartyMember
            {
                Index = (byte)i, Name = cs.Name(i).ToArray(), Joined = p.Joined, Hp = p.Hp, Mp = p.Mp, MaxHp = p.MaxHp,
                MaxMp = p.MaxMp, Stats = p.Stats.ToArray(), Ap = p.Ap, TotalAp = p.TotalAp, SphereLevels = p.SphereLevels,
                LimitCharge = p.LimitCharge, LimitChargeMax = p.LimitChargeMax, Weapon = p.Weapon, Armour = p.Armour,
                Commands = p.Commands.ToArray(), OverdriveMode = p.OverdriveMode, OverdriveModes = p.OverdriveModes,
            });
        }
        return s;
    }

    [Test]
    public void ASaveBlockMatchesTheSnapshotThatCarriesIt()
    {
        var block = Block();
        var r = new ShadowReport();
        SaveLoadCheckpoint.CompareBlock(r, At, new SaveState(block), Matching(block));
        Assert.That(r.Mismatches, Is.EqualTo(0), r.ToJson());
        Assert.That(r.Checks, Is.GreaterThan(18 * 17));
    }

    [Test]
    public void ASaveMismatchNamesTheCharacterAndTheItemSlot()
    {
        var block = Block();
        var s = Matching(block);
        s.Save.Members[1].Hp = 1;
        s.Save.Items[0].Count = 8;
        s.Save.Items.Add(new ItemStack { Slot = 5, Id = 1, Count = 1 });
        var r = new ShadowReport();
        SaveLoadCheckpoint.CompareBlock(r, At, new SaveState(block), s);
        Assert.That(r.Fields["saveLoad.party.hp"].FirstMismatch!.Field, Is.EqualTo("saveLoad.party[1].hp"));
        Assert.That(r.Fields["saveLoad.items.count"].FirstMismatch!.Field, Is.EqualTo("saveLoad.items[2].count"));
        Assert.That(r.Fields["saveLoad.items.used"].Mismatches, Is.EqualTo(1));
        Assert.That(r.Fields["saveLoad.items.id"].Mismatches, Is.EqualTo(1));
    }

    [Test]
    public void AnUnreadableSaveBlockIsAMissingSample()
    {
        var r = new ShadowReport();
        SaveLoadCheckpoint.CompareBlock(r, At, new SaveState(Block()), new Snapshot());
        Assert.That((r.Checks, r.Missing), Is.EqualTo((0, 1)));
    }

    [Test]
    public void TheRoomComparesReturnMapAndEntrance()
    {
        var r = new ShadowReport();
        SaveLoadCheckpoint.CompareRoom(r, At, 132, 2, new World { Map = 132, Entrance = 3 });
        Assert.That(r.Fields["saveLoad.map"].Matches, Is.EqualTo(1));
        Assert.That(r.Fields["saveLoad.entrance"].FirstMismatch!.Native, Is.EqualTo("3"));
    }

    [Test]
    public void TheSaveCheckpointWaitsForTheAnswerThenComparesOnce()
    {
        var block = Block();
        var file = new byte[ViewerSave.FileSize];
        block.CopyTo(file, SaveFile.StateOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(SaveFile.StateOffset + 0xba), 132);
        var r = new ShadowReport();
        var c = new ShadowContext(r, new ShadowSources(p => p == ViewerSave.ArchivePath(7) ? file : throw new Exception(p)), null)
        {
            DevSave = 7,
        };
        var cp = new SaveLoadCheckpoint();
        c.Snapshot = Matching(block);
        Assert.That(cp.Observe(c), Is.False, "no answer yet");
        c.RequestResult = "developer save 7 map 132 entrance 0 scenario 272";
        c.RequestResultUpdate = 119;
        Assert.That(cp.Observe(c), Is.True);
        Assert.That(r.Mismatches, Is.EqualTo(0), r.ToJson());
        var settled = Matching(block);
        settled.Update = 121;
        settled.World.Map = 132;
        c.Snapshot = settled;
        Assert.That(cp.Observe(c), Is.True);
        Assert.That(r.Fields["saveLoad.map"].Matches, Is.EqualTo(1));
        settled.Update = 122;
        Assert.That(cp.Observe(c), Is.False, "done");
        cp.Finish(c);
        Assert.That(r.Missing, Is.EqualTo(0));
    }

    /// <summary>A developer save's block as its file holds it on a late save: Tidus's stored maximum HP 4520 (100
    /// over his bonus, 520, and the grid's, 3900), current HP 4520.</summary>
    private static byte[] RebuiltBlock(out int tidus)
    {
        tidus = 1;
        var block = Block();
        int ply = SaveState.PlyOffset + SaveState.PlySize * tidus;
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(ply + 0x1c), 4520);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(ply + 0x24), 4520);
        return block;
    }

    /// <summary>The matching snapshot after B490's rebuild of a developer save: max HP from bonus, grid and gear
    /// (4,420), current HP clamped to it, Strength from the grid (55), and the commands MsSetSaveParam merged.</summary>
    private static Snapshot RebuiltLive(byte[] block, int tidus)
    {
        var s = Matching(block);
        s.Save.Members[tidus].MaxHp = 4420;
        s.Save.Members[tidus].Hp = 4420;
        s.Save.Members[tidus].Stats[0] = 55;
        s.Save.Members[tidus].Commands[0] ^= 0xff;
        return s;
    }

    [Test]
    public void ARebuiltDeveloperSaveDoesNotCompareWhatTheRebuildWorksOut()
    {
        var block = RebuiltBlock(out int tidus);
        var live = RebuiltLive(block, tidus);
        var at = new ShadowSample(120, "saveLoad", "savesforviewer/108");
        // The rebuilt fields differ from the file: not a mismatch, not compared (each with its reason).
        var r = new ShadowReport();
        SaveLoadCheckpoint.CompareParty(r, at, new SaveState(block), live.Save, rebuilt: true);
        Assert.That(r.Mismatches, Is.EqualTo(0), r.ToJson());
        Assert.That(r.Checks, Is.GreaterThan(0), "the other party fields are still compared");
        foreach (string field in new[] { "party.hp", "party.mp", "party.maxHp", "party.maxMp", "party.stats", "party.commands" })
            Assert.That(r.Fields.ContainsKey("saveLoad." + field), Is.False, field + " is not compared after a rebuild");
        Assert.That(r.Unsupported, Is.EqualTo(6));
        Assert.That(r.ToJson(), Does.Contain("\"saveLoad.party.maxHp\":{\"count\":1,\"reason\":\"the rebuild"));
        // A field the rebuild does not write is still compared: a wrong AP is a mismatch, and the rest still match.
        live.Save.Members[tidus].Ap = 7;
        var bad = new ShadowReport();
        SaveLoadCheckpoint.CompareParty(bad, at, new SaveState(block), live.Save, rebuilt: true);
        Assert.That(bad.Fields["saveLoad.party.ap"].FirstMismatch!.Field, Is.EqualTo("saveLoad.party[1].ap"));
        Assert.That(bad.Mismatches, Is.EqualTo(1), bad.ToJson());
        // Without the rebuild the same file and snapshot still mismatch on the derived fields (the old rule).
        var plain = new ShadowReport();
        SaveLoadCheckpoint.CompareBlock(plain, at, new SaveState(block), RebuiltLive(block, tidus));
        Assert.That(plain.Fields.ContainsKey("saveLoad.party.maxHp"), Is.True);
        Assert.That(plain.Fields["saveLoad.party.maxHp"].Mismatches, Is.EqualTo(1));
        Assert.That(plain.Fields["saveLoad.party.stats"].Mismatches, Is.EqualTo(1));
        Assert.That(plain.Fields["saveLoad.party.hp"].Mismatches, Is.EqualTo(1));
    }

    [Test]
    public void TheSaveCheckpointTreatsADeveloperBootAsRebuilt()
    {
        var block = RebuiltBlock(out int tidus);
        var file = new byte[ViewerSave.FileSize];
        block.CopyTo(file, SaveFile.StateOffset);
        var r = new ShadowReport();
        var c = new ShadowContext(r, new ShadowSources(p => p == ViewerSave.ArchivePath(7) ? file : throw new Exception(p)), null)
        {
            DevSave = 7, RequestResult = "developer save 7 map 132 entrance 0 scenario 272", RequestResultUpdate = 119,
        };
        c.Snapshot = RebuiltLive(block, tidus);
        c.Snapshot.Update = 120;
        var cp = new SaveLoadCheckpoint();
        Assert.That(cp.Observe(c), Is.True);
        Assert.That(r.Mismatches, Is.EqualTo(0), r.ToJson());
        Assert.That(r.Fields.ContainsKey("saveLoad.party.maxHp"), Is.False);
        Assert.That(r.Fields.ContainsKey("saveLoad.party.ap"), Is.True);
        Assert.That(r.Unsupported, Is.EqualTo(8), "six rebuilt party fields and the block's two known ones");
    }

    [Test]
    public void ARefusedSaveIsMissingNotMismatched()
    {
        var r = new ShadowReport();
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception()), null)
        {
            DevSave = 7, RequestResult = "err no event runs yet", RequestResultUpdate = 10,
        };
        c.Snapshot = new Snapshot { Update = 11 };
        new SaveLoadCheckpoint().Observe(c);
        Assert.That((r.Mismatches, r.Missing), Is.EqualTo((0, 1)));
    }

    [Test]
    public void ADevBootNoteIsNotARequestAnswer()
    {
        // lane B496: the dev-save rebuild line follows the request's answer in the native request results and
        // carries the devboot: prefix, so a reader that picks its own answer skips it.
        const string load = "developer save 108 map 322 entrance 0 scenario 272";
        const string rebuilt = "devboot: developer save 108: the sphere grid's totals rebuilt after the developers' loader: Tidus Strength 15 -> 55, max HP 520 -> 4420";
        const string refused = "devboot: developer save 108: the sphere grid's totals were not rebuilt: the game refused the call";
        Assert.That(FfxGame.IsDevBootNote(load), Is.False);
        Assert.That(FfxGame.IsDevBootNote(rebuilt), Is.True);
        Assert.That(FfxGame.IsDevBootNote(refused), Is.True);
        Assert.That(FfxGame.RequestAnswers(new[] { load, rebuilt }), Is.EqualTo(new[] { load }),
            "a drainer gets the request's own answer, not the note after it");
        Assert.That(FfxGame.RequestAnswers(new[] { rebuilt, refused }), Is.Empty);
        string? last = null;
        foreach (string r in FfxGame.RequestAnswers(new[] { load, rebuilt })) last = r;
        Assert.That(last, Is.EqualTo(load), "a reader keeping the last line still keeps the answer");
    }

    [Test]
    public void RequestResultsReturnsAnswersWithoutDevBootNotes()
    {
        // The filter is in FfxGame.RequestResults itself, so every drainer (GameHost, StateOverlay,
        // RoomWarpSelfTest, the self-tests) only ever sees answers.
        string source = System.IO.File.ReadAllText(System.IO.Path.Combine(UnityEngine.Application.dataPath,
            "FFXU/Interop/FfxGame.cs"));
        int at = source.IndexOf("public string[] RequestResults()", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0));
        int end = source.IndexOf(';', at);
        Assert.That(source.Substring(at, end - at), Does.Contain("RequestAnswers("));
    }

    private static AtelScriptData Native(params (int Kind, uint[] Entries, uint[] Labels, int Instructions)[] workers)
    {
        var list = new AtelWorkerData[workers.Length];
        for (int i = 0; i < workers.Length; i++)
        {
            var (kind, entries, labels, n) = workers[i];
            var e = new AtelEntryPoint[entries.Length];
            for (int k = 0; k < e.Length; k++) e[k] = new AtelEntryPoint(k, entries[k]);
            var l = new AtelLabel[labels.Length];
            for (int k = 0; k < l.Length; k++) l[k] = new AtelLabel(k, labels[k]);
            var ins = new AtelInstruction[n];
            for (int k = 0; k < n; k++) ins[k] = new AtelInstruction((uint)k, "nop", null, -1);
            list[i] = new AtelWorkerData(i, kind, "k", false, false, e, l, ins);
        }
        return new AtelScriptData(true, false, 1, "ev", "", "", "src", 0, -1, 0, "", Array.Empty<AtelControllerInfo>(), list);
    }

    [Test]
    public void OffsetsAreListedInHex()
    {
        Assert.That(RoomScriptCheckpoint.Offsets(new uint[] { 0, 0x1a, 0x100 }), Is.EqualTo("0,1a,100"));
        Assert.That(RoomScriptCheckpoint.Offsets(new[] { new AtelEntryPoint(0, 0x1a) }), Is.EqualTo("1a"));
        var data = Native((2, new uint[] { 4 }, new uint[] { 9, 10 }, 3));
        Assert.That(RoomScriptCheckpoint.Offsets(data.Workers[0].Labels), Is.EqualTo("9,a"));
    }

    [Test]
    public void BattleMonstersAreListedInSlotOrderAsTheBattleCarriesThem()
    {
        Assert.That(BattleStartCheckpoint.MonsterList(new ushort?[] { 0x1046, null, 0x1047, null }), Is.EqualTo("1046,1047"));
        Assert.That(BattleStartCheckpoint.MonsterList(new List<int> { 0x1046, 0x1047 }), Is.EqualTo("1046,1047"));
        var fxbc = new byte[464];
        Encoding.ASCII.GetBytes("bsil07_00").CopyTo(fxbc, 56);
        Assert.That(BattleStartCheckpoint.CameraFileName(fxbc), Is.EqualTo("bsil07_00"));
        Encoding.ASCII.GetBytes("abcdefghijkl").CopyTo(fxbc, 56);
        Assert.That(BattleStartCheckpoint.CameraFileName(fxbc), Is.EqualTo("abcdefghijkl"), "12 bytes, no 0");
    }

    [Test]
    public void TheBattleArgumentParsesThreeNumbers()
    {
        Assert.That(ShadowHarness.ParseBattle("8,0,4"), Is.EqualTo((8, 0, 4)));
        Assert.That(ShadowHarness.ParseBattle("8,0"), Is.Null);
        Assert.That(ShadowHarness.ParseBattle(null), Is.Null);
    }

    [Test]
    public void MessagesFoldOnlyTheTurnedOpeningQuote()
    {
        var r = new ShadowReport();
        var at = new ShadowSample(5, "message", "window 0");
        MessageCheckpoint.Compare(r, at, "We called it ”Sin.”", "We called it “Sin.”");
        Assert.That(r.Fields["message.text"].Matches, Is.EqualTo(1));
        Assert.That(r.Fields["message.quotes"].Mismatches, Is.EqualTo(1));
        MessageCheckpoint.Compare(r, at, "Wakka", "Wakko");
        Assert.That(r.Fields["message.text"].Mismatches, Is.EqualTo(1));
    }

    [Test]
    public void MessagesIgnoreTheCoresSpeakerMark()
    {
        // Review of lane B274: the core's speaker mark is FFXU's own, never in the game's bytes C0 decodes.
        var r = new ShadowReport();
        var at = new ShadowSample(5, "message", "window 0");
        MessageCheckpoint.Compare(r, at, "Zorvo\nGo.", "Zorvo" + FFXU.Runtime.UI.MessageView.SpeakerMark + "\nGo.");
        Assert.That(r.Fields["message.text"].Matches, Is.EqualTo(1));
        Assert.That(r.Fields["message.quotes"].Matches, Is.EqualTo(1));
    }

    [Test]
    public void ControlCodesKeepTheirHexArgumentUnderUnitysRuntime()
    {
        // The shadow harness's first mismatch (lane C1): under Mono an interpolated "{{{b:x2}:{arg:x2}}}" printed "x2".
        var cs = new FFXU.Game.Atel.Text.Charset(Encoding.UTF8.GetBytes("xy{x"), FFXU.Game.Atel.Text.GameLanguage.English);
        var bytes = new byte[] { 0x30, 0x09, 0x30, 0x10, 0xff, 0x0a, 0x41, 0x01, 0x32 };
        Assert.That(cs.Glyphs(bytes), Is.EqualTo("x{09:30}{10:ff}{0a:41}{01}{{"));
        Assert.That(cs.Decode(new byte[] { 0x09, 0x30 }), Is.EqualTo("{09:30}"));
        Assert.That(cs.Display(new byte[] { 0x0a, 0x41 }), Is.EqualTo("{color:41}"));
        Assert.That(cs.Display(new byte[] { 0x09, 0x34, 0x13, 0x30, 0x19, 0x31 }), Is.EqualTo("{wait:4}{name:Tidus}{macro:6:1}"));
    }

    [Test]
    public void AWindowsKeyChangesWithItsText()
    {
        var a = new Message { Text = new byte[] { 1, 2, 3 } };
        var b = new Message { Text = new byte[] { 1, 2, 4 } };
        Assert.That(MessageCheckpoint.Key(a), Is.Not.EqualTo(MessageCheckpoint.Key(b)));
        Assert.That(MessageCheckpoint.Key(a), Is.EqualTo(MessageCheckpoint.Key(new Message { Text = new byte[] { 1, 2, 3 } })));
    }

    private sealed class Fake : IShadowNative
    {
        public string Disasm = "";
        public string AtelDisasm(string which) => Disasm;
        public string? MessageText(uint update, uint window, string language) => null;
        public int BattleView(ref byte[] buffer) => 0;
        public int BattleCameras(byte[] buffer) => 0;
        public bool Asked;
        public bool RequestBattle(int field, int group, int formation) => Asked = true;
        public int AtelWorkers(ref byte[] buffer) => 0;
        public int AtelShadowLog(uint update, ref byte[] buffer) => -1;
    }

    [Test]
    public void TheRoomCheckpointWaitsForAScriptThenReportsItMissing()
    {
        var r = new ShadowReport();
        var fake = new Fake { Disasm = "{\"ready\":false,\"reason\":\"not yet\"}" };
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception()), fake);
        var cp = new RoomScriptCheckpoint();
        for (uint u = 1; u <= RoomScriptCheckpoint.ReadyLimit + 1; u++)
        {
            var s = new Snapshot { Update = u };
            s.World.Map = 10; s.World.Event = "aaaa00";
            c.Snapshot = s;
            cp.Observe(c);
        }
        Assert.That(r.Missing, Is.EqualTo(1));
        Assert.That(r.Fields["roomScript.workers"].FirstMissing!.Reason, Does.Contain("not yet"));
    }

    [Test]
    public void TheRoomCheckpointDoesNotPairScriptsAcrossRooms()
    {
        var r = new ShadowReport();
        var fake = new Fake
        {
            Disasm = "{\"ready\":true,\"battle\":false,\"map\":348,\"event\":\"other00\",\"source\":\""
                + FFXU.Game.Atel.GameData.EventPrefix + "xx/other00/other00.ebp\",\"workers\":[]}",
        };
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception("must not read mismatched room")), fake);
        var cp = new RoomScriptCheckpoint();
        var s = new Snapshot { Update = 1 };
        s.World.Map = 10; s.World.Event = "aa/aaaa00";
        c.Snapshot = s;
        Assert.That(cp.Observe(c), Is.False, "mismatched live room must wait, not compare");
        Assert.That((r.Checks, r.Mismatches, r.Missing), Is.EqualTo((0, 0, 0)));
        Assert.That(RoomScriptCheckpoint.SameEvent("aa/aaaa00", "aaaa00"), Is.True);
        Assert.That(RoomScriptCheckpoint.SameEvent("aa/aaaa00.ebp", "AAAA00"), Is.True);
        Assert.That(RoomScriptCheckpoint.SameEvent("aa/aaaa00", "other00"), Is.False);
        var same = new AtelScriptData(true, false, 10, "aa/aaaa00", "", "", "mem", 0, -1, 0, "", Array.Empty<AtelControllerInfo>(), Array.Empty<AtelWorkerData>());
        var otherMap = new AtelScriptData(true, false, 20, "aa/aaaa00", "", "", "mem", 0, -1, 0, "", Array.Empty<AtelControllerInfo>(), Array.Empty<AtelWorkerData>());
        var otherEv = new AtelScriptData(true, false, 10, "bb/bbbb00", "", "", "mem", 0, -1, 0, "", Array.Empty<AtelControllerInfo>(), Array.Empty<AtelWorkerData>());
        var inBattle = new AtelScriptData(true, true, 10, "aa/aaaa00", "", "", "mem", 0, -1, 0, "", Array.Empty<AtelControllerInfo>(), Array.Empty<AtelWorkerData>());
        Assert.That(RoomScriptCheckpoint.MemoryMatchesRoom(10, "aaaa00", same), Is.True);
        Assert.That(RoomScriptCheckpoint.MemoryMatchesRoom(10, "aaaa00", otherMap), Is.False);
        Assert.That(RoomScriptCheckpoint.MemoryMatchesRoom(10, "aaaa00", otherEv), Is.False);
        Assert.That(RoomScriptCheckpoint.MemoryMatchesRoom(10, "aaaa00", inBattle), Is.False);
    }

    [Test]
    public void ASummaryDisassemblyGivesCountsWithoutInstructions()
    {
        // lane C2: roomScript asks for summary: (counts, entries, labels) instead of every instruction's text
        var d = AtelScriptData.ParseJson("{\"ready\":true,\"workers\":[{\"index\":0,\"kind\":2,"
            + "\"entries\":[{\"index\":0,\"offset\":16}],\"labels\":[],\"instructionCount\":42}]}")!;
        Assert.That(d.Workers[0].Instructions, Is.Empty);
        Assert.That(d.Workers[0].InstructionCount, Is.EqualTo(42));
        var full = AtelScriptData.ParseJson("{\"ready\":true,\"workers\":[{\"index\":0,\"kind\":2,"
            + "\"entries\":[],\"labels\":[],\"instructions\":[{\"offset\":0,\"text\":\"nop\"}]}]}")!;
        Assert.That(full.Workers[0].InstructionCount, Is.EqualTo(1));
        Assert.That(RoomScriptCheckpoint.Summary, Is.EqualTo("summary:"));
    }

    [Test]
    public void TheBattleCheckpointAsksOnceAfterSteadyControl()
    {
        var r = new ShadowReport();
        var fake = new Fake();
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception()), fake) { Battle = (8, 0, 4) };
        var cp = new BattleStartCheckpoint();
        for (uint u = 1; u <= BattleStartCheckpoint.ControlUpdates + 1; u++)
        {
            var s = new Snapshot { Update = u };
            s.World.PlayerControl = true;
            c.Snapshot = s;
            cp.Observe(c);
        }
        Assert.That(fake.Asked, Is.True);
        cp.Finish(c);
        Assert.That(r.Fields["battleStart.start"].FirstMissing!.Reason, Does.Contain("before the battle"));
    }
}
