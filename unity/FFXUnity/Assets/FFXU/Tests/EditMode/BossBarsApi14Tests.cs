// FFXU (lane B320, boss-bars): EditMode tests for Mod API 14 (ffxu.draw, battler ownership/priority, Settings › Mods
// rows, read-only battle fields), real-time animations, zero steady-state allocations, and the bundled boss-bars mod.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using ModFontRegistry = FFXU.Runtime.UI.ModFontRegistry;

namespace FFXU.Tests.EditMode
{
    public class BossBarsApi14Tests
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

        private string _tempDir, _modsDir, _bundledDir, _settingsDir;
        private FakeServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-bossbars-test-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_tempDir, "mods");
            _bundledDir = Path.Combine(_tempDir, "bundled");
            _settingsDir = Path.Combine(_tempDir, "mod-settings");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_bundledDir);
            Directory.CreateDirectory(_settingsDir);
            _services = new FakeServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        private static string BundledBossBarsSource() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "StreamingAssets", "mods", "boss-bars"));

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
            {
                if (f.EndsWith(".meta", StringComparison.Ordinal)) continue;
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            }
            foreach (var d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private void WriteMod(string id, int api, string lua, string extraToml = "")
        {
            string dir = Path.Combine(_modsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n{extraToml}");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        private ModHost CreateHost(bool includeBundledBossBars = false)
        {
            if (includeBundledBossBars)
                CopyDir(BundledBossBarsSource(), Path.Combine(_bundledDir, "boss-bars"));
            var host = new ModHost(_services, _state) { SettingsFolder = _settingsDir };
            host.LoadAll(_modsDir, _bundledDir);
            return host;
        }

        private void SetBattleState(uint battleScene, params ModBattler[] battlers)
        {
            _state.Battle = true;
            _state.BattleScene = battleScene;
            _state.BattleHelp = true;
            _state.GameTime = 10.0;
            _state.Speed = 1f;
            _state.Battlers.Clear();
            _state.Battlers.AddRange(battlers);
        }

        // ---- 1. API 14 gating, draw CRUD & cleanup ------------------------------------------------------------------

        [Test]
        public void Api13ModDoesNotSeeApi14DrawOrRawFields()
        {
            WriteMod("old13", 13, @"
ffxu.on('update', function()
  local b = ffxu.state.battlers[1]
  ffxu.log(tostring(ffxu.draw) .. '|' .. tostring(ffxu.ui.claim) .. '|' .. tostring(ffxu.ui.settings) .. '|' .. tostring(ffxu.state.battle_scene) .. '|' .. tostring(b and b.monster_id) .. '|' .. tostring(b and b.raw_hp) .. '|' .. tostring(b and b.overkill))
end)
");
            var host = CreateHost();
            var m = host.Find("old13");
            Assert.That(m.Running, Is.True, m.Error);
            SetBattleState(0x012F0047u, new ModBattler
            {
                Index = 20, Enemy = true, Name = "Sin", MonsterId = 0x1000 + 138,
                Hp = 50000, MaxHp = 140000, Revealed = false, Targetable = true, Overkill = true,
            });
            host.Fire(ModEvent.Update);
            var logs = _services.LogsByMod["old13"];
            Assert.That(logs[logs.Count - 1], Is.EqualTo("nil|nil|nil|nil|nil|nil|nil"));
        }

        [Test]
        public void DrawElementsCreateUpdateRemoveAndCleanUpOnReloadAndStop()
        {
            WriteMod("hud", 14, @"
ffxu.draw.group('g1', { anchor = 'top', show = 'battle', y = 140, width = 700, height = 100, visible = true, owns = { battler = 20, kind = 'all', priority = 10 } })
ffxu.draw.bar('b1', { group = 'g1', shape = 'tapered', y = 77, height = 16, hp = 500, max_hp = 1000, value = 0.5, hide_fill = true })
ffxu.draw.plate('p1', { group = 'g1', style = 'ink', width = 200, height = 26, name = 'Guard', hp = 200, max_hp = 400, value = 0.5 })
ffxu.draw.text('t1', { group = 'g1', text = 'SIN', font = 'cinzel', size = 36, flourish = true })
ffxu.draw.float('g1', { value = 9999, kind = 'overkill', overkill_style = 2 })
ffxu.draw.update('b1', { hp = 250, value = 0.25, hide_fill = false })
");
            var host = CreateHost();
            var m = host.Find("hud");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.HudGroups.Count, Is.EqualTo(1));
            Assert.That(host.HudBars.Count, Is.EqualTo(1));
            Assert.That(host.HudPlates.Count, Is.EqualTo(1));
            Assert.That(host.HudTexts.Count, Is.EqualTo(1));
            Assert.That(host.HudFloats.Count, Is.EqualTo(1));
            Assert.That(host.HudBars[0].Hp, Is.EqualTo(250));
            Assert.That(host.HudBars[0].HideFill, Is.False);
            Assert.That(host.Claims.AnyClaim(20, ModClaimKind.Hp, out string owner, out int prio), Is.True);
            Assert.That(owner, Is.EqualTo("hud"));
            Assert.That(prio, Is.EqualTo(10));

            // Disabling the mod cleans up all draw elements and claims
            host.SetEnabled("hud", false);
            Assert.That(host.HudGroups.Count, Is.EqualTo(0));
            Assert.That(host.HudBars.Count, Is.EqualTo(0));
            Assert.That(host.HudPlates.Count, Is.EqualTo(0));
            Assert.That(host.HudTexts.Count, Is.EqualTo(0));
            Assert.That(host.Claims.AnyClaim(20, ModClaimKind.Hp, out _, out _), Is.False);
        }

        // ---- 2. Priority / Ownership suppression of encounters HP labels --------------------------------------------

        [Test]
        public void PriorityClaimSuppressesBarOnlyFollowWindowsWithoutAffectingOtherWindows()
        {
            WriteMod("encounters", 2, @"
ffxu.ui.window('counter', { title = 'Encounters', anchor = 'top_right', show = 'field', items = { {'row', 'Battles', '1'} } })
ffxu.ui.window('hp20', { follow = 20, show = 'battle', items = { {'bar', 0.5, label = 'HP', value = '500/1000'} } })
ffxu.ui.window('hint20', { follow = 20, show = 'battle', items = { {'text', 'Captured 3/10'} } })
");
            WriteMod("boss", 14, @"
ffxu.ui.claim(20, 'all', 10)
");
            var host = CreateHost();
            Assert.That(host.Find("encounters").Running, Is.True);
            Assert.That(host.Find("boss").Running, Is.True);

            ModWindow counter = null, hp = null, hint = null;
            foreach (var w in host.Windows)
            {
                if (w.Id == "counter") counter = w;
                else if (w.Id == "hp20") hp = w;
                else if (w.Id == "hint20") hint = w;
            }
            Assert.That(host.IsBarWindowSuppressed(counter), Is.False, "field counter is never suppressed");
            Assert.That(host.IsBarWindowSuppressed(hp), Is.True, "encounters HP follow bar is suppressed when boss-bars claims battler 20");
            Assert.That(host.IsBarWindowSuppressed(hint), Is.False, "non-bar follow window (capture-helper/ronso-hint) is never suppressed");

            // Turning boss mod off immediately restores encounters HP label
            host.SetEnabled("boss", false);
            Assert.That(host.IsBarWindowSuppressed(hp), Is.False, "disabling claiming mod restores encounters HP bar");
        }

        // ---- 3. Declarative Settings › Mods rows & persistence ------------------------------------------------------

        [Test]
        public void SettingsDeclarationStepsPersistsAndInvokesOnChange()
        {
            WriteMod("cfgmod", 14, @"
ffxu.ui.settings({
  { key = 'hp_visibility', label = 'HP visibility', kind = 'choice', choices = {'all', 'sensor'}, labels = {'Show all HP', 'Only with Sensor/Scan'}, default = 'all', on_change = function(k, v) ffxu.log('changed:' .. k .. '=' .. tostring(v)) end },
  { key = 'fiend_compact', label = 'Compact', kind = 'int', min = 0, max = 8, step = 1, default = 4, on_change = function(k, v) ffxu.log('changed:' .. k .. '=' .. tostring(v)) end },
})
");
            var host = CreateHost();
            Assert.That(host.FormatModSetting("cfgmod", "hp_visibility"), Is.EqualTo("Show all HP"));
            Assert.That(host.StepModSetting("cfgmod", "hp_visibility", +1), Is.True);
            Assert.That(host.FormatModSetting("cfgmod", "hp_visibility"), Is.EqualTo("Only with Sensor/Scan"));
            Assert.That(_services.LogsByMod["cfgmod"], Does.Contain("changed:hp_visibility=sensor"));

            // Saved file persists across fresh host load
            Assert.That(File.Exists(Path.Combine(_settingsDir, "cfgmod.toml")), Is.True);
            var host2 = CreateHost();
            Assert.That(host2.FormatModSetting("cfgmod", "hp_visibility"), Is.EqualTo("Only with Sensor/Scan"));
        }

        // ---- 4. Real-time animation determinism ---------------------------------------------------------------------

        [Test]
        public void BarAnimChipHealAndFormRefillAreDeterministicOnRealClock()
        {
            var anim = new HudBarAnim();
            // First value snaps immediately
            var f0 = anim.Update(1.0f, 0.0, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(f0.Fill, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(f0.Chip, Is.EqualTo(1f).Within(1e-4f));

            // Hit drops fill immediately, holds chip for 0.60 s, then drains over 0.50 s
            var f1 = anim.Update(0.5f, 1.0, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(f1.Fill, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(f1.Chip, Is.EqualTo(1.0f).Within(1e-4f));

            var fHold = anim.Update(0.5f, 1.50, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fHold.Chip, Is.EqualTo(1.0f).Within(1e-4f), "chip holds for 600 ms");

            var fMid = anim.Update(0.5f, 1.85, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fMid.Chip, Is.EqualTo(0.75f).Within(0.02f), "chip drains linearly over 500 ms");

            var fDone = anim.Update(0.5f, 2.20, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fDone.Chip, Is.EqualTo(0.5f).Within(1e-4f));

            // Heal eases upward with mint lead preview
            var fHeal = anim.Update(0.8f, 2.30, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fHeal.Lead, Is.EqualTo(0.8f).Within(1e-4f));
            Assert.That(fHeal.Fill, Is.GreaterThan(0.49f).And.LessThan(0.8f));

            // New form triggers 900 ms empty hold, then 1700 ms slow climb
            anim.StartRefill(1.0f, 5.0);
            var fForm0 = anim.Update(1.0f, 5.0, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fForm0.Fill, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(fForm0.FormRising, Is.True);

            var fFormDelay = anim.Update(1.0f, 5.8, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fFormDelay.Fill, Is.EqualTo(0f).Within(1e-4f), "blade stays empty during 900 ms delay");

            var fFormMid = anim.Update(1.0f, 6.75, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(fFormMid.Fill, Is.EqualTo(0.5f).Within(0.05f), "blade climbs smoothly mid-refill");

            // Hit below drawn fill during climb cuts the climb and drops with chip
            var fCut = anim.Update(0.1f, 6.76, chipEnabled: true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(anim.FormCut, Is.True);
            Assert.That(fCut.Fill, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(fCut.Chip, Is.GreaterThan(0.45f));
        }

        [Test]
        public void FloatChannelMergesFastHitsAndSupportsAllFourOverkillStyles()
        {
            var ch = new HudFloatChannel();
            ch.Spawn(1200, ModHudFloatKind.Hit, 0, 1f, 0f, 0f, 1.0);
            ch.Spawn(800, ModHudFloatKind.Hit, 0, 1f, 0f, 0f, 1.10); // within 150 ms -> merges to 2000
            int live = 0, mergedVal = 0;
            for (int i = 0; i < HudFloatChannel.Slots; i++)
                if (ch.Sample(i, 1.12, out var s)) { live++; mergedVal = s.Value; }
            Assert.That(live, Is.EqualTo(1));
            Assert.That(mergedVal, Is.EqualTo(2000));

            ch.Spawn(9999, ModHudFloatKind.Overkill, 2, 1f, 0f, 0f, 1.50);
            Assert.That(ch.Remaining(1.50), Is.GreaterThan(1.5));

            for (int style = 0; style < 4; style++)
            {
                var ov = HudOverkillStyle.Of(style);
                Assert.That(ov.ScaleAt(0.25), Is.GreaterThan(0.8f), $"style {style} active at 250 ms");
                Assert.That(ov.TotalSec, Is.GreaterThan(1.5), $"style {style} total duration > 1.5 s");
            }
        }

        [Test]
        public void FollowLayoutDepthSortsStacksAndAvoidsHudAndBossBand()
        {
            var inputs = new HudFollowLayout.Input[]
            {
                new HudFollowLayout.Input { Slot = 0, HeadX = 500, HeadY = 300, Width = 200, Height = 26, Depth = 10f },
                new HudFollowLayout.Input { Slot = 1, HeadX = 505, HeadY = 300, Width = 200, Height = 26, Depth = 20f }, // closer (higher depth)
            };
            var hud = new Rect[] { new Rect(400, 250, 240, 40) }; // overlaps anchor at y=266..292
            var bossBand = new Rect(200, 120, 800, 110);
            var outputs = new HudFollowLayout.Output[2];
            int placed = HudFollowLayout.Place(inputs, 2, hud, 1, true, bossBand, 1280, 720, 8, 8,
                ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);

            Assert.That(placed, Is.EqualTo(2));
            Assert.That(outputs[0].Slot, Is.EqualTo(0), "closer depth (smaller camera Z) placed first");
            // Both plates must clear the HUD rect and not overlap each other
            Assert.That(outputs[0].Rect.Overlaps(hud[0]), Is.False);
            Assert.That(outputs[1].Rect.Overlaps(hud[0]), Is.False);
            Assert.That(outputs[0].Rect.Overlaps(outputs[1].Rect), Is.False);
        }

        // ---- 5. Bundled boss-bars Lua mod tests (catalog, multi-form, multi-boss, HP visibility) --------------------

        [Test]
        public void BundledBossBarsShowsHeraldBarAndRespectsOwnerHpVisibilitySetting()
        {
            var host = CreateHost(includeBundledBossBars: true);
            var mod = host.Find("boss-bars");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(host.FormatModSetting("boss-bars", "hp_visibility"), Is.EqualTo("Show all HP"));

            // Unrevealed Yunalesca (m130, 3 forms) + unrevealed ordinary fiend (m001)
            SetBattleState(0x00100000u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = false, Targetable = true, OnScreen = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Dingo", MonsterId = 0x1000 + 1, Hp = 125, MaxHp = 125, Revealed = false, Targetable = true, OnScreen = true });

            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            // Default: Show all HP -> fill & numbers shown on both boss and fiend
            ModHudBar blade = null;
            ModHudText nameTxt = null, epithetTxt = null, numsTxt = null;
            ModHudPlate fiendPlate = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_blade") blade = b;
            foreach (var t in host.HudTexts) { if (t.Id == "boss_name") nameTxt = t; if (t.Id == "boss_epithet") epithetTxt = t; if (t.Id == "boss_nums") numsTxt = t; }
            foreach (var p in host.HudPlates) if (p.Id == "fiend_p_21") fiendPlate = p;

            Assert.That(blade, Is.Not.Null);
            Assert.That(blade.Stages, Is.EqualTo(3));
            Assert.That(blade.Stage, Is.EqualTo(1));
            Assert.That(blade.HideFill, Is.False, "Show all HP shows boss fill");
            Assert.That(nameTxt.Text, Is.EqualTo("Yunalesca"));
            Assert.That(epithetTxt.Text, Is.EqualTo("FIRST HIGH SUMMONER"));
            Assert.That(numsTxt.Visible, Is.True, "Show all HP shows boss HP numbers");
            Assert.That(fiendPlate, Is.Not.Null);
            Assert.That(fiendPlate.HideFill, Is.False, "Show all HP shows fiend fill");
            Assert.That(fiendPlate.ShowHp, Is.True);
            Assert.That(host.Claims.AnyClaim(20, ModClaimKind.All, out string owner, out _), Is.True);
            Assert.That(owner, Is.EqualTo("boss-bars"));

            // Owner decision: switch to "Only with Sensor/Scan" -> unrevealed foes keep name, frame, phase gems, NO fill/numbers!
            Assert.That(host.StepModSetting("boss-bars", "hp_visibility", +1), Is.True);
            Assert.That(host.FormatModSetting("boss-bars", "hp_visibility"), Is.EqualTo("Only with Sensor/Scan"));

            Assert.That(blade.Visible, Is.True, "boss bar frame stays visible when hidden");
            Assert.That(blade.HideFill, Is.True, "boss bar fill is hidden without Sensor/Scan");
            Assert.That(blade.Stages, Is.EqualTo(3), "phase marks stay visible when HP hidden");
            Assert.That(nameTxt.Visible, Is.True, "boss name stays visible when HP hidden");
            Assert.That(epithetTxt.Visible, Is.True, "boss epithet stays visible when HP hidden");
            Assert.That(numsTxt.Visible, Is.False, "boss HP numbers hidden without Sensor/Scan");
            Assert.That(fiendPlate.Visible, Is.True, "fiend plate frame stays visible when hidden");
            Assert.That(fiendPlate.HideFill, Is.True, "fiend plate fill hidden without Sensor/Scan");
            Assert.That(fiendPlate.ShowName, Is.True, "fiend name stays visible when hidden");
            Assert.That(fiendPlate.ShowHp, Is.False, "fiend HP numbers hidden without Sensor/Scan");

            // Now Scan / Sensor reveals Yunalesca -> boss HP immediately appears while unrevealed fiend stays hidden!
            var b0 = _state.Battlers[0]; b0.Revealed = true; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(blade.HideFill, Is.False, "revealed boss shows fill under Only with Sensor/Scan");
            Assert.That(numsTxt.Visible, Is.True, "revealed boss shows HP numbers");
            Assert.That(fiendPlate.HideFill, Is.True, "unrevealed fiend still hides fill");

            // Advance Yunalesca to form 2 (48,000) and form 3 (60,000, Final Form)
            b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(blade.Stage, Is.EqualTo(2));
            Assert.That(epithetTxt.Text, Is.EqualTo("WARDEN OF THE FINAL SUMMONING"));
            Assert.That(blade.FinalForm, Is.False);

            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(blade.Stage, Is.EqualTo(3));
            Assert.That(blade.FinalForm, Is.True);
            Assert.That(epithetTxt.Text, Is.EqualTo("MOTHER OF THE CALM"));
            Assert.That(blade.Fill.Mid, Is.EqualTo(0xD81E3Cu), "final form uses BLOOD crimson palette");
        }

        [Test]
        public void BundledBossBarsHandlesMultiBossR7SwapAndPeersLayout()
        {
            var host = CreateHost(includeBundledBossBars: true);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 5000, MaxHp = 5000, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yenke Ronso", MonsterId = 0x1000 + 135, Hp = 5000, MaxHp = 5000, Targetable = true },
                new ModBattler { Index = 0, Enemy = false, Name = "Kimahri", Hp = 1200, MaxHp = 1200, Revealed = true, Targetable = true });

            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            ModHudText nameTxt = null;
            foreach (var t in host.HudTexts) if (t.Id == "boss_name") nameTxt = t;
            Assert.That(nameTxt.Text, Is.EqualTo("Biran Ronso"));
            Assert.That(host.HudPlates.Count, Is.EqualTo(1), "Yenke sits in the co-boss row");

            // Yenke deals heavy damage after 6s hold -> R7 swaps Yenke onto the lead bar
            _state.ActingActor = 21;
            _state.GameTime = 17.0;
            host.Fire(ModEvent.Damage, 0, 600, "hp");
            host.Fire(ModEvent.Update);

            Assert.That(nameTxt.Text, Is.EqualTo("Yenke Ronso"), "R7 promotes Yenke to lead bar after clear threat lead + 6s hold");

            // Switch to Peers layout -> both bosses get equal peer blades under group title
            Assert.That(host.StepModSetting("boss-bars", "multiboss_layout", +1), Is.True);
            Assert.That(host.FormatModSetting("boss-bars", "multiboss_layout"), Is.EqualTo("Peers"));
            int peerBlades = 0;
            foreach (var b in host.HudBars) if (b.Id.StartsWith("peer_", StringComparison.Ordinal)) peerBlades++;
            Assert.That(peerBlades, Is.EqualTo(2));
            nameTxt = null;
            foreach (var t in host.HudTexts) if (t.Id == "boss_name") nameTxt = t;
            Assert.That(nameTxt, Is.Not.Null);
            Assert.That(nameTxt.Text, Is.EqualTo("BIRAN & YENKE"));
        }

        [Test]
        public void PureLuaCatalogAndModelHandleEncountersDeltaAttackAndInsideSinPagodas()
        {
            var host = CreateHost(includeBundledBossBars: true);
            // Dark Ixion re-encounter override (scene 0x012F0047 -> "LIGHTNING STRIKES TWICE")
            SetBattleState(0x012F0047u,
                new ModBattler { Index = 20, Enemy = true, Name = "Dark Ixion", MonsterId = 0x1000 + 336, Hp = 1200000, MaxHp = 1200000, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            ModHudText ep = null;
            foreach (var t in host.HudTexts) if (t.Id == "boss_epithet") ep = t;
            Assert.That(ep.Text, Is.EqualTo("LIGHTNING STRIKES TWICE"));

            // Inside Sin: Braska's Final Aeon (m132, 2 forms) + Yu Pagoda Left (m174) + Yu Pagoda Right (m173)
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 60000, MaxHp = 60000, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 5000, MaxHp = 5000, Targetable = true },
                new ModBattler { Index = 22, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 173, Hp = 5000, MaxHp = 5000, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            ModHudBar blade = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_blade") blade = b;
            Assert.That(blade.Stages, Is.EqualTo(2));
            Assert.That(blade.Ticks, Is.EqualTo(new[] { 0.25f, 0.75f }), "multi-form blade skips center notch under phase gems");
            Assert.That(host.HudPlates.Count, Is.EqualTo(2), "both Yu Pagodas appear as helper plates");
            Assert.That(host.HudPlates[0].Name, Is.EqualTo("Yu Pagoda (left)"));
            Assert.That(host.HudPlates[1].Name, Is.EqualTo("Yu Pagoda (right)"));
        }

        [Test]
        public void FollowLayoutStaysWithinViewportAcrossAspectRatiosAndRealTimeClockIgnoresGameSpeed()
        {
            var viewports = new[] { (1920f, 1080f), (1280f, 800f), (1440f, 1080f), (2560f, 1080f) };
            var inputs = new HudFollowLayout.Input[4];
            var outputs = new HudFollowLayout.Output[4];
            var hud = new Rect[1];
            foreach (var (w, h) in viewports)
            {
                hud[0] = new Rect(0, h * 0.78f, w, h * 0.22f);
                var bossBand = new Rect(w * 0.2f, h * 0.12f, w * 0.6f, h * 0.11f);
                for (int i = 0; i < 4; i++)
                    inputs[i] = new HudFollowLayout.Input { Slot = i, HeadX = w * (0.15f + 0.22f * i), HeadY = h * 0.55f, Width = 200f * (h / 1080f), Height = 26f * (h / 1080f), Depth = 10f + i };
                int n = HudFollowLayout.Place(inputs, 4, hud, 1, true, bossBand, w, h, 8f, 8f, ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 1f, outputs);
                Assert.That(n, Is.EqualTo(4), $"all 4 fiends placed at {w}x{h}");
                for (int i = 0; i < n; i++)
                {
                    Assert.That(outputs[i].Rect.xMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(outputs[i].Rect.xMax, Is.LessThanOrEqualTo(w + 0.5f));
                    Assert.That(outputs[i].Rect.yMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(outputs[i].Rect.Overlaps(hud[0]), Is.False);
                }
            }

            // Real-time clock invariance: chip hold (0.60s) and drain (0.50s) depend ONLY on real seconds, not game speed
            var a1x = new HudBarAnim();
            var a4x = new HudBarAnim();
            a1x.Update(1f, 0.0, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            a4x.Update(1f, 0.0, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            a1x.Update(0.4f, 1.0, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            a4x.Update(0.4f, 1.0, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            var f1 = a1x.Update(0.4f, 1.85, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            var f4 = a4x.Update(0.4f, 1.85, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            Assert.That(f4.Chip, Is.EqualTo(f1.Chip).Within(1e-5f));
        }

        // ---- 6. Zero per-frame heap allocation check on steady-state host animation ---------------------------------

        [Test]
        public void SteadyStateHostAnimationAllocatesZeroBytes()
        {
            var anim = new HudBarAnim();
            var phase = new HudPhaseAnim();
            var fade = new HudFadeAnim();
            var floats = new HudFloatChannel();
            var inputs = new HudFollowLayout.Input[4];
            var outputs = new HudFollowLayout.Output[4];
            var hud = new Rect[2];
            for (int i = 0; i < 4; i++)
                inputs[i] = new HudFollowLayout.Input { Slot = i, HeadX = 300 + i * 120, HeadY = 320, Width = 200, Height = 26, Depth = 10 + i };

            // Warm up JIT & static tables
            for (int i = 0; i < 8; i++)
            {
                anim.Update(0.5f, i * 0.016, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
                phase.Active(i * 0.016);
                fade.Update(true, false, i * 0.016, 0.3f, 1.5f, 0.0);
                floats.Sample(0, i * 0.016, out _);
                HudFollowLayout.Place(inputs, 4, hud, 2, false, default, 1280, 720, 8, 8, ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 0.5f, outputs);
            }

            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");

            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 120; i++)
                {
                    double now = 1.0 + i * (1.0 / 60.0);
                    anim.Update(0.5f, now, true, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain,
                        HudBarAnim.DefaultHealDur);
                    phase.Active(now);
                    fade.Update(true, false, now, 0.3f, 1.5f, 0.0);
                    for (int k = 0; k < HudFloatChannel.Slots; k++) floats.Sample(k, now, out _);
                    HudFollowLayout.Place(inputs, 4, hud, 2, false, default, 1280, 720, 8, 8,
                        ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, 0.5f, outputs);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(alloc, Is.EqualTo(0), $"steady-state 120-frame host HUD tick must allocate 0 bytes (allocated {alloc} B)");
        }

        // ---- 7. API 14 untrusted-mod safety, caps, isolation & reload cleanup ---------------------------------------

        [Test]
        public void Api14SafetyCapsRejectNaNBadSettingsIsolateFloatsAndClearOnReload()
        {
            // NaN in claim and bad setting key must fail cleanly without corrupting state
            WriteMod("badkey", 14, @"
ffxu.ui.settings({ { key = 'bad=key\n[sec]', label = 'X', kind = 'bool', default = true } })
");
            WriteMod("badnan", 14, @"
ffxu.ui.claim(0/0, 'all', 10)
");
            WriteMod("mod_a", 14, @"
ffxu.draw.group('ga', { anchor = 'top', show = 'battle', width = 400, height = 80, owns = { battler = 20, kind = 'all', priority = 20 } })
ffxu.draw.bar('ba', { group = 'ga', ticks = { 0/0, 0.5, 2.0 } })
ffxu.draw.float('ga', { value = 777, kind = 'hit' })
-- Float targeting non-existent group is ignored
local bad = ffxu.draw.float('missing_group', { value = 555, kind = 'hit' })
ffxu.log('missing=' .. tostring(bad))
");
            WriteMod("mod_b", 14, @"
ffxu.draw.group('gb', { anchor = 'top', show = 'battle', width = 400, height = 80 })
for i = 1, 25 do
  ffxu.draw.float('gb', { value = i, kind = 'hit' })
end
");
            var host = CreateHost();
            Assert.That(host.Find("badkey").Running, Is.False, "unsafe setting key must be rejected");
            Assert.That(host.Find("badnan").Running, Is.False, "NaN battler in claim must be rejected");
            Assert.That(host.Find("mod_a").Running, Is.True, host.Find("mod_a").Error);
            Assert.That(host.Find("mod_b").Running, Is.True, host.Find("mod_b").Error);

            // mod_a's NaN tick clamped to 0, never NaN
            Assert.That(float.IsNaN(host.HudBars[0].Ticks[0]), Is.False);
            Assert.That(host.HudBars[0].Ticks[0], Is.EqualTo(0f));
            Assert.That(host.HudBars[0].Ticks[2], Is.EqualTo(1f));
            Assert.That(_services.LogsByMod["mod_a"], Does.Contain("missing=false"));

            // mod_b spamming 25 floats must cap at MaxHudFloatsPerMod (16) and never evict mod_a's float
            int aFloats = 0, bFloats = 0;
            foreach (var f in host.HudFloats)
            {
                if (f.ModId == "mod_a") aFloats++;
                else if (f.ModId == "mod_b") bFloats++;
            }
            Assert.That(aFloats, Is.EqualTo(1), "mod_b spamming floats must not evict mod_a's pending float");
            Assert.That(bFloats, Is.EqualTo(ModHost.MaxHudFloatsPerMod));

            // Reloading mod_a with an empty script clears its claims and HUD elements
            Assert.That(host.Claims.AnyClaim(20, ModClaimKind.All, out string owner, out _), Is.True);
            Assert.That(owner, Is.EqualTo("mod_a"));
            File.WriteAllText(Path.Combine(_modsDir, "mod_a", "main.lua"), "-- empty after reload\n");
            host.Reload("mod_a");
            Assert.That(host.Claims.AnyClaim(20, ModClaimKind.All, out _, out _), Is.False, "claim must not survive mod reload");
            foreach (var g in host.HudGroups) Assert.That(g.ModId, Is.Not.EqualTo("mod_a"));

            // ModFontRegistry caches by canonical resource so arbitrary untrusted font names cannot grow it
            FFXU.Runtime.UI.ModFontRegistry.ClearCache();
            for (int i = 0; i < 64; i++) FFXU.Runtime.UI.ModFontRegistry.Resolve("untrusted_font_" + i);
            Assert.That(FFXU.Runtime.UI.ModFontRegistry.CachedDefinitionCount, Is.LessThanOrEqualTo(1));

            // Group with owns = false or field-only show must not keep an active battle claim
            WriteMod("fieldonly", 14, @"
ffxu.draw.group('gf', { anchor = 'top', show = 'field', width = 200, height = 40, owns = { battler = 21, kind = 'all', priority = 50 } })
");
            host.LoadAll(_modsDir, _bundledDir);
            Assert.That(host.Claims.AnyClaim(21, ModClaimKind.All, out _, out _), Is.False, "field-only group must not hold an active battle claim");
        }

        // ---- 8. Native wire ABI compatibility for BattlerInfo.ExtraFlags (byte 11) ----------------------------------

        [Test]
        public void BattleViewParseDecodesExtraFlagsAndOldPluginZeroPadding()
        {
            static byte[] MakeView(int recordSize, byte[] extraFlagsPerBattler)
            {
                const int header = 48;
                int n = extraFlagsPerBattler.Length;
                var buf = new byte[header + n * recordSize];
                buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'B'; buf[3] = (byte)'V';
                buf[4] = 1; buf[5] = 0; // version 1
                buf[6] = header; buf[7] = 0; // header size
                buf[12] = 1; // in_battle
                buf[30] = (byte)n; // battlers count
                buf[40] = (byte)recordSize; // battler record stride
                for (int i = 0; i < n; i++)
                {
                    int o = header + i * recordSize;
                    buf[o] = (byte)(20 + i); // monster index
                    buf[o + 1] = 1; // listed
                    buf[o + 4] = 0x82; buf[o + 5] = 0x10; // id = 0x1082
                    buf[o + 11] = extraFlagsPerBattler[i];
                }
                return buf;
            }

            // Old plug-in (byte 11 == 0) & new plug-in (bits 0, 1, 3) with full 80-byte stride
            var view = new FFXU.Runtime.UI.Battle.BattleView();
            byte[] full = MakeView(80, new byte[] { 0, 1, 2, 3 });
            Assert.That(view.Parse(full, full.Length), Is.True);
            Assert.That(view.BattlerCount, Is.EqualTo(4));
            Assert.That(view.Battlers[0].ExtraFlags, Is.EqualTo(0));
            Assert.That(view.Battlers[0].Overkill, Is.False);
            Assert.That(view.Battlers[1].OverkillFlag, Is.True);
            Assert.That(view.Battlers[1].OverkillSpent, Is.False);
            Assert.That(view.Battlers[1].Overkill, Is.True);
            Assert.That(view.Battlers[2].OverkillFlag, Is.False);
            Assert.That(view.Battlers[2].OverkillSpent, Is.True);
            Assert.That(view.Battlers[2].Overkill, Is.True);
            Assert.That(view.Battlers[3].OverkillFlag, Is.True);
            Assert.That(view.Battlers[3].OverkillSpent, Is.True);

            // Minimum older record size (12 bytes) still parses byte 11 safely without out-of-range reads
            byte[] minimal = MakeView(12, new byte[] { 2 });
            Assert.That(view.Parse(minimal, minimal.Length), Is.True);
            Assert.That(view.Battlers[0].ExtraFlags, Is.EqualTo(2));
            Assert.That(view.Battlers[0].OverkillSpent, Is.True);
        }

        // ---- 9. Overdrive live update without HP change & float anchor suffix clearance -----------------------------

        [Test]
        public void OverdriveUpdatesWithoutHpChangeAndFloatAnchorClearsSuffix()
        {
            var host = CreateHost(includeBundledBossBars: true);
            // Overdrive Sin (m140) starts with OD 20/100; HP stays fixed while OD fills to 100/100
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sin", MonsterId = 0x1000 + 140, Hp = 140000, MaxHp = 140000, Targetable = true, Limit = 20, LimitMax = 100, LimitBar = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            ModHudBar odBar = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_od") odBar = b;
            Assert.That(odBar, Is.Not.Null);
            Assert.That(odBar.Value, Is.EqualTo(0.20f).Within(1e-3f));
            Assert.That(odBar.IsFull, Is.False);

            // Only OD changes; HP is unchanged -> boss_od must still update live
            var b0 = _state.Battlers[0]; b0.Limit = 100; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(odBar.Value, Is.EqualTo(1.0f).Within(1e-3f));
            Assert.That(odBar.IsFull, Is.True);

            // Right-aligned HP text with " / 3,000" suffix shifts damage float left so it does not collide with "/ 3,000"
            var gr = new Rect(100, 100, 900, 104);
            var withSuffix = new ModHudText { Align = 2, X = -10, Suffix = " / 3,000", SuffixSize = 15f };
            var noSuffix = new ModHudText { Align = 2, X = -10, Suffix = "" };
            float axWith = HudGeom.FloatChannelAnchorX(gr, withSuffix, 1f);
            float axPlain = HudGeom.FloatChannelAnchorX(gr, noSuffix, 1f);
            Assert.That(axWith, Is.LessThan(axPlain - 30f), "damage float anchor must clear right-aligned '/ max' suffix");
        }

        // lane B429 (boss-bars-aeons): the game clears its own limit-bar flag during summons, aeon attacks and aeon
        // overdrives; a gauge the bars have shown stays up while the bars do, and keeps filling from the raw numbers.
        [Test]
        public void OverdriveGaugeStaysVisibleAndFillsWhileTheGameHidesItsLimitBarDuringSummons()
        {
            var host = CreateHost(includeBundledBossBars: true);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sandy", MonsterId = 0x1000 + 289, Hp = 8000, MaxHp = 8000, Targetable = true, Limit = 10, LimitMax = 20, LimitBar = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            ModHudBar odBar = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_od") odBar = b;
            Assert.That(odBar, Is.Not.Null);
            Assert.That(odBar.Visible, Is.True);
            Assert.That(odBar.Value, Is.EqualTo(0.5f).Within(1e-3f));

            // Summon / aeon attack: the game drops limit_bar (limit and limit_max go nil) while the aeon's hits fill it
            var b0 = _state.Battlers[0]; b0.LimitBar = false; b0.Limit = 15; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            odBar = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_od") odBar = b;
            Assert.That(odBar, Is.Not.Null, "the gauge is not removed during a summon");
            Assert.That(odBar.Visible, Is.True, "the gauge follows the bars, not the game's limit-bar flag");
            Assert.That(odBar.Value, Is.EqualTo(0.75f).Within(1e-3f), "the gauge keeps filling during the summon");

            b0.Limit = 20; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(odBar.Value, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(odBar.IsFull, Is.True);

            // Back from the summon: the flag returns and nothing jumps
            b0.LimitBar = true; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(odBar.Visible, Is.True);
            Assert.That(odBar.Value, Is.EqualTo(1f).Within(1e-3f));
        }

        // review B429: the gauge belongs to the monster, not to the slot. A wave or a replacement puts another monster in
        // the same slot; it must not inherit the last one's shown gauge, and a dead owner's gauge is not drawn.
        [Test]
        public void AnotherMonsterInASlotWaitsForItsOwnBarAndADeadOwnersGaugeIsNotDrawn()
        {
            var host = CreateHost(includeBundledBossBars: true);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sandy", MonsterId = 0x1000 + 289, Hp = 8000, MaxHp = 8000, Targetable = true, Limit = 10, LimitMax = 20, LimitBar = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            ModHudBar od = GaugeBar(host);
            Assert.That(od, Is.Not.Null);
            Assert.That(od.Visible, Is.True, "the game's bar is up, so the gauge is drawn");

            // A summon hides the game's bar: the same monster keeps its gauge (the lane's rule)
            var b0 = _state.Battlers[0]; b0.LimitBar = false; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            od = GaugeBar(host);
            Assert.That(od, Is.Not.Null);
            Assert.That(od.Visible, Is.True, "the same monster keeps its gauge through a summon");

            // Another monster takes the slot while the game's bar is still down: no gauge until the game shows its own
            b0.MonsterId = 0x1000 + 290; b0.Name = "Mindy"; b0.Limit = 5; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            od = GaugeBar(host);
            Assert.That(od == null || !od.Visible, Is.True, "a new monster in the slot does not inherit the last one's gauge");

            // The game shows the new monster's bar: its gauge opens with its own numbers
            b0.LimitBar = true; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            od = GaugeBar(host);
            Assert.That(od, Is.Not.Null);
            Assert.That(od.Visible, Is.True, "the new monster's gauge opens with the game's bar");
            Assert.That(od.Value, Is.EqualTo(0.25f).Within(1e-3f), "its own charge over its own maximum");

            // Dead: the band holds before it fades, and the dead owner's gauge is not drawn in that time
            b0.Hp = 0; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            od = GaugeBar(host);
            Assert.That(od == null || !od.Visible, Is.True, "a dead owner's gauge is not drawn");
        }

        private static ModHudBar GaugeBar(ModHost host)
        {
            foreach (var b in host.HudBars) if (b.Id == "boss_od") return b;
            return null;
        }

        // ---- 10. Per-tick Battler() field gating eliminates unchanged proxy rewrites --------------------------------

        [Test]
        public void BattlerPushGatesUnchangedFieldsOnScreenCoordJitter()
        {
            WriteMod("reader", 14, @"
last = ''
ffxu.on('update', function()
  local b = ffxu.state.battlers[1]
  if b then last = tostring(b.hp) .. '|' .. tostring(b.x) end
end)
");
            var host = CreateHost();
            Assert.That(host.Find("reader").Running, Is.True);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Geneaux", MonsterId = 0x1000 + 102, Hp = 3000, MaxHp = 3000, Revealed = true, Targetable = true, OnScreen = true, X = 0.50000f, Y = 0.40000f, Depth = 10f },
                new ModBattler { Index = 21, Enemy = true, Name = "Tentacle A", MonsterId = 0x1000 + 103, Hp = 450, MaxHp = 450, Revealed = true, Targetable = true, OnScreen = true, X = 0.30000f, Y = 0.45000f, Depth = 12f },
                new ModBattler { Index = 22, Enemy = true, Name = "Tentacle B", MonsterId = 0x1000 + 103, Hp = 450, MaxHp = 450, Revealed = true, Targetable = true, OnScreen = true, X = 0.70000f, Y = 0.45000f, Depth = 12f });
            // Warm up tables & handler
            for (int i = 0; i < 4; i++) host.Fire(ModEvent.Update);

            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            string Last() => mod.Script.Globals.Get("last").String;
            Assert.That(Last(), Is.EqualTo("3000|0.5"));

            // Sub-threshold jitter (rounds to the same 4-decimal X/Y, depth delta < 0.05) must write no field: the push
            // alone, as an update makes it, with every battler moved before each one. The event around it allocates on this
            // thread (its dispatch and the handler's strings), and a window in which this thread allocates is answered with
            // the whole process's bytes, so another thread's burst failed the old bound of 4096 B; and as the push takes
            // the moved place, only the first of the windows asked had any jitter in it.
            var push = FrameCall.Of<Action<ModHost.Mod>>(host, "PushState");
            const int Pushes = 60;
            int at = 0;
            void Push(float x, float depth)
            {
                float sign = (at++ & 1) == 0 ? 1f : -1f;
                for (int i = 0; i < _state.Battlers.Count; i++)
                {
                    var b = _state.Battlers[i];
                    b.X += sign * x; b.Y += sign * x; b.Depth += sign * depth;
                    _state.Battlers[i] = b;
                }
                push(mod);
            }
            long Window(float x, float depth) => Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int n = 0; n < Pushes; n++) Push(x, depth);
                return AllocCounter.Since(before);
            });
            if (AllocCounter.Available)
            {
                long jitter = Window(0.00001f, 0.01f), moved = Window(0.01f, 0.01f);
                TestContext.WriteLine($"{Pushes} pushes of 3 battlers: {jitter} B with jitter, {moved} B with a move each");
                Assert.That(jitter, Is.EqualTo(0), "sub-threshold battler jitter writes no field");
                Assert.That(moved, Is.GreaterThan(0), "the window sees the fields a real move writes");
            }

            // Real X/Y movement still reaches Lua, and an HP change still propagates
            var b0 = _state.Battlers[0]; b0.X = 0.625f; b0.Hp = 2500; _state.Battlers[0] = b0;
            host.Fire(ModEvent.Update);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Last(), Is.EqualTo("2500|0.625"));
        }

        // ---- 9. Herald text style table & fill-over-outline / gradient rules ----------------------------------------

        [Test]
        public void HeraldTextStyleTableAndLuaBossTextMatchSpec()
        {
            // Canonical style table matches HpHerald.Pure.cs / BarRenderer.HpBars.cs / BarRenderer.FiendBars.cs
            Assert.That(HudHeraldStyle.EpithetFont, Is.EqualTo("cinzel"));
            Assert.That(HudHeraldStyle.EpithetSize, Is.EqualTo(15.6f).Within(0.01f));
            Assert.That(HudHeraldStyle.EpithetReferenceLetterSpacing, Is.EqualTo(5.0f).Within(0.01f));
            Assert.That(HudHeraldStyle.EpithetLetterSpacing, Is.EqualTo(7.5f).Within(0.01f));
            Assert.That(HudHeraldStyle.EpithetGold, Is.EqualTo(0xD8C28Cu));
            Assert.That(HudHeraldStyle.FinalEpithet, Is.EqualTo(0xFF9C86u));

            Assert.That(HudHeraldStyle.NameFont, Is.EqualTo("cinzel"));
            Assert.That(HudHeraldStyle.NameSize, Is.EqualTo(36.0f).Within(0.01f));
            Assert.That(HudHeraldStyle.NameLetterSpacing, Is.EqualTo(3.6f).Within(0.01f));

            Assert.That(HudHeraldStyle.NumFont, Is.EqualTo("barlow"));
            Assert.That(HudHeraldStyle.NumSize, Is.EqualTo(21.0f).Within(0.01f));
            Assert.That(HudHeraldStyle.MaxFont, Is.EqualTo("barlow-semibold"));
            Assert.That(HudHeraldStyle.MaxSize, Is.EqualTo(15.0f).Within(0.01f));

            Assert.That(HudHeraldStyle.FiendNameFont, Is.EqualTo("cinzel"));
            Assert.That(HudHeraldStyle.FiendNameSize, Is.EqualTo(12.5f).Within(0.01f));
            Assert.That(HudHeraldStyle.FiendHpFont, Is.EqualTo("barlow"));
            Assert.That(HudHeraldStyle.FiendHpSize, Is.EqualTo(14.5f).Within(0.01f));

            // Fill pass must never apply inward-eating SDF outline; backing outline handles contrast behind glyphs
            Assert.That(HudHeraldStyle.FillOutlineWidth, Is.EqualTo(0f));
            Assert.That(HudHeraldStyle.BackingOutlineWidth(36f, true, false), Is.GreaterThan(1.5f));
            Assert.That(HudHeraldStyle.BackingOutlineWidth(12.5f, true, false), Is.GreaterThan(1.0f));
            Assert.That(HudHeraldStyle.BackingOutlineWidth(54f, true, true), Is.EqualTo(0f));
            Assert.That(HudHeraldStyle.BackingOutlineWidth(36f, false, false), Is.EqualTo(0f));

            // 4-stop silver-to-theme boss name gradient (Yunalesca form 1 orchid: top 0xE2B4FF, mid 0xA85CEC)
            HudHeraldStyle.NameGradient(0xE2B4FF, 0xA85CEC, out uint g0, out uint g1, out uint g2, out uint g3);
            Assert.That(g0, Is.EqualTo(0xFFFFFFu));
            Assert.That(g1, Is.EqualTo(0xE6E9F6u));
            Assert.That(g2, Is.EqualTo(HudGeom.MixRgb(0xC8CDE6, 0xE2B4FF, 0.22f)));
            Assert.That(g3, Is.EqualTo(HudGeom.MixRgb(0xAEB5D6, 0xA85CEC, 0.42f)));
            Assert.That(HudHeraldStyle.SampleFourStop(0f, g0, g1, g2, g3), Is.EqualTo(g0));
            Assert.That(HudHeraldStyle.SampleFourStop(0.55f, g0, g1, g2, g3), Is.EqualTo(g1));
            Assert.That(HudHeraldStyle.SampleFourStop(0.80f, g0, g1, g2, g3), Is.EqualTo(g2));
            Assert.That(HudHeraldStyle.SampleFourStop(1f, g0, g1, g2, g3), Is.EqualTo(g3));

            // Bundled boss-bars Lua mod emits matching Herald styles for Yunalesca form 1 and final form 3
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);

            ModHudText FindText(string id)
            {
                foreach (var t in host.HudTexts) if (t.Id == id) return t;
                return null;
            }
            ModHudBar FindBar(string id)
            {
                foreach (var b in host.HudBars) if (b.Id == id) return b;
                return null;
            }

            var name1 = FindText("boss_name");
            var epi1 = FindText("boss_epithet");
            var nums1 = FindText("boss_nums");
            var wm1 = FindText("boss_watermark");
            var blade1 = FindBar("boss_blade");
            Assert.That(name1, Is.Not.Null);
            Assert.That(name1.Font, Is.EqualTo("cinzel"));
            Assert.That(name1.Size, Is.EqualTo(36f).Within(0.01f));
            Assert.That(name1.LetterSpacing, Is.EqualTo(3.6f).Within(0.01f));
            Assert.That(name1.Color, Is.EqualTo(0xFFFFFFu));
            Assert.That(name1.ColorMid, Is.EqualTo(0xE6E9F6u));
            Assert.That(name1.ColorLow, Is.EqualTo(g2));
            Assert.That(name1.ColorBottom, Is.EqualTo(g3));
            Assert.That(name1.FlourishColor, Is.EqualTo(HudHeraldStyle.Gold));
            Assert.That(epi1.Font, Is.EqualTo("cinzel"));
            Assert.That(epi1.Size, Is.EqualTo(15.6f).Within(0.01f));
            Assert.That(epi1.LetterSpacing, Is.EqualTo(HudHeraldStyle.EpithetLetterSpacing).Within(0.01f));
            Assert.That(epi1.PlateMargin, Is.EqualTo(HudHeraldStyle.EpithetMargin).Within(0.01f));
            Assert.That(epi1.Color, Is.EqualTo(HudHeraldStyle.EpithetGold));
            Assert.That(epi1.Text, Is.EqualTo("FIRST HIGH SUMMONER"));
            Assert.That(nums1.Font, Is.EqualTo("barlow"));
            Assert.That(nums1.Size, Is.EqualTo(21f).Within(0.01f));
            Assert.That(nums1.SuffixFont, Is.EqualTo("barlow-semibold"));
            Assert.That(nums1.SuffixSize, Is.EqualTo(15f).Within(0.01f));
            Assert.That(nums1.Color, Is.EqualTo(HudHeraldStyle.Ink));
            Assert.That(nums1.SuffixColor, Is.EqualTo(HudHeraldStyle.Mute));
            Assert.That(blade1.RimColor, Is.EqualTo(HudHeraldStyle.RimSteel));
            Assert.That(wm1.Visible, Is.False);

            // Advance Yunalesca to form 2 (48,000) then final form 3 (60,000) -> crimson rules/epithet/rim/watermark
            _state.GameTime = 5.0;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 48000, MaxHp = 48000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.Update);
            _state.GameTime = 10.0;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 60000, MaxHp = 60000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.Update);

            HudHeraldStyle.NameGradient(0xFF8FA0, 0xD81E3C, out _, out _, out uint fLow, out uint fBot);
            Assert.That(epi1.Text, Is.EqualTo("MOTHER OF THE CALM"));
            Assert.That(epi1.Color, Is.EqualTo(HudHeraldStyle.FinalEpithet));
            Assert.That(name1.FlourishColor, Is.EqualTo(HudHeraldStyle.Crimson));
            Assert.That(name1.ColorLow, Is.EqualTo(fLow));
            Assert.That(name1.ColorBottom, Is.EqualTo(fBot));
            Assert.That(blade1.RimColor, Is.EqualTo(HudHeraldStyle.RimFinal));
            Assert.That(wm1.Visible, Is.True);
            Assert.That(wm1.Color, Is.EqualTo(HudHeraldStyle.Crimson));
        }

        // ---- 10. Blade clipping rule (chip, glow, fills, sparks strictly inside blade, points included) & fiend/glass

        [Test]
        public void ChipGlowFillsAndSparksStayStrictlyInsideTaperedBladeAtEveryScaleAndAspect()
        {
            var blade = new Vector2[6];
            var scratch = new Vector2[16];
            var clipped = new Vector2[16];
            var yClip = new Vector2[16];

            // Test across 720p, 1080p, 4:3 (960p), 1440p, 4K scales and narrow/wide widths
            var cases = new[]
            {
                (scale: 0.667f, width: 480f), // 720p narrow
                (scale: 0.889f, width: 720f), // 4:3 1280x960
                (scale: 1.000f, width: 980f), // 1080p full Herald
                (scale: 1.333f, width: 980f), // 1440p
                (scale: 2.000f, width: 980f), // 4K
            };
            // Include the exact Geneaux hit (2911/3000 = 0.9703 -> 1.0) inside the right tapered point,
            // plus low HP inside the left point, mid-bar hits, and full-bar drops
            var spans = new[]
            {
                (fill: 0.9703f, chip: 1.0000f),
                (fill: 0.9900f, chip: 1.0000f),
                (fill: 0.0000f, chip: 0.0250f),
                (fill: 0.4500f, chip: 0.6800f),
                (fill: 0.0000f, chip: 1.0000f),
            };

            foreach (var c in cases)
            {
                float s = c.scale;
                float x0 = 100f * s, y0 = 77f * s, w = c.width * s, h = 16f * s;
                float x1 = x0 + w, y1 = y0 + h, tip = 16f * s;
                HudGeom.Blade(blade, x0, x1, y0, y1, tip, 0f);

                foreach (var sp in spans)
                {
                    float fx = x0 + w * sp.fill;
                    float cx = x0 + w * sp.chip;

                    // 1. Clipped ember chip & its 4-stop vertical bands stay strictly inside the blade (points included)
                    int cn = HudGeom.ClipBandX(blade, 6, fx, cx, scratch, clipped);
                    Assert.That(cn, Is.GreaterThanOrEqualTo(3), $"chip [{sp.fill},{sp.chip}] at s={s} must produce polygon");
                    for (int i = 0; i < cn; i++)
                        Assert.That(HudGeom.PointInBlade(clipped[i], x0, x1, y0, y1, tip), Is.True,
                            $"chip vertex {clipped[i]} escaped blade [{x0},{x1}]x[{y0},{y1}] tip={tip}");

                    float ya = y0 + h * 0.15f, yb = y0 + h * 0.70f;
                    foreach (var band in new[] { (y0, ya), (ya, yb), (yb, y1) })
                    {
                        int yn = HudGeom.ClipBandY(clipped, cn, band.Item1, band.Item2, scratch, yClip);
                        for (int i = 0; i < yn; i++)
                            Assert.That(HudGeom.PointInBlade(yClip[i], x0, x1, y0, y1, tip), Is.True,
                                $"ember band vertex {yClip[i]} escaped blade");
                    }

                    // 2. Clipped ember glow bands stay strictly inside the blade
                    for (int k = 1; k <= 3; k++)
                    {
                        float g = 2.2f * k * s;
                        int gn = HudGeom.ClipBandX(blade, 6, Mathf.Max(x0, fx - g), Mathf.Min(x1, cx + g), scratch, clipped);
                        for (int i = 0; i < gn; i++)
                            Assert.That(HudGeom.PointInBlade(clipped[i], x0, x1, y0, y1, tip), Is.True,
                                $"chip glow vertex {clipped[i]} escaped blade");
                    }

                    // 3. Clipped main fill and lead edge stay strictly inside the blade
                    if (sp.fill > 0f)
                    {
                        int fn = HudGeom.ClipBandX(blade, 6, x0 - 1f, Mathf.Max(fx, x0 + 1f), scratch, clipped);
                        for (int i = 0; i < fn; i++)
                            Assert.That(HudGeom.PointInBlade(clipped[i], x0, x1, y0, y1, tip), Is.True,
                                $"fill vertex {clipped[i]} escaped blade");

                        int ln = HudGeom.ClipBandX(blade, 6, fx - 2.5f * s, fx + 2.5f * s, scratch, clipped);
                        for (int i = 0; i < ln; i++)
                            Assert.That(HudGeom.PointInBlade(clipped[i], x0, x1, y0, y1, tip), Is.True,
                                $"lead edge vertex {clipped[i]} escaped blade");
                    }

                    // 4. Every clipped chip spark (center + entire halo disc) stays strictly inside the blade across time
                    for (int tStep = 0; tStep < 6; tStep++)
                    {
                        double now = tStep * 0.17;
                        for (int k = 0; k < HudSparks.ChipSparkCount; k++)
                        {
                            if (!HudGeom.TryClipChipSparkToBlade(k, now, fx, cx, x0, x1, y0, y1, tip, s,
                                out float sx, out float sy, out float sr, out float haloR, out float sa, out _))
                                continue;
                            Assert.That(sa, Is.GreaterThan(0f));
                            Assert.That(sr, Is.LessThanOrEqualTo(haloR + 0.001f));
                            Assert.That(HudGeom.PointInBlade(new Vector2(sx, sy), x0, x1, y0, y1, tip), Is.True);
                            Assert.That(HudGeom.PointInBlade(new Vector2(sx, sy - haloR), x0, x1, y0, y1, tip), Is.True,
                                $"spark top ({sx},{sy - haloR}) escaped blade");
                            Assert.That(HudGeom.PointInBlade(new Vector2(sx, sy + haloR), x0, x1, y0, y1, tip), Is.True,
                                $"spark bottom ({sx},{sy + haloR}) escaped blade");
                            Assert.That(HudGeom.PointInBlade(new Vector2(sx - haloR, sy), x0, x1, y0, y1, tip), Is.True,
                                $"spark left ({sx - haloR},{sy}) escaped blade");
                            Assert.That(HudGeom.PointInBlade(new Vector2(sx + haloR, sy), x0, x1, y0, y1, tip), Is.True,
                                $"spark right ({sx + haloR},{sy}) escaped blade");
                        }
                    }
                }
            }
        }

        [Test]
        public void BundledBossBarsUsesCinzelFiendPlatesAndFrostedGlassInBothLooks()
        {
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);

            // Classic look must keep frosted glass track on the boss bar when track_glass is enabled
            _state.Classic = true;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sinspawn Geneaux", MonsterId = 0x1000 + 102, Hp = 3000, MaxHp = 3000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            ModHudBar blade = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_blade") { blade = b; break; }
            Assert.That(blade, Is.Not.Null);
            // track_tint is on by default (B346), so the frosted track is the tinted one
            Assert.That(blade.Track, Is.EqualTo(ModHudTrackStyle.TintedGlass), "Classic look must preserve frosted glass track when track_glass=true");
            Assert.That(blade.RimColor, Is.EqualTo(HudHeraldStyle.RimSteel));

            // turning the row off gives the plain frosted glass again
            Assert.That(host.SetModSettingValue("boss-bars", "track_tint", false), Is.True);
            host.Fire(ModEvent.BattleStart);
            blade = null;
            foreach (var b in host.HudBars) if (b.Id == "boss_blade") { blade = b; break; }
            Assert.That(blade, Is.Not.Null);
            Assert.That(blade.Track, Is.EqualTo(ModHudTrackStyle.Glass), "track_tint=false gives plain glass");

            // Ordinary fiends use Cinzel Bold 12.5 px names, Barlow Bold 14.5 px HP, Ink theme, steel rim
            _state.Classic = false;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Floating Eye", MonsterId = 0x1000 + 10, Hp = 140, MaxHp = 140, Revealed = true, Targetable = true, OnScreen = true, X = 0.4f, Y = 0.5f, Depth = 10f },
                new ModBattler { Index = 21, Enemy = true, Name = "White Element", MonsterId = 0x1000 + 11, Hp = 390, MaxHp = 390, Revealed = true, Targetable = true, OnScreen = true, X = 0.6f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            Assert.That(host.HudPlates.Count, Is.EqualTo(2));
            foreach (var p in host.HudPlates)
            {
                Assert.That(p.Style, Is.EqualTo(ModHudPlateStyle.Ink));
                Assert.That(p.FontName, Is.EqualTo(HudHeraldStyle.FiendNameFont));
                Assert.That(p.NameSize, Is.EqualTo(HudHeraldStyle.FiendNameSize).Within(0.01f));
                Assert.That(p.FontNum, Is.EqualTo(HudHeraldStyle.FiendHpFont));
                Assert.That(p.HpSize, Is.EqualTo(HudHeraldStyle.FiendHpSize).Within(0.01f));
                Assert.That(p.RimColor, Is.EqualTo(HudHeraldStyle.RimSteel));
            }
        }

        // ---- 11. Lane B338: Kill float survival, every role's kill/overkill, and reference overkill parity ----------

        [Test]
        public void KillFloatSurvivesBarAndGroupRemovalAndBattleEnd()
        {
            WriteMod("killkeep", 14, @"
ffxu.draw.group('boss', { anchor = 'top', show = 'battle', y = 116, width = 800, height = 104, visible = true, keep_for_floats = true })
ffxu.draw.bar('boss_blade', { group = 'boss', shape = 'tapered', y = 77, height = 16, hp = 300, max_hp = 3000, value = 0.1 })
ffxu.draw.text('boss_nums', { group = 'boss', use_count = true, count = 300, align = 'right', x = -10, y = 70, float_channel = 'boss' })
ffxu.on('update', function()
  if ffxu.state.game_time == 20 then
    ffxu.draw.float('boss', { channel = 'boss', value = 9999, kind = 'overkill', overkill_style = 0, scale = 1.0 })
    ffxu.draw.remove('boss_blade')
    ffxu.draw.remove('boss_nums')
    ffxu.draw.remove('boss')
  elseif ffxu.state.game_time == 30 then
    ffxu.draw.group('fiend', { anchor = 'top', show = 'battle', y = 200, width = 200, height = 26, visible = true, keep_for_floats = true })
    ffxu.draw.float('fiend', { channel = 'fiend', value = 450, kind = 'kill', scale = 0.69 })
    ffxu.draw.remove('fiend')
  end
end)
");
            var host = CreateHost();
            var m = host.Find("killkeep");
            Assert.That(m.Running, Is.True, m.Error);

            var view = new ModHudView(host);
            view.SyncAndConsumeForTest(1.0);
            Assert.That(host.HudGroups.Count, Is.EqualTo(1));

            // Same-tick overkill float + removal of bar, text, and owning group: float must detach and play out in full (3.42 s)
            _state.GameTime = 20.0;
            host.Fire(ModEvent.Update);
            Assert.That(host.HudGroups.Count, Is.EqualTo(0), "boss group was removed");
            view.SyncAndConsumeForTest(2.0);
            Assert.That(view.DetachedFloatCount(2.0), Is.EqualTo(1), "overkill float must survive its group being removed");
            Assert.That(view.TryFindLiveFloat("killkeep", 2.5, out var ovMid, ModHudFloatKind.Overkill), Is.True);
            Assert.That(ovMid.Value, Is.EqualTo(9999));
            Assert.That(ovMid.Alpha, Is.GreaterThan(0.5f));
            // Past number life (2.10 s), Look D word still lives until 3.42 s
            Assert.That(view.TryFindLiveFloat("killkeep", 2.0 + 2.8, out var ovWord, ModHudFloatKind.Overkill), Is.True);
            Assert.That(ovWord.Alpha, Is.EqualTo(0f));
            Assert.That(view.DetachedFloatCount(2.0 + 3.6), Is.EqualTo(0), "detached overkill float cleans up once finished");

            // Plain kill float survives same-tick group removal for full 1.05 s duration
            _state.GameTime = 30.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.0);
            Assert.That(view.DetachedFloatCount(10.0), Is.EqualTo(1), "plain kill float must survive its bar/group being removed");
            Assert.That(view.TryFindLiveFloat("killkeep", 10.4, out var killMid, ModHudFloatKind.Kill), Is.True);
            Assert.That(killMid.Value, Is.EqualTo(450));
            Assert.That(view.DetachedFloatCount(11.2), Is.EqualTo(0));

            // Disabling mod immediately clears any detached floats owned by it
            _state.GameTime = 30.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(12.0);
            Assert.That(view.DetachedFloatCount(12.0), Is.EqualTo(1));
            host.SetEnabled("killkeep", false);
            view.SyncAndConsumeForTest(12.1);
            Assert.That(view.DetachedFloatCount(12.1), Is.EqualTo(0), "disabling mod must clear detached floats");

            // Fade hold keeps an in-battle group visible while kill/overkill floats still play, then drops immediately once battle ends
            var fade = new HudFadeAnim();
            Assert.That(fade.Update(true, false, 0.0, 0.3, 1.5, 0.0), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(fade.Update(true, false, 0.4, 0.3, 1.5, 0.0), Is.EqualTo(1f).Within(1e-4f));
            bool holdInBattle = HudFadeAnim.ShouldHold(showPlace: true, visible: false, hidden: false, keepForFloats: true, keepSec: 3.42, everShown: true);
            Assert.That(holdInBattle, Is.True, "in-battle hidden KeepForFloats group must hold while floats remain");
            Assert.That(fade.Update(holdInBattle, true, 1.0, 0.3, 1.5, 3.42), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(fade.Update(holdInBattle, true, 4.0, 0.3, 1.5, 0.42), Is.EqualTo(1f).Within(1e-4f));
            bool afterBattle = HudFadeAnim.ShouldHold(showPlace: false, visible: true, hidden: false, keepForFloats: true, keepSec: 3.42, everShown: true);
            Assert.That(afterBattle, Is.False, "nothing may be held once showPlace is false (battle ended)");
            bool done = HudFadeAnim.ShouldHold(showPlace: true, visible: false, hidden: false, keepForFloats: true, keepSec: 0.0, everShown: true);
            Assert.That(done, Is.False);
            Assert.That(fade.Update(done, true, 5.0, 0.3, 1.5, 0.0), Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void BundledBossBarsFloatsKillAndOverkillForEveryRoleAndVanishedFoes()
        {
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);

            // 1. Single boss vanishing on the kill tick (+0xdc8 cleared to 0) with damage + overkill popup (amount=0, kind="overkill")
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sinspawn Geneaux", MonsterId = 0x1000 + 102, Hp = 300, MaxHp = 3000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.0);

            // Boss vanishes from battlers in the same tick MsSubHP + MsDamageCheckDeath fire
            _state.Battlers.Clear();
            host.Fire(ModEvent.Damage, 20, 9999, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 1.2, out var f1, ModHudFloatKind.Overkill), Is.True,
                "vanished boss must still emit overkill float with the killing blow's damage");
            Assert.That(f1.Value, Is.EqualTo(9999));

            // 2. Late overkill promotion: plain kill on tick T, overkill word popup on tick T+1 -> upgrades without duplicating
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Klikk", MonsterId = 0x1000 + 158, Hp = 200, MaxHp = 1500, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.0);

            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Klikk", MonsterId = 0x1000 + 158, Hp = 0, MaxHp = 1500, Dead = true, Revealed = true };
            host.Fire(ModEvent.Damage, 20, 1200, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 5.15, out var fKill, ModHudFloatKind.Kill), Is.True);
            Assert.That(fKill.Value, Is.EqualTo(1200));

            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.2);
            Assert.That(view.TryFindLiveFloat("boss-bars", 5.25, out var fPromoted, ModHudFloatKind.Overkill), Is.True,
                "late overkill event must promote the live kill float to overkill");
            Assert.That(fPromoted.Value, Is.EqualTo(1200), "promotion must not double the damage value");

            // 3. Multi-boss Lead + Row: killing the lead triggers step_primary swap, yet outgoing lead STILL floats on 'boss';
            //    and killing the co-boss floats on 'boss_co_row'
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 400, MaxHp = 5000, Revealed = true, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yenke Ronso", MonsterId = 0x1000 + 135, Hp = 500, MaxHp = 5000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.0);

            // Kill co-boss Yenke first -> floats on boss_co_row
            _state.Battlers[1] = new ModBattler { Index = 21, Enemy = true, Name = "Yenke Ronso", MonsterId = 0x1000 + 135, Hp = 0, MaxHp = 5000, Dead = true, Revealed = true };
            host.Fire(ModEvent.Damage, 21, 777, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 10.15, out var fCo, ModHudFloatKind.Kill), Is.True,
                "co-boss kill in lead_row layout must float its damage");
            Assert.That(fCo.Value, Is.EqualTo(777));

            // Now fresh Biran & Yenke fight: kill the LEAD boss (Biran) while Yenke is alive -> step_primary swaps lead to Yenke,
            // yet Biran's killing blow must still float on 'boss'!
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 400, MaxHp = 5000, Revealed = true, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yenke Ronso", MonsterId = 0x1000 + 135, Hp = 5000, MaxHp = 5000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(15.0);

            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 0, MaxHp = 5000, Dead = true, Revealed = true, Overkill = true };
            host.Fire(ModEvent.Damage, 20, 4444, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(15.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 15.15, out var fLeadSwap, ModHudFloatKind.Overkill), Is.True,
                "killed lead boss must still float even when step_primary immediately promotes the co-boss");
            Assert.That(fLeadSwap.Value, Is.EqualTo(4444));

            // 4. Multi-part boss + helper (BFA + Yu Pagoda): helper kill floats on 'boss_helpers'
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 60000, MaxHp = 60000, Revealed = true, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 50, MaxHp = 5000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(20.0);

            // Pagoda killed with script writing a new max_hp (9999) in the same read. B580: a part chip's number is the HP the
            // part had (50), never the size of the blow (an all-enemies blow can carry the boss's number, owner report 1650)
            _state.Battlers[1] = new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 9999, MaxHp = 9999, Revealed = true, Targetable = true };
            host.Fire(ModEvent.Damage, 21, 9999, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(20.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 20.15, out var fHelper, ModHudFloatKind.Kill), Is.True,
                "helper / multi-part boss kill must float on its chip");
            Assert.That(fHelper.Value, Is.EqualTo(50), "B580: a part chip shows the HP the part had, not the blow");

            // 5. Fiend vanishing on overkill tick (+0xdc8 == 0): emits Overkill at smaller fiend scale (~0.69)
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Dingo", MonsterId = 0x1000 + 1, Hp = 125, MaxHp = 125, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.5f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(25.0);

            _state.Battlers.Clear();
            host.Fire(ModEvent.Damage, 20, 9999, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(25.1);
            Assert.That(view.TryFindLiveFloat("boss-bars", 25.15, out var fFiend, ModHudFloatKind.Overkill), Is.True,
                "vanished overkilled fiend must emit overkill float");
            Assert.That(fFiend.Value, Is.EqualTo(9999));
            Assert.That(fFiend.BaseScale, Is.EqualTo(14.5f / 21f).Within(0.01f));

            // 6. Delayed g_BtlNumbers damage arriving after HP hits 0 with overkill=true refines the float from remaining HP (125) to true dealt (268) without duplicating
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Dingo", MonsterId = 0x1000 + 1, Hp = 125, MaxHp = 125, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.5f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(30.0);

            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Dingo", MonsterId = 0x1000 + 1, Hp = 0, MaxHp = 125, Dead = true, Overkill = true, Revealed = true, OnScreen = true, X = 0.5f, Y = 0.5f, Depth = 10f };
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(30.05);
            Assert.That(view.TryFindLiveFloat("boss-bars", 30.06, out var fInit, ModHudFloatKind.Overkill), Is.True);
            Assert.That(fInit.Value, Is.EqualTo(125));

            host.Fire(ModEvent.Damage, 20, 268, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(30.12);
            Assert.That(view.LiveFloatCount(30.15), Is.EqualTo(1), "late damage refinement must update in-place without spawning a duplicate float");
            Assert.That(view.TryFindLiveFloat("boss-bars", 30.15, out var fRefined, ModHudFloatKind.Overkill), Is.True);
            Assert.That(fRefined.Value, Is.EqualTo(268), "late damage popup must refine killing blow from remaining HP to dealt damage");
        }

        [Test]
        public void OverkillStylesAndWordActorMatchReferenceAtFixedTimes()
        {
            // Reference constants from <projects>/fflocal-boxbars Shared/HpOverkill.Pure.cs (fix3)
            var d = HudOverkillStyle.CrimsonRadiance;
            Assert.That(HudOverkillStyle.Of(0), Is.SameAs(d));
            Assert.That(HudOverkillStyle.Of(1), Is.SameAs(HudOverkillStyle.GildedBreak));
            Assert.That(HudOverkillStyle.Of(2), Is.SameAs(HudOverkillStyle.CrimsonShatter));
            Assert.That(HudOverkillStyle.Of(3), Is.SameAs(HudOverkillStyle.Radiant));
            Assert.That(d.DurSec, Is.EqualTo(2.10).Within(1e-6));
            Assert.That(d.WordDurSec, Is.EqualTo(3.42).Within(1e-6));
            Assert.That(d.WordFadeFrom, Is.EqualTo(2.58).Within(1e-6));
            Assert.That(d.WordHaloMax, Is.EqualTo(4.4f).Within(1e-4f));
            Assert.That(d.WordBurnDim, Is.EqualTo(0.35f).Within(1e-4f));

            // 1. Fixed-time sample checks for Look D word: position, scale, spacing, halo, burn alpha
            const float restBaseY = 221.37f, nsz = 25.2f;
            d.WordAt(0.0, out float a0, out float tr0, out float px0, out float ls0, out float h0, out uint rgb0);
            Assert.That(tr0, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(px0, Is.EqualTo(15f).Within(1e-3f));
            Assert.That(ls0, Is.EqualTo(0.213f).Within(1e-4f));
            Assert.That(h0, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(rgb0, Is.EqualTo(0xFFD98Au));
            float expectedSpawnY = restBaseY - nsz * 0.85f - 3f - 15f * 0.70f * 0.5f;
            Assert.That(d.WordCentreY(tr0, restBaseY, nsz, 1f), Is.EqualTo(expectedSpawnY).Within(0.02f));

            // At 1.0 s: word has glided ~90.75%, grown to ~28.13 px, halo ~3.62, spacing widening at 5% background rate
            d.WordAt(1.0, out float a1, out float tr1, out float px1, out float ls1, out float h1, out _);
            float refTr1 = (float)(1.0 - Math.Exp(-1.0 / 0.42));
            float refPx1 = 15f + 15f * (float)(1.0 - Math.Exp(-1.0 / 0.48));
            Assert.That(tr1, Is.EqualTo(refTr1).Within(1e-4f));
            Assert.That(px1, Is.EqualTo(refPx1).Within(1e-3f));
            Assert.That(ls1, Is.EqualTo(0.213f + 0.0333f).Within(1e-4f));
            Assert.That(h1, Is.EqualTo(4.4f * refTr1 * refTr1).Within(1e-3f));
            Assert.That(a1, Is.EqualTo(1f + (0.78f - 1f) * refTr1).Within(1e-3f));

            // At 2.58 s (burn start): word sits at number's final centre, full widening speed reached (0.667 em/s)
            d.WordAt(2.58, out float aBurn0, out float trBurn0, out _, out float lsBurn0, out _, out uint rgbBurn0);
            float expectedEndY = restBaseY - 36f - nsz * 1.52f * 0.42f;
            Assert.That(d.WordCentreY(trBurn0, restBaseY, nsz, 1f), Is.EqualTo(expectedEndY).Within(0.6f));
            Assert.That(d.WidenSpeed(0.0) / d.WidenSpeed(2.58), Is.InRange(0.04f, 0.06f));
            Assert.That(d.WidenSpeed(2.58), Is.EqualTo(0.667f).Within(1e-4f));
            Assert.That(lsBurn0, Is.GreaterThan(0.55f));
            d.WordAt(d.WordDurSec * 0.85, out _, out _, out _, out _, out _, out uint rgbLate);
            Assert.That(rgbLate, Is.EqualTo(0xFF9A2Au));

            // Mid-burn (2.58 + 0.336 = 2.916 s): whole word dims by burn_dim (0.35), letters burn left-to-right, embers spawn
            double midBurn = 2.58 + 0.84 * 0.4;
            d.WordAt(midBurn, out float aMid, out _, out _, out float lsMid, out _, out _);
            Assert.That(aMid, Is.LessThan(aBurn0));
            Assert.That(aMid, Is.GreaterThan(0.5f * aBurn0), "word dims by burn_dim=0.35 rather than fading uniformly to 0");
            Assert.That(lsMid, Is.GreaterThan(lsBurn0), "letter spacing keeps widening through the burn");
            d.WordGlyph(0, 8, midBurn, out float ga0, out float gdy0, out float gheat0);
            d.WordGlyph(7, 8, midBurn, out float ga7, out _, out float gheat7);
            Assert.That(ga0, Is.LessThan(ga7), "letters burn away left to right");
            Assert.That(gdy0, Is.LessThan(0f), "burning letters rise");
            Assert.That(gheat0, Is.GreaterThan(gheat7));
            Assert.That(HudPhaseAnim.BurnRgb(0xFF9A2A, 0f), Is.EqualTo(0xFF9A2Au));
            Assert.That(HudPhaseAnim.BurnRgb(0xFF9A2A, HudPhaseAnim.BurnHotAt), Is.EqualTo(HudPhaseAnim.BurnHot));
            Assert.That(HudPhaseAnim.BurnRgb(0xFF9A2A, 1f), Is.EqualTo(HudPhaseAnim.BurnAsh));

            // Burn embers active during burn window
            int liveEmbers = 0;
            for (int i = 0; i < HudSparks.BurnEmberCount; i++)
                if (HudSparks.BurnEmber(i, 0.4, 100f, 300f, 200f, 1f).A > 0.01f) liveEmbers++;
            Assert.That(liveEmbers, Is.GreaterThan(10));

            // Word position is strictly monotonic upward (screen Y decreases) with zero backward move or overshoot
            float prevY = d.WordCentreY(0f, restBaseY, nsz, 1f);
            for (double t = 0.016; t < d.WordDurSec; t += 0.016)
            {
                d.WordAt(t, out _, out float tr, out _, out _, out _, out _);
                float y = d.WordCentreY(tr, restBaseY, nsz, 1f);
                Assert.That(y, Is.LessThanOrEqualTo(prevY + 1e-4f), $"word moved back down at t={t:F3}s");
                prevY = y;
            }

            // 2. Number stamps in place during 0..StampSec, holds 2x normal (2.10s), then leaves word alive until 3.42s
            var ch = new HudFloatChannel();
            ch.Spawn(9999, ModHudFloatKind.Overkill, 0, 1f, 0f, 0f, 1.0);
            Assert.That(ch.Sample(0, 1.0 + 0.12, out var stampSample), Is.True);
            Assert.That(stampSample.Dy, Is.EqualTo(0f).Within(1e-4f), "overkill number must stamp in place during 0..StampSec");
            Assert.That(ch.Sample(0, 1.0 + 1.40, out var holdSample), Is.True);
            Assert.That(holdSample.Alpha, Is.GreaterThan(0.5f), "Look D number must hold past normal float duration (1.05s)");
            Assert.That(holdSample.Dy, Is.LessThan(-10f), "overkill number rises smoothly after stamp");
            Assert.That(ch.Sample(0, 1.0 + 2.20, out var wordOnlySample), Is.True);
            Assert.That(wordOnlySample.Alpha, Is.EqualTo(0f), "number gone at 2.20s while Look D word still plays");
            Assert.That(ch.Sample(0, 1.0 + 3.45, out _), Is.False, "Look D ends at 3.42s");

            // 3. All 4 styles: A/B/C tag strike-in, burst dist, ring & rays flags, frame-rate invariance (30/60/120 fps)
            for (int style = 0; style < 4; style++)
            {
                var ov = HudOverkillStyle.Of(style);
                ov.TagAt(0.04, out float ta0, out float sp0);
                ov.TagAt(0.30, out float ta1, out float sp1);
                Assert.That(ta0, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(sp0, Is.EqualTo(1.6f).Within(1e-3f));
                Assert.That(ta1, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(sp1, Is.EqualTo(1f).Within(1e-3f));
                ov.BurstParticle(0, ov.BurstSec * 0.3, out _, out _, out _, out float pa, out _, out float dist);
                Assert.That(pa, Is.GreaterThan(0f));
                Assert.That(dist, Is.GreaterThan(0f));
            }

            // 4. Zero per-frame heap allocations across 120 frames of active Look D overkill sampling
            var detached = new HudDetachedFloatPool();
            var allocCh = new HudFloatChannel();
            allocCh.Spawn(9999, ModHudFloatKind.Overkill, 0, 1f, 0f, 0f, 1.0);
            detached.Detach("boss-bars", allocCh, new Rect(100, 100, 800, 104), 1f, 800f, 170f, 1.0);
            for (int w = 0; w < 4; w++)
            {
                allocCh.Sample(0, 1.1 + w * 0.016, out _);
                d.WordAt(0.5, out _, out _, out _, out _, out _, out _);
                d.WordGlyph(0, 8, 2.8, out _, out _, out _);
                HudSparks.BurnEmber(0, 0.2, 100f, 300f, 200f, 1f);
            }
            if (AllocCounter.Available)
            {
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int frame = 0; frame < 120; frame++)
                    {
                        double now = 1.0 + frame * (1.0 / 60.0);
                        double kt = frame * (1.0 / 60.0) + 2.0; // spans number fade + full burn window
                        for (int s = 0; s < HudFloatChannel.Slots; s++) allocCh.Sample(s, now, out _);
                        d.WordAt(kt, out _, out _, out _, out _, out _, out _);
                        for (int g = 0; g < 8; g++) d.WordGlyph(g, 8, kt, out _, out _, out _);
                        for (int b = 0; b < d.BurstCount; b++)
                            d.BurstParticle(b, kt * 0.2, out _, out _, out _, out _, out _, out _);
                        for (int e = 0; e < HudSparks.BurnEmberCount; e++)
                            HudSparks.BurnEmber(e, kt - d.WordFadeFrom, 100f, 300f, 200f, 1f);
                        detached.Prune(now);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0), $"active overkill animation sampling must allocate 0 bytes (allocated {alloc} B)");
            }
        }

        [Test]
        public void BundledBossBarsKillEdgeCasesNoPhantomStaleOrDuplicateFloats()
        {
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);

            // 1. Vanished fiend without damage (escape, Bribe, Ejection, Petrify-shatter, or Sinscale despawn when boss dies):
            //    must NOT emit a phantom kill float, while a vanished fiend whose g_BtlNumbers arrives 1-2 ticks later DOES float once.
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Cactuar", MonsterId = 0x1000 + 50, Hp = 800, MaxHp = 800, Revealed = true, Targetable = true, OnScreen = true, X = 0.3f, Y = 0.5f, Depth = 10f },
                new ModBattler { Index = 21, Enemy = true, Name = "Dingo", MonsterId = 0x1000 + 1, Hp = 125, MaxHp = 125, Revealed = true, Targetable = true, OnScreen = true, X = 0.6f, Y = 0.5f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.0);

            // Cactuar escapes (vanishes with no damage) and Dingo dies on vanish tick with delayed damage arriving next tick
            _state.Battlers.Clear();
            _state.GameTime = 10.1;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.1);
            Assert.That(view.LiveFloatCount(1.12), Is.EqualTo(0), "escaped/despawned fiends with no damage must not emit phantom kill floats");

            // Next tick: delayed g_BtlNumbers arrives ONLY for Dingo (slot 21) -> emits Dingo's overkill once; Cactuar stays silent
            _state.GameTime = 10.15;
            host.Fire(ModEvent.Damage, 21, 310, "hp");
            host.Fire(ModEvent.Damage, 21, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.15);
            Assert.That(view.LiveFloatCount(1.18), Is.EqualTo(1), "only the damaged vanished fiend emits a float");
            Assert.That(view.TryFindLiveFloat("boss-bars", 1.18, out var dingoOk, ModHudFloatKind.Overkill), Is.True);
            Assert.That(dingoOk.Value, Is.EqualTo(310));

            // 2. Opening a party-only target menu (Cure/Potion) sets targetable=false on living enemies:
            //    living fiends must NOT drop to 0 HP or die while the player targets the party.
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Condor", MonsterId = 0x1000 + 2, Hp = 95, MaxHp = 95, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.4f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.0);

            var condor = _state.Battlers[0];
            condor.Targetable = false; // party-only target menu open
            _state.Battlers[0] = condor;
            _state.GameTime = 10.2;
            host.Fire(ModEvent.Update);
            ModHudPlate condorPlate = null;
            foreach (var p in host.HudPlates) if (p.Id == "fiend_p_20") condorPlate = p;
            Assert.That(condorPlate, Is.Not.Null);
            Assert.That(condorPlate.Dead, Is.False, "living fiend must not turn dead when party target menu clears targetable");
            Assert.That(condorPlate.Hp, Is.EqualTo(95), "living fiend HP must stay intact when targetable flips false");

            // 3. Stale dmg_accum from a late non-killing g_BtlNumbers popup must NOT inflate the next hit or killing blow.
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sinspawn Geneaux", MonsterId = 0x1000 + 102, Hp = 3000, MaxHp = 3000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.0);

            // Hit 1: HP drops 3000 -> 2000 on tick T; g_BtlNumbers (1000) arrives 1 tick later on T+1
            var boss = _state.Battlers[0]; boss.Hp = 2000; _state.Battlers[0] = boss;
            _state.GameTime = 11.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.1);

            _state.GameTime = 11.05;
            host.Fire(ModEvent.Damage, 20, 1000, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(10.15);

            // Wait until first float expires, then Hit 2 deals 150 damage (2000 -> 1850) -> must float 150, NOT stale 1000!
            boss.Hp = 1850; _state.Battlers[0] = boss;
            _state.GameTime = 15.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(14.0);
            Assert.That(view.TryFindLiveFloat("boss-bars", 14.05, out var hit2, ModHudFloatKind.Hit), Is.True);
            Assert.That(hit2.Value, Is.EqualTo(150), "late g_BtlNumbers from an earlier hit must never inflate a subsequent hit");

            // Miss event produces no float
            _state.GameTime = 17.0;
            host.Fire(ModEvent.Damage, 20, 0, "miss");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(16.0);
            Assert.That(view.LiveFloatCount(16.05), Is.EqualTo(0), "a miss must never spawn a float");

            // 4. Killed lead boss in Lead + Row (step_primary swaps lead immediately) + late overkill refinement:
            //    must refine the original float on 'boss' in-place, NEVER spawn a duplicate float on 'boss_co_row'.
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 400, MaxHp = 5000, Revealed = true, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yenke Ronso", MonsterId = 0x1000 + 135, Hp = 5000, MaxHp = 5000, Revealed = true, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(20.0);

            // Tick T: Biran dies (HP -> 0, no g_BtlNumbers yet) -> step_primary swaps lead to Yenke; Biran floats -400 on 'boss'
            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Biran Ronso", MonsterId = 0x1000 + 134, Hp = 0, MaxHp = 5000, Dead = true, Revealed = true };
            _state.GameTime = 20.1;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(20.1);
            Assert.That(view.LiveFloatCount(20.12), Is.EqualTo(1));

            // Tick T+1: late g_BtlNumbers (3500 + overkill) arrives for Biran -> must upgrade in place (still 1 float, NOT 2!)
            _state.GameTime = 20.15;
            host.Fire(ModEvent.Damage, 20, 3500, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(20.15);
            Assert.That(view.LiveFloatCount(20.18), Is.EqualTo(1), "late overkill refinement after lead swap must not duplicate float onto co-boss row");
            Assert.That(view.TryFindLiveFloat("boss-bars", 20.18, out var swappedOk, ModHudFloatKind.Overkill), Is.True);
            Assert.That(swappedOk.Value, Is.EqualTo(3500));

            // 5. Wave reinforcement reusing the exact same fiend slot (same monster_id): must snap HP cleanly and reset kill state
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Sinscale", MonsterId = 0x1000 + 115, Hp = 100, MaxHp = 100, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.5f, Depth = 10f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(30.0);

            // Kill wave 1 Sinscale
            _state.Battlers.Clear();
            _state.GameTime = 30.1;
            host.Fire(ModEvent.Damage, 20, 220, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(30.1);
            ModHudPlate sinscalePlate = null;
            foreach (var p in host.HudPlates) if (p.Id == "fiend_p_20") sinscalePlate = p;
            Assert.That(sinscalePlate, Is.Not.Null);
            int snapBefore = sinscalePlate.SnapSeq;

            // Wave 2 spawns fresh Sinscale in slot 20 -> must snap bar to full and be able to kill cleanly without carrying wave 1's overkill flag
            _state.Battlers.Add(new ModBattler { Index = 20, Enemy = true, Name = "Sinscale", MonsterId = 0x1000 + 115, Hp = 100, MaxHp = 100, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.5f, Depth = 10f });
            _state.GameTime = 35.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(35.0);
            Assert.That(sinscalePlate.SnapSeq, Is.GreaterThan(snapBefore), "wave reinforcement reusing a fiend slot must snap HP bar to full");

            // Kill wave 2 Sinscale with plain kill (100 dmg, no overkill) -> must emit Kill, not Overkill carried from wave 1
            _state.Battlers.Clear();
            _state.GameTime = 35.5;
            host.Fire(ModEvent.Damage, 20, 100, "hp");
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(35.5);
            Assert.That(view.TryFindLiveFloat("boss-bars", 35.55, out var wave2Kill, ModHudFloatKind.Kill), Is.True,
                "wave 2 plain kill must emit Kill, not stale Overkill from wave 1");
            Assert.That(wave2Kill.Value, Is.EqualTo(100));
        }

        [Test]
        public void AFloatOfOneBattleNeverShowsInTheNextThoughNoFrameRanBetween()
        {
            // Lane B472: the view is told a battle began while it still believes it is in one (no frame out of
            // battle reached it). What was pooled for the last battle must be gone by then.
            WriteMod("ghostcheck", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', width = 400, height = 80, visible = true, keep_for_floats = true })
ffxu.on('update', function()
  if ffxu.state.game_time == 50 then
    ffxu.draw.float('g', { channel = 'c', value = 9999, kind = 'hit' })
  end
end)
");
            var host = CreateHost();
            var view = new ModHudView(host);
            view.SyncAndConsumeForTest(1.0, battle: true, map: 205);
            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(2.0, battle: true, map: 205);
            Assert.That(view.LiveFloatCount(2.1), Is.EqualTo(1), "the first battle's hit is on screen");

            view.SyncAndConsumeForTest(2.2, battle: true, map: 205, battleStarted: true);
            Assert.That(view.LiveFloatCount(2.2), Is.EqualTo(0), "a pooled float of the last battle must not show in the next");
            Assert.That(view.DetachedFloatCount(2.2), Is.EqualTo(0));
        }

        [Test]
        public void AnotherMonsterInASlotClearsOnlyThatSlotsFloats()
        {
            WriteMod("slotcheck", 14, @"
ffxu.draw.group('g21', { follow = 21, show = 'battle', width = 200, height = 26, visible = true, keep_for_floats = true })
ffxu.draw.group('g22', { follow = 22, show = 'battle', width = 200, height = 26, visible = true, keep_for_floats = true })
ffxu.on('update', function()
  if ffxu.state.game_time == 50 then
    ffxu.draw.float('g21', { channel = 'c', value = 9999, kind = 'hit' })
    ffxu.draw.float('g22', { channel = 'c', value = 9999, kind = 'hit' })
  elseif ffxu.state.game_time == 51 then
    ffxu.draw.remove('g22')
  end
end)
");
            var host = CreateHost();
            var view = new ModHudView(host);
            view.SyncAndConsumeForTest(1.0, battle: true, map: 205);
            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(2.0, battle: true, map: 205);
            Assert.That(view.LiveFloatCount(2.1), Is.EqualTo(2), "both hits are on screen");

            // Another monster takes slot 21: its float goes, slot 22's stays
            view.BattlerReplaced(21);
            Assert.That(view.LiveFloatCount(2.1), Is.EqualTo(1), "the replaced slot's float is cleared");

            // Slot 22's plate goes while its float is in flight: the float outlives the plate, not its battler
            _state.GameTime = 51.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(2.5, battle: true, map: 205);
            Assert.That(view.DetachedFloatCount(2.5), Is.EqualTo(1), "the float outlives its plate");
            view.BattlerReplaced(22);
            Assert.That(view.DetachedFloatCount(2.5), Is.EqualTo(0), "but not its battler");
        }

        [Test]
        public void HoldsAndPoolsDoNotLeakAcrossBattleEndReloadClearOrMissedPromote()
        {
            // 1. Battle-only group must NOT hold once showPlace is false (battle ended -> field/menu)
            Assert.That(
                HudFadeAnim.ShouldHold(showPlace: false, visible: true, hidden: false, keepForFloats: true, keepSec: 3.42, everShown: true),
                Is.False, "nothing may be drawn after the battle ends (showPlace == false)");
            Assert.That(
                HudFadeAnim.ShouldHold(showPlace: true, visible: false, hidden: false, keepForFloats: true, keepSec: 3.42, everShown: true),
                Is.True, "in-battle hidden group still holds while kill/overkill floats remain");

            // 2. Missed promote = true on a channel with no live kill/overkill must NOT spawn a duplicate float
            var ch = new HudFloatChannel();
            ch.Spawn(9999, ModHudFloatKind.Overkill, 0, 1f, 0f, 0f, 1.0, promote: true);
            Assert.That(ch.Remaining(1.0), Is.EqualTo(0.0), "promote=true with no active kill float must not spawn a new float");

            // 3. Lua reload and ffxu.draw.clear() must immediately clear detached floats (zero leaks across reload or new battle)
            WriteMod("leakcheck", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', width = 400, height = 80, visible = true, keep_for_floats = true })
ffxu.on('update', function()
  if ffxu.state.game_time == 50 then
    ffxu.draw.float('g', { channel = 'c', value = 5555, kind = 'overkill', overkill_style = 0 })
  elseif ffxu.state.game_time == 51 then
    ffxu.draw.clear()
  end
end)
");
            var host = CreateHost();
            var view = new ModHudView(host);
            view.SyncAndConsumeForTest(1.0);

            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(2.0);
            Assert.That(view.LiveFloatCount(2.1), Is.EqualTo(1));

            // Reload while overkill is active -> must clear, never detach stale pre-reload floats
            host.Reload("leakcheck");
            view.SyncAndConsumeForTest(2.2);
            Assert.That(view.DetachedFloatCount(2.2), Is.EqualTo(0), "Lua reload must not leave detached floats behind");
            Assert.That(view.LiveFloatCount(2.2), Is.EqualTo(0), "Lua reload must clear live floats");

            // Trigger overkill then call ffxu.draw.clear() (as on battle_start) -> must clear, never detach into next battle
            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.0, battle: true, map: 10);
            Assert.That(view.LiveFloatCount(5.1), Is.EqualTo(1));

            _state.GameTime = 51.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(5.2, battle: true, map: 10);
            Assert.That(view.DetachedFloatCount(5.2), Is.EqualTo(0), "ffxu.draw.clear() must clear floats rather than detaching them into the next battle");

            // 4. Battle end (battle: false) and room change (map change) immediately clear battle floats
            host.Reload("leakcheck");
            view.SyncAndConsumeForTest(8.0, battle: true, map: 10);
            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(8.1, battle: true, map: 10);
            Assert.That(view.LiveFloatCount(8.2), Is.EqualTo(1));
            view.SyncAndConsumeForTest(8.3, battle: false, map: 10);
            Assert.That(view.LiveFloatCount(8.3), Is.EqualTo(0), "leaving battle must clear all battle floats immediately");
            Assert.That(view.DetachedFloatCount(8.3), Is.EqualTo(0), "leaving battle must clear all detached battle floats");

            _state.GameTime = 50.0;
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(12.0, battle: true, map: 10);
            Assert.That(view.LiveFloatCount(12.1), Is.EqualTo(1));
            view.SyncAndConsumeForTest(12.2, battle: true, map: 20);
            Assert.That(view.LiveFloatCount(12.2), Is.EqualTo(0), "room change must clear battle floats");

            // 5. Real-time animation clock pauses cleanly on Esc (paused=true) and resumes at exact ms
            double t0 = view.StepClockForTest(100.0, paused: false);
            double t1 = view.StepClockForTest(100.2, paused: false);
            Assert.That(t1 - t0, Is.EqualTo(0.2).Within(1e-6));
            double tPaused1 = view.StepClockForTest(100.4, paused: true);
            double tPaused2 = view.StepClockForTest(105.0, paused: true);
            Assert.That(tPaused1, Is.EqualTo(t1).Within(1e-6), "Esc pause must freeze real-time animation clock");
            Assert.That(tPaused2, Is.EqualTo(t1).Within(1e-6), "long Esc pause must not expire animations");
            double tResume = view.StepClockForTest(105.1, paused: false);
            Assert.That(tResume - t1, Is.EqualTo(0.1).Within(1e-6), "unpausing resumes animation at exact millisecond");

            // 6. Multi-channel simultaneous floats carry cached Text and allocate 0 bytes across 120 frames
            var channels = new HudFloatChannel[4];
            for (int i = 0; i < channels.Length; i++)
            {
                channels[i] = new HudFloatChannel();
                channels[i].Spawn(1000 + i * 333, i == 0 ? ModHudFloatKind.Overkill : ModHudFloatKind.Kill, 0, 1f, 0f, 0f, 1.0);
                Assert.That(channels[i].Sample(0, 1.1, out var s0), Is.True);
                Assert.That(s0.Text, Is.EqualTo($"-{(1000 + i * 333):N0}"));
            }
            if (AllocCounter.Available)
            {
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++)
                    {
                        double now = 1.0 + f * (1.0 / 60.0);
                        for (int i = 0; i < channels.Length; i++)
                        {
                            if (channels[i].Sample(0, now, out var sample) && sample.Text == null)
                                Assert.Fail("cached Text must stay non-null");
                        }
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0), $"multi-group simultaneous floats must allocate 0 B/frame (allocated {alloc} B)");
            }
        }

        // ---- 12. Lane B340: Soft shadow-only watermark & widened subtitle letter spacing ----------------------------

        private static void AdvanceDraw(ModHudView view, ref double t, double delta, float w, float h)
        {
            double target = t + delta;
            while (t < target - 1e-6)
            {
                t = Math.Min(target, t + 0.20);
                view.TickDrawForTest(t, w, h);
            }
        }

        // Lane B429 (dome06 Yunalesca, build 222): "The \"Final Form\" behind Yunalesca isn't blurry enough. It's soft
        // but not blurry. It should be much blurrier." B340 blurred 0.09 em with rings at 1.8/3.3 px (54 px text), and its
        // SDF spread (16 px padding at 64 pt = 0.25 em) capped how soft the shadow could get. The letters now dissolve:
        // the blur is over twice B340's, the rings spread with it, and the SDF spread is wide enough to hold the blur.
        [Test]
        public void FinalFormWatermarkIsMuchBlurrierThanB340AndItsSdfHoldsTheBlur()
        {
            const float b340Ratio = 0.09f, b340Outer = 3.3f;
            foreach (float size in new[] { HudHeraldStyle.WatermarkSize, HudHeraldStyle.WatermarkSize * (720f / 1080f),
                         HudHeraldStyle.WatermarkSize * 2f })
            {
                float blur = HudHeraldStyle.WatermarkBlurRadius(size);
                Assert.That(blur, Is.GreaterThanOrEqualTo(size * b340Ratio * 2.2f), $"{size:F0} px: blur {blur:F1} px");
                HudHeraldStyle.WatermarkRingCopy(4, size, out float ox, out float oy, out _);
                float outer = Mathf.Sqrt(ox * ox + oy * oy);
                Assert.That(outer, Is.GreaterThanOrEqualTo(b340Outer * size / HudHeraldStyle.WatermarkSize * 2f),
                    $"{size:F0} px: outer ring {outer:F1} px");
                // the SDF's spread at this size (padding scaled from the sampling size) must cover the blur, or the
                // shadow is cut off at the spread's edge and reads as a soft-edged solid letter
                float spread = FFXU.Runtime.UI.ModFontRegistry.WatermarkAtlasPadding * size
                    / FFXU.Runtime.UI.ModFontRegistry.WatermarkSamplingPointSize;
                Assert.That(spread, Is.GreaterThanOrEqualTo(blur * 1.5f), $"{size:F0} px: SDF spread {spread:F1} px vs blur {blur:F1}");
                // the SDF shadows only soften the letters' edges (the text shader draws the face crisp); the drawn
                // word itself is blurred by a real Gaussian filter, about a tenth of an em
                float sigma = HudHeraldStyle.WatermarkFilterSigma(size);
                Assert.That(sigma, Is.GreaterThanOrEqualTo(size * 0.08f), $"{size:F0} px: filter sigma {sigma:F1} px");
                Assert.That(sigma, Is.LessThanOrEqualTo(size * 0.2f), $"{size:F0} px: the word still reads by shape");
            }
        }

        // The watermark's container carries the blur filter only while it is a watermark: a pooled label reused for
        // an ordinary word (OVERKILL's letters) is drawn sharp again.
        internal static void AssertWatermarkFilter(VisualElement container, float size, bool watermark, string what)
        {
            var f = container.style.filter;
            if (!watermark)
            {
                Assert.That(f.keyword == StyleKeyword.Null || f.value == null || f.value.Count == 0, Is.True,
                    what + ": no filter on an ordinary label");
                Assert.That(container.style.width.keyword, Is.EqualTo(StyleKeyword.Null), what + ": an ordinary label's box is auto");
                return;
            }
            // UI Toolkit applies a filter only to an element with a size (VisualElement.useRenderTexture is false
            // while !hasSize); the container's children are absolutely placed, so without its own box it is 0x0 and
            // the blur silently draws nothing in the player (B429's first try: the picture didn't change)
            Assert.That(container.style.width.keyword, Is.EqualTo(StyleKeyword.Undefined), what + ": the filtered box has a width");
            Assert.That(container.style.width.value.value, Is.GreaterThan(size * 0.5f), what + ": the box spans the word");
            Assert.That(container.style.height.value.value, Is.GreaterThanOrEqualTo(size), what + ": the box spans the line");
            Assert.That(f.value, Is.Not.Null, what + ": watermark filter set");
            Assert.That(f.value.Count, Is.EqualTo(1), what + ": one filter");
            Assert.That(f.value[0].type, Is.EqualTo(FilterFunctionType.Blur), what + ": a blur");
            Assert.That(f.value[0].GetParameter(0).floatValue, Is.EqualTo(HudHeraldStyle.WatermarkFilterSigma(size)).Within(0.05f),
                what + ": sigma for the drawn size");
        }

        [Test]
        public void FinalFormWatermarkHasNoCrispFillMatchesReferenceBlurAndKeepsOverkillHalo()
        {
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            float s = canvasH / 1080f;
            view.AttachForTest(root, canvasW, canvasH);

            // Start Yunalesca in Form 1, advance to Form 2, then Form 3 (Final Form) to exercise phase fade-in.
            double t = 1.0;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            AdvanceDraw(view, ref t, 0.5, canvasW, canvasH);

            var b0 = _state.Battlers[0]; b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            _state.GameTime = 15.0;
            host.Fire(ModEvent.Update);
            AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);

            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            _state.GameTime = 20.0;
            host.Fire(ModEvent.Update);

            // Triggered at current t: hidden before StrikeAt (0.82s), half-faded at StrikeAt + 0.30s, full after +1.0s more.
            view.TickDrawForTest(t, canvasW, canvasH);
            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out _, out _, out _), Is.False,
                "watermark must wait until StrikeAt during final-form transition");

            AdvanceDraw(view, ref t, HudPhaseAnim.StrikeAt + HudPhaseAnim.WatermarkFadeDur * 0.5, canvasW, canvasH);
            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out _, out _, out var midContainer), Is.True,
                "watermark must fade in on underLayer during final-form transition");
            Assert.That(midContainer.style.opacity.value, Is.EqualTo(0.28f * 0.5f).Within(0.02f),
                "watermark fade-in must follow smooth((pt - StrikeAt) / 0.60)");

            AdvanceDraw(view, ref t, 1.0, canvasW, canvasH);
            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out var wmStroke, out var wmFill, out var wmContainer), Is.True);
            Assert.That(wmContainer.style.opacity.value, Is.EqualTo(0.28f).Within(0.01f));

            // No crisp front fill layer; staggered 9-copy soft-SDF stack (center + 4 inner + 4 outer) has C0-continuous
            // face/shadow alpha (face = 0.50 * shadow) so every edge is soft without hollowing the glyph interior.
            Assert.That(wmFill.style.display.value, Is.EqualTo(DisplayStyle.None),
                "watermark must not render a crisp front fill label");
            Assert.That(wmStroke.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(wmStroke.style.unityTextOutlineWidth.value, Is.EqualTo(0f).Within(1e-4f));

            float expectedSize = HudHeraldStyle.WatermarkSize * s;
            AssertWatermarkFilter(wmContainer, expectedSize, true, "Final Form");
            float expectedBlur = HudHeraldStyle.WatermarkBlurRadius(expectedSize);
            var shadow = wmStroke.style.textShadow.value;
            Assert.That(shadow.offset, Is.EqualTo(Vector2.zero));
            Assert.That(shadow.blurRadius, Is.EqualTo(expectedBlur).Within(0.05f));
            Assert.That(shadow.color.a, Is.EqualTo(HudHeraldStyle.WatermarkCenterShadowAlpha).Within(0.02f));
            Assert.That(wmStroke.style.color.value.a,
                Is.EqualTo(HudHeraldStyle.WatermarkCenterShadowAlpha * HudHeraldStyle.WatermarkFaceAlphaRatio).Within(0.02f),
                "watermark face alpha must equal 0.50 * shadow alpha for C0 continuity across the glyph edge");
            Assert.That(HudHeraldStyle.DrawnLetterSpacingPx(wmStroke.style.letterSpacing.value.value, expectedSize),
                Is.EqualTo(HudHeraldStyle.WatermarkLetterSpacing * s).Within(0.05f));

            Assert.That(view.TryGetActiveWatermarkCopiesForTest("FINAL FORM", out var ringCopies), Is.True,
                "watermark must populate its staggered soft-SDF ring copies");
            Assert.That(ringCopies.Length, Is.EqualTo(HudHeraldStyle.WatermarkRingCopies));
            Assert.That(1 + ringCopies.Length, Is.LessThan(17),
                "UI Toolkit watermark stack must stay well below the reference 17 live copies");
            float maxRingDist = 0f;
            for (int ri = 0; ri < ringCopies.Length; ri++)
            {
                var rl = ringCopies[ri];
                Assert.That(rl.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(rl.style.textShadow.value.blurRadius, Is.EqualTo(expectedBlur).Within(0.05f));
                float pad = HudHeraldStyle.WatermarkBoxPad(expectedSize); // lane B491: the copies sit a pad in from the box
                HudHeraldStyle.WatermarkRingCopy(ri, expectedSize, out float ex, out float ey, out float eSh);
                Assert.That(rl.style.left.value.value, Is.EqualTo(pad + ex).Within(0.05f));
                Assert.That(rl.style.top.value.value, Is.EqualTo(pad + ey).Within(0.05f));
                Assert.That(rl.style.textShadow.value.color.a, Is.EqualTo(eSh).Within(0.02f));
                Assert.That(rl.style.color.value.a, Is.EqualTo(eSh * HudHeraldStyle.WatermarkFaceAlphaRatio).Within(0.02f));
                maxRingDist = Mathf.Max(maxRingDist, Mathf.Sqrt(ex * ex + ey * ey));
            }
            Assert.That(maxRingDist + expectedBlur, Is.GreaterThan(4.4f * s),
                "watermark outer ring + SDF blur reach must match/exceed the reference 4.4*s outer ring");

            var wmAsset = FFXU.Runtime.UI.ModFontRegistry.ResolveWatermarkAsset("cinzel");
            if (wmAsset != null)
            {
                Assert.That(wmAsset.atlasPadding, Is.GreaterThanOrEqualTo(FFXU.Runtime.UI.ModFontRegistry.WatermarkAtlasPadding),
                    "watermark SDF font must have wide atlas padding so blur never clips at the SDF boundary");
                Assert.That(wmAsset.getFontFeatures, Is.False,
                    "watermark SDF font must disable dynamic GPOS features so TextCore never drops letterSpacing on pairs");
            }
            var cinzelAsset = FFXU.Runtime.UI.ModFontRegistry.ResolveAsset("cinzel");
            if (cinzelAsset != null)
            {
                Assert.That(cinzelAsset.getFontFeatures, Is.False,
                    "Cinzel SDF font must disable dynamic GPOS features so Unity 6.3 TextCore never drops letterSpacing on pairs");
            }

            // B338 OVERKILL halo path (haloRadius > 0.3f on underLayer) must remain completely unchanged.
            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 0, MaxHp = 60000, Dead = true, Overkill = true, Revealed = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f };
            _state.GameTime = 22.0;
            host.Fire(ModEvent.Damage, 20, 9999, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            AdvanceDraw(view, ref t, 1.0, canvasW, canvasH); // kt = 1.0 s -> Look D OVERKILL letters active with haloRadius > 0.3f
            Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out var ovStroke, out var ovFill, out _), Is.True,
                "Look D OVERKILL letters must still render on underLayer");
            Assert.That(ovFill.style.display.value, Is.EqualTo(DisplayStyle.Flex),
                "OVERKILL halo path must keep its crisp front fill layer");
            Assert.That(ovStroke.style.unityTextOutlineWidth.value, Is.GreaterThan(0.5f),
                "OVERKILL halo path must keep its dark outline width");
            Assert.That(ovStroke.style.textShadow.value.blurRadius, Is.InRange(1.5f, 10f),
                "OVERKILL halo path must keep its B338 halo blur radius");

            view.Dispose();
        }

        [Test]
        public void OverkillLettersKeepTheLayoutTheyHadBeforeFloatWordsSharedIt()
        {
            // Before lane B412 OVERKILL's letters were laid by hand in ModHudView; the lane moved them to the layout the
            // float words use. ffxu-dev's rule: letter i sits at the word's left edge plus the widths before it, each
            // width being the letter's own advance (em: the table ffxu-dev had, below) times the letter size plus one
            // tracking gap. So the gap after letter i is em[i] * A + B for one A and one B through the word.
            var em = new[] { 0.84f, 0.68f, 0.58f, 0.67f, 0.68f, 0.35f, 0.56f, 0.56f };
            const string word = "OVERKI";
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(new VisualElement(), canvasW, canvasH);
            double t = 1.0;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            AdvanceDraw(view, ref t, 0.5, canvasW, canvasH);
            var b0 = _state.Battlers[0]; b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            _state.GameTime = 15.0;
            host.Fire(ModEvent.Update);
            AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);
            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            _state.GameTime = 20.0;
            host.Fire(ModEvent.Update);

            // The kill, overkilled
            _state.Battlers[0] = new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 0, MaxHp = 60000, Dead = true, Overkill = true, Revealed = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f };
            _state.GameTime = 22.0;
            host.Fire(ModEvent.Damage, 20, 9999, "hp");
            host.Fire(ModEvent.Damage, 20, 0, "overkill");
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            double t0 = t;

            // Once the letters are burning in, and once more while they hold
            foreach (double kt in new[] { 1.0, 1.6 })
            {
                AdvanceDraw(view, ref t, t0 + kt - t, canvasW, canvasH);
                var x = new float[word.Length];
                for (int i = 0; i < word.Length; i++)
                {
                    Assert.That(view.TryGetActiveLabelForTest(word[i].ToString(), underLayer: true, out _, out _, out var box), Is.True,
                        $"{word[i]} down at {kt:0.0} s after the kill");
                    x[i] = box.style.translate.value.x.value;
                }
                float a = ((x[1] - x[0]) - (x[2] - x[1])) / (em[0] - em[1]);
                float b = (x[1] - x[0]) - em[0] * a;
                Assert.That(a, Is.GreaterThan(5f), "the letters are some tens of pixels wide");
                for (int i = 2; i + 1 < word.Length; i++)
                    Assert.That(x[i + 1] - x[i], Is.EqualTo(em[i] * a + b).Within(0.05f), $"the gap after {word[i]} at {kt:0.0} s");
                TestContext.WriteLine($"OVERKILL {kt:0.0} s after the kill: {a:0.0} px to the em, tracking {b:0.00} px, O at x {x[0]:0.0}");
            }

            view.Dispose();
        }

        [Test]
        public void SubtitleLetterSpacingFixesTextCoreUnitLossFitsLongEpithetsAlignsPhaseAndAllocatesZero()
        {
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();

            // 1. Wide 1080p scale (s = 1.0): subtitle drawn letter gap matches widened 7.5 px (1.5x reference 5.0 px).
            double t = 1.0;
            view.AttachForTest(root, 1920f, 1080f);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, 1920f, 1080f);
            AdvanceDraw(view, ref t, 0.5, 1920f, 1080f);

            Assert.That(view.TryGetActiveLabelForTest("FIRST HIGH SUMMONER", underLayer: false, out var epiStroke, out var epiFill, out _), Is.True);
            float drawnSize1080 = epiFill.style.fontSize.value.value;
            float drawnGap1080 = HudHeraldStyle.DrawnLetterSpacingPx(epiFill.style.letterSpacing.value.value, drawnSize1080);
            Assert.That(drawnSize1080, Is.EqualTo(HudHeraldStyle.EpithetSize).Within(0.05f));
            Assert.That(drawnGap1080, Is.EqualTo(HudHeraldStyle.EpithetLetterSpacing).Within(0.05f),
                "drawn subtitle letter gap at 1080p must equal 7.5 px (fixing TextCore 1/100 em unit loss + 1.5x widening)");
            Assert.That(epiStroke.style.letterSpacing.value.value, Is.EqualTo(epiFill.style.letterSpacing.value.value).Within(0.01f),
                "stroke and fill labels must share identical TextCore letterSpacing");

            // 2. Standard 720p panel scale (s = 2/3): drawn gap scales cleanly with s (5.0 panel px = 7.5 design px).
            const float s720 = 720f / 1080f;
            AdvanceDraw(view, ref t, 0.1, 1280f, 720f);
            Assert.That(view.TryGetActiveLabelForTest("FIRST HIGH SUMMONER", underLayer: false, out _, out var epi720, out _), Is.True);
            float sz720 = epi720.style.fontSize.value.value;
            Assert.That(HudHeraldStyle.DrawnLetterSpacingPx(epi720.style.letterSpacing.value.value, sz720),
                Is.EqualTo(HudHeraldStyle.EpithetLetterSpacing * s720).Within(0.05f));

            // 3. Long epithet ("WARDEN OF THE FINAL SUMMONING") on a narrow plate (min_width=480) must shrink to fit
            //    with 40*s margin on each side, and burn/strike transition must keep identical metrics (zero shift).
            var b0 = _state.Battlers[0]; b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            _state.GameTime = 15.0;
            host.Fire(ModEvent.Update);
            const float narrowW = 500f, narrowH = 720f; // AutoWidth clamps plate near min_width (480*s = 320 panel px, room ~280 panel px)
            view.TickDrawForTest(t, narrowW, narrowH);
            AdvanceDraw(view, ref t, 2.0, narrowW, narrowH); // past phase transition -> steady-state Form 2 on narrow plate
            Assert.That(view.TryGetGroupShown("boss-bars", "boss", out Rect narrowPlate, out _), Is.True);
            Assert.That(view.TryGetActiveLabelForTest("WARDEN OF THE FINAL SUMMONING", underLayer: false, out _, out var longFill, out var longContainer), Is.True);
            float longSizeSteady = longFill.style.fontSize.value.value;
            float longLsStyleSteady = longFill.style.letterSpacing.value.value;
            float longDrawnGap = HudHeraldStyle.DrawnLetterSpacingPx(longLsStyleSteady, longSizeSteady);
            float longEstW = HudGeom.EstimateTextWidth("WARDEN OF THE FINAL SUMMONING", longSizeSteady, longDrawnGap, true);
            float room = narrowPlate.width - 2f * HudHeraldStyle.EpithetMargin * s720;
            Assert.That(longSizeSteady, Is.LessThan(HudHeraldStyle.EpithetSize * s720),
                "long epithet on a narrow plate must shrink to fit");
            Assert.That(longEstW, Is.LessThanOrEqualTo(room + 0.5f),
                $"shrunk long epithet width ({longEstW:F1}) must fit inside plate room ({room:F1})");
            float longTxSteady = longContainer.style.translate.value.x.value;

            // Transition Form 2 -> Form 3: OldText ("WARDEN OF THE FINAL SUMMONING") during burn must use identical size,
            // spacing, and X centering as steady-state Form 2 (letter-for-letter alignment, no unshrunk jump).
            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            _state.GameTime = 20.0;
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, narrowW, narrowH); // pt = 0.0 -> burn start
            Assert.That(view.TryGetActiveLabelForTest("WARDEN OF THE FINAL SUMMONING", underLayer: false, out _, out var burnFill, out var burnContainer), Is.True);
            Assert.That(burnFill.style.fontSize.value.value, Is.EqualTo(longSizeSteady).Within(0.02f),
                "burning OldText must keep identical shrunk fontSize");
            Assert.That(burnFill.style.letterSpacing.value.value, Is.EqualTo(longLsStyleSteady).Within(0.02f),
                "burning OldText must keep identical letterSpacing");
            Assert.That(burnContainer.style.translate.value.x.value, Is.EqualTo(longTxSteady).Within(0.05f),
                "burning OldText must align horizontally letter-for-letter with pre-transition epithet");

            // End of strike-in vs post-transition steady state for "MOTHER OF THE CALM" must also align identically.
            AdvanceDraw(view, ref t, HudPhaseAnim.StrikeAt + HudPhaseAnim.StrikeTotal - 0.005, narrowW, narrowH);
            Assert.That(view.TryGetActiveLabelForTest("MOTHER OF THE CALM", underLayer: false, out _, out var strikeFill, out var strikeContainer), Is.True);
            float strikeSize = strikeFill.style.fontSize.value.value;
            float strikeLs = strikeFill.style.letterSpacing.value.value;
            float strikeTx = strikeContainer.style.translate.value.x.value;

            AdvanceDraw(view, ref t, 0.5, narrowW, narrowH);
            Assert.That(view.TryGetActiveLabelForTest("MOTHER OF THE CALM", underLayer: false, out _, out var restFill, out var restContainer), Is.True);
            Assert.That(restFill.style.fontSize.value.value, Is.EqualTo(strikeSize).Within(0.02f));
            Assert.That(restFill.style.letterSpacing.value.value, Is.EqualTo(strikeLs).Within(0.02f));
            Assert.That(restContainer.style.translate.value.x.value, Is.EqualTo(strikeTx).Within(0.05f));

            // 4. Zero per-frame heap allocations across 120 steady-state frames (active watermark + widened subtitle,
            //    after the 2.60s HP refill count-up & surge finish).
            AdvanceDraw(view, ref t, 3.0, 1280f, 720f);
            for (int w = 0; w < 6; w++) { t += 0.016; view.TickDrawForTest(t, 1280f, 720f); }
            if (AllocCounter.Available)
            {
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++)
                    {
                        t += 1.0 / 60.0;
                        view.TickDrawForTest(t, 1280f, 720f);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0),
                    $"120 steady-state frames with soft watermark + widened subtitle must allocate 0 bytes (allocated {alloc} B)");
            }

            view.Dispose();
        }

        // With its font warm, FINAL FORM's placed frame was still 15-19 ms (local-box, three runs): it also made the label
        // (a container, a stroke and eight ring copies), laid their nine texts out and drew the blur filter for the
        // first time. The view now draws each declared watermark once before it shows, at an opacity below what anyone
        // can see; its first real draw then takes that label and makes nothing. Once per font and text.
        [Test]
        public void WatermarkLabelIsPreparedOnceAndItsFirstDrawMakesNothing()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm").Running, Is.True, host.Find("wm-warm").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);
            var wm = host.HudTexts[0];
            wm.Opacity = 0f; // declared with the battle, as boss-bars does; shown forms later

            double t = 1.0;
            TickFrames(view, ref t, 40, canvasW, canvasH);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("Final Form", out _), Is.False, "hidden: not shown");
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "the hidden watermark was drawn once, unseen");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "one label for it");
            Assert.That(view.WatermarkRingSetsMade, Is.EqualTo(1), "with its ring of copies");
            TickFrames(view, ref t, 120, canvasW, canvasH);
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "once per font and text");

            // Shown: the first draw takes the prepared label and makes nothing.
            wm.Opacity = 0.28f;
            TickFrames(view, ref t, 1, canvasW, canvasH);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("Final Form", out _), Is.True, "the watermark is drawn");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "the first draw reused the prepared label");
            Assert.That(view.WatermarkRingSetsMade, Is.EqualTo(1), "and its ring");
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "a watermark that is drawn is not prepared again");
            TickFrames(view, ref t, 60, canvasW, canvasH);
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1));
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1));

            // Another word on the same font, hidden again: prepared once more, on that same label.
            wm.Opacity = 0f;
            wm.Text = "Final Shape";
            TickFrames(view, ref t, 40, canvasW, canvasH);
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(2), "a new text is prepared once");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "on the label already made");
            view.Dispose();
        }

        [Test]
        public void WatermarkAtlasIsCachedAcrossBattlesAndLooksAndFreedOnDispose()
        {
            FFXU.Runtime.UI.ModFontRegistry.ClearCache();
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);

            // Battle 1 (Remastered): Yunalesca reaches Final Form -> watermark atlas created once and cached.
            double t = 1.0;
            _state.Classic = false;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            AdvanceDraw(view, ref t, 0.5, canvasW, canvasH);
            var b0 = _state.Battlers[0]; b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            _state.GameTime = 15.0; host.Fire(ModEvent.Update); AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);
            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            _state.GameTime = 20.0; host.Fire(ModEvent.Update); AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);

            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out _, out _, out _), Is.True);
            Assert.That(FFXU.Runtime.UI.ModFontRegistry.CachedWatermarkCount, Is.EqualTo(1));
            var wmAsset = FFXU.Runtime.UI.ModFontRegistry.ResolveWatermarkAsset("cinzel");
            Assert.That(wmAsset != null, Is.True, "Cinzel soft-SDF watermark FontAsset should be created");

            // Look switch to Classic + Battle 2 (Braska's Final Aeon, 2 forms) -> exact same cached watermark atlas, no leak per boss.
            _state.Classic = true;
            host.Fire(ModEvent.LookChanged, "classic");
            host.Fire(ModEvent.BattleEnd);
            _state.Battle = false;
            AdvanceDraw(view, ref t, 0.5, canvasW, canvasH);

            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 60000, MaxHp = 60000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            _state.GameTime = 40.0;
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            AdvanceDraw(view, ref t, 0.5, canvasW, canvasH);
            var b1 = _state.Battlers[0]; b1.Hp = 120000; b1.MaxHp = 120000; _state.Battlers[0] = b1;
            _state.GameTime = 50.0; host.Fire(ModEvent.Update); AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);

            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out _, out _, out _), Is.True);
            Assert.That(FFXU.Runtime.UI.ModFontRegistry.CachedWatermarkCount, Is.EqualTo(1));
            Assert.That(ReferenceEquals(FFXU.Runtime.UI.ModFontRegistry.ResolveWatermarkAsset("cinzel"), wmAsset), Is.True,
                "watermark SDF atlas must be cached and reused across battles, bosses, and look switches");

            // Teardown / quit: ModHudView.Dispose() must free cached SDF atlases (no leaked FontAssets on quit).
            view.Dispose();
            Assert.That(FFXU.Runtime.UI.ModFontRegistry.CachedWatermarkCount, Is.EqualTo(0),
                "ModHudView.Dispose() must release cached watermark SDF atlases");
            Assert.That(FFXU.Runtime.UI.ModFontRegistry.CachedDefinitionCount, Is.EqualTo(0),
                "ModHudView.Dispose() must release cached mod SDF definitions");
            Assert.That(wmAsset == null, Is.True,
                "cached watermark FontAsset must be destroyed on ModHudView.Dispose()");
        }

        // ---- Lane B494: the watermark font is warmed before FINAL FORM is first drawn ------------------------------

        private const string WatermarkWarmMod = @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 600, height = 160, visible = true, fade = 0 })
