// FFXU (lane B412, capture-float): EditMode tests for mod API 32 (ffxu.float_word) and the bundled capture-helper's
// CAPTURED word: a mod on an older API does not see the call, its arguments are checked, queued words go when the mod
// stops or clears its HUD, and the mod floats CAPTURED only when the game's arena count for a fiend it showed goes up.
// Lane B452: the word names its capture (CAPTURED 7/10: the count after it over the arena's maximum).
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public class CaptureFloatTests
    {
        private sealed class FakeServices : IModServices
        {
            public readonly Dictionary<string, List<string>> LogsByMod = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public void Log(string modId, string message, bool error)
            {
                if (!LogsByMod.TryGetValue(modId, out var list)) { list = new List<string>(); LogsByMod[modId] = list; }
                list.Add(message);
            }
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

        private const string Helper = "capture-helper";
        private string _tempDir, _modsDir, _bundledDir, _settingsDir;
        private FakeServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-capture-float-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_tempDir, "mods");
            _bundledDir = Path.Combine(_tempDir, "bundled");
            _settingsDir = Path.Combine(_tempDir, "mod-settings");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_bundledDir);
            Directory.CreateDirectory(_settingsDir);
            _services = new FakeServices();
            _state = new ModState();
            _state.Battle = true; // a float word plays over a battler in a battle: the API tests float in one
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        private void WriteMod(string id, int api, string lua)
        {
            string dir = Path.Combine(_modsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        /// <summary>A mod for API 32 whose update handler runs <paramref name="calls"/> once and logs its results.</summary>
        private void WriteWordMod(string id, string calls, int api = 32)
        {
            WriteMod(id, api, "local done = false\nffxu.on('update', function()\n  if done then return end\n  done = true\n  "
                + calls + "\nend)\n");
        }

        private ModHost CreateHost()
        {
            var host = new ModHost(_services, _state) { SettingsFolder = _settingsDir };
            host.LoadAll(_modsDir, _bundledDir);
            return host;
        }

        /// <summary>Loads an API 32 mod whose update handler runs <paramref name="calls"/> once, fires that update, and answers the host.</summary>
        private ModHost RunHost(string id, string calls)
        {
            WriteWordMod(id, calls);
            var host = CreateHost();
            host.Fire(ModEvent.Update);
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            return host;
        }

        /// <summary>As <see cref="RunHost"/> for a mod meant to fail: answers the mod, to read why it stopped.</summary>
        private ModHost.Mod Run(string id, string calls, int api = 32)
        {
            WriteWordMod(id, calls, api);
            var host = CreateHost();
            host.Fire(ModEvent.Update);
            return host.Find(id);
        }

        private static string Last(FakeServices services, string id)
        {
            var logs = services.LogsByMod[id];
            return logs[logs.Count - 1];
        }

        private ModHost LoadCaptureHelper()
        {
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, Helper))) Assert.Ignore("capture-helper mod missing");
            var host = new ModHost(_services, _state, id => id == Helper ? true : (bool?)false, () => 0) { SettingsFolder = _settingsDir };
            host.LoadAll(_tempDir, bundledRoot);
            var mod = host.Find(Helper);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        /// <summary>
        /// Lane B452: the bundled mod as a user copy with <paramref name="tail"/> appended to its chunk, so the tail
        /// can call the mod's local word function (a local of a chunk is in scope at its end). Loaded as any user mod.
        /// </summary>
        private ModHost LoadCaptureHelperWithTail(string tail)
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods", Helper);
            if (!File.Exists(Path.Combine(bundled, "main.lua"))) Assert.Ignore("capture-helper mod missing");
            string dir = Path.Combine(_modsDir, Helper);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                File.ReadAllText(Path.Combine(bundled, "mod.toml")).Replace("enabled = false", "enabled = true"));
            File.WriteAllText(Path.Combine(dir, "main.lua"), File.ReadAllText(Path.Combine(bundled, "main.lua")) + "\n" + tail);
            File.Copy(Path.Combine(bundled, "region.lua"), Path.Combine(dir, "region.lua"), true); // lane B473: main.lua requires it
            return CreateHost();
        }

        private void AddFiend(int index, int arena, int captures) =>
            _state.Battlers.Add(new ModBattler { Index = index, Enemy = true, Name = "Fiend", ArenaId = arena, Captures = captures });

        private void EnemiesChanged(ModHost host)
        {
            _state.Update++;
            host.Fire(ModEvent.EnemiesChanged);
        }

        /// <summary>
        /// In battle with Capture ready and one arena fiend of <paramref name="captures"/> so far: the mod's first refresh has
        /// run, then one more, so the fiend counts as tracked (the mod takes a fiend for a badged one from its second sighting).
        /// </summary>
        private void EnterBattle(ModHost host, int index, int arena, int captures)
        {
            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            AddFiend(index, arena, captures);
            _state.Update = 1;
            host.Fire(ModEvent.Update);
            EnemiesChanged(host);
        }

        private void SetEnemy(int slot, bool dead, int captures)
        {
            var e = _state.Battlers[slot];
            e.Dead = dead;
            e.Captures = captures;
            _state.Battlers[slot] = e;
        }

        private void ArenaCount(int row, int count)
        {
            _state.ArenaCaptures[row] = count;
            _state.ArenaVersion++;
        }

        private static int Count(IReadOnlyList<ModHudWordTrigger> words, int battler)
        {
            int n = 0;
            foreach (var w in words) if (w.Battler == battler) n++;
            return n;
        }

        // ---- ffxu.float_word ------------------------------------------------------------------------------------------

        [Test]
        public void Api31ModDoesNotSeeFloatWord()
        {
            var m = Run("old31", "ffxu.log(tostring(ffxu.float_word))", api: 31);
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(ModManifest.CurrentApi, Is.EqualTo(48)); // 48 is autobattle-editor (B464); 47 is save-editor-5 (B518)
            Assert.That(Last(_services, "old31"), Is.EqualTo("nil"));
        }

        [Test]
        public void FloatWordQueuesATriggerWithItsSpec()
        {
            var host = RunHost("words", "ffxu.log(tostring(ffxu.float_word(20, ' Captured! ', { style = 'net', color = '#7ef7d6', size = 34, "
                + "spacing = 0.25, duration = 1.5, rise = 60, anchor = 'head', x = 4, y = -8, scale = 1.2, glow = 0.5 })))");
            Assert.That(Last(_services, "words"), Is.EqualTo("true"));
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            var w = host.HudWords[0];
            Assert.That((w.ModId, w.Battler, w.Text), Is.EqualTo(("words", 20, "CAPTURED!")));
            Assert.That((w.Style, w.Anchor), Is.EqualTo((ModHudWordStyle.Net, ModHudWordAnchor.Head)));
            Assert.That(w.Rgb, Is.EqualTo(0x7EF7D6u));
            Assert.That((w.Size, w.Spacing, w.Duration, w.Rise, w.X, w.Y, w.Scale, w.Glow),
                Is.EqualTo((34f, 0.25f, 1.5f, 60f, 4f, -8f, 1.2f, 0.5f)));
        }

        [Test]
        public void FloatWordDefaults()
        {
            var host = RunHost("def", "ffxu.float_word(20, 'hi')");
            var w = host.HudWords[0];
            Assert.That((w.ModId, w.Battler, w.Text), Is.EqualTo(("def", 20, "HI")));
            Assert.That((w.Style, w.Anchor), Is.EqualTo((ModHudWordStyle.Ring, ModHudWordAnchor.Center)));
            Assert.That(w.Rgb, Is.EqualTo(0x84C8BAu));
            Assert.That((w.Size, w.Spacing, w.Duration, w.Rise, w.X, w.Y, w.Scale, w.Glow), Is.EqualTo((30f, 0.18f, 0.9f, 44f, 0f, 0f, 1f, 1f)));
        }

        [Test]
        public void FloatWordClampsItsNumbersAndReadsNamedAndNumberColours()
        {
            var host = RunHost("big", "ffxu.float_word(20, 'X', { size = 999, spacing = 5, duration = 99, rise = -999, scale = 0, glow = -5, color = 'cyan' })\n"
                + "ffxu.float_word(21, 'Y', { size = 1, scale = 9, glow = 4, color = 0x123456 })\n"
                + "ffxu.float_word(22, 'Z', { color = 'crimson' })");
            var words = host.HudWords;
            Assert.That(words.Count, Is.EqualTo(3));
            Assert.That((words[0].Size, words[0].Spacing, words[0].Duration, words[0].Rise, words[0].Scale, words[0].Glow, words[0].Rgb),
                Is.EqualTo((64f, 1.0f, 6f, -100f, 0.5f, 0f, 0x7EF7D6u)));
            Assert.That((words[1].Size, words[1].Scale, words[1].Glow, words[1].Rgb), Is.EqualTo((12f, 2f, 2f, 0x123456u)));
            Assert.That(words[2].Rgb, Is.EqualTo(0xFF7A88u));
        }

        [Test]
        public void FloatWordRefusesBadArgumentsAndStopsTheMod()
        {
            var cases = new (string Id, string Call, string Error)[]
            {
                ("range", "ffxu.float_word(32, 'X')", "out of range"),
                ("neg", "ffxu.float_word(-1, 'X')", "out of range"),
                ("frac", "ffxu.float_word(1.5, 'X')", "out of range"),
                ("strb", "ffxu.float_word('20', 'X')", "integer 0..31"),
                ("args", "ffxu.float_word(20)", "expected (battler, text, spec)"),
                ("empty", "ffxu.float_word(20, '   ')", "1 to 16"),
                ("long", "ffxu.float_word(20, 'ABCDEFGHIJKLMNOPQ')", "1 to 16"),
                ("num", "ffxu.float_word(20, 5)", "must be a string"),
                ("uni", "ffxu.float_word(20, 'caf\\195\\169')", "ASCII"),
                ("style", "ffxu.float_word(20, 'X', { style = 'blob' })", "style must be one of"),
                ("anchor", "ffxu.float_word(20, 'X', { anchor = 'feet' })", "anchor must be one of"),
                ("cname", "ffxu.float_word(20, 'X', { color = 'nosuch' })", "unknown color"),
                ("cnum", "ffxu.float_word(20, 'X', { color = 0x1FFFFFF })", "0..0xFFFFFF"),
                ("ctype", "ffxu.float_word(20, 'X', { color = true })", "must be a color"),
                ("size", "ffxu.float_word(20, 'X', { size = 'abc' })", "'size' must be a number"),
                ("spec", "ffxu.float_word(20, 'X', 7)", "float_word"),
            };
            foreach (var (id, call, error) in cases)
            {
                var m = Run(id, call);
                Assert.That(m.Running, Is.False, id + ": " + call);
                Assert.That(m.Error, Does.Contain("ffxu.float_word"), id);
                Assert.That(m.Error, Does.Contain(error), id + ": " + m.Error);
            }
        }

        [Test]
        public void FloatWordKeepsAtMostSixWordsPerModWaitingAndReplacesTheSameBattler()
        {
            var host = RunHost("many", string.Join("\n", new[]
            {
                "ffxu.log(tostring(ffxu.float_word(0, 'ONE')))", "ffxu.float_word(1, 'TWO')", "ffxu.float_word(2, 'THREE')",
                "ffxu.float_word(3, 'FOUR')", "ffxu.float_word(4, 'FIVE')", "ffxu.float_word(5, 'SIX')", "ffxu.float_word(6, 'SEVEN')",
                "ffxu.float_word(3, 'FOUR AGAIN')",
            }));
            var words = host.HudWords;
            Assert.That(words.Count, Is.EqualTo(ModHost.MaxHudWordsPerMod));
            Assert.That(Count(words, 0), Is.EqualTo(0), "the oldest waiting word goes first");
            long top = long.MinValue;
            foreach (var w in words) top = Math.Max(top, w.Seq);
            Assert.That(Count(words, 3), Is.EqualTo(1), "a new word for the same battler replaces the old one");
            foreach (var w in words) if (w.Battler == 3) Assert.That((w.Text, w.Seq), Is.EqualTo(("FOUR AGAIN", top)));
        }

        [Test]
        public void QueuedFloatWordsGoWhenTheModStops()
        {
            var host = RunHost("gone", "ffxu.float_word(20, 'ONE')\nffxu.float_word(21, 'TWO')");
            Assert.That(host.HudWords.Count, Is.EqualTo(2));
            host.SetEnabled("gone", false);
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "a stopped mod leaves no waiting words");

            // Enabled again, the mod runs from its start: its words come back with it
            host.SetEnabled("gone", true);
            host.Fire(ModEvent.Update);
            Assert.That(host.HudWords.Count, Is.EqualTo(2));
        }

        [Test]
        public void FloatWordAnswersFalseOutsideBattleAndQueuesNothing()
        {
            // Outside a battle, past the 2.5 s after a battle_end, there is no battler to float over: nothing is queued
            // (and no HUD view is made only to drop it), where the other refusals still stop the mod
            _state.Battle = false;
            var host = RunHost("field", "ffxu.log(tostring(ffxu.float_word(20, 'CAPTURED')))\nffxu.log(tostring(ffxu.float_word(20, 'X')))");
            // (a mod's log starts with the host's line about loading it)
            Assert.That(_services.LogsByMod["field"].GetRange(1, 2), Is.EqualTo(new[] { "false", "false" }));
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "nothing waits for a battle that is not on");
            var bad = Run("fieldbad", "ffxu.float_word(20, 'X', { style = 'blob' })");
            Assert.That(bad.Running, Is.False, "the arguments are still checked outside a battle");
            Assert.That(bad.Error, Does.Contain("style must be one of"));
        }

        [Test]
        public void AWordForABattlerThatIsNotDrawnIsQueuedAndTheViewDropsIt()
        {
            // The call cannot see whether a battler is drawn this frame (a dying fiend still is, and that is the word's
            // moment): it queues the word for any index in range, and the view drops one whose battler is not on screen
            var host = RunHost("ghost", "ffxu.log(tostring(ffxu.float_word(31, 'X')))");
            Assert.That(Last(_services, "ghost"), Is.EqualTo("true"));
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
        }

        [Test]
        public void FloatWordAnswersFalseWhenEveryQueueSlotIsTaken()
        {
            // Three mods float in one update: 6 and 6 words fill twelve of the sixteen places, the third gets four
            var six = new string[6];
            for (int i = 0; i < 6; i++) six[i] = $"ffxu.float_word({i}, 'X')";
            WriteWordMod("m1", string.Join("\n", six));
            for (int i = 0; i < 6; i++) six[i] = $"ffxu.float_word({6 + i}, 'X')";
            WriteWordMod("m2", string.Join("\n", six));
            var third = new string[6];
            for (int i = 0; i < 6; i++) third[i] = $"ffxu.log(tostring(ffxu.float_word({12 + i}, 'X')))";
            WriteWordMod("m3", string.Join("\n", third));
            var host = CreateHost();
            host.Fire(ModEvent.Update);
            foreach (var id in new[] { "m1", "m2", "m3" }) Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            Assert.That(host.HudWords.Count, Is.EqualTo(ModHost.MaxHudWords));
            Assert.That(_services.LogsByMod["m3"].GetRange(1, 6), Is.EqualTo(new[] { "true", "true", "true", "true", "false", "false" }),
                "the fifth and sixth of the third mod find every place taken by other mods");
            Assert.That(host.Find("m1").Running && host.Find("m2").Running, Is.True, "no mod is stopped for a full queue");
        }

        [Test]
        public void FloatWordCountsAgainstTheUiBudgetAndItsLimitErrorCannotBeCaught()
        {
            // 300 UI calls a frame is every ffxu call's budget. The 301st is the mod's stop, pcall or no pcall
            var lua = new System.Text.StringBuilder("local ok, err = pcall(function()\n");
            for (int i = 0; i <= ModHost.UiCallsPerFrame; i++) lua.Append("  ffxu.float_word(").Append(i % 20).Append(", 'X')\n");
            lua.Append("end)\nffxu.log('caught ' .. tostring(ok))\n");
            var m = Run("budget", lua.ToString());
            Assert.That(m.Running, Is.False, "a mod over the UI budget is stopped");
            Assert.That(m.Error, Does.Contain($"more than {ModHost.UiCallsPerFrame} UI calls this frame"));
            var logs = _services.LogsByMod["budget"];
            Assert.That(logs.Count, Is.EqualTo(2), "the host's lines only (loaded, then the stop): the limit is not caught, nothing of the mod's runs after it");
            Assert.That(logs[1], Does.Contain("more than 300 UI calls this frame"));
        }

        [Test]
        public void DrawClearDropsTheModsWaitingFloatWords()
        {
            var host = RunHost("clear", "ffxu.float_word(20, 'ONE')\nffxu.draw.clear()");
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "ffxu.draw.clear() takes the float words with the rest of the mod's HUD");
        }

        // ---- the bundled capture-helper ------------------------------------------------------------------------------

        [Test]
        public void WordTextNamesTheCaptureOverTheMaximum()
        {
            // The mod's own pure function, called once per case from a tail this test appends to a copy of its chunk:
            // one log line per case, in order
            var cases = new (string Args, string Want)[]
            {
                ("7, 10", "CAPTURED 7/10"), // the seventh capture of ten
                ("1, 10", "CAPTURED 1/10"),
                ("10, 10", "CAPTURED 10/10"), // a row this capture fills
                ("3, 5", "CAPTURED 3/5"), // another maximum
                ("123, 456", "CAPTURED 123/456"), // the longest word ffxu.float_word takes
                ("1234, 5678", "CAPTURED"), // past it: the word alone, never a word the call refuses
                ("nil, 10", "CAPTURED"),
                ("7, nil", "CAPTURED"),
                ("'7', 10", "CAPTURED"),
                ("7.5, 10", "CAPTURED 7/10"),
                ("-1, 10", "CAPTURED"),
                ("0/0, 10", "CAPTURED"),
                ("7, math.huge", "CAPTURED"),
            };
            var lua = new System.Text.StringBuilder("-- (a test's tail: it calls the word function once)\nlocal said = false\n"
                + "ffxu.on('update', function()\n  if said then return end\n  said = true\n");
            foreach (var c in cases) lua.Append("  ffxu.log(word_text(").Append(c.Args).Append("))\n");
            lua.Append("end)\n");
            var host = LoadCaptureHelperWithTail(lua.ToString());
            var mod = host.Find(Helper);
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(mod.Running, Is.True, mod.Error);
            var logs = _services.LogsByMod[Helper];
            Assert.That(logs.Count, Is.EqualTo(cases.Length + 1), "the host's load line, then one line per case: " + string.Join(" | ", logs));
            for (int i = 0; i < cases.Length; i++)
                Assert.That(logs[i + 1], Is.EqualTo(cases[i].Want), $"word_text({cases[i].Args})");
            foreach (var c in cases)
                Assert.That(c.Want.Length, Is.LessThanOrEqualTo(ModHost.FloatWordTextMaxLength), c.Want);
        }

        [Test]
        public void CaptureHelperNamesTheCaptureInTheWord()
        {
            // The sixth capture of a kind, at 6: the word says 7/10, the count after it over the arena's maximum
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 6);
            SetEnemy(0, dead: true, captures: 7);
            ArenaCount(13, 7);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            var w = host.HudWords[0];
            Assert.That((w.ModId, w.Battler, w.Text), Is.EqualTo((Helper, 20, "CAPTURED 7/10")));
            Assert.That(w.Style, Is.EqualTo(ModHudWordStyle.Ring));
            Assert.That(host.Find(Helper).Running, Is.True, host.Find(Helper).Error);
        }

        [Test]
        public void TwoOfAKindTakenInOneHitSaySixThenSevenInOrder()
        {
            // Two of a kind at 5, both killed by one hit: the arena takes both (5 to 7). The words go in battler
            // order, the first for the sixth capture and the second for the seventh.
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 5);
            AddFiend(21, 13, 5);
            EnemiesChanged(host);
            EnemiesChanged(host);
            SetEnemy(0, dead: true, captures: 7);
            SetEnemy(1, dead: true, captures: 7);
            ArenaCount(13, 7);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(2), "one word per capture the arena took");
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 6/10")), "said first");
            Assert.That((host.HudWords[1].Battler, host.HudWords[1].Text), Is.EqualTo((21, "CAPTURED 7/10")), "said second");

            // The same two seen dying before the arena's count rises: the words wait for it, and come out the same
            var host2 = LoadCaptureHelper();
            _state.Battlers.Clear();
            EnterBattle(host2, 20, 13, 5);
            ArenaCount(13, 5); // the arena's counts outlive a battle in this state: the row starts at 5 again
            AddFiend(21, 13, 5);
            EnemiesChanged(host2);
            EnemiesChanged(host2);
            _state.Battlers.Clear();
            EnemiesChanged(host2);
            Assert.That(host2.HudWords.Count, Is.EqualTo(0), "nothing is said before the count has moved");
            ArenaCount(13, 7);
            host2.Fire(ModEvent.CapturesChanged);
            Assert.That(host2.HudWords.Count, Is.EqualTo(2));
            Assert.That((host2.HudWords[0].Battler, host2.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 6/10")));
            Assert.That((host2.HudWords[1].Battler, host2.HudWords[1].Text), Is.EqualTo((21, "CAPTURED 7/10")));

            // Three of a kind at 5 killed together, the row taking two (5 to 7): two words, the third owes nothing
            var host3 = LoadCaptureHelper();
            _state.Battlers.Clear();
            EnterBattle(host3, 20, 13, 5);
            ArenaCount(13, 5);
            AddFiend(21, 13, 5);
            AddFiend(22, 13, 5);
            EnemiesChanged(host3);
            EnemiesChanged(host3);
            _state.Battlers.Clear();
            ArenaCount(13, 7);
            _state.Update = 2;
            host3.Fire(ModEvent.EnemiesChanged);
            host3.Fire(ModEvent.CapturesChanged);
            Assert.That(host3.HudWords.Count, Is.EqualTo(2));
            Assert.That((host3.HudWords[0].Battler, host3.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 6/10")));
            Assert.That((host3.HudWords[1].Battler, host3.HudWords[1].Text), Is.EqualTo((21, "CAPTURED 7/10")));
        }

        [Test]
        public void EachCaptureOfAKindInTheBattleGetsItsOwnWord()
        {
            // Two of a kind at 3: one is taken, and the other some turns later (3 to 4, then 4 to 5). The second
            // capture owes its word as the first did (lane B452: B412's mod said one word a row a battle).
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            AddFiend(21, 13, 3);
            EnemiesChanged(host);
            EnemiesChanged(host);
            SetEnemy(0, dead: true, captures: 4);
            SetEnemy(1, dead: false, captures: 4); // the game reports the kind's count for the survivor too
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            Assert.That(host.HudWords[0].Battler, Is.EqualTo(20));
            Assert.That(host.Badges.Find(Helper, 21, "capture")?.Text, Is.EqualTo("C 4/10"), "the other's badge reads the new count");

            SetEnemy(1, dead: true, captures: 5);
            ArenaCount(13, 5);
            _state.Update = 3;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(2), "the second capture of the kind has its own word");
            Assert.That(host.HudWords[1].Battler, Is.EqualTo(21), "over the fiend that was captured");
            Assert.That((host.HudWords[0].Text, host.HudWords[1].Text), Is.EqualTo(("CAPTURED 4/10", "CAPTURED 5/10")),
                "the arena's count after each capture");

            // A third of the kind (4) that dies without a capture: the count does not move, so no word
            AddFiend(22, 13, 5);
            EnemiesChanged(host);
            EnemiesChanged(host);
            SetEnemy(2, dead: true, captures: 5);
            _state.Update = 4;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(2), "an ordinary kill after a capture is no capture");
        }

        [Test]
        public void CaptureHelperRunsOnApi41AndHoldsNoUpdateOrFrameHandler()
        {
            var host = LoadCaptureHelper();
            var mod = host.Find(Helper);
            Assert.That(mod.Manifest.Api, Is.EqualTo(41), "41 is the region window's (lane B473) on top of 32's float word");
            EnterBattle(host, 20, 13, 3);
            Assert.That(host.Handles(ModEvent.Update), Is.False, "the capture helper must stay event-driven");
            Assert.That(host.Handles(ModEvent.Frame), Is.False, "the capture helper must stay event-driven");
            Assert.That(host.Badges.Find(Helper, 20, "capture")?.Text, Is.EqualTo("C 3/10"));
        }

        [Test]
        public void CaptureHelperFloatsCapturedWhenATrackedFiendIsCaptured()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);

            // The kill: the fiend is dead and the arena's count for its row went up by one, as the game does as it dies
            SetEnemy(0, dead: true, captures: 4);
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);

            Assert.That(host.HudWords.Count, Is.EqualTo(1), "a captured fiend gets one CAPTURED word");
            var w = host.HudWords[0];
            Assert.That((w.ModId, w.Battler, w.Text), Is.EqualTo((Helper, 20, "CAPTURED 4/10")), "3 to 4: the fourth of ten");
            Assert.That(w.Style, Is.EqualTo(ModHudWordStyle.Ring), "the soft ring is the default effect");

            // The arena's own event, right after, must not say it again
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// How the game shows a captured fiend as it dies (measured live, lane B412: developer save 7, two Piranhas): in the
        /// update the arena's count rises, the fiend is still listed and not yet dead, but already off the arena's list (no
        /// row, no count); some updates later it leaves the list. The first live check failed on this: the word never came.
        /// </summary>
        [Test]
        public void CaptureHelperFloatsCapturedWhileTheDyingFiendIsStillListedAlive()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            var e = _state.Battlers[0];
            e.Dead = false;
            e.ArenaId = -1;
            e.Captures = 0;
            _state.Battlers[0] = e;
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "the row the badge showed is remembered");
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")));

            // Then the arena's own event, the fiend leaving the list, and another enemy event: still the one word
            host.Fire(ModEvent.CapturesChanged);
            _state.Battlers.Clear();
            EnemiesChanged(host);
            EnemiesChanged(host);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
        }

        [Test]
        public void CaptureHelperFloatsCapturedWhenTheArenasCountComesAfterTheFiendIsGone()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            // The fiend is gone first, the count still where it was: nothing is said yet
            _state.Battlers.Clear();
            EnemiesChanged(host);
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "no capture is shown before the arena's count rose");

            // The count rises an update later: the capture is the fiend that died
            ArenaCount(13, 4);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")));

            // A count that never rises (a kill by a weapon without Capture) says nothing
            var host2 = LoadCaptureHelper();
            _state.Battlers.Clear();
            EnterBattle(host2, 21, 16, 5);
            _state.Battlers.Clear();
            EnemiesChanged(host2);
            host2.Fire(ModEvent.CapturesChanged);
            Assert.That(host2.HudWords.Count, Is.EqualTo(0));
        }

        [Test]
        public void AFiendSeenOnceIsNotTakenForACapturedOne()
        {
            // At a battle's first updates the game lists its enemies before their arena link: every one reads as row 0
            // with 0 captures. A fiend seen that once only, then gone (or listed without its row), is no capture, even
            // where row 0 has captures of its own.
            ArenaCount(0, 5);
            var host = LoadCaptureHelper();
            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            AddFiend(20, 0, 0);
            _state.Update = 1;
            host.Fire(ModEvent.Update);
            _state.Battlers.Clear();
            EnemiesChanged(host);
            ArenaCount(0, 6);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(0));

            // Listed without its row instead: the same
            var host2 = LoadCaptureHelper();
            _state.Battlers.Clear();
            _state.ArenaKnown = true;
            _state.Battle = true;
            _state.CaptureReady = true;
            AddFiend(20, 0, 0);
            _state.Update = 1;
            host2.Fire(ModEvent.Update);
            var e = _state.Battlers[0];
            e.ArenaId = -1;
            e.Captures = 0;
            _state.Battlers[0] = e;
            EnemiesChanged(host2);
            Assert.That(host2.HudWords.Count, Is.EqualTo(0));
        }

        [Test]
        public void CaptureHelperSaysItOnceEvenIfTheFiendLeavesTheList()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            _state.Battlers.Clear();
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "a fiend that is gone from the list is still the capture");
        }

        [Test]
        public void CaptureHelperStaysQuietOnAnOrdinaryKillAndOnAFullRow()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            AddFiend(21, 14, 10);
            EnemiesChanged(host);
            Assert.That(host.Badges.Find(Helper, 21, "capture"), Is.Null, "a fiend at 10 of 10 has no badge");

            // Killed by a weapon without Capture: the arena's count does not move
            SetEnemy(0, dead: true, captures: 3);
            SetEnemy(1, dead: true, captures: 10);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "no capture, no word");

            // A full row cannot take another: the count stays at 10
            ArenaCount(14, 10);
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(0));
        }

        [Test]
        public void CaptureHelperFloatsTheLastCaptureOfARow()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 9);
            SetEnemy(0, dead: true, captures: 10);
            ArenaCount(13, 10);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "9 to 10 is a capture");
            Assert.That(host.HudWords[0].Text, Is.EqualTo("CAPTURED 10/10"), "the capture that fills the row names its maximum");
        }

        [Test]
        public void AKindAtTenOrMoreIsNeverWordedHoweverItsRowCountMoves()
        {
            // The arena keeps ten of a kind (the game counts no capture past that: its own rule, MsMonsterCapture). A
            // fiend at 10 has no badge and is never tracked, so nothing is said for it whatever its row's count does:
            // there is no eleventh capture to name, and none is named as one.
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 9);
            AddFiend(21, 14, 10);
            AddFiend(22, 15, 11); // a kind an edited arena keeps past its maximum
            EnemiesChanged(host);
            EnemiesChanged(host);
            Assert.That(host.Badges.Find(Helper, 21, "capture"), Is.Null, "a full kind has no badge");
            Assert.That(host.Badges.Find(Helper, 22, "capture"), Is.Null, "nor has one past its maximum");
            SetEnemy(0, dead: true, captures: 10);
            SetEnemy(1, dead: true, captures: 11);
            SetEnemy(2, dead: true, captures: 12);
            ArenaCount(13, 10);
            ArenaCount(14, 11);
            ArenaCount(15, 12);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "only the tracked fiend's capture is said");
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 10/10")), "the tenth, which fills its row");
            Assert.That(host.Find(Helper).Running, Is.True, host.Find(Helper).Error);
        }

        [Test]
        public void TwoOfAKindKilledTogetherFloatAsManyWordsAsTheArenaTook()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 9);
            AddFiend(21, 13, 9);
            EnemiesChanged(host);
            EnemiesChanged(host);
            Assert.That(host.Badges.Find(Helper, 20, "capture")?.Text, Is.EqualTo("C 9/10"));
            Assert.That(host.Badges.Find(Helper, 21, "capture")?.Text, Is.EqualTo("C 9/10"));
            // Both die at once, but the row has room for one
            SetEnemy(0, dead: true, captures: 10);
            SetEnemy(1, dead: true, captures: 10);
            ArenaCount(13, 10);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "one slot left: one word");
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 10/10")), "the lower battler has the word: the tenth capture");

            // With room for both (3 to 5): two words, the fourth and the fifth
            var host2 = LoadCaptureHelper();
            _state.Battlers.Clear();
            EnterBattle(host2, 20, 16, 3);
            AddFiend(21, 16, 3);
            EnemiesChanged(host2);
            EnemiesChanged(host2);
            SetEnemy(0, dead: true, captures: 5);
            SetEnemy(1, dead: true, captures: 5);
            ArenaCount(16, 5);
            _state.Update = 2;
            host2.Fire(ModEvent.EnemiesChanged);
            Assert.That(host2.HudWords.Count, Is.EqualTo(2));
            Assert.That(Count(host2.HudWords, 20), Is.EqualTo(1));
            Assert.That(Count(host2.HudWords, 21), Is.EqualTo(1));
            Assert.That((host2.HudWords[0].Battler, host2.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")));
            Assert.That((host2.HudWords[1].Battler, host2.HudWords[1].Text), Is.EqualTo((21, "CAPTURED 5/10")));
        }

        [Test]
        public void AFiendThatLeftAnotherWaySaysNothingAndALaterCaptureIsTheFiendThatDied()
        {
            // Flee, Bribe, a removal like Banish or Zanmato: the fiend is gone and the arena's count did not move
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            ArenaCount(13, 3);
            AddFiend(21, 13, 3);
            EnemiesChanged(host);
            EnemiesChanged(host);
            _state.Battlers.RemoveAt(0);
            EnemiesChanged(host);
            host.Fire(ModEvent.CapturesChanged);
            EnemiesChanged(host);
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "a fiend that left any other way is no capture");

            // The other of its kind dies captured later: one word, over that one
            SetEnemy(0, dead: true, captures: 4);
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "one capture, one word");
            Assert.That(host.HudWords[0].Battler, Is.EqualTo(21), "over the fiend that was captured, not the one that left");
            Assert.That(host.HudWords[0].Text, Is.EqualTo("CAPTURED 4/10"));
        }

        [Test]
        public void AMultipartFiendsPartWithoutARowFloatsNothingAndItsTrackedPartIsCapturedOnce()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            ArenaCount(13, 3);
            // An arm or a head: listed, but no arena row of its own, so never badged
            AddFiend(21, -1, 0);
            EnemiesChanged(host);
            EnemiesChanged(host);
            SetEnemy(1, dead: true, captures: 0);
            EnemiesChanged(host);
            Assert.That(host.Badges.Find(Helper, 21, "capture"), Is.Null, "a part without a row has no badge");
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "a part that dies is no capture");

            // The tracked part is listed without its row for a while (as while it hides): the count has not moved
            var e = _state.Battlers[0];
            e.ArenaId = -1;
            e.Captures = 0;
            _state.Battlers[0] = e;
            EnemiesChanged(host);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "nothing is said while no count has moved");

            // Back with its row, then captured: one word, though the part's earlier leave is still on record
            e.ArenaId = 13;
            e.Captures = 3;
            _state.Battlers[0] = e;
            EnemiesChanged(host);
            EnemiesChanged(host);
            e.Dead = true;
            e.Captures = 4;
            _state.Battlers[0] = e;
            _state.Battlers.RemoveAt(1);
            ArenaCount(13, 4);
            _state.Update = 3;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1), "one capture, one word");
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")));
        }

        [Test]
        public void TwoFiendsOfDifferentKindsKilledOnOneHitFloatTwoWords()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            AddFiend(21, 16, 7);
            EnemiesChanged(host);
            EnemiesChanged(host);
            SetEnemy(0, dead: true, captures: 4);
            SetEnemy(1, dead: true, captures: 8);
            ArenaCount(13, 4);
            ArenaCount(16, 8);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(2));
            Assert.That((Count(host.HudWords, 20), Count(host.HudWords, 21)), Is.EqualTo((1, 1)));
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")), "each kind its own count");
            Assert.That((host.HudWords[1].Battler, host.HudWords[1].Text), Is.EqualTo((21, "CAPTURED 8/10")));
        }

        [Test]
        public void BattleEndForgetsTheFiendsTheModShowed()
        {
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            _state.Battle = false;
            _state.Update = 2;
            host.Fire(ModEvent.BattleEnd);
            Assert.That(host.Badges.CountForMod(Helper), Is.EqualTo(0));

            // The count moves after the battle (a capture the mod did not see): no word for a fiend it no longer tracks
            SetEnemy(0, dead: true, captures: 4);
            ArenaCount(13, 4);
            _state.Update = 3;
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(0));
        }

        [Test]
        public void CaptureHelperEffectSettingPicksTheNextWordsStyleAndPersists()
        {
            var host = LoadCaptureHelper();
            Assert.That(host.FormatModSetting(Helper, "effect"), Is.EqualTo("Soft ring"));
            Assert.That(host.StepModSetting(Helper, "effect", +1), Is.True);
            Assert.That(host.FormatModSetting(Helper, "effect"), Is.EqualTo("Net"));

            EnterBattle(host, 20, 13, 3);
            SetEnemy(0, dead: true, captures: 4);
            ArenaCount(13, 4);
            _state.Update = 2;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            Assert.That(host.HudWords[0].Style, Is.EqualTo(ModHudWordStyle.Net));

            // The choice is the player's: a fresh load starts with it (in a fresh battle: no fiend is left from the last)
            var host2 = LoadCaptureHelper();
            _state.Battlers.Clear();
            Assert.That(host2.FormatModSetting(Helper, "effect"), Is.EqualTo("Net"));
            EnterBattle(host2, 20, 13, 3);
            SetEnemy(0, dead: true, captures: 4);
            ArenaCount(13, 4);
            _state.Update = 2;
            host2.Fire(ModEvent.EnemiesChanged);
            Assert.That(host2.HudWords.Count, Is.EqualTo(1));
            Assert.That(host2.HudWords[0].Style, Is.EqualTo(ModHudWordStyle.Net));
        }
        // ---- lane B478: the battle's last capture -----------------------------------------------------------------

        [Test]
        public void TheLastCaptureOfABattleIsWordedWhenTheBattleEndsInTheSameUpdate()
        {
            // The capture and the end of its battle can reach the mod in one go (one long frame folds the game's
            // last updates). battle_end came with the mod forgetting the fiends it tracked, and nothing was worded.
            var host = LoadCaptureHelper();
            EnterBattle(host, 20, 13, 3);
            _state.Battlers.Clear();
            ArenaCount(13, 4);
            _state.Battle = false;
            _state.Update = 2;
            host.Fire(ModEvent.BattleEnd);
            host.Fire(ModEvent.EnemiesChanged);
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            Assert.That((host.HudWords[0].Battler, host.HudWords[0].Text), Is.EqualTo((20, "CAPTURED 4/10")));

            // A last fiend that died uncaptured says nothing
            var quiet = LoadCaptureHelper();
            EnterBattle(quiet, 21, 16, 5);
            _state.Battlers.Clear();
            _state.Battle = false;
            _state.Update = 2;
            quiet.Fire(ModEvent.BattleEnd);
            Assert.That(quiet.HudWords.Count, Is.EqualTo(0));
        }

        [Test]
        public void FloatWordIsTakenFromBattleEndUntilTheNextBattleBegins()
        {
            _state.Battle = false;
            WriteMod("tail", 32, "local n = 0\nffxu.on('update', function() n = n + 1; ffxu.log(tostring(ffxu.float_word(20, 'CAPTURED'))) end)\n"
                + "ffxu.on('battle_end', function() ffxu.log('end:' .. tostring(ffxu.float_word(21, 'CAPTURED'))) end)\n");
            var host = CreateHost();
            Assert.That(host.Find("tail").Running, Is.True, host.Find("tail").Error);
            host.Fire(ModEvent.BattleEnd);
            host.Fire(ModEvent.Update);
            Assert.That(_services.LogsByMod["tail"].GetRange(1, 2), Is.EqualTo(new[] { "end:true", "true" }),
                "as the battle ends, its last words are still taken");
            Assert.That(host.HudWords.Count, Is.EqualTo(2));
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            Assert.That(Last(_services, "tail"), Is.EqualTo("false"), "the next battle began: outside a battle nothing is queued again");
        }

        [Test]
        public void FloatWordsGraceEndsWhenEveryModIsUnloaded()
        {
            // Mods off and on again, or all of them reloaded, within the 2.5 s after a battle: no mod that runs now saw
            // that battle's end, so outside a battle a word is not taken again until the next battle (review of B478)
            _state.Battle = false;
            WriteMod("again", 32, "ffxu.on('update', function() ffxu.log(tostring(ffxu.float_word(20, 'CAPTURED'))) end)\n");
            var host = CreateHost();
            Assert.That(host.Find("again").Running, Is.True, host.Find("again").Error);
            host.Fire(ModEvent.BattleEnd);
            host.Fire(ModEvent.Update);
            Assert.That(Last(_services, "again"), Is.EqualTo("true"), "the battle just ended: its last word is taken");
            Assert.That(host.HudWords.Count, Is.EqualTo(1));
            host.UnloadAll();
            Assert.That(host.HudWords.Count, Is.EqualTo(0), "no mod is left: no word waits");
            host.LoadAll(_modsDir, _bundledDir);
            host.Fire(ModEvent.Update);
            Assert.That(Last(_services, "again"), Is.EqualTo("false"), "loaded again in the field: no word is taken");
            Assert.That(host.HudWords.Count, Is.EqualTo(0));
        }
    }
}
