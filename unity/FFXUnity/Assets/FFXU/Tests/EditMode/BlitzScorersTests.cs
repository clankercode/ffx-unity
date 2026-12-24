// FFXU (lane B384, blitz-top-scorers): EditMode tests for the BlitzScorers wire decoder, Mod API 21 isolation &
// caching, the bundled blitz-scorers Lua mod, BlitzCards mod-section hook, Remastered/Classic blitz window chrome,
// and bottom-right layout avoidance across 16:9, 21:9, and 4:3 at UI scales 1.0..2.0.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class BlitzScorersTests
    {
        private sealed class FakeBlitzServices : IModServices, IModBlitzScorers
        {
            public readonly Dictionary<string, List<string>> ModLogs = new Dictionary<string, List<string>>();
            public readonly Dictionary<string, (string Title, string Empty, bool Standalone, List<BlitzCardRow> Rows)> CardSections =
                new Dictionary<string, (string, string, bool, List<BlitzCardRow>)>();
            public BlitzScorers Scorers = new BlitzScorers();
            public readonly Dictionary<int, string> PlayerNames = new Dictionary<int, string>
            {
                { 0, "Tidus" }, { 1, "Wakka" }, { 2, "Datto" }, { 10, "Bickson" },
                { 20, "Eigaar" }, { 30, "Argai" }, { 40, "Giera" }, { 50, "Brother" },
            };
            public readonly Dictionary<int, string> TeamNames = new Dictionary<int, string>
            {
                { 0, "Luca Goers" }, { 1, "Kilika Beasts" }, { 2, "Al Bhed Psyches" },
                { 3, "Ronso Fangs" }, { 4, "Guado Glories" }, { 5, "Besaid Aurochs" },
                { BlitzScorers.FreeAgentTeam, "Free" },
            };

            public void Log(string modId, string message, bool error)
            {
                if (!ModLogs.TryGetValue(modId, out var list)) ModLogs[modId] = list = new List<string>();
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
            public BlitzState ReadBlitzState() => null;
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

            public BlitzScorers ReadBlitzScorers() => Scorers;
            public string ResolveBlitzPlayerName(int playerId) => PlayerNames.TryGetValue(playerId, out var n) ? n : "#" + playerId;
            public string ResolveBlitzTeamName(int teamId) => TeamNames.TryGetValue(teamId, out var n) ? n : "";

            public void SetBlitzCardSection(string modId, string sectionId, string title, string emptyText, bool standalone,
                IReadOnlyList<BlitzCardRow> rows)
            {
                CardSections[modId + ":" + sectionId] = (title, emptyText, standalone, new List<BlitzCardRow>(rows));
            }

            public bool ClearBlitzCardSection(string modId, string sectionId)
            {
                if (sectionId != null) return CardSections.Remove(modId + ":" + sectionId);
                string prefix = modId + ":";
                var gone = new List<string>();
                foreach (var k in CardSections.Keys)
                    if (k.StartsWith(prefix, StringComparison.Ordinal)) gone.Add(k);
                foreach (var k in gone) CardSections.Remove(k);
                return gone.Count > 0;
            }
        }

        private string _tempDir;
        private FakeBlitzServices _services;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-blitz-scorers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _services = new FakeBlitzServices();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        private void WriteMod(string id, int api, string lua)
        {
            string dir = Path.Combine(_tempDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        private static byte[] MakeRecord(uint update, byte comp, byte round, byte flags, params BlitzScorers.Row[] rows)
        {
            var b = new byte[BlitzScorers.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'S';
            BitConverter.GetBytes(BlitzScorers.WireVersion).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)BlitzScorers.WireBytes).CopyTo(b, 6);
            BitConverter.GetBytes(update).CopyTo(b, 8);
            b[12] = comp;
            b[13] = round;
            b[14] = flags;
            b[15] = (byte)Math.Min(rows.Length, BlitzScorers.MaxRows);
            for (int i = 0; i < b[15]; i++)
            {
                int at = 16 + i * 8;
                b[at] = rows[i].Player;
                b[at + 1] = rows[i].Team;
                b[at + 2] = rows[i].Rank;
                b[at + 3] = rows[i].Flags;
                BitConverter.GetBytes(rows[i].Goals).CopyTo(b, at + 4);
                BitConverter.GetBytes(rows[i].MatchGoals).CopyTo(b, at + 6);
            }
            return b;
        }

        [Test]
        public void WireDecoderParsesRowsTracksContentVersionAndClearsOnInvalid()
        {
            var sc = new BlitzScorers();
            var buf = MakeRecord(100, BlitzScorers.CompLeague, 4,
                BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 7, MatchGoals = 2 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 5, MatchGoals = 0 },
                new BlitzScorers.Row { Player = 50, Team = BlitzScorers.FreeAgentTeam, Rank = 3, Flags = 0, Goals = 3, MatchGoals = 0 });

            Assert.That(sc.Decode(buf, buf.Length), Is.True);
            Assert.That(sc.Active, Is.True);
            Assert.That(sc.CompetitionName, Is.EqualTo("league"));
            Assert.That(sc.Round, Is.EqualTo(4));
            Assert.That(sc.InMatch && sc.LiveGoalsIncluded && !sc.HalfTime, Is.True);
            Assert.That(sc.Count, Is.EqualTo(3));
            Assert.That(sc.Rows[0].Player, Is.EqualTo(0));
            Assert.That(sc.Rows[0].Ours, Is.True);
            Assert.That(sc.Rows[0].Goals, Is.EqualTo(7));
            Assert.That(sc.Rows[0].MatchGoals, Is.EqualTo(2));
            Assert.That(sc.Rows[2].Team, Is.EqualTo(BlitzScorers.FreeAgentTeam));

            int v1 = sc.Version;
            // Same scorers on a later game update must NOT bump Version (zero-alloc steady state)
            var bufNextUpdate = MakeRecord(101, BlitzScorers.CompLeague, 4,
                BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 7, MatchGoals = 2 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 5, MatchGoals = 0 },
                new BlitzScorers.Row { Player = 50, Team = BlitzScorers.FreeAgentTeam, Rank = 3, Flags = 0, Goals = 3, MatchGoals = 0 });
            Assert.That(sc.Decode(bufNextUpdate, bufNextUpdate.Length), Is.True);
            Assert.That(sc.Version, Is.EqualTo(v1), "identical scorers on next update keeps same Version");

            // A new goal bumps Version
            bufNextUpdate[20] = 8;
            Assert.That(sc.Decode(bufNextUpdate, bufNextUpdate.Length), Is.True);
            Assert.That(sc.Version, Is.GreaterThan(v1), "goal change bumps Version");

            // Bad magic / short / CompNone clears
            buf[0] = (byte)'X';
            Assert.That(sc.Decode(buf, buf.Length), Is.False);
            Assert.That(sc.Active, Is.False);
            Assert.That(sc.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api20ModCannotSeeApi21BlitzScorersOrCardHooksOrBlitzWindowStyle()
        {
            WriteMod("api20-mod", 20, @"
ffxu.log(type(ffxu.blitz.state))
ffxu.log(tostring(ffxu.blitz.scorers))
ffxu.log(tostring(ffxu.blitz.scorers_version))
ffxu.log(tostring(ffxu.blitz.set_card_section))
ffxu.log(tostring(ffxu.blitz.clear_card_section))
ffxu.ui.window('w', {
  title = 'Old', style = 'blitz',
  items = { { 'row', 'A', '1', highlight = true } },
})
");
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_tempDir);
            var m = host.Find("api20-mod");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.ModLogs["api20-mod"];
            Assert.That(logs[0], Is.EqualTo("function"), "API 20 keeps ffxu.blitz.state");
            Assert.That(logs[1], Is.EqualTo("nil"), "API 20 must not see ffxu.blitz.scorers");
            Assert.That(logs[2], Is.EqualTo("nil"), "API 20 must not see ffxu.blitz.scorers_version");
            Assert.That(logs[3], Is.EqualTo("nil"), "API 20 must not see ffxu.blitz.set_card_section");
            Assert.That(logs[4], Is.EqualTo("nil"), "API 20 must not see ffxu.blitz.clear_card_section");
            Assert.That(m.OpenWindows.Count, Is.EqualTo(1));
            Assert.That(m.OpenWindows[0].Style, Is.EqualTo(ModWindowStyle.Default), "API 20 ignores style='blitz'");
            Assert.That(m.OpenWindows[0].Items[0].Highlight, Is.False, "API 20 ignores highlight=true");
        }

        [Test]
        public void Api21ScorersReturnsNilOutsideCompetitionAndReadOnlyTableInside()
        {
            WriteMod("api21-mod", 21, @"
ffxu.on('update', function()
  local s = ffxu.blitz.scorers()
  if s == nil then
    ffxu.log('nil:' .. tostring(ffxu.blitz.scorers_version()))
    return
  end
  local ok = pcall(function() s.competition = 'hack' end)
  local okRow = pcall(function() s.rows[1].goals = 99 end)
  ffxu.log(s.competition .. ':' .. s.round .. ':' .. #s.rows .. ':' .. s.rows[1].name .. ':' .. s.rows[1].team .. ':' .. tostring(s.rows[1].ours) .. ':' .. tostring(ok) .. ':' .. tostring(okRow))
end)
");
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_tempDir);
            var m = host.Find("api21-mod");
            Assert.That(m.Running, Is.True, m.Error);

            // Outside competition -> nil
            host.Fire(ModEvent.Update, 1u);
            var logs = _services.ModLogs["api21-mod"];
            Assert.That(logs, Does.Contain("nil:0"));

            // Inside League match -> read-only table with resolved player & team names
            var buf = MakeRecord(10, BlitzScorers.CompLeague, 3, BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 6, MatchGoals = 1 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 4, MatchGoals = 0 });
            _services.Scorers.Decode(buf, buf.Length);
            host.Fire(ModEvent.Update, 2u);
            Assert.That(logs, Does.Contain("league:3:2:Tidus:Besaid Aurochs:true:false:false"));
        }

        [Test]
        public void BundledBlitzScorersModShowsWindowInMatchCardAtHalftimeAndHidesInExhibitionAndOnDisable()
        {
            string bundledDir = Path.GetFullPath(Path.Combine(Application.dataPath, "StreamingAssets", "mods", "blitz-scorers"));
            Assert.That(Directory.Exists(bundledDir), Is.True, "bundled blitz-scorers mod must exist at " + bundledDir);

            // Copy into isolated temp folder so ModHost loads just this mod
            string modCopy = Path.Combine(_tempDir, "blitz-scorers");
            Directory.CreateDirectory(modCopy);
            File.Copy(Path.Combine(bundledDir, "mod.toml"), Path.Combine(modCopy, "mod.toml"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(modCopy, "main.lua"));

            var host = new ModHost(_services, new ModState());
            host.LoadAll(_tempDir);
            var m = host.Find("blitz-scorers");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.Manifest.Enabled, Is.True, "blitz-scorers must be enabled by default");
            Assert.That(m.Manifest.Api, Is.EqualTo(21));
            Assert.That(m.Running, Is.True, m.Error);

            // 1. Outside blitz / exhibition: no window, no card section
            host.Fire(ModEvent.Update, 1u);
            Assert.That(m.OpenWindows.Count, Is.EqualTo(0));
            Assert.That(_services.CardSections.Count, Is.EqualTo(0));

            // 2. League match with 6 scorers: opens compact bottom_right blitz-styled window with top 5 rows
            var matchBuf = MakeRecord(2, BlitzScorers.CompLeague, 4, BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 9, MatchGoals = 2 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 7, MatchGoals = 0 },
                new BlitzScorers.Row { Player = 20, Team = 2, Rank = 3, Flags = 0, Goals = 6, MatchGoals = 0 },
                new BlitzScorers.Row { Player = 1, Team = 5, Rank = 4, Flags = BlitzScorers.RowOurs, Goals = 5, MatchGoals = 1 },
                new BlitzScorers.Row { Player = 30, Team = 3, Rank = 5, Flags = 0, Goals = 4, MatchGoals = 0 },
                new BlitzScorers.Row { Player = 40, Team = 4, Rank = 6, Flags = 0, Goals = 3, MatchGoals = 0 });
            _services.Scorers.Decode(matchBuf, matchBuf.Length);
            host.Fire(ModEvent.Update, 2u);

            Assert.That(m.OpenWindows.Count, Is.EqualTo(1));
            var win = m.OpenWindows[0];
            Assert.That(win.Id, Is.EqualTo("blitz-top-scorers"));
            Assert.That(win.Anchor, Is.EqualTo(ModAnchor.BottomRight));
            Assert.That(win.Style, Is.EqualTo(ModWindowStyle.Blitz));
            Assert.That(win.AvoidHud, Is.True);
            Assert.That(win.Title, Is.EqualTo("Top Scorers · League R4"));
            Assert.That(win.Count, Is.EqualTo(5), "capped to top 5 scorers");
            Assert.That(win.Items[0].Text, Is.EqualTo("1. Tidus (Aurochs)"));
            Assert.That(win.Items[0].Value, Is.EqualTo("9"));
            Assert.That(win.Items[0].Highlight, Is.True);
            Assert.That(win.Items[1].Highlight, Is.False);
            Assert.That(win.Items[3].Highlight, Is.True);
            Assert.That(_services.CardSections.Count, Is.EqualTo(0), "card section stays cleared during play");

            // 3. Half-time in tournament: closes in-match window, registers standalone half-time card section
            var htBuf = MakeRecord(3, BlitzScorers.CompTournament, 2,
                BlitzScorers.FlagInSetup | BlitzScorers.FlagHalfTime | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 20, Team = 2, Rank = 1, Flags = 0, Goals = 4, MatchGoals = 1 },
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 2, Flags = BlitzScorers.RowOurs, Goals = 3, MatchGoals = 2 });
            _services.Scorers.Decode(htBuf, htBuf.Length);
            host.Fire(ModEvent.Update, 3u);

            Assert.That(m.OpenWindows.Count, Is.EqualTo(0), "match window hides at half-time");
            Assert.That(_services.CardSections.ContainsKey("blitz-scorers:top-scorers"), Is.True);
            var sec = _services.CardSections["blitz-scorers:top-scorers"];
            Assert.That(sec.Title, Is.EqualTo("Top Scorers · Cup"));
            Assert.That(sec.Standalone, Is.True);
            Assert.That(sec.Rows.Count, Is.EqualTo(2));
            Assert.That(sec.Rows[0].Highlight, Is.False);
            Assert.That(sec.Rows[1].Highlight, Is.True);

            // 4. Disabling / unloading mod clears its card section automatically
            host.SetEnabled("blitz-scorers", false);
            Assert.That(_services.CardSections.Count, Is.EqualTo(0), "disabling mod clears BlitzCards section");
            Assert.That(m.OpenWindows.Count, Is.EqualTo(0));
        }

        [Test]
        public void BottomRightMatchWindowAvoidsRadarScoreMinimapMenusAndTechCardAcrossAspectsAndScales()
        {
            var basePanels = new[]
            {
                ("16:9", new Vector2(1280f, 720f)),
                ("21:9", new Vector2(1707f, 720f)),
                ("4:3",  new Vector2(1280f, 960f)),
            };
            float[] uiScales = { 1.0f, 1.25f, 1.5f, 1.75f, 2.0f };
            var keepOuts = new List<HudKeepOut>(16);

            foreach (var (aspect, basePanel) in basePanels)
            {
                foreach (float scale in uiScales)
                {
                    // UI Toolkit InterfaceScale shrinks logical panel dimensions by 1/scale (clamped to FFXU's floor)
                    var panelSize = new Vector2(basePanel.x / scale, basePanel.y / scale);
                    var radar = BlitzRadar.ComputeLayout(panelSize);
                    var frame = MessageView.DesignFrame(panelSize);
                    var techCard = new Rect(frame.x + frame.width * 0.035f, frame.y + frame.height * 0.30f,
                        Mathf.Min(230f, frame.width * 0.25f), Mathf.Min(160f, frame.height * 0.28f));

                    keepOuts.Clear();
                    HudAvoidance.CollectBlitzMatchKeepOuts(panelSize, radar, techCard, keepOuts);

                    // Compact 5-row bottom-right top scorers window (~195x138 logical px, clamped for small scaled panels)
                    float winW = Mathf.Min(195f, panelSize.x * 0.36f);
                    float winH = Mathf.Min(138f, panelSize.y * 0.36f);
                    const float margin = 16f, inset = 8f, gap = 8f;
                    var baseRect = new Rect(panelSize.x - margin - winW, panelSize.y - margin - winH, winW, winH);
                    var viewport = new Rect(inset, inset, Math.Max(0f, panelSize.x - 2f * inset), Math.Max(0f, panelSize.y - 2f * inset));

                    var arr = keepOuts.ToArray();
                    Vector2 off = HudAvoidance.Resolve(baseRect, arr, viewport, gap, HudAvoidance.DefaultMargin(gap));
                    var placed = new Rect(baseRect.x + off.x, baseRect.y + off.y, baseRect.width, baseRect.height);

                    Assert.That(placed.xMin, Is.GreaterThanOrEqualTo(viewport.xMin - 0.5f), $"{aspect}@{scale}x: inside left");
                    Assert.That(placed.xMax, Is.LessThanOrEqualTo(viewport.xMax + 0.5f), $"{aspect}@{scale}x: inside right");
                    Assert.That(placed.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 0.5f), $"{aspect}@{scale}x: inside top");
                    Assert.That(placed.yMax, Is.LessThanOrEqualTo(viewport.yMax + 0.5f), $"{aspect}@{scale}x: inside bottom");

                    // Must not overlap ANY blitz HUD element (TIME/score, radar, stat rows, play menu, minimap, tech card)
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Assert.That(HudAvoidance.Intersects(placed, arr[i].Bounds), Is.False,
                            $"{aspect}@{scale}x: window {placed} overlapped keep-out #{i} {arr[i].Bounds} (dir={arr[i].Dir})");
                    }
                }
            }
        }

        [Test]
        public void BlitzWindowFrameSwitchesBetweenRemasteredAndClassicLookClasses()
        {
            var root = new VisualElement();
            ModWindowFrame.Apply(root, bare: false, width: 0, style: ModWindowStyle.Blitz, classic: false);
            Assert.That(root.ClassListContains("blitz-card"), Is.True);
            Assert.That(root.ClassListContains("blitz-card-classic"), Is.False);
            Assert.That(root.ClassListContains("ui-panel"), Is.False);

            ModWindowFrame.Apply(root, bare: false, width: 0, style: ModWindowStyle.Blitz, classic: true);
            Assert.That(root.ClassListContains("blitz-card"), Is.True);
            Assert.That(root.ClassListContains("blitz-card-classic"), Is.True);
            Assert.That(root.ClassListContains("ui-panel"), Is.False);
        }

        [Test]
        public void BlitzWindowUpdatesLookWhenToggledWhileHiddenInEscMenu()
        {
            WriteMod("look-mod", 21, @"
ffxu.ui.window('w', {
  title = 'Top Scorers', anchor = 'bottom_right', show = 'field', style = 'blitz',
  items = { { 'row', '1. Tidus (Aurochs)', '3', highlight = true } },
})
");
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_tempDir);
            var m = host.Find("look-mod");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];

            var layer = new VisualElement();
            var views = new ModWindows(host);
            views.AttachForTest(layer);
            var snap = new FFXU.Api.Snapshot();

            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
            try
            {
                // Visible in Remastered look
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null);
                Assert.That(root.ClassListContains("blitz-card"), Is.True);
                Assert.That(root.ClassListContains("blitz-card-classic"), Is.False);

                // Esc menu opens (hidden = true) and player switches look to Classic (F7 / Settings › Graphics)
                views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.1, paused: true);
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.2, paused: true);

                // Esc menu closes (hidden = false): window must show Classic look, not stale Remastered
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.3, paused: false);
                Assert.That(root.ClassListContains("blitz-card-classic"), Is.True,
                    "blitz window must adopt Classic look when look changed while hidden under Esc menu");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
            }
        }

        [Test]
        public void SetupCardWithModSectionNeverPushesOffScreenAcrossAspectsAndScales()
        {
            var basePanels = new[]
            {
                ("16:9", new Vector2(1280f, 720f)),
                ("21:9", new Vector2(1707f, 720f)),
                ("4:3",  new Vector2(1280f, 960f)),
            };
            float[] uiScales = { 1.0f, 1.25f, 1.5f, 1.75f, 2.0f };
            // Realistic laid-out card sizes with 5-row Top Scorers attached:
            // Set Mark (4 stat rows + 5 scorer rows ~245x340), Mark: (6 opponent rows + 5 scorer rows ~310x380)
            var setMarkCard = new Vector2(245f, 340f);
            var markCard = new Vector2(310f, 380f);

            foreach (var (aspect, basePanel) in basePanels)
            {
                foreach (float scale in uiScales)
                {
                    var panel = new Vector2(basePanel.x / scale, basePanel.y / scale);
                    foreach (var (markMode, card) in new[] { (false, setMarkCard), (true, markCard) })
                    {
                        var rect = BlitzCards.SetupRect(panel, markMode, card);
                        Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(0f), $"{aspect}@{scale}x mark={markMode}: xMin on screen ({rect})");
                        Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(0f), $"{aspect}@{scale}x mark={markMode}: yMin on screen ({rect})");
                        Assert.That(rect.xMax, Is.LessThanOrEqualTo(panel.x + 0.5f), $"{aspect}@{scale}x mark={markMode}: xMax on screen ({rect})");
                        Assert.That(rect.yMax, Is.LessThanOrEqualTo(panel.y + 0.5f), $"{aspect}@{scale}x mark={markMode}: yMax on screen ({rect})");
                    }
                }
            }
        }

        [Test]
        public void Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll()
        {
            // 1. Card section cap per mod (at most 4 distinct sections; updating existing & clearing frees slots)
            WriteMod("cap-mod", 21, @"
for i = 1, 4 do
  ffxu.blitz.set_card_section('s' .. i, { title = 'S' .. i, rows = {} })
end
-- updating an existing id succeeds
ffxu.blitz.set_card_section('s1', { title = 'Updated', rows = {} })
-- 5th distinct id must fail
local ok5 = pcall(function() ffxu.blitz.set_card_section('s5', { title = 'TooMany', rows = {} }) end)
ffxu.log('ok5:' .. tostring(ok5))
-- clearing one slot allows adding s5
ffxu.blitz.clear_card_section('s2')
local okAfterClear = pcall(function() ffxu.blitz.set_card_section('s5', { title = 'Fits', rows = {} }) end)
ffxu.log('after:' .. tostring(okAfterClear))
");
            // 2. Unresolved player name ('#7') must NOT be permanently cached once the dictionary loads
            WriteMod("name-mod", 21, @"
ffxu.on('update', function()
  local s = ffxu.blitz.scorers()
  if s ~= nil and #s.rows > 0 then
    ffxu.log('name:' .. s.rows[1].name)
  end
end)
");
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_tempDir);
            Assert.That(host.Find("cap-mod").Running, Is.True, host.Find("cap-mod").Error);
            Assert.That(_services.ModLogs["cap-mod"], Does.Contain("ok5:false"), "exceeding per-mod card section cap must throw");
            Assert.That(_services.ModLogs["cap-mod"], Does.Contain("after:true"), "clearing a section frees its slot");

            var buf = MakeRecord(20, BlitzScorers.CompLeague, 2, BlitzScorers.FlagInMatch,
                new BlitzScorers.Row { Player = 7, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 2, MatchGoals = 1 });
            _services.Scorers.Decode(buf, buf.Length);
            // Dictionary not loaded yet -> resolves to '#7'
            _services.ModLogs.Remove("name-mod");
            host.Fire(ModEvent.Update, 1u);
            Assert.That(_services.ModLogs["name-mod"], Is.EqualTo(new[] { "name:#7" }));
            // Dictionary finishes loading -> same scorers version must now return 'Brother' (not stale '#7')
            _services.PlayerNames[7] = "Brother";
            host.Fire(ModEvent.Update, 2u);
            Assert.That(_services.ModLogs["name-mod"], Is.EqualTo(new[] { "name:#7", "name:Brother" }),
                "unresolved '#7' player name must not be permanently cached once dictionary loads");

            // 3. Steady-state ffxu.blitz.scorers_version() polling allocates no DynValue per call
            WriteMod("poll-mod", 21, @"
poll = ffxu.blitz.scorers_version
local last = -1
ffxu.on('update', function()
  local v = ffxu.blitz.scorers_version()
  if v == last then return end
  last = v
end)
");
            var pollMod = host.Reload("poll-mod");
            Assert.That(pollMod.Running, Is.True, pollMod.Error);
            host.Fire(ModEvent.Update, 3u); // the version is new: read and kept
            host.Fire(ModEvent.Update, 4u); // steady state
            Assert.That(pollMod.Running, Is.True, pollMod.Error);
            // The call as Lua makes it, without the event around it. An event allocates on this thread (its dispatch, and
            // name-mod's handler beside this one), and a window in which this thread allocates is answered with the whole
            // process's bytes, so any other thread's burst counted against the bound: 60 updates alone read 230,400 B of
            // the 245,760 allowed, two failed full runs 248,624 and 254,480. Nor did the bound check the call: a number
            // made on every poll is 3,840 B more in 60.
            var poll = pollMod.Script.Globals.Get("poll").Callback.ClrCallback;
            Assert.That(poll(null, null).Number, Is.EqualTo(_services.Scorers.Version).And.GreaterThan(0));
            if (FFXU.Runtime.Allocation.AllocCounter.Available)
            {
                long delta = FFXU.Tests.Allocations.LeastBytes(() =>
                {
                    long b0 = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    for (int n = 0; n < 60; n++) poll(null, null);
                    return FFXU.Runtime.Allocation.AllocCounter.Since(b0);
                });
                Assert.That(delta, Is.EqualTo(0), "60 steady-state scorers_version calls");
            }

            // 4. Hot reload of an API 21 mod clears and re-registers its card sections cleanly without leaking
            string capLua = Path.Combine(_tempDir, "cap-mod", "main.lua");
            File.WriteAllText(capLua, "ffxu.blitz.set_card_section('only', { title = 'Reloaded', rows = {} })");
            Assert.That(host.Reload("cap-mod").Running, Is.True);
            Assert.That(_services.CardSections.Count, Is.EqualTo(1));
            Assert.That(_services.CardSections.ContainsKey("cap-mod:only"), Is.True);
        }
    }
}