ffxu.draw.text('wm', { group = 'g', text = 'Final Form', font = 'cinzel', size = 54, letter_spacing = 14, align = 'center', watermark = true, visible = true, opacity = 0.28 })
";

        private static string Distinct(string text)
        {
            var seen = new HashSet<char>();
            var unique = new System.Text.StringBuilder(text.Length);
            foreach (char c in text) if (seen.Add(c)) unique.Append(c);
            return unique.ToString();
        }

        private static void TickFrames(ModHudView view, ref double t, int frames, float w, float h)
        {
            for (int f = 0; f < frames; f++) { t += 1.0 / 60.0; view.TickDrawForTest(t, w, h); }
        }

        // A watermark draws from a second asset of its font (64 pt, 24 px padding, 1024x1024). The registry's warm-up
        // adds each of a text's characters once, a few at a time when sliced, and never a character the font's own file
        // lacks (a fallback font draws those, as before).
        [Test]
        public void WatermarkWarmAddsEachCharacterOnceAndOnlyWhatTheFontHas()
        {
            ModFontRegistry.ClearCache();
            try
            {
                int missing = 0;
                foreach (char c in Distinct("FINAL FORM"))
                    if (!ModFontRegistry.WatermarkCharacterReady("cinzel", c)) missing++;
                Assert.That(missing, Is.GreaterThanOrEqualTo(8), "FINAL FORM's letters are the Cinzel file's own");
                Assert.That(ModFontRegistry.WarmWatermark("cinzel", "FINAL FORM"), Is.EqualTo(missing), "every missing character is added");
                Assert.That(ModFontRegistry.WarmWatermark("cinzel", "FINAL FORM"), Is.Zero, "once per font and text: nothing is left to add");
                Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True);
                var asset = ModFontRegistry.ResolveWatermarkAsset("cinzel");
                int characters = asset.characterTable.Count;

                // Sliced: at most the characters asked for per call; the lower-case word is another set of glyphs.
                Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "final form"), Is.False, "lower case is not upper case");
                int lowerMissing = 0;
                foreach (char c in Distinct("final form"))
                    if (!ModFontRegistry.WatermarkCharacterReady("cinzel", c)) lowerMissing++;
                int total = 0, calls = 0;
                for (int guard = 0; guard < 32; guard++)
                {
                    int n = ModFontRegistry.WarmWatermark("cinzel", "final form", 3);
                    if (n == 0) break;
                    Assert.That(n, Is.LessThanOrEqualTo(3), "a slice adds at most the characters asked for");
                    total += n; calls++;
                }
                Assert.That(calls, Is.GreaterThanOrEqualTo(2), "more than one slice of 3");
                Assert.That(total, Is.EqualTo(lowerMissing));
                Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "final form"), Is.True);
                Assert.That(asset.characterTable.Count, Is.EqualTo(characters + total));

                // One character at a time, as the HUD view slices it; what the font lacks is never added.
                Assert.That(ModFontRegistry.AddWatermarkCharacter("cinzel", 'Z'), Is.True, "a letter of the font");
                Assert.That(ModFontRegistry.AddWatermarkCharacter("cinzel", 'Z'), Is.False, "already there");
                Assert.That(ModFontRegistry.WatermarkCharacterReady("cinzel", 'Z'), Is.True);
                Assert.That(ModFontRegistry.AddWatermarkCharacter("cinzel", '中'), Is.False, "a CJK character is not Cinzel's");
                Assert.That(ModFontRegistry.WatermarkCharacterReady("cinzel", '中'), Is.True, "nothing to warm for it");
                Assert.That(ModFontRegistry.WatermarkCharacterReady("cinzel", '\n'), Is.True, "a control character");

                Assert.That(ModFontRegistry.WatermarkCharactersAddedOnDraw, Is.Zero, "no draw added anything here");
                Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(missing + total + 1));
                Assert.That(ModFontRegistry.WatermarkAssetCreates, Is.EqualTo(1), "one asset for the font");
            }
            finally { ModFontRegistry.ClearCache(); }
        }

        // B491 measured FINAL FORM's first frame at 18-33 ms of main-thread work (settled hold 4.4-5.1 ms): the frame
        // the word was first placed made the Cinzel watermark font and rasterised its glyphs. The HUD view now warms
        // every watermark a mod declares from the frame it declares it (the battle's first, two forms before it shows).
        [Test]
        public void FinalFormWatermarkFontIsWarmedBeforeTheWordIsFirstDrawn()
        {
            ModFontRegistry.ClearCache();
            var host = CreateHost(includeBundledBossBars: true);
            Assert.That(host.Find("boss-bars").Running, Is.True, host.Find("boss-bars").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);

            // Form 1 of 3: the mod has declared its watermark (hidden until the last form). A few frames warm its font.
            double t = 1.0;
            _state.Classic = false;
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Yunalesca", MonsterId = 0x1000 + 130, Hp = 24000, MaxHp = 24000, Revealed = true, Targetable = true, OnScreen = true, X = 0.5f, Y = 0.45f, Depth = 12f });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);
            TickFrames(view, ref t, 40, canvasW, canvasH);

            Assert.That(view.TryGetActiveWatermarkCopiesForTest("FINAL FORM", out _), Is.False, "not drawn before the last form");
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True,
                "every FINAL FORM glyph is in the Cinzel watermark font before the word is first drawn");
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "final form"), Is.True, "the lower-case word too");
            var wm = ModFontRegistry.ResolveWatermarkAsset("cinzel");
            int characters = wm.characterTable.Count;
            Assert.That(characters, Is.GreaterThanOrEqualTo(15), "both cases of the word's eight letters");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedOnDraw, Is.Zero, "nothing was drawn yet");
            Assert.That(ModFontRegistry.WatermarkAssetCreates, Is.EqualTo(1));

            // Forms 2 and 3, as the live self-test drives them: the word fades in and adds no glyph.
            var b0 = _state.Battlers[0]; b0.Hp = 48000; b0.MaxHp = 48000; _state.Battlers[0] = b0;
            _state.GameTime = 15.0; host.Fire(ModEvent.Update); AdvanceDraw(view, ref t, 2.0, canvasW, canvasH);
            b0.Hp = 60000; b0.MaxHp = 60000; _state.Battlers[0] = b0;
            _state.GameTime = 20.0; host.Fire(ModEvent.Update);
            AdvanceDraw(view, ref t, HudPhaseAnim.StrikeAt + HudPhaseAnim.WatermarkFadeDur * 0.5, canvasW, canvasH);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("FINAL FORM", out _), Is.True, "the watermark fades in on the final form");
            AdvanceDraw(view, ref t, 1.0, canvasW, canvasH);
            Assert.That(wm.characterTable.Count, Is.EqualTo(characters), "no glyph is added on the watermark's first draw");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedOnDraw, Is.Zero, "the draw found every glyph in place");
            Assert.That(ModFontRegistry.WatermarkAssetCreates, Is.EqualTo(1), "still one asset");
            view.Dispose();
        }

        // The warm-up runs once per font and text: later frames, the first draw, and a new text that shares most
        // characters add nothing again, and the per-frame check allocates nothing once the font is warm.
        [Test]
        public void WatermarkWarmRunsOncePerFontAndTextAndCostsNothingOnceDone()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm").Running, Is.True, host.Find("wm-warm").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);
            var wm = host.HudTexts[0];
            Assert.That(wm.Watermark, Is.True, "the test mod's text is a watermark");
            wm.Visible = false; // declared, not drawn

            double t = 1.0;
            TickFrames(view, ref t, 40, canvasW, canvasH);
            var asset = ModFontRegistry.ResolveWatermarkAsset("cinzel");
            int creates = ModFontRegistry.WatermarkAssetCreates, added = ModFontRegistry.WatermarkCharactersAddedByWarm, slices = ModFontRegistry.WatermarkWarmSlices;
            int characters = asset.characterTable.Count;
            Assert.That(creates, Is.EqualTo(1), "one Cinzel watermark asset");
            Assert.That(added, Is.GreaterThanOrEqualTo(15), "both cases of the word's letters are warmed (Final Form: 8 letters, 16 glyphs)");
            Assert.That(added, Is.LessThanOrEqualTo(17), "the word's 16 letters and at most its space");
            Assert.That(slices, Is.InRange(1, added), "a few characters per frame");

            // The per-frame check with the text re-declared (new strings, the same words) costs no allocation.
            var fonts = new string[120];
            var texts = new string[120];
            for (int f = 0; f < 120; f++) { fonts[f] = new string(wm.Font.ToCharArray()); texts[f] = new string(wm.Text.ToCharArray()); }
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 120; f++)
                {
                    wm.Font = fonts[f];
                    wm.Text = texts[f];
                    view.WarmWatermarkFonts();
                }
                return AllocCounter.Since(before);
            });
            Assert.That(alloc, Is.EqualTo(0), $"120 warm-up checks of a warm watermark text must allocate 0 bytes (allocated {alloc} B)");

            // Shown: its first draw finds every glyph.
            wm.Visible = true;
            TickFrames(view, ref t, 4, canvasW, canvasH);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("Final Form", out _), Is.True, "the watermark is drawn");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedOnDraw, Is.Zero, "the first draw found every glyph in place");
            Assert.That(asset.characterTable.Count, Is.EqualTo(characters));
            Assert.That(ModFontRegistry.WatermarkAssetCreates, Is.EqualTo(creates), "no second asset");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(added), "nothing added again");
            Assert.That(ModFontRegistry.WatermarkWarmSlices, Is.EqualTo(slices), "the warm-up did not run again");

            // A new text on the same font warms only its new letters, once: "Final Shape" adds S, H, P, E, s, h, p, e.
            wm.Visible = false;
            wm.Text = "Final Shape";
            view.WarmWatermarkFonts();
            TickFrames(view, ref t, 40, canvasW, canvasH);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "Final Shape"), Is.True);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL SHAPE"), Is.True);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "final shape"), Is.True);
            Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(added + 8), "the new text's eight new letters, once");
            int added2 = ModFontRegistry.WatermarkCharactersAddedByWarm, slices2 = ModFontRegistry.WatermarkWarmSlices;
            TickFrames(view, ref t, 120, canvasW, canvasH);
            Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(added2), "and never again");
            Assert.That(ModFontRegistry.WatermarkWarmSlices, Is.EqualTo(slices2));
            Assert.That(ModFontRegistry.WatermarkAssetCreates, Is.EqualTo(creates));
            view.Dispose();
        }

        // Lane B494: a preparation's frame is its label's first blurred draw, some 10 ms however quiet the frame, and
        // the first frames of a battle are long for the game's own reasons (35-57 ms measured without a preparation),
        // so it waits for quiet frames: the last three each at most 20 ms. A game that never gets that quiet is not
        // kept waiting for ever, and a second watermark waits afresh.
        [Test]
        public void WatermarkPrepareWaitsForQuietFramesButNotForever()
        {
            Assert.That(WatermarkPrepareGate.QuietFrames, Is.EqualTo(3));
            var gate = new WatermarkPrepareGate();
            gate.Note(35.3);
            Assert.That(gate.Open, Is.False, "one frame is not enough to tell");
            gate.Note(14.2);
            Assert.That(gate.Open, Is.False, "two neither");
            gate.Note(5.2);
            Assert.That(gate.Open, Is.False, "the long frame is still among the last three");
            gate.Arm(); // a watermark is warm and its label is ready
            Assert.That(gate.Waited, Is.EqualTo(0), "it has not waited a frame yet");
            gate.Note(12.1);
            Assert.That(gate.Open, Is.True, "the last three frames were 14.2, 5.2 and 12.1 ms");
            Assert.That(gate.Waited, Is.EqualTo(1));

            // At 60 Hz with vsync every frame is 16.7 ms: quiet.
            var vsync = new WatermarkPrepareGate();
            for (int i = 0; i < WatermarkPrepareGate.QuietFrames; i++) vsync.Note(16.7);
            Assert.That(vsync.Open, Is.True);
            vsync.Note(20.0);
            Assert.That(vsync.Open, Is.True, "at most 20 ms is quiet");
            vsync.Note(20.1);
            Assert.That(vsync.Open, Is.False, "20.1 ms is not");

            // A slow game (30 fps) is never quiet: after its patience the label is prepared all the same.
            var slow = new WatermarkPrepareGate();
            slow.Arm();
            for (int i = 0; i < WatermarkPrepareGate.PatienceFrames; i++)
            {
                Assert.That(slow.Open, Is.False, $"still waiting on frame {i}");
                slow.Note(33.3);
            }
            Assert.That(slow.Open, Is.True, "the patience is " + WatermarkPrepareGate.PatienceFrames + " frames");
            Assert.That(slow.Waited, Is.EqualTo(WatermarkPrepareGate.PatienceFrames));

            // The next watermark waits afresh.
            slow.Disarm();
            Assert.That(slow.Waited, Is.EqualTo(0));
            Assert.That(slow.Open, Is.False, "the game is still slow");
            slow.Arm();
            for (int i = 0; i < WatermarkPrepareGate.PatienceFrames - 1; i++) slow.Note(33.3);
            Assert.That(slow.Open, Is.False);
            slow.Note(33.3);
            Assert.That(slow.Open, Is.True);
        }

        // ---- Lane B494, its review -----------------------------------------------------------------------------------------

        // Two words with the same text and font (two groups) were both prepared on one label: a draw took any free label
        // with that text and font, so the second preparation took the first word's label, and the second word's first
        // draw made a new one, with everything the preparation pays for. Each word keeps the label prepared for it.
        [Test]
        public void TwoWatermarksWithTheSameWordAreEachPreparedOnTheirOwnLabel()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm-pair", 14, @"
