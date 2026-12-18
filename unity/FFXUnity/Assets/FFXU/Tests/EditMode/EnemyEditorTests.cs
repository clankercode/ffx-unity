// FFXU (lane B134, enemy-editor): EditMode tests for FileModDiscovery, EnemyEditorState,
// monster/formation diffing, save payloads, revert, and the mods-off rule.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class EnemyEditorTests
    {
        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-enemy-editor-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        // ---- lane B547 (B535 follow-up): the map the field list is keyed by ----

        /// <summary>
        /// Lane B547: the encounter lookup is made once a room, once the player controls the field, and again for the next
        /// room. Every reader after the first takes the same answer (the arena helper's region and the enemy editor's
        /// field list: one native call a room); before control nothing is asked; a room the game has no map for is
        /// asked and known to have none.
        /// </summary>
        [Test]
        public void TheEncounterMapIsLookedUpOnceARoomAtControlAndSharedByEveryReader()
        {
            try
            {
                var tracker = new EncounterMapTracker();
                int asks = 0;
                int? Answer() { asks++; return 82; }
                Assert.That(tracker.Asked, Is.False, "a new tracker: nothing asked");
                Assert.That(tracker.StepForTest(62, control: false, Answer), Is.Zero, "before control: nothing known");
                Assert.That(tracker.StepForTest(62, control: false, Answer), Is.Zero);
                Assert.That(asks, Is.Zero, "and nothing asked");
                Assert.That(tracker.StepForTest(62, control: true, Answer), Is.EqualTo(82), "at control: the game's answer");
                Assert.That(tracker.StepForTest(62, control: true, Answer), Is.EqualTo(82));
                Assert.That(tracker.StepForTest(62, control: false, Answer), Is.EqualTo(82), "kept while control comes and goes");
                Assert.That(asks, Is.EqualTo(1), "asked once in the room");

                // the next room: nothing carried over, asked again
                Assert.That(tracker.StepForTest(84, control: true, () => { asks++; return 96; }), Is.EqualTo(96));
                Assert.That(asks, Is.EqualTo(2));
                Assert.That(tracker.Room, Is.EqualTo(84));

                // a room the game has no encounter map for (a town): asked, and known to be none
                Assert.That(tracker.StepForTest(7, control: true, () => { asks++; return null; }), Is.Zero);
                Assert.That(tracker.Asked, Is.True);
                Assert.That(tracker.StepForTest(7, control: true, () => { asks++; return 50; }), Is.Zero, "not asked again in the room");
                Assert.That(asks, Is.EqualTo(3));

                // no room (the title's 0, or no game): nothing is asked
                Assert.That(tracker.StepForTest(0, control: true, () => { asks++; return 5; }), Is.Zero);
                Assert.That(tracker.StepForTest(-1, control: true, () => { asks++; return 5; }), Is.Zero);
                Assert.That(tracker.Asked, Is.False);
                Assert.That(tracker.Room, Is.EqualTo(EncounterMapTracker.NoRoom));
                Assert.That(asks, Is.EqualTo(3));

                // the session's one tracker: a later reader takes the first one's answer
                EncounterMapTracker.Shared.StepForTest(62, control: true, () => 82);
                var again = EncounterMapTracker.Shared;
                Assert.That(again.StepForTest(62, control: true, () => 99), Is.EqualTo(82));
                Assert.That(again.Map, Is.EqualTo(82));
                Assert.That(again.Asked, Is.True);
                again.Reset();
                Assert.That(again.Asked || again.Map != 0 || again.Room != EncounterMapTracker.NoRoom, Is.False,
                    "reset: nothing asked, nothing known, no room");
            }
            finally { EncounterMapTracker.Shared.Reset(); }
        }

        /// <summary>
        /// Lane B547: the editor's field list is keyed by the jump map once the lookup was made (the key B535 fixed the
        /// arena helper's region list with), by the room's event map number only until then, and by no map when the game
        /// has none for the room.
        /// </summary>
        [Test]
        public void TheFieldListIsKeyedByTheJumpMapAndByTheEventMapOnlyBeforeTheLookup()
        {
            Assert.That(EnemyEditorView.FieldListMap(62, 0, asked: false), Is.EqualTo(62), "before the lookup: the event map stands in");
            Assert.That(EnemyEditorView.FieldListMap(62, 82, asked: true), Is.EqualTo(82), "after it: the jump map");
            Assert.That(EnemyEditorView.FieldListMap(62, 0, asked: true), Is.EqualTo(-1), "no encounter map for the room: no map is current");
            Assert.That(EnemyEditorView.FieldListMap(-1, 0, asked: false), Is.EqualTo(-1), "no game: nothing");
            Assert.That(EnemyEditorView.FieldListMap(62, 62, asked: true), Is.EqualTo(62), "where both agree: the same key as before");
        }

        /// <summary>
        /// Lane B547 review: a field-list read that failed is not asked again every frame the editor is open. A key
        /// that is not the one on screen is read; after a failed read for that key it waits, then is asked again;
        /// another key is asked at once.
        /// </summary>
        [Test]
        public void AFieldListReadThatFailedIsNotAskedAgainEveryFrame()
        {
            const int shown = 62, failed = 82, other = 83;
            Assert.That(EnemyEditorView.FieldsReadWanted(liveKey: failed, shownKey: shown, failedKey: int.MinValue, now: 10.0, retryAt: 0.0),
                Is.True, "another key than the one on screen: read");
            Assert.That(EnemyEditorView.FieldsReadWanted(failed, shown, failedKey: failed, now: 10.0, retryAt: 12.0),
                Is.False, "the read for this key failed a moment ago: wait");
            Assert.That(EnemyEditorView.FieldsReadWanted(failed, shown, failed, now: 11.9, retryAt: 12.0), Is.False, "still waiting");
            Assert.That(EnemyEditorView.FieldsReadWanted(failed, shown, failed, now: 12.0, retryAt: 12.0),
                Is.True, "the wait is over: ask again");
            Assert.That(EnemyEditorView.FieldsReadWanted(other, shown, failed, now: 10.0, retryAt: 12.0),
                Is.True, "another key is asked at once");
            Assert.That(EnemyEditorView.FieldsReadWanted(shown, shown, failed, now: 10.0, retryAt: 12.0),
                Is.False, "the list on screen is current: nothing to read");
            Assert.That(EnemyEditorView.FieldsRetrySeconds, Is.GreaterThan(0.0));
        }

        private void WriteFile(string rel, byte[] data)
        {
            string full = Path.Combine(_dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, data);
        }

        private void WriteText(string rel, string text)
        {
            string full = Path.Combine(_dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        // ---- FileModDiscovery & switches -----------------------------------------------------------------------

        [Test]
        public void FileModDiscoveryRespectsSwitchesAndExcludesPureLuaMods()
        {
            string modsDir = Path.Combine(_dir, "mods");
            // 1. Pure Lua mod (no files/)
            WriteText("mods/lua-only/mod.toml", "id = \"lua-only\"\nname = \"Lua\"\nversion = \"1\"\napi = 2\n");
            WriteText("mods/lua-only/main.lua", "ffxu.log('hi')");
            // 2. File-only mod enabled by default
            WriteText("mods/hp-boost/mod.toml", "id = \"hp-boost\"\nname = \"HP Boost\"\nversion = \"1\"\napi = 2\n");
            WriteFile("mods/hp-boost/files/ffx_ps2/ffx/master/jppc/battle/mon/_m001/m001.bin", new byte[] { 1, 2, 3 });
            // 3. Hybrid mod (Lua + files/)
            WriteText("mods/hybrid/mod.toml", "id = \"hybrid\"\nname = \"Hybrid\"\nversion = \"1\"\napi = 2\n");
            WriteText("mods/hybrid/main.lua", "ffxu.log('h')");
            WriteFile("mods/hybrid/files/ffx_ps2/ffx/master/jppc/battle/mon/_m002/m002.bin", new byte[] { 4, 5 });
            // 4. Disabled-by-default file mod
            WriteText("mods/off-mod/mod.toml", "id = \"off-mod\"\nname = \"Off\"\nenabled = false\n");
            WriteFile("mods/off-mod/files/ffx_ps2/a.bin", new byte[] { 6 });
            // 5. No-manifest hook-layout mod (off by default)
            WriteFile("mods/no-toml/ffx_ps2/b.bin", new byte[] { 7 });

            var settings = new UserSettings { Mods = true };
            Func<string, string?> noArg = _ => null;
            Func<string, bool> noFlag = _ => false;

            // Normal player run: hp-boost and hybrid enabled; lua-only excluded (no game files); off-mod & no-toml off
            var plan = FileModDiscovery.BuildPlan(settings, noArg, noFlag, automated: false, isDevBuild: false, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(plan.ModsEnabled, Is.True);
            Assert.That(plan.EnabledFileModIds, Is.EqualTo(new[] { "hp-boost", "hybrid" }));
            Assert.That(plan.AllowLiveOverlay, Is.True);

            // Automated run without --mods: mods off
            var autoOff = FileModDiscovery.BuildPlan(settings, noArg, noFlag, automated: true, isDevBuild: false, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(autoOff.ModsEnabled, Is.False);
            Assert.That(autoOff.EnabledFileModIds, Is.Empty);
            Assert.That(autoOff.AllowLiveOverlay, Is.False);

            // Automated run WITH --mods: mods on
            var autoOn = FileModDiscovery.BuildPlan(settings, noArg, f => f == "mods", automated: true, isDevBuild: false, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(autoOn.ModsEnabled, Is.True);
            Assert.That(autoOn.EnabledFileModIds, Is.EqualTo(new[] { "hp-boost", "hybrid" }));

            // --no-mods always forces off
            var noMods = FileModDiscovery.BuildPlan(settings, noArg, f => f == "no-mods" || f == "mods", automated: false, isDevBuild: false, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(noMods.ModsEnabled, Is.False);
            Assert.That(noMods.EnabledFileModIds, Is.Empty);

            // Settings > Mods per-mod overrides (DisabledMods / EnabledMods)
            settings.DisabledMods = new[] { "hp-boost" };
            settings.EnabledMods = new[] { "off-mod", "no-toml" };
            var custom = FileModDiscovery.BuildPlan(settings, noArg, noFlag, automated: false, isDevBuild: false, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(custom.EnabledFileModIds, Is.EqualTo(new[] { "hybrid", "no-toml", "off-mod" }));

            // Settings > Mods master switch off
            settings.Mods = false;
            var masterOff = FileModDiscovery.BuildPlan(settings, noArg, noFlag, automated: false, isDevBuild: true, modsFolderOverride: modsDir, bundledFolderOverride: "");
            Assert.That(masterOff.ModsEnabled, Is.False);
            Assert.That(masterOff.EnabledFileModIds, Is.Empty);
            Assert.That(masterOff.AllowLiveOverlay, Is.True, "dev builds keep live overlay hook ready for in-game editor");
        }

        // ---- EnemyEditorState & EnemyMonsterRecord -------------------------------------------------------------

        [Test]
        public void MonsterListFilteringAndRecordEditSaveRevert()
        {
            var state = new EnemyEditorState();
            state.LoadMonstersListJson(
                "{\"mod_id\":\"ffxu-editor\",\"mod_files\":1,\"rows\":[" +
                "{\"id\":1,\"code\":\"m001\",\"name\":\"Raldo\",\"hp\":240,\"original_hp\":240,\"modified\":false,\"model\":\"m001\",\"battle_count\":2,\"battles\":[{\"field\":3,\"group\":0,\"formation\":0,\"field_name\":\"bsil00\",\"file\":\"bsil00_00\",\"map\":19}]}," +
                "{\"id\":2,\"code\":\"m002\",\"name\":\"Dingo\",\"hp\":500,\"original_hp\":125,\"modified\":true,\"model\":\"m002\",\"battle_count\":1,\"battles\":[{\"field\":3,\"group\":0,\"formation\":1,\"field_name\":\"bsil00\",\"file\":\"bsil00_01\",\"map\":19}]}" +
                "]}");
            Assert.That(state.ModFileCount, Is.EqualTo(1));
            Assert.That(state.Monsters.Count, Is.EqualTo(2));

            state.MonsterSearch = "dingo";
            Assert.That(state.FilterMonsters().Count, Is.EqualTo(1));
            Assert.That(state.FilterMonsters()[0].Code, Is.EqualTo("m002"));

            state.MonsterSearch = "";
            state.OnlyModifiedMonsters = true;
            Assert.That(state.FilterMonsters().Count, Is.EqualTo(1));
            Assert.That(state.FilterMonsters()[0].Id, Is.EqualTo(2));

            var rec = state.LoadMonsterRecordJson(
                "{\"id\":1,\"code\":\"m001\",\"archive_path\":\"ffx_ps2/ffx/master/jppc/battle/mon/_m001/m001.bin\",\"model\":\"m001\",\"modified\":false," +
                "\"values\":{\"name\":\"Raldo\",\"stats.hp\":240,\"elements.weak\":0,\"statuses.poison\":20,\"spoils.gil\":42}," +
                "\"originals\":{\"name\":\"Raldo\",\"stats.hp\":240,\"elements.weak\":0,\"statuses.poison\":20,\"spoils.gil\":42}," +
                "\"fields\":[" +
                "{\"key\":\"stats.hp\",\"label\":\"HP\",\"doc\":\"max HP\",\"group\":\"Stats\",\"kind\":\"int\",\"min\":0,\"max\":4294967295,\"requires_restart\":false}," +
                "{\"key\":\"elements.weak\",\"label\":\"Weak\",\"doc\":\"1.5x\",\"group\":\"Elements\",\"kind\":\"elem_mask\",\"min\":0,\"max\":31,\"requires_restart\":false}" +
                "],\"items\":[{\"value\":0,\"label\":\"(none)\"},{\"value\":8192,\"label\":\"Potion\"}]," +
                "\"battles\":[{\"field\":3,\"group\":0,\"formation\":0,\"field_name\":\"bsil00\",\"file\":\"bsil00_00\",\"map\":19}]}");

            Assert.That(rec.IsDirty, Is.False);
            Assert.That(rec.IsChangedFromOriginal("stats.hp"), Is.False);

            // Edit HP and Weak element
            rec.SetDraft("stats.hp", 999L);
            rec.SetDraft("elements.weak", 5L); // Fire + Lightning
            Assert.That(rec.IsDirty, Is.True);
            Assert.That(rec.IsChangedFromOriginal("stats.hp"), Is.True);
            Assert.That(rec.GetOriginalLong("stats.hp"), Is.EqualTo(240));
            Assert.That(EnemyMonsterRecord.FormatElementMask(5), Is.EqualTo("Fire, Lightning"));

            string payload = rec.BuildSaveChangesJson();
            Assert.That(payload, Does.Contain("\"stats.hp\":999"));
            Assert.That(payload, Does.Contain("\"elements.weak\":5"));

            // Revert single field
            rec.RevertFieldToOriginal("stats.hp");
            Assert.That(rec.IsChangedFromOriginal("stats.hp"), Is.False);
            Assert.That(rec.GetLong("stats.hp"), Is.EqualTo(240));
            Assert.That(rec.IsDirty, Is.True); // elements.weak still drafted

            // Revert second field -> clean again
            rec.RevertFieldToOriginal("elements.weak");
            Assert.That(rec.IsDirty, Is.False);
        }

        [Test]
        public void FieldListCurrentMapFilterAndFormationSavePayloads()
        {
            var state = new EnemyEditorState();
            state.LoadFieldsListJson(
                "{\"btl_modified\":false,\"current_map\":19,\"current_fields\":[3],\"rows\":[" +
                "{\"id\":3,\"name\":\"bsil00\",\"map\":19,\"groups\":1,\"formations\":2,\"random\":true,\"shared_with\":\"\",\"is_current_map\":true,\"modified\":false}," +
                "{\"id\":8,\"name\":\"klyt00\",\"map\":43,\"groups\":1,\"formations\":1,\"random\":false,\"shared_with\":\"\",\"is_current_map\":false,\"modified\":true}" +
                "]}");
            state.OnlyCurrentMap = true;
            var filtered = state.FilterFields();
            Assert.That(filtered.Count, Is.EqualTo(1));
            Assert.That(filtered[0].Name, Is.EqualTo("bsil00"));

            string groupJson = EnemyEditorState.BuildGroupSaveJson(3, 0, 80, 1024, new[] { 4, 6 });
            Assert.That(groupJson, Does.Contain("\"field\":3"));
            Assert.That(groupJson, Does.Contain("\"rate\":80"));
            Assert.That(groupJson, Does.Contain("\"weights\":[4,6]"));

            string formJson = EnemyEditorState.BuildFormationSaveJson("bsil00_00", new int?[] { 0x1001, null }, true, 12);
            Assert.That(formJson, Does.Contain("\"file\":\"bsil00_00\""));
            Assert.That(formJson, Does.Contain("\"underwater\":true"));
            Assert.That(formJson, Does.Contain("\"footsteps\":12"));
            Assert.That(formJson, Does.Contain("\"monsters\":[4097,null]"));
        }

        [Test]
        public void NativeEditorRoundTripAgainstGameArchiveWhenAvailable()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("FFX_GAME_DIR not available in this test environment");

            string modsDir = Path.Combine(_dir, "mods");
            string listJson = FfxGame.EditorMonstersList(gameDir!, modsDir, "en");
            var state = new EnemyEditorState();
            state.LoadMonstersListJson(listJson);
            Assert.That(state.Monsters.Count, Is.GreaterThanOrEqualTo(300));

            // Read Raldo (1), edit HP -> 1337, save, verify mod.toml and m001.bin, then revert
            var rec = state.LoadMonsterRecordJson(FfxGame.EditorMonsterGet(gameDir!, modsDir, "en", 1));
            Assert.That(rec.GetOriginalLong("stats.hp"), Is.EqualTo(240));
            rec.SetDraft("stats.hp", 1337L);
            FfxGame.EditorMonsterSave(gameDir!, modsDir, "en", 1, rec.BuildSaveChangesJson());
            Assert.That(File.Exists(Path.Combine(modsDir, "ffxu-editor", "mod.toml")), Is.True);

            var afterSave = state.LoadMonsterRecordJson(FfxGame.EditorMonsterGet(gameDir!, modsDir, "en", 1));
            Assert.That(afterSave.GetLong("stats.hp"), Is.EqualTo(1337));
            Assert.That(afterSave.GetOriginalLong("stats.hp"), Is.EqualTo(240));

            FfxGame.EditorModRevertAll(gameDir!, modsDir, "en");
            Assert.That(Directory.Exists(Path.Combine(modsDir, "ffxu-editor")), Is.False);
            var afterRevert = state.LoadMonsterRecordJson(FfxGame.EditorMonsterGet(gameDir!, modsDir, "en", 1));
            Assert.That(afterRevert.GetLong("stats.hp"), Is.EqualTo(240));
        }
    }
}