ffxu.draw.group('g1', { anchor = 'top', show = 'battle', y = 120, width = 600, height = 160, visible = true, fade = 0 })
ffxu.draw.group('g2', { anchor = 'top', show = 'battle', y = 360, width = 600, height = 160, visible = true, fade = 0 })
ffxu.draw.text('wm1', { group = 'g1', text = 'Final Form', font = 'cinzel', size = 54, letter_spacing = 14, align = 'center', watermark = true, visible = true, opacity = 0.28 })
ffxu.draw.text('wm2', { group = 'g2', text = 'Final Form', font = 'cinzel', size = 30, letter_spacing = 14, align = 'center', watermark = true, visible = true, opacity = 0.28 })
");
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm-pair").Running, Is.True, host.Find("wm-warm-pair").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);
            Assert.That(host.HudTexts.Count, Is.EqualTo(2));
            var a = host.HudTexts[0];
            var b = host.HudTexts[1];
            a.Opacity = 0f; b.Opacity = 0f; // declared with the battle, as boss-bars does; shown later

            double t = 1.0;
            TickFrames(view, ref t, 60, canvasW, canvasH);
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(2), "both words were drawn once, unseen");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(2), "each on a label of its own");
            Assert.That(view.WatermarkRingSetsMade, Is.EqualTo(2), "each with its ring of copies");

            // Shown: each first draw takes its own prepared label and makes nothing.
            a.Opacity = 0.28f; b.Opacity = 0.28f;
            TickFrames(view, ref t, 1, canvasW, canvasH);
            Assert.That(view.ActiveWatermarkLabelCountForTest("Final Form"), Is.EqualTo(2), "both words are drawn");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(2), "no first draw made a label");
            Assert.That(view.WatermarkRingSetsMade, Is.EqualTo(2), "nor a ring of copies");
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(2), "a word that is drawn is not prepared again");
            view.Dispose();
        }

        // A mod's reload makes new models. The label prepared for the old copy's word is not kept from the new copy's:
        // ten reloads make one label, not eleven (each is a container, a stroke and eight ring copies), and one font
        // asset; the asset goes when the view does.
        [Test]
        public void AReloadDoesNotKeepTheOldCopiesPreparedLabelFromTheNewCopy()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-reload", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-reload").Running, Is.True, host.Find("wm-reload").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);

            double t = 1.0;
            for (int reload = 0; reload <= 10; reload++)
            {
                if (reload > 0)
                {
                    var before = host.HudTexts[0];
                    var mod = host.Reload("wm-reload");
                    Assert.That(mod, Is.Not.Null);
                    Assert.That(mod.Running, Is.True, mod.Error);
                    Assert.That(host.HudTexts[0], Is.Not.SameAs(before), $"reload {reload}: the reload made a new model");
                }
                var wm = host.HudTexts[0];
                wm.Opacity = 0f; // declared with the battle; shown later
                int prepared = view.WatermarkLabelsPrepared;
                TickFrames(view, ref t, 40, canvasW, canvasH);
                Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(prepared + 1), $"reload {reload}: the new copy's word is prepared once");
                Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), $"reload {reload}: on the label the last copy left");
                Assert.That(ModFontRegistry.CachedWatermarkCount, Is.EqualTo(1), $"reload {reload}: one asset for the font");
            }
            view.Dispose();
            Assert.That(ModFontRegistry.CachedWatermarkCount, Is.Zero, "the asset goes when the view does");
        }

        // A watermark that counts (use_count = true) draws a number, never its text. The preparation drew a label for
        // that text: a frame of the blur's first draw and a label nothing draws. The digits a count draws are warmed
        // all the same; lane B521 (item 2) prepares the count's own label for its number.
        [Test]
        public void ACountWatermarkIsPreparedAsItsCountNeverItsTextAndItsDigitsAreWarmed()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-count", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 600, height = 160, visible = true, fade = 0 })
ffxu.draw.text('wm', { group = 'g', text = 'HP', font = 'cinzel', size = 54, use_count = true, count = 24000, watermark = true, visible = true, opacity = 0 })
");
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-count").Running, Is.True, host.Find("wm-count").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);
            var wm = host.HudTexts[0];
            Assert.That(wm.UseCount, Is.True, "the test mod's text counts");

            double t = 1.0;
            VisualElement countBox = null;
            for (int f = 0; f < 120 && countBox == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, canvasW, canvasH);
                if (view.WatermarkLabelsPrepared == 1)
                {
                    Assert.That(view.TryGetActiveLabelForTest("HP", true, out _, out _, out _), Is.False, "never for its text");
                    Assert.That(view.TryGetActiveLabelForTest("24,000", true, out _, out _, out countBox), Is.True, "for its count");
                }
            }
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "0123456789,"), Is.True, "the digits a count draws are warm");
            // Lane B521 (item 2): the count's own label is prepared for the number it draws, never for its text.
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "the count's label is prepared once, unseen");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "on a label of its own");
            Assert.That(countBox, Is.Not.Null, "prepared on its frame, and put away after");
            view.Dispose();
        }

        // A wait nobody held any more went on counting: a word drawn for real before its preparation, or gone, left the
        // gate armed, and once its patience had passed unseen the next watermark was prepared at once, on whatever frame,
        // however long. A wait lasts only while a word waits at the gate.
        [Test]
        public void AWaitNobodyHoldsIsDroppedAndTheNextWordWaitsAfresh()
        {
            const double slow = 33.3; // a 30 fps game is never quiet
            var gate = new WatermarkPrepareGate();
            for (int i = 0; i < WatermarkPrepareGate.QuietFrames; i++) gate.Note(slow);
            gate.Arm();
            for (int i = 0; i < WatermarkPrepareGate.PatienceFrames; i++) gate.Note(slow, waiting: true);
            Assert.That(gate.Open, Is.True, "a word that waits has its patience honoured");
            Assert.That(gate.Waited, Is.EqualTo(WatermarkPrepareGate.PatienceFrames));

            // That word was drawn for real instead, and no word has waited since: its wait is not the next word's.
            for (int i = 0; i < 5; i++) gate.Note(slow, waiting: false);
            Assert.That(gate.Waited, Is.Zero, "nobody waits");
            Assert.That(gate.Open, Is.False, "so the gate is closed again: the game is still slow");
            gate.Arm(); // another word, declared before it shows
            for (int i = 0; i < WatermarkPrepareGate.PatienceFrames - 1; i++) gate.Note(slow, waiting: true);
            Assert.That(gate.Open, Is.False, "it waits its whole patience");
            gate.Note(slow, waiting: true);
            Assert.That(gate.Open, Is.True, "and no longer than that");
            Assert.That(gate.Waited, Is.EqualTo(WatermarkPrepareGate.PatienceFrames));

            // Quiet frames open it sooner, as before, and a wait dropped early counts for nothing later.
            var early = new WatermarkPrepareGate();
            early.Arm();
            early.Note(slow, waiting: true);
            early.Note(slow, waiting: true);
            early.Note(slow, waiting: false); // drawn for real
            Assert.That(early.Waited, Is.Zero);
            early.Note(16.0, waiting: false);
            early.Note(16.0, waiting: false);
            Assert.That(early.Open, Is.False, "two quiet frames are not three");
            early.Note(16.0, waiting: false);
            Assert.That(early.Open, Is.True, "three quiet frames");
        }

        // The prepared frame draws the label at the prepare opacity, a quarter of one percent, and for that frame only:
        // the next frame puts it away.
        [Test]
        public void APreparedLabelIsDrawnOnceAtThePrepareOpacityThenPutAway()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm").Running, Is.True, host.Find("wm-warm").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1280f, canvasH = 720f;
            view.AttachForTest(root, canvasW, canvasH);
            var wm = host.HudTexts[0];
            wm.Opacity = 0f; // declared with the battle; shown later

            double t = 1.0;
            VisualElement container = null;
            for (int f = 0; f < 120 && container == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, canvasW, canvasH);
                if (view.WatermarkLabelsPrepared == 1)
                    Assert.That(view.TryGetActiveLabelForTest("Final Form", true, out _, out _, out container), Is.True,
                        "the frame that prepared the label holds it");
            }
            Assert.That(container, Is.Not.Null, "the watermark was prepared");
            Assert.That(ModHudView.WatermarkPrepareOpacity, Is.InRange(0.0021f, 0.003f),
                "above the HUD's cut-off for drawing a text at all (0.002), below a third of one percent");
            Assert.That(container.style.opacity.value, Is.EqualTo(ModHudView.WatermarkPrepareOpacity).Within(1e-6),
                "drawn at the prepare opacity");
            t += 1.0 / 60.0;
            view.TickDrawForTest(t, canvasW, canvasH);
            Assert.That(container.style.display.value, Is.EqualTo(DisplayStyle.None), "put away the next frame");
            view.Dispose();
        }

        // The slice stops at its budget with the clock read for every character, not once a frame: with a clock that moves
        // a millisecond at each read, a frame adds one character, however many remain; with one that stands still, the
        // first frame adds them all. And a character the font cannot take is tried once: no later frame asks again (each
        // retry would make a string for it), so a check of such a text allocates nothing.
        [Test]
        public void TheWarmUpReadsItsClockForEveryCharacterAndStopsAtItsBudget()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-clock", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-clock").Running, Is.True, host.Find("wm-clock").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Visible = false; // declared, not drawn
            long clock = 0, step = System.Diagnostics.Stopwatch.Frequency / 1000; // a millisecond a read
            ModHudView.WarmClockForTest = () => { clock += step; return clock; };
            try
            {
                // Past the 0.75 ms budget at the second character: one character a frame. (A frame of the view, whose
                // first step is the warm-up: it is the view that knows the mod's texts.)
                var perFrame = new List<int>();
                int added = 0, last;
                double t = 1.0;
                for (int f = 0; f < 60; f++)
                {
                    last = added;
                    t += 1.0 / 60.0;
                    view.TickDrawForTest(t, 1280f, 720f);
                    added = ModFontRegistry.WatermarkCharactersAddedByWarm;
                    perFrame.Add(added - last);
                }
                Assert.That(added, Is.InRange(15, 17), "the word's letters in both cases, and at most its space, are warm");
                Assert.That(perFrame.TrueForAll(v => v == 0 || v == 1), Is.True, "never a second character in a frame");
                Assert.That(perFrame.FindAll(v => v == 1).Count, Is.EqualTo(added),
                    "one character in each of the frames that added one, while the clock outpaces the budget");

                // A clock that stands still: nothing stops the frame before the last character.
                ModFontRegistry.ClearCache();
                step = 0;
                view.WarmWatermarkFonts();
                Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(added), "every character in one frame");

                // A character the font cannot take: asked for once, then never again.
                wm.Text = "中Form";
                for (int f = 0; f < 4; f++) view.WarmWatermarkFonts(); // the first asks for it; the last finds nothing to do
                Assert.That(ModFontRegistry.WatermarkCharacterReady("cinzel", '中'), Is.True, "nothing to warm for it now");
                if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++) view.WarmWatermarkFonts();
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0),
                    $"120 warm-up checks of a text with a character the font cannot take must allocate 0 bytes (allocated {alloc} B)");
            }
            finally { ModHudView.WarmClockForTest = null; view.Dispose(); }
        }

        [Test]
        public void UnderLayerPooledLabelRefreshesFillAndRingMetricsWhenSwitchingBetweenWatermarkAndNormal()
        {
            const string lua = @"
local mode = 0
ffxu.on('update', function()
  mode = mode + 1
  if mode == 1 then
    ffxu.draw.group('g', { anchor = 'top', show = 'battle', width = 600, height = 100, y = 100, visible = true, fade = 0 })
    ffxu.draw.text('wm', { group = 'g', text = 'FINAL FORM', font = 'cinzel', size = 30, letter_spacing = 0, align = 'left', x = 0, y = 40, color = 0xE0304E, watermark = true, opacity = 0.28, visible = true })
  elseif mode == 2 then
    ffxu.draw.update('wm', { visible = false })
    ffxu.draw.float('g', { value = 9999, kind = 'overkill', overkill_style = 0, scale = 1.0 })
  elseif mode == 3 then
    ffxu.draw.update('wm', { text = 'O', visible = true })
  end
end)";
            WriteMod("wm-reuse", 14, lua);
            var host = CreateHost(includeBundledBossBars: false);
            Assert.That(host.Find("wm-reuse").Running, Is.True, host.Find("wm-reuse").Error);
            var view = new ModHudView(host);
            var root = new VisualElement();
            const float canvasW = 1920f, canvasH = 1080f; // s = 1.0 so watermark size 30 == Look D OVERKILL WordPxTo (30)
            view.AttachForTest(root, canvasW, canvasH);
            SetBattleState(0u);

            // Step 1: allocate _underLabels[0] as a watermark (size=30, ls=0, align=left); pl.Fill is skipped & hidden.
            double t = 1.0;
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out _, out var wmFill, out _), Is.True);
            Assert.That(wmFill.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Step 2: hide watermark and trigger Look D OVERKILL (size=30, ls=0, align=left) -> 'O' reuses _underLabels[0].
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            AdvanceDraw(view, ref t, 1.0, canvasW, canvasH); // kt = 1.0s -> Look D OVERKILL letters active
            Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out var ovStroke, out var ovFill, out _), Is.True);
            Assert.That(ovFill.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out _, out _, out var ovBox), Is.True);
            AssertWatermarkFilter(ovBox, 30f, false, "OVERKILL letter on a reused watermark label");
            Assert.That(ovFill.style.fontSize.value.value, Is.EqualTo(ovStroke.style.fontSize.value.value).Within(0.05f),
                "reused underLayer PooledLabel switching watermark->normal must refresh pl.Fill fontSize even when size matches");
            Assert.That(ovFill.style.unityTextAlign.value, Is.EqualTo(ovStroke.style.unityTextAlign.value),
                "reused underLayer PooledLabel switching watermark->normal must refresh pl.Fill alignment");

            // Step 3: wait for OVERKILL float to expire, then reuse _underLabels[0] as a watermark with text='O' (matching Step 2's pl.Text).
            AdvanceDraw(view, ref t, 4.0, canvasW, canvasH);
            host.Fire(ModEvent.Update);
            view.TickDrawForTest(t, canvasW, canvasH);
            Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out var wmStroke2, out _, out _), Is.True);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("O", out var ringCopies), Is.True);
            Assert.That(wmStroke2.text, Is.EqualTo("O"));
            Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out _, out _, out var wmBox2), Is.True);
            AssertWatermarkFilter(wmBox2, 30f, true, "watermark again after OVERKILL");
            for (int ri = 0; ri < ringCopies.Length; ri++)
            {
                Assert.That(ringCopies[ri].text, Is.EqualTo("O"),
                    $"reused underLayer PooledLabel switching normal->watermark must refresh ring copy {ri} text (not keep stale 'FINAL FORM')");
            }

            view.Dispose();
        }

        // ---- 12b. Lane B491: the watermark's box is padded by its outer ring and shadow ---------------------------------

        // review B429 follow-up 2: the filtered element was sized to the word, and UI Toolkit's blur draws only what lies
        // inside its element, so the outer ring copies (7.5 px at 54 px text) and the 0.22 em shadow were trimmed at its
        // edge. The element is now the word's box grown by the ring and the shadow (one function, the computed rect).
        [Test]
        public void WatermarkBoxHoldsEveryRingCopyAndItsShadowAtEverySize()
        {
            const float at54 = HudHeraldStyle.WatermarkSize;
            foreach (float size in new[] { 20f, 30f, 36f, at54, 81f, 108f })
            {
                string at = $"{size:0} px text";
                float ring = HudHeraldStyle.WatermarkOuterRing * size / at54, blur = HudHeraldStyle.WatermarkBlurRadius(size);
                float pad = HudHeraldStyle.WatermarkBoxPad(size);
                Assert.That(pad, Is.GreaterThanOrEqualTo(ring + blur), at + ": the pad covers the outer ring and the shadow");

                // A word 300 x 54 px: the box is the word's, grown by the pad on every side, its corner up-left of the word's
                HudHeraldStyle.WatermarkBox(300f, 54f, 0f, size, out float p, out float x, out float y, out float w, out float h);
                Assert.That(p, Is.EqualTo(pad));
                Assert.That((x, y), Is.EqualTo((-pad, -pad)), at + ": the box starts the pad up and left of the word");
                Assert.That((w, h), Is.EqualTo((300f + 2f * pad, 54f + 2f * pad)), at + ": the word's box plus the pad each way");
                Assert.That(x + w, Is.EqualTo(300f + pad).Within(1e-3f), at + ": the word's right edge is the pad in from the box's");

                // Fractional sizes round up to whole pixels, as before
                HudHeraldStyle.WatermarkBox(301.3f, 69.12f, 0f, size, out _, out _, out _, out float fw, out float fh);
                Assert.That((fw, fh), Is.EqualTo((Mathf.Ceil(301.3f) + 2f * pad, Mathf.Ceil(69.12f) + 2f * pad)), at + ": whole pixels");

                // A max width cuts the word, not the pad; nothing (an empty measure) is still a box
                HudHeraldStyle.WatermarkBox(400f, 54f, 100f, size, out _, out float cx, out _, out float cw, out _);
                Assert.That((cx, cw), Is.EqualTo((-pad, 100f + 2f * pad)), at + ": cut at the max width");
                HudHeraldStyle.WatermarkBox(0f, 0f, 0f, size, out _, out _, out _, out float ew, out float eh);
                Assert.That((ew, eh), Is.EqualTo((1f + 2f * pad, 1f + 2f * pad)), at + ": a word with no measure");

                // Every one of the nine copies, with its shadow, is inside the box: wide and narrow words, all four canvas
                // scales (720, 810, 1080 and 1620 px) and twice that
                foreach (float wordW in new[] { 12f, 120.5f, 300f, 720f })
                    foreach (float wordH in new[] { size * 1.28f, size })
                    {
                        Assert.That(HudHeraldStyle.WatermarkBoxHolds(wordW, wordH, 0f, size), Is.True,
                            $"{at}: a {wordW:0.#} x {wordH:0.#} px word's copies and shadows lie inside the box");
                        Assert.That(HudHeraldStyle.WatermarkBoxHolds(wordW, wordH, 80f, size), Is.True,
                            $"{at}: ... with the word cut at a max width");
                    }
            }
        }

        // The same rect on the live view: the container that carries the blur filter is the word's box plus the pad, its
        // copies sit the pad in from its corner, the word itself is drawn where it was, and a pooled label that stops
        // being a watermark (an OVERKILL letter) has no pad left on it.
        [Test]
        public void WatermarkBoxOnTheViewIsPaddedAndTheWordStaysWhereItWas()
        {
            const string lua = @"
local mode = 0
ffxu.on('update', function()
  mode = mode + 1
  if mode == 1 then
    ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 100, width = 600, height = 100, visible = true, fade = 0 })
    ffxu.draw.text('wm', { group = 'g', text = 'FINAL FORM', font = 'cinzel', size = 30, letter_spacing = 2, align = 'center', x = 0, y = 40, color = 0xE0304E, watermark = true, opacity = 0.28, visible = true })
    ffxu.draw.text('plain', { group = 'g', text = 'FINAL FORM', font = 'cinzel', size = 30, letter_spacing = 2, align = 'center', x = 0, y = 40, color = 0xE0304E, opacity = 0.28, visible = true })
  elseif mode == 2 then
    ffxu.draw.update('wm', { visible = false })
    ffxu.draw.float('g', { value = 9999, kind = 'overkill', overkill_style = 0, scale = 1.0 })
  end
end)";
            WriteMod("wm-box", 14, lua);
            foreach (float h in new[] { 720f, 1080f })
            {
                float s = h / 1080f, w = h * 16f / 9f;
                string at = $" (canvas {w:0}x{h:0})";
                var host = CreateHost();
                Assert.That(host.Find("wm-box").Running, Is.True, host.Find("wm-box").Error);
                SetBattleState(0u);
                var view = new ModHudView(host);
                var root = new VisualElement();
                view.AttachForTest(root, w, h);
                double t = 1.0;
                host.Fire(ModEvent.Update);
                // the tick that syncs the new models places nothing: the next ones lay the words out
                for (int f = 0; f < 3; f++) { t += 1.0 / 60.0; view.TickDrawForTest(t, w, h); }

                Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: true, out var stroke, out _, out var box), Is.True, at);
                Assert.That(view.TryGetActiveWatermarkCopiesForTest("FINAL FORM", out var ringCopies), Is.True, at);
                float size = stroke.style.fontSize.value.value;
                Assert.That(size, Is.EqualTo(30f * s).Within(0.05f), at + ": the drawn size");
                float estW = HudGeom.EstimateTextWidth("FINAL FORM", size, 2f * s, true);
                float lineH = size * 1.28f;
                HudHeraldStyle.WatermarkBox(estW, lineH, 0f, size, out float pad, out float bx, out _, out float bw, out float bh);

                Assert.That(HudHeraldStyle.WatermarkBoxHolds(estW, lineH, 0f, size), Is.True, at);
                Assert.That(box.style.width.value.value, Is.EqualTo(bw).Within(0.01f), at + ": the filtered box is the word's width plus the pad each way");
                Assert.That(box.style.height.value.value, Is.EqualTo(bh).Within(0.01f), at + ": the filtered box is the line's height plus the pad each way");

                // The copies sit the pad in from the box's corner
                Assert.That(stroke.style.left.value.value, Is.EqualTo(pad).Within(0.01f), at + ": the centre copy");
                Assert.That(stroke.style.top.value.value, Is.EqualTo(pad).Within(0.01f), at + ": the centre copy");
                for (int ri = 0; ri < ringCopies.Length; ri++)
                {
                    HudHeraldStyle.WatermarkRingCopy(ri, size, out float ox, out float oy, out _);
                    Assert.That(ringCopies[ri].style.left.value.value, Is.EqualTo(pad + ox).Within(0.05f), at + $": ring copy {ri}");
                    Assert.That(ringCopies[ri].style.top.value.value, Is.EqualTo(pad + oy).Within(0.05f), at + $": ring copy {ri}");
                }

                // The word is drawn where it was: the box is moved up-left by the pad, so the word (a copy plus its inset)
                // starts exactly where the same word as an ordinary label does, and the box holds all the ink
                Assert.That(view.TryGetActiveLabelForTest("FINAL FORM", underLayer: false, out _, out _, out var plainBox), Is.True, at + ": the same word as an ordinary label");
                Assert.That(plainBox.style.width.keyword, Is.EqualTo(StyleKeyword.Null), at + ": an ordinary label's box is auto");
                Assert.That(box.style.translate.value.x.value + pad, Is.EqualTo(plainBox.style.translate.value.x.value).Within(0.05f),
                    at + ": the word still starts where it did");
                Assert.That(box.style.translate.value.y.value + pad, Is.EqualTo(plainBox.style.translate.value.y.value).Within(0.05f),
                    at + ": and at the same height");
                Assert.That(box.style.translate.value.x.value, Is.EqualTo(plainBox.style.translate.value.x.value + bx).Within(0.05f),
                    at + ": the box is the pad left of the word");
                Assert.That(box.style.translate.value.x.value + box.style.width.value.value,
                    Is.EqualTo(plainBox.style.translate.value.x.value + Mathf.Ceil(estW) + pad).Within(0.06f),
                    at + ": and the pad follows the word's right edge (the box is whole pixels wide)");

                // Step 2: the pooled label is reused for an OVERKILL letter: no pad left on it, the letter where it was
                host.Fire(ModEvent.Update);
                view.TickDrawForTest(t, w, h);
                AdvanceDraw(view, ref t, 1.0, w, h);
                Assert.That(view.TryGetActiveLabelForTest("O", underLayer: true, out var ovStroke, out var ovFill, out var ovBox), Is.True, at);
                Assert.That(ovStroke.style.left.keyword, Is.EqualTo(StyleKeyword.Null).Or.EqualTo(StyleKeyword.Auto).Or.EqualTo(StyleKeyword.Undefined), at + ": no inset left on a reused label");
                Assert.That(ovStroke.style.top.keyword, Is.EqualTo(StyleKeyword.Null).Or.EqualTo(StyleKeyword.Auto).Or.EqualTo(StyleKeyword.Undefined), at + ": no inset left on a reused label");
                AssertWatermarkFilter(ovBox, 30f * s, false, "OVERKILL letter on a reused watermark label" + at);
                view.Dispose();
            }
        }

        // ---- Lane B521 (watermark-nits): the B494 review's follow-ups 1-6 -------------------------------------------

        // Item 1, its review: the player's attach (Attach) on a root the test gives, in a real panel. While the view's
        // layer is still in its panel nothing is built again; when the document goes (the layer leaves its panel) the
        // next attach builds the layers again under the new root, under the game's UI, and the word is prepared again
        // on a label of the new layers. The lookup of the live document (FindHudRoot) is the only part of Attach that
        // needs a live Ui, and the only one this does not run.
        [Test]
        public void AReattachedViewBuildsItsLayersAgainAndPreparesItsWatermarksAgain()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm").Running, Is.True, host.Find("wm-warm").Error);
            var view = new ModHudView(host);
            var firstRoot = new VisualElement();
            view.AttachForTest(firstRoot, 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Opacity = 0f; // declared with the battle; shown later
            double t = 1.0;
            TickFrames(view, ref t, 60, 1280f, 720f);
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "prepared on the first layers");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1));

            using (var document = new FFXU.Tests.ModdingTests.ToastPanel())
            using (var rebuilt = new FFXU.Tests.ModdingTests.ToastPanel())
            {
                var safeArea = new VisualElement { name = FFXU.Runtime.UI.SafeArea.Name };
                document.Root.Add(safeArea); // the game's UI tier: above every mod layer

                // Attached to the live document, as Tick is on each of its frames.
                Assert.That(view.ReattachForTest(document.Root), Is.True, "attached");
                var layer = view.RootLayerForTest;
                Assert.That(layer.panel, Is.Not.Null, "the layer is in a panel, as in the player while its document lives");
                Assert.That(document.Root.IndexOf(safeArea), Is.GreaterThan(document.Root.IndexOf(layer)),
                    "under the game's UI, as Attach puts it");
                Assert.That(firstRoot.childCount, Is.Zero, "the first layers went with their root");
                TickFrames(view, ref t, 60, 1280f, 720f);
                int prepared = view.WatermarkLabelsPrepared, made = view.WatermarkLabelsMade;
                Assert.That(prepared, Is.EqualTo(2), "prepared again on the new layers");
                Assert.That(made, Is.EqualTo(2), "on a label of them");

                // Still attached: the next frame's attach builds nothing and moves nothing.
                Assert.That(view.ReattachForTest(document.Root), Is.True, "still attached");
                Assert.That(view.RootLayerForTest, Is.SameAs(layer), "the same layers");
                Assert.That(document.Root.childCount, Is.EqualTo(2), "nothing was added to the document");
                TickFrames(view, ref t, 10, 1280f, 720f);
                Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(prepared), "and nothing was prepared again");

                // The document is rebuilt: the layer's panel goes with the old one.
                document.Root.Remove(layer);
                Assert.That(layer.panel, Is.Null, "the layer is in no panel now");
                var secondSafeArea = new VisualElement { name = FFXU.Runtime.UI.SafeArea.Name };
                rebuilt.Root.Add(secondSafeArea);
                Assert.That(view.ReattachForTest(rebuilt.Root), Is.True, "attached to the new document");
                var second = view.RootLayerForTest;
                Assert.That(second, Is.Not.SameAs(layer), "the layers are built again");
                Assert.That(second.panel, Is.Not.Null, "in a panel again");
                Assert.That(rebuilt.Root.IndexOf(secondSafeArea), Is.GreaterThan(rebuilt.Root.IndexOf(second)),
                    "under the game's UI again");
                Assert.That(document.Root.childCount, Is.EqualTo(1), "the old document keeps only its own child");
                TickFrames(view, ref t, 60, 1280f, 720f);
                Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(prepared + 1), "prepared again after the document was rebuilt");
                Assert.That(view.WatermarkLabelsMade, Is.EqualTo(made + 1), "on a label of the new layers");

                // Shown: its first draw takes that label, in the new layers, and makes nothing.
                wm.Opacity = 0.28f;
                TickFrames(view, ref t, 1, 1280f, 720f);
                Assert.That(view.TryGetActiveLabelForTest("Final Form", true, out _, out _, out var box), Is.True, "the watermark is drawn");
                Assert.That(Under(box, second), Is.True, "on a label of the new layers");
                Assert.That(view.WatermarkLabelsMade, Is.EqualTo(made + 1), "no first draw made a label");
                view.Dispose();
            }
            view.Dispose();
        }

        // Item 2: a watermark that counts gets a prepared label too, for the number it draws ("24,000"), never for its
        // text. Its digits are already warm (WarmCountChars).
        [Test]
        public void ACountWatermarkGetsItsCountLabelPrepared()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-count", 14, CountWatermarkMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-count").Running, Is.True, host.Find("wm-count").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            Assert.That(wm.UseCount, Is.True, "the test mod's text counts");

            double t = 1.0;
            VisualElement box = null;
            for (int f = 0; f < 120 && box == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, 1280f, 720f);
                if (view.WatermarkLabelsPrepared == 1)
                {
                    Assert.That(view.TryGetActiveLabelForTest("HP", true, out _, out _, out _), Is.False, "never for its text");
                    Assert.That(view.TryGetActiveLabelForTest("24,000", true, out _, out _, out box), Is.True, "for its count");
                }
            }
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "the count's label is prepared once, unseen");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "on a label of its own");
            Assert.That(box, Is.Not.Null, "the label the preparation drew once");
            Assert.That(box.style.opacity.value, Is.EqualTo(ModHudView.WatermarkPrepareOpacity).Within(1e-6),
                "drawn at the prepare opacity");

            // Shown: its first draw takes that label and makes nothing.
            wm.Opacity = 0.28f;
            TickFrames(view, ref t, 1, 1280f, 720f);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("24,000", out _), Is.True, "the count is drawn");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "no first draw made a label");
            view.Dispose();
        }

        // Item 2, its review: the label is prepared for the count the mod declares. While the word stays hidden and its
        // count changes (a boss loses HP before its number is shown), each new number is prepared on that same label;
        // and when the word first shows a number that was not prepared, its first draw still takes the label: the
        // number changes on it, and nothing is made on the visible frame.
        [Test]
        public void ACountWatermarkWhoseCountChangedIsStillFirstDrawnOnItsPreparedLabel()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-count", 14, CountWatermarkMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-count").Running, Is.True, host.Find("wm-count").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];

            double t = 1.0;
            VisualElement box = null;
            for (int f = 0; f < 120 && box == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, 1280f, 720f);
                if (view.WatermarkLabelsPrepared == 1)
                    Assert.That(view.TryGetActiveLabelForTest("24,000", true, out _, out _, out box), Is.True, "prepared for 24,000");
            }
            Assert.That(box, Is.Not.Null, "prepared once");

            // Hidden still, the count changes: prepared again for the new number, on the same label.
            wm.CountTarget = 23980;
            VisualElement again = null;
            for (int f = 0; f < 120 && again == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, 1280f, 720f);
                if (view.WatermarkLabelsPrepared == 2)
                    Assert.That(view.TryGetActiveLabelForTest("23,980", true, out _, out _, out again), Is.True, "prepared for 23,980");
            }
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(2), "once more for the new number");
            Assert.That(again, Is.SameAs(box), "on the label the word already has");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "no second label");

            // Shown with a number nobody prepared: its first draw takes that label and makes nothing.
            wm.CountTarget = 23005;
            wm.Opacity = 0.28f;
            TickFrames(view, ref t, 1, 1280f, 720f);
            Assert.That(view.TryGetActiveLabelForTest("23,005", true, out _, out _, out var drawn), Is.True, "the count is drawn");
            Assert.That(drawn, Is.SameAs(box), "on the prepared label");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "no first draw made a label");
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(2), "a word that is drawn is never prepared");
            view.Dispose();
        }

        // Item 4: a watermark with a suffix is drawn left of its suffix; its preparation must place it there too, so
        // the first real draw does not move it.
        [Test]
        public void AWatermarkWithASuffixIsPreparedWhereItIsDrawn()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-suffix", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-suffix").Running, Is.True, host.Find("wm-suffix").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Opacity = 0f;
            wm.Suffix = " / 33,000";
            wm.SuffixSize = 30f;

            double t = 1.0;
            VisualElement box = null;
            for (int f = 0; f < 120 && box == null; f++)
            {
                t += 1.0 / 60.0;
                view.TickDrawForTest(t, 1280f, 720f);
                if (view.WatermarkLabelsPrepared == 1)
                    Assert.That(view.TryGetActiveLabelForTest("Final Form", true, out _, out _, out box), Is.True, "a prepared label");
            }
            Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "prepared once");
            Assert.That(box, Is.Not.Null);
            float prepTx = box.style.translate.value.x.value;

            // Shown: the first real draw puts the label where the preparation did.
            wm.Opacity = 0.28f;
            TickFrames(view, ref t, 1, 1280f, 720f);
            Assert.That(view.TryGetActiveLabelForTest(" / 33,000", false, out _, out _, out _), Is.True,
                "the suffix is drawn too: the word's x is its left-of-the-suffix one");
            Assert.That(view.TryGetActiveLabelForTest("Final Form", true, out _, out _, out var drawn), Is.True, "the watermark is drawn");
            float drawTx = drawn.style.translate.value.x.value;
            Assert.That(drawTx, Is.EqualTo(prepTx).Within(0.01f), "the first real draw does not move the label");
            Assert.That(view.WatermarkLabelsMade, Is.EqualTo(1), "no first draw made a label");
            view.Dispose();
        }

        // Item 3: the probes and the watermark's log lines are diagnostics, behind --watermark-probe: off by default,
        // on with the flag, read from the player's command line as --no-watermark-prepare is. Without it a watermark's
        // warm-up, preparation and first draw write nothing to the log. (The recorders themselves start in play mode
        // only: that half is the player's, shown by a run with the flag.)
        [Test]
        public void TheWatermarkDiagnosticsComeOnlyWithTheProbeFlag()
        {
            Assert.That(ModHudView.WatermarkProbeFlag, Is.EqualTo("watermark-probe"));
            Assert.That(FFXU.Runtime.GameSettings.HasFlag(new[] { "FFXU", "--watermark-probe", "--mods" }, ModHudView.WatermarkProbeFlag), Is.True,
                "--watermark-probe on the command line turns the diagnostics on");
            Assert.That(FFXU.Runtime.GameSettings.HasFlag(new[] { "FFXU", "--watermark-probes", "--no-watermark-prepare" }, ModHudView.WatermarkProbeFlag),
                Is.False, "another flag does not");
            Assert.That(ModHudView.WatermarkProbeEnabled, Is.False, "off by default: no such flag on the editor's command line");

            var lines = new List<string>();
            Application.LogCallback take = (message, trace, type) => lines.Add(message);
            ModHudView view = null;
            Application.logMessageReceived += take;
            try
            {
                ModFontRegistry.ClearCache();
                WriteMod("wm-quiet", 14, WatermarkWarmMod);
                SetBattleState(0u);
                var host = CreateHost();
                Assert.That(host.Find("wm-quiet").Running, Is.True, host.Find("wm-quiet").Error);
                view = new ModHudView(host);
                view.AttachForTest(new VisualElement(), 1280f, 720f);
                var wm = host.HudTexts[0];
                wm.Opacity = 0f;
                double t = 1.0;
                TickFrames(view, ref t, 60, 1280f, 720f); // the warm-up, then the preparation
                Assert.That(view.WatermarkLabelsPrepared, Is.EqualTo(1), "the warm-up and the preparation ran");
                wm.Opacity = 0.28f;
                TickFrames(view, ref t, 40, 1280f, 720f); // the first real draw, and the frames a probe would report on
                Assert.That(view.TryGetActiveWatermarkCopiesForTest("Final Form", out _), Is.True, "the watermark is drawn");
            }
            finally
            {
                Application.logMessageReceived -= take;
                view?.Dispose();
            }
            Assert.That(lines.FindAll(l => l != null && l.Contains("ffx mod-hud")), Is.Empty,
                "no warm-up report and no probe line without the flag (got: " + string.Join(" | ", lines) + ")");
        }

        // The report's follow-up (a): with the probes off the warm-up's report never ran, so a warm-up that had gone
        // quiet kept its font's name and its busy mark for the view's life (bounded by the fonts a mod names: not a
        // leak that grows, but kept). It is let go when the warm-up goes quiet, and by Dispose while one is under way.
        [Test]
        public void AWarmUpThatHasGoneQuietKeepsNoFontBehind()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-hold", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-hold").Running, Is.True, host.Find("wm-hold").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Visible = false; // declared, not drawn

            double t = 1.0;
            TickFrames(view, ref t, 60, 1280f, 720f);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True, "the word is warm");
            Assert.That(view.WarmFontsHeldForTest, Is.Zero, "nothing is kept once the warm-up has gone quiet");

            // Another font's warm-up, cut short by the view's end: the frame it starts holds the font, the next lets it go.
            wm.Font = "barlow";
            wm.Text = "Later Words";
            view.WarmWatermarkFonts();
            Assert.That(view.WarmFontsHeldForTest, Is.EqualTo(1), "held while the warm-up is under way");
            int calls = 1; // a call adds what fits in one frame's budget (WatermarkWarmBudgetMs), then finds nothing left
            while (view.WarmFontsHeldForTest != 0 && calls < 400)
            {
                view.WarmWatermarkFonts();
                calls++;
            }
            Assert.That(view.WarmFontsHeldForTest, Is.Zero, "let go once it has gone quiet (" + calls + " calls)");

            wm.Font = "lato";
            wm.Text = "Cut Short";
            view.WarmWatermarkFonts();
            Assert.That(view.WarmFontsHeldForTest, Is.EqualTo(1), "under way again");
            view.Dispose();
            Assert.That(view.WarmFontsHeldForTest, Is.Zero, "Dispose lets go of a warm-up that never went quiet");
        }

        // Item 5: the gate's patience is bounded by frames since a word first asked, even if it asks on and off in a
        // game that never has three quiet frames.
        [Test]
        public void TheGatesPatienceIsBoundedSinceTheFirstAsk()
        {
            const double slow = 33.3; // a 30 fps game is never quiet
            var gate = new WatermarkPrepareGate();
            for (int i = 0; i < WatermarkPrepareGate.QuietFrames; i++) gate.Note(slow, waiting: false);
            gate.Arm(); // a word asks
            Assert.That(gate.Waited, Is.EqualTo(0));
            for (int i = 0; i < WatermarkPrepareGate.PatienceFrames; i++)
            {
                // It asks on and off: every other frame nobody waits. The bound still runs from its first ask.
                gate.Note(slow, waiting: i % 2 == 0);
                if (i < WatermarkPrepareGate.PatienceFrames - 1)
                    Assert.That(gate.Open, Is.False, $"still waiting on frame {i}");
                gate.Arm(); // the word asks again, as PrepareWatermarkLabel does each frame it waits
            }
            Assert.That(gate.Open, Is.True, "open once the frames since the first ask reach the bound, though it asked only half the frames");
            Assert.That(gate.Waited, Is.Zero, "nobody waits on the last frame; the bound is on the age, not the asking count");
        }

        // Item 5, its review: a word that stops asking (drawn for real, or gone) for three frames drops the gate's age,
        // as B494's fix 2 dropped its count, so the next word waits its own patience; one that asks on and off with
        // gaps of a frame keeps it.
        [Test]
        public void AWordThatStopsAskingForThreeFramesDropsTheGateSAge()
        {
            const double slow = 33.3;
            int patience = WatermarkPrepareGate.PatienceFrames;
            var gate = new WatermarkPrepareGate();
            for (int i = 0; i < WatermarkPrepareGate.QuietFrames; i++) gate.Note(slow, waiting: false);

            // A word asks for 60 long frames, then is gone for three: its age goes with it.
            gate.Arm();
            for (int i = 0; i < 60; i++) { gate.Note(slow, waiting: true); gate.Arm(); }
            for (int i = 0; i < 3; i++) gate.Note(slow, waiting: false);
            // The next word waits from zero: not open before its own 90 frames.
            gate.Arm();
            for (int i = 0; i < patience - 1; i++)
            {
                gate.Note(slow, waiting: true);
                Assert.That(gate.Open, Is.False, $"the next word still waits on frame {i} (the last word's 63 were not carried over)");
                gate.Arm();
            }
            gate.Note(slow, waiting: true);
            Assert.That(gate.Open, Is.True, "open on its own 90th frame");
            gate.Disarm();

            // Gone for two frames only (it asks on and off): the age is kept, so it opens 28 frames after it asks again
            // (60 asked + 2 silent + 28), not 90.
            gate.Arm();
            for (int i = 0; i < 60; i++) { gate.Note(slow, waiting: true); gate.Arm(); }
            gate.Note(slow, waiting: false);
            gate.Note(slow, waiting: false);
            gate.Arm();
            int asked = 0;
            while (!gate.Open)
            {
                gate.Note(slow, waiting: true);
                asked++;
                Assert.That(asked, Is.LessThan(patience), "not a full patience: the 62 frames before the gap are still counted");
                gate.Arm();
            }
            Assert.That(asked, Is.EqualTo(patience - 62), "60 asked and 2 silent frames were kept: open on the 90th frame since its first ask");
        }

        // Item 6: once a text is warm, the per-frame scan of it stops: a warm text's frame asks for no table lookup.
        // (Asserted through the view's per-text warm flag.)
        [Test]
        public void AWarmWatermarkTextIsNotScannedAgain()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-warm", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-warm").Running, Is.True, host.Find("wm-warm").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Visible = false; // declared, not drawn

            double t = 1.0;
            TickFrames(view, ref t, 60, 1280f, 720f);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True, "the word is warm");
            Assert.That(view.WatermarkWarmScansForTest, Is.GreaterThan(0L), "the scan ran while warming");
            long scans = view.WatermarkWarmScansForTest;
            TickFrames(view, ref t, 120, 1280f, 720f);
            Assert.That(view.WatermarkWarmScansForTest, Is.EqualTo(scans), "a warm text is not scanned again");

            // A new text on the same font is scanned until warm, then not again.
            wm.Text = "Final Shape";
            TickFrames(view, ref t, 120, 1280f, 720f);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL SHAPE"), Is.True, "the new text is warm");
            scans = view.WatermarkWarmScansForTest;
            TickFrames(view, ref t, 120, 1280f, 720f);
            Assert.That(view.WatermarkWarmScansForTest, Is.EqualTo(scans), "and then not again");
            view.Dispose();
        }

        // Item 6, its review: the flag is keyed to the font cache's generation. The game's UI clears that cache when
        // it goes (Ui): the assets are new and have no character, so a text is scanned and warmed again. A flag kept
        // across that would leave every draw of the word to add its glyphs itself, on the frame the word is placed.
        [Test]
        public void AWarmTextIsWarmedAgainOnceTheFontCacheIsCleared()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-agen", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-agen").Running, Is.True, host.Find("wm-agen").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Visible = false; // declared, not drawn

            double t = 1.0;
            TickFrames(view, ref t, 60, 1280f, 720f);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True, "the word is warm");
            int added = ModFontRegistry.WatermarkCharactersAddedByWarm;
            Assert.That(added, Is.GreaterThan(0));
            long scans = view.WatermarkWarmScansForTest;
            int generation = ModFontRegistry.WatermarkWarmGeneration;

            ModFontRegistry.ClearCache();
            Assert.That(ModFontRegistry.WatermarkWarmGeneration, Is.EqualTo(generation + 1), "a cleared cache is a new generation");
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.False, "the new asset has no character of the word");
            TickFrames(view, ref t, 60, 1280f, 720f);
            Assert.That(ModFontRegistry.WatermarkHasCharacters("cinzel", "FINAL FORM"), Is.True, "warmed again");
            Assert.That(view.WatermarkWarmScansForTest, Is.GreaterThan(scans), "scanned again");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedByWarm, Is.EqualTo(added), "the same characters, on the new asset");
            scans = view.WatermarkWarmScansForTest;
            TickFrames(view, ref t, 120, 1280f, 720f);
            Assert.That(view.WatermarkWarmScansForTest, Is.EqualTo(scans), "and then not again");

            // A draw after it finds every glyph in place.
            wm.Visible = true;
            wm.Opacity = 0.28f;
            TickFrames(view, ref t, 1, 1280f, 720f);
            Assert.That(view.TryGetActiveWatermarkCopiesForTest("Final Form", out _), Is.True, "the watermark is drawn");
            Assert.That(ModFontRegistry.WatermarkCharactersAddedOnDraw, Is.Zero, "no draw had to add a glyph");
            view.Dispose();
        }

        // The new per-frame paths allocate nothing (lane B133's counter): a declared watermark that is warm costs 0 B
        // on a frame of the warm-up's check (the flag ends the scan B494 measured), and the gate's note and arm, asked
        // on and off for longer than its patience, 0 B a frame.
        [Test]
        public void AWarmWatermarkFlagAndTheGateAllocateNothingPerFrame()
        {
            ModFontRegistry.ClearCache();
            WriteMod("wm-alloc", 14, WatermarkWarmMod);
            SetBattleState(0u);
            var host = CreateHost();
            Assert.That(host.Find("wm-alloc").Running, Is.True, host.Find("wm-alloc").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), 1280f, 720f);
            var wm = host.HudTexts[0];
            wm.Visible = false; // declared, not drawn
            try
            {
                if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
                double t = 1.0;
                TickFrames(view, ref t, 60, 1280f, 720f);
                long scans = view.WatermarkWarmScansForTest;
                TickFrames(view, ref t, 10, 1280f, 720f);
                Assert.That(view.WatermarkWarmScansForTest, Is.EqualTo(scans), "warm: the flag ends the scan");

                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++) view.WarmWatermarkFonts();
                    return AllocCounter.Since(before);
                });
                Assert.That(alloc, Is.EqualTo(0),
                    $"120 warm-up checks of a warm watermark text must allocate 0 bytes (allocated {alloc} B)");

                var gate = new WatermarkPrepareGate();
                long gateAlloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < WatermarkPrepareGate.PatienceFrames * 4; f++)
                    {
                        gate.Note(33.3, f % 2 == 0);
                        if (gate.Open) gate.Disarm();
                        else gate.Arm();
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(gateAlloc, Is.EqualTo(0),
                    $"the gate's note, arm and disarm over four patiences must allocate 0 bytes (allocated {gateAlloc} B)");
            }
            finally { view.Dispose(); }
        }

        private const string CountWatermarkMod = @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 600, height = 160, visible = true, fade = 0 })
ffxu.draw.text('wm', { group = 'g', text = 'HP', font = 'cinzel', size = 54, use_count = true, count = 24000, watermark = true, visible = true, opacity = 0 })
";

        private static bool Under(VisualElement e, VisualElement root)
        {
            for (var v = e; v != null; v = v.parent)
                if (v == root) return true;
            return false;
        }

        // ---- 13. Lane B429: long plate names squeeze, then the plate widens; never an ellipsis ---------------------

        // The name's drawn right edge (its left + its width x its squeeze) against the HP number's left edge, and its
        // scale against what the plate's drawers ask for: Fit of the name's width in its room (PlateNameRoom, as each
        // plate kind lays it out). tooWide: the name is too wide for its room (so it is squeezed) or fits (untouched).
        // maxText is what the plate draws beside its HP number: the slash-max (' / 2,000').
        private static ModHudPlate Plate(ModHudPlateStyle style, float width, float height, float nameSize, float hpSize,
            bool showMax = false) =>
            new ModHudPlate { Style = style, Width = width, Height = height, NameSize = nameSize, HpSize = hpSize, ShowName = true, ShowHp = true, ShowMaxHp = showMax };

        private static void AssertNameClearOfHp(ModHudView view, ModHudPlate p, string name, string hp, string maxText,
            float s, string what, bool? tooWide)
        {
            float nameSize = Mathf.Max(10f, p.NameSize * s);
            float ls = p.Style == ModHudPlateStyle.CoBoss ? 1.6f * s
                : p.Style == ModHudPlateStyle.Ink ? HudHeraldStyle.FiendNameLetterSpacing * s : 0.5f * s;
            float nameW = HudGeom.EstimateTextWidth(name, nameSize, ls, true);
            float room = ModHudView.PlateNameRoom(p, name, hp, p.Width * s, s, out float roomNameW, maxText);
            Assert.That(roomNameW, Is.EqualTo(nameW).Within(0.01f), what + ": the room is measured against the name's own width");
            if (p.Style == ModHudPlateStyle.CoBoss) room = Mathf.Max(8f * s, room);
            HudNameFit.Fit(nameW, room, out float esx, out float esy);
            TestContext.WriteLine($"{what}: name {nameW:F1} px in {room:F1} px, fit {esx:F3} x {esy:F3}");
            if (tooWide == true) Assert.That(esx, Is.LessThan(1f - 1e-3f), what + ": the name is too wide for its room");
            if (tooWide == false) Assert.That(esx, Is.EqualTo(1f), what + ": the name fits its room");

            Assert.That(view.TryGetActiveLabelForTest(name, false, out _, out var fill, out var box), Is.True, what + ": name drawn");
            Assert.That(fill.style.textOverflow.value, Is.Not.EqualTo(TextOverflow.Ellipsis), what + ": the name is never cut with an ellipsis");
            Assert.That(fill.style.overflow.value, Is.EqualTo(Overflow.Visible), what + ": the name is never clipped");
            float sx = box.style.scale.value.value.x, sy = box.style.scale.value.value.y;
            Assert.That(float.IsFinite(sx) && float.IsFinite(sy), Is.True, what + $": the name's scale is finite ({sx}, {sy})");
            Assert.That(sx / sy, Is.GreaterThanOrEqualTo(HudNameFit.FloorSqueeze - 1e-4f), what + ": letters squeezed no narrower than the floor");
            Assert.That(sx, Is.LessThanOrEqualTo(1f + 1e-4f), what + ": a name is never stretched wider");
            Assert.That(sy, Is.LessThanOrEqualTo(1f + 1e-4f), what + ": a name is never stretched taller");
            Assert.That(sx, Is.EqualTo(esx).Within(2e-3f), what + $": squeezed as the drawers fit it ({sx} for {esx})");
            Assert.That(sy, Is.EqualTo(esy).Within(2e-3f), what + $": shrunk as the drawers fit it ({sy} for {esy})");
            float nameRight = box.style.translate.value.x.value + nameW * sx;
            Assert.That(view.TryGetActiveLabelForTest(hp, false, out _, out _, out var hpBox), Is.True, what + ": HP drawn");
            Assert.That(nameRight, Is.LessThanOrEqualTo(hpBox.style.translate.value.x.value + 0.5f),
                what + ": the whole name ends before the HP number starts");
        }

        private static void AssertHpDrawn(ModHudView view, string hp, string what)
        {
            Assert.That(view.TryGetActiveLabelForTest(hp, false, out _, out _, out _), Is.True, what + ": HP drawn");
        }

        [Test]
        public void LongPlateNamesSqueezeAndAreNeverCut()
        {
            // The owner's omeg00 report: "BLACK ELEMENT…" on ink plates at 720p. Every plate kind, long names, fixed
            // layout (helpers, co-bosses): the name squeezes to fit and is never cut.
            WriteMod("names", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 200, width = 1100, height = 120, visible = true })
ffxu.draw.plate('ink1', { group = 'g', style = 'ink', x = 0, y = 0, width = 200, height = 26, name = 'Black Element', hp = 7600, max_hp = 7600, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('ink2', { group = 'g', style = 'ink', x = 0, y = 40, width = 220, height = 28, name = 'Sinspawn Gragagas', hp = 36000, max_hp = 36000, value = 1, name_size = 14, hp_size = 17 })
ffxu.draw.plate('tile1', { group = 'g', style = 'tile', x = 260, y = 0, width = 200, height = 26, name = 'Greater Sandworm', hp = 5400, max_hp = 5400, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('co1', { group = 'g', style = 'co_boss', x = 520, y = 0, width = 400, height = 50, name = 'Sinspawn Echuilles', hp = 2000, max_hp = 2000, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
");
            var host = CreateHost();
            Assert.That(host.Find("names").Running, Is.True, host.Find("names").Error);
            SetBattleState(0u);
            var view = new ModHudView(host);
            const float w = 1280f, h = 720f;
            float s = h / 1080f;
            view.AttachForTest(new VisualElement(), w, h);
            double t = 1.0;
            view.TickDrawForTest(t, w, h);
            AdvanceDraw(view, ref t, 1.0, w, h);

            AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), "BLACK ELEMENT", "7,600", null, s, "ink, Black Element", null);
            AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 220f, 28f, 14f, 17f), "SINSPAWN GRAGAGAS", "36,000", null, s, "ink helper, Sinspawn Gragagas", null);
            AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Tile, 200f, 26f, 12.5f, 14.5f), "GREATER SANDWORM", "5,400", null, s, "tile, Greater Sandworm", null);
            AssertNameClearOfHp(view, Plate(ModHudPlateStyle.CoBoss, 400f, 50f, 17f, 19f, true), "SINSPAWN ECHUILLES", "2,000", " / 2,000", s, "co-boss, Sinspawn Echuilles", null);
            view.Dispose();
        }

        // review B429: the picture test above ran at 720p only. The plate drawers at 720p, UI 75 % (an 810 px canvas),
        // 1080p and UI 150 % (a 1620 px canvas), with a short name, an empty one and a very long one on every plate kind.
        [Test]
        public void PlateNamesShortEmptyAndVeryLongFitAtEveryUiScale()
        {
            // Fixed layouts (helpers, co-bosses): the plates keep their width. Names and HP values differ, so every label
            // is found alone.
            WriteMod("scales", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 1100, height = 180, visible = true })
ffxu.draw.plate('ink_short', { group = 'g', style = 'ink', x = 0, y = 0, width = 200, height = 26, name = 'Dingo', hp = 170, max_hp = 170, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('ink_empty', { group = 'g', style = 'ink', x = 0, y = 40, width = 200, height = 26, name = '', hp = 800, max_hp = 800, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('ink_long', { group = 'g', style = 'ink', x = 0, y = 80, width = 200, height = 26, name = 'Sinspawn Geneaux Tentacle West', hp = 7600, max_hp = 7600, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('tile_short', { group = 'g', style = 'tile', x = 260, y = 0, width = 200, height = 26, name = 'Water Flan', hp = 171, max_hp = 171, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('tile_empty', { group = 'g', style = 'tile', x = 260, y = 40, width = 200, height = 26, name = '', hp = 801, max_hp = 801, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('tile_long', { group = 'g', style = 'tile', x = 260, y = 80, width = 200, height = 26, name = 'Master Tonberry Guardian King', hp = 5400, max_hp = 5400, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('co_short', { group = 'g', style = 'co_boss', x = 520, y = 0, width = 400, height = 50, name = 'Bomb', hp = 173, max_hp = 173, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
ffxu.draw.plate('co_empty', { group = 'g', style = 'co_boss', x = 520, y = 60, width = 400, height = 50, name = '', hp = 803, max_hp = 803, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
ffxu.draw.plate('co_long', { group = 'g', style = 'co_boss', x = 520, y = 120, width = 400, height = 50, name = 'Sinspawn Echuilles Geneaux Flux', hp = 2000, max_hp = 2000, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
");
            foreach (float h in new[] { 720f, 810f, 1080f, 1620f })
            {
                float s = h / 1080f, w = h * 16f / 9f;
                string at = $" (canvas {w:0}x{h:0})";
                var host = CreateHost();
                Assert.That(host.Find("scales").Running, Is.True, host.Find("scales").Error);
                SetBattleState(0u);
                var view = new ModHudView(host);
                view.AttachForTest(new VisualElement(), w, h);
                double t = 1.0;
                view.TickDrawForTest(t, w, h);
                AdvanceDraw(view, ref t, 1.0, w, h);

                // Short names fit and are not touched
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), "DINGO", "170", null, s, "ink, Dingo" + at, false);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Tile, 200f, 26f, 12.5f, 14.5f), "WATER FLAN", "171", null, s, "tile, Water Flan" + at, false);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.CoBoss, 400f, 50f, 17f, 19f, true), "BOMB", "173", " / 173", s, "co-boss, Bomb" + at, false);

                // An empty name draws no name; the plate and its HP number still do
                Assert.That(view.TryGetActiveLabelForTest("", false, out _, out _, out _), Is.False, "an empty name draws no label" + at);
                AssertHpDrawn(view, "800", "ink, empty name" + at);
                AssertHpDrawn(view, "801", "tile, empty name" + at);
                AssertHpDrawn(view, "803", "co-boss, empty name" + at);

                // Very long names are squeezed (then shrunk) whole: never cut, never clipped, never stretched, never NaN
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), "SINSPAWN GENEAUX TENTACLE WEST", "7,600", null, s, "ink, very long name" + at, true);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Tile, 200f, 26f, 12.5f, 14.5f), "MASTER TONBERRY GUARDIAN KING", "5,400", null, s, "tile, very long name" + at, true);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.CoBoss, 400f, 50f, 17f, 19f, true), "SINSPAWN ECHUILLES GENEAUX FLUX", "2,000", " / 2,000", s, "co-boss, very long name" + at, true);
                view.Dispose();
            }
        }

        [Test]
        public void FollowingPlateWidensForALongNameUpToACapAfterSqueezing()
        {
            // A fiend's plate follows the fiend and has room to grow: the name squeezes to the preferred squeeze first,
            // then the plate widens (up to a cap), and only past the cap does the squeeze go on toward the floor. The
            // drawers fit with HudNameFit.Fit (review B429: this test used Squeeze, which no drawer calls).
            foreach (float h in new[] { 720f, 810f, 1080f, 1620f })
            {
                float s = h / 1080f;
                foreach (var style in new[] { ModHudPlateStyle.Ink, ModHudPlateStyle.Tile })
                {
                    string what = $"{style} at a {h:0} px canvas";
                    var p = Plate(style, 200f, 26f, 12.5f, 14.5f);
                    float baseW = p.Width * s;
                    float cap = baseW * HudNameFit.MaxGrow;

                    // A short name needs nothing
                    Assert.That(ModHudView.FollowPlateWidth(p, "DINGO", "7,600", baseW, s), Is.EqualTo(baseW).Within(1e-3f), what + ": short name");

                    // Black Element: fits, or the plate widens just enough for it to fit at the preferred squeeze
                    float bw = ModHudView.FollowPlateWidth(p, "BLACK ELEMENT", "7,600", baseW, s);
                    float room = ModHudView.PlateNameRoom(p, "BLACK ELEMENT", "7,600", bw, s, out float nameW);
                    HudNameFit.Fit(nameW, room, out float sx, out float sy);
                    Assert.That(bw, Is.InRange(baseW - 1e-3f, cap + 1e-3f), what + ": between its own width and the cap");
                    Assert.That(nameW * sx, Is.LessThanOrEqualTo(room + 0.01f), what + ": Black Element fits whole");
                    Assert.That(sx, Is.GreaterThanOrEqualTo(HudNameFit.PreferredSqueeze - 1e-3f), what + ": no narrower than the preferred squeeze");
                    Assert.That(sy, Is.EqualTo(1f).Within(1e-4f), what + ": not shrunk");

                    // A very long name widens the plate to the cap, then squeezes (never below the floor) to fit
                    string longName = "SINSPAWN GENEAUX TENTACLE WEST GUARDIAN";
                    float lw = ModHudView.FollowPlateWidth(p, longName, "7,600", baseW, s);
                    Assert.That(lw, Is.EqualTo(cap).Within(1e-3f), what + ": a very long name widens the plate to the cap");
                    float lroom = ModHudView.PlateNameRoom(p, longName, "7,600", lw, s, out float lnameW);
                    HudNameFit.Fit(lnameW, lroom, out float lsx, out float lsy);
                    Assert.That(lsx / lsy, Is.GreaterThanOrEqualTo(HudNameFit.FloorSqueeze - 1e-4f), what + ": squeeze floor");
                    Assert.That(lnameW * lsx, Is.LessThanOrEqualTo(lroom + 0.01f), what + ": the long name fits whole");
                    Assert.That(lsy, Is.LessThanOrEqualTo(1f + 1e-4f), what + ": never stretched");
                    Assert.That(lsx, Is.LessThan(sx), what + ": a longer name is squeezed more");

                    // A longer name never gets a narrower plate
                    Assert.That(bw, Is.LessThanOrEqualTo(lw + 1e-3f), what + ": monotone");
                }
            }
        }

        // review B429: the production path, Fit (width first, then both ways): its boundaries, the empty and the very
        // long name, no room at all, and nothing that is not a number
        [Test]
        public void NameFitBoundariesStayFiniteWholeAndProportioned()
        {
            void Fit(float nameW, float room, out float sx, out float sy) => HudNameFit.Fit(nameW, room, out sx, out sy);

            // Fits (also exactly): untouched
            Fit(100f, 100f, out float sx, out float sy);
            Assert.That((sx, sy), Is.EqualTo((1f, 1f)), "exactly fits");
            Fit(99f, 100f, out sx, out sy);
            Assert.That((sx, sy), Is.EqualTo((1f, 1f)), "fits");

            // Empty (no width), zero and negative: untouched
            foreach (float empty in new[] { 0f, -1f })
            {
                Fit(empty, 40f, out sx, out sy);
                Assert.That((sx, sy), Is.EqualTo((1f, 1f)), "an empty name is not squeezed");
            }

            // Just too wide: narrower letters only, exactly to the room
            Fit(100f, 90f, out sx, out sy);
            Assert.That(sx, Is.EqualTo(0.9f).Within(1e-4f), "just too wide: squeezed to the room");
            Assert.That(sy, Is.EqualTo(1f), "just too wide: not shrunk");

            // Exactly at the floor: still letters only
            Fit(100f, 60f, out sx, out sy);
            Assert.That(sx, Is.EqualTo(HudNameFit.FloorSqueeze).Within(1e-4f), "at the floor");
            Assert.That(sy, Is.EqualTo(1f), "at the floor: not shrunk");

            // Past the floor: the width goes on, the height follows so the letters keep the floor's proportion
            Fit(100f, 50f, out sx, out sy);
            Assert.That(sx, Is.EqualTo(0.5f).Within(1e-4f), "past the floor: narrower");
            Assert.That(sy, Is.EqualTo(0.5f / HudNameFit.FloorSqueeze).Within(1e-4f), "past the floor: shrunk in proportion");

            // Very long names, little room, no room, a room that is not a number: finite, whole (down to the smallest
            // whole name, 5 % of a name), never below the floor's proportion, never stretched
            foreach (float nameW in new[] { 100f, 1000f, 100000f, 1e9f })
                foreach (float room in new[] { 80f, 8f, 0f, -20f, float.NaN })
                {
                    Fit(nameW, room, out sx, out sy);
                    string what = $"name {nameW} px, room {room} px";
                    Assert.That(float.IsFinite(sx) && float.IsFinite(sy), Is.True, what + ": finite");
                    Assert.That(sx, Is.GreaterThan(0f), what + ": drawn");
                    Assert.That(sx, Is.LessThanOrEqualTo(1f), what + ": never stretched wider");
                    Assert.That(sy, Is.LessThanOrEqualTo(1f), what + ": never stretched taller");
                    Assert.That(sx / sy, Is.GreaterThanOrEqualTo(HudNameFit.FloorSqueeze - 1e-4f), what + ": letters no narrower than the floor");
                    float whole = Mathf.Max(room > 0f ? room : 0f, nameW * 0.05f);
                    Assert.That(nameW * sx, Is.LessThanOrEqualTo(whole + 0.01f), what + ": fits whole");
                }

            // A width that is not a number is not squeezed
            Fit(float.NaN, 40f, out sx, out sy);
            Assert.That((sx, sy), Is.EqualTo((1f, 1f)), "a NaN width is not squeezed");
        }

        // ---- 14. Lane B491: the plate name path allocates nothing per update ---------------------------------------------

        // review B429 follow-up 9: no test watched the plate name path for allocations. The path is the fit (the name's
        // width against its room beside the HP number, and the plate's grown width for a fiend it follows) and the draw
        // (the name's label and its gradient slices): 0 B per update after the first, on every plate kind, with a short
        // name, a long one that only squeezes and a very long one that squeezes past the floor and shrinks, and the width a
        // plate grows to for a long name on a fiend it follows (that fit is called directly: a following plate is laid
        // out from a head point the live runtime supplies, so this harness places none).
        [Test]
        public void PlateNamesFitAndDrawWithZeroBytesPerUpdateAfterTheFirst()
        {
            WriteMod("plate-alloc", 14, @"
ffxu.draw.group('g', { anchor = 'top', show = 'battle', y = 120, width = 1100, height = 180, visible = true, fade = 0 })
ffxu.draw.plate('ink_short', { group = 'g', style = 'ink', x = 0, y = 0, width = 200, height = 26, name = 'Dingo', hp = 170, max_hp = 170, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('ink_squeeze', { group = 'g', style = 'ink', x = 0, y = 40, width = 200, height = 26, name = 'Black Element', hp = 7600, max_hp = 7600, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('ink_shrink', { group = 'g', style = 'ink', x = 0, y = 80, width = 200, height = 26, name = 'Sinspawn Geneaux Tentacle West Guardian King', hp = 36000, max_hp = 36000, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('tile_short', { group = 'g', style = 'tile', x = 260, y = 0, width = 200, height = 26, name = 'Water Flan', hp = 171, max_hp = 171, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('tile_shrink', { group = 'g', style = 'tile', x = 260, y = 40, width = 200, height = 26, name = 'Master Tonberry Guardian King', hp = 5400, max_hp = 5400, value = 1, name_size = 12.5, hp_size = 14.5 })
ffxu.draw.plate('co_short', { group = 'g', style = 'co_boss', x = 520, y = 0, width = 400, height = 50, name = 'Bomb', hp = 173, max_hp = 173, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
ffxu.draw.plate('co_shrink', { group = 'g', style = 'co_boss', x = 520, y = 60, width = 400, height = 50, name = 'Sinspawn Echuilles Geneaux Flux Guardian King', hp = 2000, max_hp = 2000, value = 1, show_max_hp = true, name_size = 17, hp_size = 19 })
");
            SetBattleState(0u);
            if (!AllocCounter.Available) Assert.Inconclusive("AllocCounter unavailable on this runtime");
            const string longUpper = "SINSPAWN GENEAUX TENTACLE WEST GUARDIAN KING";
            const string coLong = "SINSPAWN ECHUILLES GENEAUX FLUX GUARDIAN KING"; // too wide for a 400 px plate at every scale

            foreach (float h in new[] { 720f, 1080f })
            {
                float s = h / 1080f, w = h * 16f / 9f;
                string at = $" (canvas {w:0}x{h:0})";
                var host = CreateHost();
                Assert.That(host.Find("plate-alloc").Running, Is.True, host.Find("plate-alloc").Error);
                var view = new ModHudView(host);
                view.AttachForTest(new VisualElement(), w, h);
                var follow = Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f);
                double t = 1.0;

                // The first updates make the labels and their gradient slices
                for (int f = 0; f < 12; f++) { t += 1.0 / 60.0; view.TickDrawForTest(t, w, h); }

                // What is on screen: every name whole and clear of its HP number, the squeezed and the shrunk among them
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), "DINGO", "170", null, s, "ink, Dingo" + at, false);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), "BLACK ELEMENT", "7,600", null, s, "ink, Black Element" + at, h < 1000f); // squeezed only where its size bottoms out at 10 px
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Ink, 200f, 26f, 12.5f, 14.5f), longUpper, "36,000", null, s, "ink, very long name" + at, true);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Tile, 200f, 26f, 12.5f, 14.5f), "WATER FLAN", "171", null, s, "tile, Water Flan" + at, false);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.Tile, 200f, 26f, 12.5f, 14.5f), "MASTER TONBERRY GUARDIAN KING", "5,400", null, s, "tile, very long name" + at, true);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.CoBoss, 400f, 50f, 17f, 19f, true), "BOMB", "173", " / 173", s, "co-boss, Bomb" + at, false);
                AssertNameClearOfHp(view, Plate(ModHudPlateStyle.CoBoss, 400f, 50f, 17f, 19f, true), coLong, "2,000", " / 2,000", s, "co-boss, very long name" + at, true);
                Assert.That(view.TryGetActiveLabelForTest(longUpper, false, out _, out _, out var shrunkBox), Is.True, at);
                Assert.That(shrunkBox.style.scale.value.value.y, Is.LessThan(1f - 1e-3f), "a name past the squeeze floor shrinks" + at);
                Assert.That(view.TryGetActiveLabelForTest(coLong, false, out var coStroke, out var coFill, out var coBox), Is.True, at);
                Assert.That(coBox.style.scale.value.value.x, Is.LessThan(1f - 1e-3f), "a long name squeezes" + at);
                Assert.That(coFill.style.fontSize.value.value, Is.EqualTo(coStroke.style.fontSize.value.value).Within(0.01f), at);

                // The measurement: 120 updates of the seven plates' names (fit + draw) and of the width a following plate
                // grows to for its long name
                float grown = 0f;
                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 120; f++)
                    {
                        t += 1.0 / 60.0;
                        view.TickDrawForTest(t, w, h);
                        grown += ModHudView.FollowPlateWidth(follow, longUpper, "36,000", 200f * s, s);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(grown, Is.GreaterThan(0f).And.Not.NaN, at);
                Assert.That(alloc, Is.EqualTo(0),
                    $"120 updates of seven plates' names (fit + draw) and a following plate's grown width must allocate 0 bytes (allocated {alloc} B)" + at);
                Assert.That(view.TryGetActiveLabelForTest(longUpper, false, out _, out _, out _), Is.True, at);
                view.Dispose();
            }
        }

        private static string DumpFloats(ModHost host)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in host.HudFloats)
                sb.Append(t.GroupId).Append('/').Append(t.Channel).Append('=').Append(t.Value).Append('@').Append(t.X).Append(',').Append(t.Y).Append(' ');
            var m = host.Find("boss-bars");
            return "running=" + (m != null && m.Running) + " error=" + (m != null ? m.Error : "no mod") + " floats: " + sb;
        }

        // Lane B580 (owner, 2026-12-20: "yu pagoda left shows -59k damage which was the damage auron just did to
        // the boss", and "old damage numbers in gray once again drawn via bossbars"): a part chip stands for one
        // part of a multi-part boss. Its kill number is the HP that part had, and it hangs under its own chip.
        [Test]
        public void APartChipsKillNumberIsTheHpItLostAndHangsUnderItsOwnChip()
        {
            var host = CreateHost(includeBundledBossBars: true);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 60000, MaxHp = 60000, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 5000, MaxHp = 5000, Targetable = true },
                new ModBattler { Index = 22, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 173, Hp = 5000, MaxHp = 5000, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            // One all-enemies blow: the game lists the same 59,582 on the boss and on both 5,000-HP parts.
            host.Fire(ModEvent.Damage, 20, 59582, "hp");
            host.Fire(ModEvent.Damage, 21, 59582, "hp");
            host.Fire(ModEvent.Damage, 22, 59582, "hp");
            int first = host.HudFloats.Count;
            // Both parts leave the battler list in the same tick (their HP is never read at 0).
            _state.Battlers.Clear();
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 418, MaxHp = 60000, Targetable = true });
            host.Fire(ModEvent.Update);

            ModHudFloatTrigger left = default, right = default, boss = default;
            bool bossSeen = false, leftSeen = false, rightSeen = false;
            for (int i = first; i < host.HudFloats.Count; i++)
            {
                var t = host.HudFloats[i];
                if (t.GroupId == "boss_helpers" && t.Channel == "helper_1") { left = t; leftSeen = true; }
                else if (t.GroupId == "boss_helpers" && t.Channel == "helper_2") { right = t; rightSeen = true; }
                else if (t.GroupId == "boss") { boss = t; bossSeen = true; }
            }
            Assert.That(leftSeen, Is.True, "the left part chip gets its kill number: " + DumpFloats(host));
            Assert.That(rightSeen, Is.True, "the right part chip gets its kill number");
            Assert.That(left.Value, Is.EqualTo(5000), "a part never shows more than the HP it had: 59,582 is the boss's number");
            Assert.That(right.Value, Is.EqualTo(5000), "a part never shows more than the HP it had");
            Assert.That(bossSeen && boss.Value == 59582, Is.True, "the boss keeps the whole blow (B338)");
            // Under its own chip (28 units high, 220 wide, 232 apart), right-aligned with its HP digits: x counts
            // from the chip row's left edge, y down from its top, which is the chip's top. A float is born at its
            // anchor and rises 30, so it stays under the chip only with y >= 28 + 30 (+ 17 of text: 76 leaves its
            // last position flush under the chip). y < 0 is the boss band: -14 was seen live in the band, over the
            // boss bar (test-box, a Yu Pagoda's "-1,886").
            Assert.That(left.X, Is.EqualTo(206f));
            Assert.That(left.Y, Is.EqualTo(76f), "a part's number hangs under its chip, never in the boss band");
            Assert.That(left.Y, Is.GreaterThanOrEqualTo(58f), "born far enough down that its rise ends below the chip");
            Assert.That(right.X, Is.EqualTo(438f));
            Assert.That(right.Y, Is.EqualTo(76f));

            // The game's OVERKILL popup follows a tick later: the word comes, the number stays the part's.
            int before = host.HudFloats.Count;
            host.Fire(ModEvent.Damage, 21, 0, "overkill");
            host.Fire(ModEvent.Update);
            bool promoted = false;
            for (int i = before; i < host.HudFloats.Count; i++)
            {
                var t = host.HudFloats[i];
                if (t.GroupId != "boss_helpers" || t.Channel != "helper_1") continue;
                promoted = true;
                Assert.That(t.Value, Is.EqualTo(5000), "the OVERKILL word does not grow a part's number");
            }
            Assert.That(promoted, Is.True, "the part's kill is promoted to an overkill");

            // A later blow listed on the dead part (the model's late kill update) changes nothing either.
            before = host.HudFloats.Count;
            host.Fire(ModEvent.Damage, 21, 9999, "hp");
            host.Fire(ModEvent.Update);
            for (int i = before; i < host.HudFloats.Count; i++)
            {
                var t = host.HudFloats[i];
                if (t.GroupId != "boss_helpers" || t.Channel != "helper_1") continue;
                Assert.That(t.Value, Is.EqualTo(5000), "a late blow on a dead part does not grow its number");
                Assert.That(t.Y, Is.EqualTo(76f), "a late update stays under the chip");
            }
        }

        // Same rule when the part's HP is read at 0 on the killing tick (the model's other kill path).
        [Test]
        public void APartChipReadAtZeroHpShowsTheHpItHad()
        {
            var host = CreateHost(includeBundledBossBars: true);
            SetBattleState(0u,
                new ModBattler { Index = 20, Enemy = true, Name = "Braska's Final Aeon", MonsterId = 0x1000 + 132, Hp = 60000, MaxHp = 60000, Targetable = true },
                new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 5000, MaxHp = 5000, Targetable = true });
            host.Fire(ModEvent.BattleStart);
            host.Fire(ModEvent.Update);

            _state.Battlers[1] = new ModBattler { Index = 21, Enemy = true, Name = "Yu Pagoda", MonsterId = 0x1000 + 174, Hp = 0, MaxHp = 5000, Dead = true, Targetable = true };
            host.Fire(ModEvent.Damage, 21, 63552, "hp");
            int first = host.HudFloats.Count;
            host.Fire(ModEvent.Update);

            ModHudFloatTrigger left = default;
            bool seen = false;
            for (int i = first; i < host.HudFloats.Count; i++)
            {
                var t = host.HudFloats[i];
                if (t.GroupId == "boss_helpers" && t.Channel == "helper_1") { left = t; seen = true; }
            }
            Assert.That(seen, Is.True, "the part chip gets its kill number: " + DumpFloats(host));
            Assert.That(left.Value, Is.EqualTo(5000), "not the 63,552 blow that was the boss's number (owner 1655)");
            Assert.That(left.X, Is.EqualTo(206f));
            Assert.That(left.Y, Is.EqualTo(76f), "under its chip, not in the boss band above it");
        }
    }
}
