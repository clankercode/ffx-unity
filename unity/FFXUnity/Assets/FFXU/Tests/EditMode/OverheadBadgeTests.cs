// FFXU (lane B375, overhead-badges): EditMode tests for the overhead badge registry, zero-overlap layout
// across narrow screens / many badges / UI scales / aspects, built-in Doom & counted status badges matching
// the game's own counters, Classic vs Remastered Doom presentation, and smoothed head anchor stability.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    [TestFixture]
    public sealed class OverheadBadgeTests
    {
        private static byte[] MakeBattleViewBytes(int battlerSize, byte doomCount, byte doomInit, byte[] statusCounters, ulong statusMask)
        {
            const int header = 76;
            const int turns = 32;
            const int chars = 18;
            const int window = 0;
            const int gear = 0;
            int total = header + battlerSize + 8 * turns + 12 * chars + 4 * window + 8 * gear;
            var b = new byte[total];
            // FXBV magic
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'V';
            b[4] = 6; b[5] = 0; // version 6
            b[6] = header; b[7] = 0;
            b[8] = 42; // update
            b[12] = 1; // in_battle
            b[30] = 1; // 1 battler
            b[31] = turns;
            b[40] = (byte)battlerSize;
            b[41] = chars;
            b[75] = 2; // battle_active

            int o = header;
            b[o] = 20; // monster index 20
            b[o + 1] = 0x11; // in_order | shown
            b[o + 4] = 0x40; b[o + 5] = 0x10; // id 0x1040 (m064)
            b[o + 55] = 1; // has head
            if (battlerSize >= 80)
            {
                for (int k = 0; k < 8; k++) b[o + 72 + k] = (byte)((statusMask >> (8 * k)) & 0xffUL);
            }
            if (battlerSize >= 104)
            {
                b[o + 88] = doomCount;
                b[o + 89] = doomInit;
                if (statusCounters != null)
                {
                    for (int k = 0; k < Math.Min(13, statusCounters.Length); k++)
                        b[o + 90 + k] = statusCounters[k];
                }
            }
            return b;
        }

        [Test]
        public void BattleViewParsesDoomAndStatusCountersFrom104ByteWireAndFallsBackOn88ByteWire()
        {
            var counters = new byte[] { 3, 0, 2, 0xff, 0, 0, 1, 0, 0, 0, 10, 0xff, 4 };
            ulong mask = (1UL << BattleStatuses.BitDoom) | (1UL << BattleStatuses.BitSleep)
                | (1UL << BattleStatuses.BitDarkness) | (1UL << BattleStatuses.BitShell)
                | (1UL << BattleStatuses.BitNulTide) | (1UL << BattleStatuses.BitRegen)
                | (1UL << BattleStatuses.BitHaste) | (1UL << BattleStatuses.BitSlow);
            var wire = MakeBattleViewBytes(104, doomCount: 7, doomInit: 7, counters, mask);
            var view = new BattleView();
            Assert.That(view.Parse(wire, wire.Length), Is.True);
            Assert.That(view.BattlerCount, Is.EqualTo(1));
            var info = view.Battlers[0];
            Assert.That(info.HasStatusCounters, Is.True);
            Assert.That(info.HasDoom, Is.True);
            Assert.That(info.DoomCounter, Is.EqualTo(7));
            Assert.That(info.DoomCounterInit, Is.EqualTo(7));
            for (int k = 0; k < 13; k++)
                Assert.That(info.StatusCounters[k], Is.EqualTo(counters[k]), $"slot {k}");

            // Older 88-byte wire parses cleanly with HasStatusCounters == false and zeroes
            var oldWire = MakeBattleViewBytes(88, 0, 0, null, mask);
            Assert.That(view.Parse(oldWire, oldWire.Length), Is.True);
            Assert.That(view.Battlers[0].HasStatusCounters, Is.False);
            Assert.That(view.Battlers[0].DoomCounter, Is.EqualTo(0));
            for (int k = 0; k < 13; k++)
                Assert.That(view.Battlers[0].StatusCounters[k], Is.EqualTo(0));
        }

        [Test]
        public void DoomBadgeValueEqualsGameCounterAndUpdatesAsItTicks()
        {
            var reg = new ModBadgeRegistry();
            var state = new ModState { Battle = true };
            var mb = new ModBattler
            {
                Index = 20,
                Enemy = true,
                Name = "Malboro",
                HasStatusMask = true,
                StatusMask = 1UL << BattleStatuses.BitDoom,
                HasStatusCounters = true,
                DoomCounter = 7,
                DoomStart = 7,
            };
            state.Battlers.Add(mb);

            // Remastered: shows "DOOM 7"
            reg.SyncBuiltIns(state, classic: false);
            var doom = reg.Find(ModBadge.BuiltInModId, 20, "status_doom");
            Assert.That(doom, Is.Not.Null, "Doom badge must exist when Doom bit + counter > 0");
            Assert.That(doom.Text, Is.EqualTo("DOOM 7"));
            Assert.That(doom.Bare, Is.False);
            Assert.That(doom.Pulse, Is.True);
            Assert.That(doom.PulseCount, Is.EqualTo(7));
            Assert.That(doom.PulseInit, Is.EqualTo(7));

            // Ticks down 7 -> 6 -> 1
            mb.DoomCounter = 6;
            state.Battlers[0] = mb;
            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_doom").Text, Is.EqualTo("DOOM 6"));

            mb.DoomCounter = 1;
            state.Battlers[0] = mb;
            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_doom").Text, Is.EqualTo("DOOM 1"));

            // Classic look: shows what the game shows — bare pulsing digits "1"
            reg.SyncBuiltIns(state, classic: true);
            var classicDoom = reg.Find(ModBadge.BuiltInModId, 20, "status_doom");
            Assert.That(classicDoom, Is.Not.Null);
            Assert.That(classicDoom.Text, Is.EqualTo("1"));
            Assert.That(classicDoom.Bare, Is.True);
            Assert.That(classicDoom.Pulse, Is.True);

            // Dead or Doom cleared: badge disappears
            mb.Dead = true;
            state.Battlers[0] = mb;
            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_doom"), Is.Null, "dead battler drops Doom badge");

            // Party member (index 0, Enemy == false) with Doom + finite Sleep + 0xfe/0xff permanent statuses
            state.Battlers.Clear();
            var party = new ModBattler
            {
                Index = 0,
                Enemy = false,
                Name = "Tidus",
                HasStatusMask = true,
                StatusMask = (1UL << BattleStatuses.BitDoom) | (1UL << BattleStatuses.BitHaste)
                    | (1UL << BattleStatuses.BitProtect) | (1UL << BattleStatuses.BitShell),
                HasStatusCounters = true,
                DoomCounter = 5,
                DoomStart = 5,
            };
            party.SetStatusCounter(11, 4);    // Haste: 4 turns -> SHOW in Remastered
            party.SetStatusCounter(4, 0xfe);  // Protect: 0xfe permanent -> DO NOT SHOW
            party.SetStatusCounter(3, 0xff);  // Shell: 0xff forever -> DO NOT SHOW
            state.Battlers.Add(party);

            reg.SyncBuiltIns(state, classic: false);
            var partyDoom = reg.Find(ModBadge.BuiltInModId, 0, "status_doom");
            Assert.That(partyDoom, Is.Not.Null, "Doom badge must also render on party members");
            Assert.That(partyDoom.Text, Is.EqualTo("DOOM 5"));
            Assert.That(reg.Find(ModBadge.BuiltInModId, 0, "status_haste")?.Text, Is.EqualTo("HST 4"));
            Assert.That(reg.Find(ModBadge.BuiltInModId, 0, "status_protect"), Is.Null, "0xfe counter must not show");
            Assert.That(reg.Find(ModBadge.BuiltInModId, 0, "status_shell"), Is.Null, "0xff counter must not show");

            reg.SyncBuiltIns(state, classic: true);
            var partyClassicDoom = reg.Find(ModBadge.BuiltInModId, 0, "status_doom");
            Assert.That(partyClassicDoom, Is.Not.Null);
            Assert.That(partyClassicDoom.Text, Is.EqualTo("5"));
            Assert.That(partyClassicDoom.Bare, Is.True);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 0, "status_haste"), Is.Null, "Classic omits non-Doom counted statuses on party");
        }

        [Test]
        public void CountedStatusesShowFiniteTurnsInRemasteredOnlyAndSkipInfiniteOrNul()
        {
            var reg = new ModBadgeRegistry();
            var state = new ModState { Battle = true };
            var mb = new ModBattler
            {
                Index = 20,
                Enemy = true,
                Name = "Chimera Brain",
                HasStatusMask = true,
                StatusMask = (1UL << BattleStatuses.BitSleep)
                    | (1UL << BattleStatuses.BitSilence)
                    | (1UL << BattleStatuses.BitShell)
                    | (1UL << BattleStatuses.BitNulBlaze)
                    | (1UL << BattleStatuses.BitRegen),
                HasStatusCounters = true,
            };
            mb.SetStatusCounter(0, 3);    // Sleep: 3 turns (finite, turn-counted -> SHOW)
            mb.SetStatusCounter(1, 2);    // Silence: 2 turns (finite, turn-counted -> SHOW)
            mb.SetStatusCounter(3, 0xff); // Shell: permanent/forever -> DO NOT SHOW
            mb.SetStatusCounter(7, 1);    // NulBlaze: 1 hit absorbed (not turn-counted) -> DO NOT SHOW
            mb.SetStatusCounter(10, 10);  // Regen: 10 turns (finite, turn-counted -> SHOW)
            state.Battlers.Add(mb);

            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_sleep")?.Text, Is.EqualTo("SLP 3"));
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_silence")?.Text, Is.EqualTo("SIL 2"));
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_regen")?.Text, Is.EqualTo("RGN 10"));
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_shell"), Is.Null, "0xff forever status has no countdown badge");
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_nul_blaze"), Is.Null, "hit-absorbed Nul element is not turn-counted");

            // Sleep ticks 3 -> 2 -> 0
            mb.SetStatusCounter(0, 2);
            state.Battlers[0] = mb;
            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_sleep")?.Text, Is.EqualTo("SLP 2"));

            mb.SetStatusCounter(0, 0);
            state.Battlers[0] = mb;
            reg.SyncBuiltIns(state, classic: false);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_sleep"), Is.Null);

            // Classic look: shows only what the original game shows (Doom digits only, not Sleep/Silence/Regen badges)
            reg.SyncBuiltIns(state, classic: true);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_silence"), Is.Null);
            Assert.That(reg.Find(ModBadge.BuiltInModId, 20, "status_regen"), Is.Null);
        }

        [Test]
        public void BadgeRowLayoutNeverOverlapsManyBadgesOnNarrowScreensAndAllUiScales()
        {
            var resolutions = new (float w, float h, string tag)[]
            {
                (640f, 480f, "4:3 narrow 640x480"),
                (800f, 600f, "4:3 800x600"),
                (853f, 480f, "720p @ 150% UI scale"),
                (1280f, 720f, "16:9 720p"),
                (1920f, 1080f, "16:9 1080p"),
                (2560f, 1080f, "21:9 ultrawide"),
            };

            const int badgeCount = 10;
            var items = new BadgeRowLayout.BadgeMeasure[badgeCount];
            var placed = new BadgeRowLayout.PlacedBadge[badgeCount];

            foreach (var (w, h, tag) in resolutions)
            {
                float scale = Mathf.Max(0.35f, h / 1080f);
                float inset = 8f * scale;
                var viewport = new Rect(inset, inset, w - 2f * inset, h - 2f * inset);
                float gap = 4f * scale;
                float rowGap = 3f * scale;

                for (int i = 0; i < badgeCount; i++)
                {
                    var mb = new ModBadge
                    {
                        Text = i == 0 ? "DOOM 7" : i == 1 ? "" : i == 2 ? "C 7/10" : $"SLP {i}",
                        IconPath = i == 1 ? "icon.png" : "",
                        Height = i == 1 ? 24f : 22f,
                        Bare = i == 1,
                    };
                    BadgeRowLayout.MeasureBadge(mb, scale, 1f, out float bw, out float bh);
                    items[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = mb.Bare };
                }

                // Anchor right above a fiend bar near the top-right edge to stress clamping + wrapping + zero-overlap
                var barRect = new Rect(w - 220f * scale, 140f * scale, 200f * scale, 26f * scale);
                int count = BadgeRowLayout.LayoutRow(items, barRect.center.x, barRect.yMin - 4f * scale,
                    viewport, gap, rowGap, 0.65f, placed, out Rect bounds);

                Assert.That(count, Is.EqualTo(badgeCount), tag);
                Assert.That(bounds.yMax, Is.LessThanOrEqualTo(barRect.yMin + 0.01f), $"{tag}: badge row must stay strictly above bar");

                for (int i = 0; i < count; i++)
                {
                    var r = placed[i].Rect;
                    Assert.That(r.width, Is.GreaterThan(1f), $"{tag}[{i}] positive width");
                    Assert.That(r.height, Is.GreaterThan(1f), $"{tag}[{i}] positive height");
                    Assert.That(r.xMin, Is.GreaterThanOrEqualTo(viewport.xMin - 0.05f), $"{tag}[{i}] inside left");
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(viewport.xMax + 0.05f), $"{tag}[{i}] inside right");
                    Assert.That(r.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 0.05f), $"{tag}[{i}] inside top");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(viewport.yMax + 0.05f), $"{tag}[{i}] inside bottom");
                    Assert.That(HudAvoidance.Intersects(r, barRect), Is.False, $"{tag}[{i}] must not overlap bar");

                    for (int j = i + 1; j < count; j++)
                    {
                        Assert.That(HudAvoidance.Intersects(r, placed[j].Rect), Is.False,
                            $"{tag}: badge {i} ({r}) overlaps badge {j} ({placed[j].Rect})");
                    }
                }
            }
        }

        [Test]
        public void BadgeRowAvoidsBossBandCameraBarCtbAndOtherFiendBars()
        {
            var viewport = new Rect(8f, 8f, 1264f, 704f);
            var keepOuts = new HudKeepOut[]
            {
                new HudKeepOut(new Rect(480f, 8f, 320f, 28f), HudAvoidDir.Down, screenEdge: true),   // camera bar
                new HudKeepOut(new Rect(340f, 44f, 600f, 86f), HudAvoidDir.Vertical, screenEdge: false), // boss band
                new HudKeepOut(new Rect(1080f, 12f, 192f, 520f), HudAvoidDir.Left, screenEdge: true), // CTB bar
                new HudKeepOut(new Rect(520f, 180f, 200f, 26f), HudAvoidDir.Vertical, screenEdge: false), // fiend bar
            };

            // Badge row initially placed directly on top of the fiend bar + boss band
            var baseRow = new Rect(540f, 175f, 140f, 24f);
            var resolved = BadgeRowLayout.PlaceRowAvoiding(baseRow, viewport, keepOuts, 6f, Vector2.zero, false, 1f, out _);

            for (int i = 0; i < keepOuts.Length; i++)
            {
                Assert.That(HudAvoidance.Intersects(resolved, keepOuts[i].Bounds), Is.False,
                    $"resolved badge row {resolved} must not overlap keepOut[{i}] {keepOuts[i].Bounds}");
            }
        }

        [Test]
        public void SmoothedHeadAnchorEliminatesIdleBobbingJitterAndSnapsOnCut()
        {
            var smoother = new OverheadAnchorSmoother();
            const int battler = 20;
            const int idHash = 1001;
            const float height = 18f;
            const float dt = 1f / 60f;

            // Simulate a hovering Calm Lands Nebiros bobbing ±2.2 units vertically and ±1.0 horizontally at 2x speed
            Vector3 anchor = default;
            float maxSteadyWorldDelta = 0f;
            Vector3 prev = default;
            for (int f = 0; f < 300; f++)
            {
                float t = f * dt;
                var raw = new Vector3(
                    10f + Mathf.Sin(t * 5.2f) * 1.0f,
                    16f + Mathf.Sin(t * 7.5f) * 2.2f,
                    -4f + Mathf.Cos(t * 4.8f) * 0.8f);
                anchor = smoother.StepWorld(battler, idHash, raw, height, dt, snap: false);
                if (f >= 90) // after 1.5s settle
                {
                    float d = (anchor - prev).magnitude;
                    if (d > maxSteadyWorldDelta) maxSteadyWorldDelta = d;
                }
                prev = anchor;
            }
            Assert.That(maxSteadyWorldDelta, Is.LessThan(0.01f),
                $"idle bobbing must settle to rock-still world anchor (got max step {maxSteadyWorldDelta:F4})");

            // Screen-space sub-pixel deadzone absorbs tiny 0.4px camera shimmer
            var s0 = smoother.StepScreen(battler, new Vector2(640.0f, 300.0f), cut: true);
            var s1 = smoother.StepScreen(battler, new Vector2(640.35f, 300.40f), cut: false);
            Assert.That((s1 - s0).magnitude, Is.LessThan(0.01f), "sub-pixel shimmer must be absorbed");

            // Camera cut snaps immediately
            var sCut = smoother.StepScreen(battler, new Vector2(920.0f, 410.0f), cut: true);
            Assert.That((sCut - new Vector2(920f, 410f)).magnitude, Is.LessThan(1.0f), "camera cut must snap immediately");
        }

        private sealed class FakeServices : IModServices
        {
            public readonly List<string> Logs = new List<string>();
            public void Log(string modId, string message, bool error) => Logs.Add(modId + ":" + message);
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

        [Test]
        public void Api20LuaBadgesApiIsolationValidationAndBattlerCounters()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api20-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // API 19 mod must NOT see ffxu.badges or doom_counter / status_counters
                string m19 = Path.Combine(dir, "old19");
                Directory.CreateDirectory(m19);
                File.WriteAllText(Path.Combine(m19, "mod.toml"), "id = \"old19\"\nname = \"Old 19\"\nversion = \"1.0.0\"\napi = 19\nenabled = true\n");
                File.WriteAllText(Path.Combine(m19, "main.lua"),
                    "ffxu.on('update', function() local e = ffxu.state.enemies[1] " +
                    "ffxu.log(tostring(ffxu.badges) .. ' ' .. tostring(e and e.doom_counter) .. ' ' .. tostring(e and e.doom_start) .. ' ' .. tostring(e and e.status_counters)) end)");

                // API 20 mod tests set/remove/clear, validation, and read-only counters
                string m20 = Path.Combine(dir, "new20");
                Directory.CreateDirectory(m20);
                File.WriteAllText(Path.Combine(m20, "mod.toml"), "id = \"new20\"\nname = \"New 20\"\nversion = \"1.0.0\"\napi = 20\nenabled = true\n");
                File.WriteAllText(Path.Combine(m20, "main.lua"), @"
ffxu.on('update', function()
  local e = ffxu.state.enemies[1]
  if not e then return end
  ffxu.log('counters=' .. tostring(e.doom_counter) .. '/' .. tostring(e.doom_start)
    .. ' slp=' .. tostring(e.status_counters.sleep)
    .. ' shl=' .. tostring(e.status_counters.shell))
  ffxu.badges.set(e.index, 'tag', { text = 'MARK', priority = 50, color = 'gold' })
  local okBad = pcall(ffxu.badges.set, 99, 'bad', { text = 'x' })
  local okTrav = pcall(ffxu.badges.set, e.index, 'trav', { icon = '../escape.png' })
  local okEmpty = pcall(ffxu.badges.set, e.index, 'empty', {})
  ffxu.log('guards=' .. tostring(okBad) .. ',' .. tostring(okTrav) .. ',' .. tostring(okEmpty))
end)
ffxu.on('battle_end', function()
  ffxu.badges.clear()
end)
");

                var services = new FakeServices();
                var state = new ModState { Battle = true, Update = 1 };
                var mb = new ModBattler
                {
                    Index = 20, Enemy = true, Name = "Malboro",
                    HasStatusMask = true, StatusMask = (1UL << BattleStatuses.BitDoom) | (1UL << BattleStatuses.BitSleep),
                    HasStatusCounters = true, DoomCounter = 3, DoomStart = 3,
                };
                mb.SetStatusCounter(0, 4);    // Sleep = 4
                mb.SetStatusCounter(3, 0xff); // Shell = forever (nil in Lua)
                state.Battlers.Add(mb);

                var host = new ModHost(services, state, _ => true, () => 0);
                host.LoadAll(dir, null);
                Assert.That(host.Find("old19").Running, Is.True, host.Find("old19").Error);
                Assert.That(host.Find("new20").Running, Is.True, host.Find("new20").Error);

                host.Fire(ModEvent.Update);

                Assert.That(services.Logs, Does.Contain("old19:nil nil nil nil"), "API 19 mod must not see API 20 additions");
                Assert.That(services.Logs, Does.Contain("new20:counters=3/3 slp=4 shl=nil"));
                Assert.That(services.Logs, Does.Contain("new20:guards=false,false,false"));
                var badge = host.Badges.Find("new20", 20, "tag");
                Assert.That(badge, Is.Not.Null);
                Assert.That(badge.Text, Is.EqualTo("MARK"));
                Assert.That(badge.Priority, Is.EqualTo(50));

                // Disabling the mod removes all of its badges cleanly
                host.SetEnabled("new20", false);
                Assert.That(host.Badges.CountForMod("new20"), Is.EqualTo(0), "stopping a mod clears its badges");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        [Test]
        public void CrowdedThreeFiendsWithBadgeRowsReserveSpaceAndNeverOverlapPlates()
        {
            var hud = new[]
            {
                new HudKeepOut(new Rect(480f, 8f, 320f, 28f), HudAvoidDir.Down, screenEdge: true),   // camera bar
                new HudKeepOut(new Rect(1080f, 12f, 192f, 520f), HudAvoidDir.Left, screenEdge: true), // CTB bar
            };
            var inputs = new HudFollowLayout.Input[3];
            var outputs = new HudFollowLayout.Output[3];

            // Three Calm Lands fiends clustered closely horizontally & vertically, each with a 30px badge row reserve
            const float reserve = 30f;
            inputs[0] = new HudFollowLayout.Input { Slot = 0, HeadX = 560f, HeadY = 260f, Width = 176f, Height = 26f, Depth = 14f, TopReserve = reserve, MinSpanWidth = 176f };
            inputs[1] = new HudFollowLayout.Input { Slot = 1, HeadX = 600f, HeadY = 268f, Width = 176f, Height = 26f, Depth = 10f, TopReserve = reserve, MinSpanWidth = 176f };
            inputs[2] = new HudFollowLayout.Input { Slot = 2, HeadX = 640f, HeadY = 262f, Width = 176f, Height = 26f, Depth = 18f, TopReserve = reserve, MinSpanWidth = 176f };

            int placedCount = HudFollowLayout.Place(inputs, 3, hud.AsSpan(), hasBossBand: false, default,
                1280f, 720f, gap: 6f, inset: 8f, ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0f, motion: 1f, outputs);
            Assert.That(placedCount, Is.EqualTo(3));

            var plates = new Rect[3];
            var rows = new Rect[3];
            for (int i = 0; i < 3; i++)
            {
                Assert.That(outputs[i].Placed, Is.True);
                plates[i] = outputs[i].Rect;
                rows[i] = new Rect(outputs[i].Rect.x, outputs[i].Rect.y - reserve, outputs[i].Rect.width, reserve - 4f);
            }

            // No badge row may overlap ANY fiend plate or ANY other badge row
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Assert.That(HudAvoidance.Intersects(rows[i], plates[j]), Is.False,
                        $"badge row {i} ({rows[i]}) overlaps fiend plate {j} ({plates[j]})");
                    if (i != j)
                    {
                        Assert.That(HudAvoidance.Intersects(rows[i], rows[j]), Is.False,
                            $"badge row {i} ({rows[i]}) overlaps badge row {j} ({rows[j]})");
                        Assert.That(HudAvoidance.Intersects(plates[i], plates[j]), Is.False,
                            $"fiend plate {i} ({plates[i]}) overlaps fiend plate {j} ({plates[j]})");
                    }
                }
            }
        }

        [Test]
        public void BundledCaptureAndRonsoShareOneOrderedRowWithBuiltInDoomAndSleep()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))
                || !Directory.Exists(Path.Combine(bundledRoot, "ronso-hint")))
                Assert.Ignore("bundled mods missing");

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-bundle-row-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var services = new FakeServices();
                var state = new ModState { Battle = true, ArenaKnown = true, CaptureReady = true, KimahriJoined = true, Update = 1 };
                var mb = new ModBattler
                {
                    Index = 20, Enemy = true, Name = "Malboro", ArenaId = 0, Captures = 7, RonsoRage = 0x3071,
                    HasStatusMask = true, StatusMask = (1UL << BattleStatuses.BitDoom) | (1UL << BattleStatuses.BitSleep),
                    HasStatusCounters = true, DoomCounter = 3, DoomStart = 3,
                };
                mb.SetStatusCounter(0, 2);
                state.Battlers.Add(mb);

                var host = new ModHost(services, state,
                    id => (id == "capture-helper" || id == "ronso-hint") ? true : (bool?)false, () => 0);
                host.LoadAll(dir, bundledRoot);
                host.Fire(ModEvent.Update);
                host.Badges.SyncBuiltIns(state, classic: false);

                var row = new List<ModBadge>();
                int n = host.Badges.CollectForBattler(20, ModShow.Battle, row);
                Assert.That(n, Is.EqualTo(4), "Doom + Sleep + Ronso icon + Capture badge all share one row");
                Assert.That(row[0].Text, Is.EqualTo("DOOM 3"));
                Assert.That(row[1].Text, Is.EqualTo("SLP 2"));
                Assert.That(row[2].IconPath, Does.EndWith("icon.png"));
                Assert.That(row[3].Text, Is.EqualTo("C 7/10"));
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        [Test]
        public void SteadyStateBadgeSyncLayoutAndAnchorSmoothingAllocateZeroBytes()
        {
            var reg = new ModBadgeRegistry();
            var state = new ModState { Battle = true };
            for (int e = 0; e < 3; e++)
            {
                var mb = new ModBattler
                {
                    Index = 20 + e, Enemy = true, Name = "E",
                    HasStatusMask = true, StatusMask = (1UL << BattleStatuses.BitDoom) | (1UL << BattleStatuses.BitSleep),
                    HasStatusCounters = true, DoomCounter = (byte)(7 - e), DoomStart = 7,
                };
                mb.SetStatusCounter(0, 3);
                state.Battlers.Add(mb);
            }
            var smoother = new OverheadAnchorSmoother();
            var rowList = new List<ModBadge>(8);
            var items = new BadgeRowLayout.BadgeMeasure[8];
            var placed = new BadgeRowLayout.PlacedBadge[8];
            var keepOuts = new[] { new HudKeepOut(new Rect(480f, 8f, 320f, 28f), HudAvoidDir.Down, true) };
            var viewport = new Rect(8f, 8f, 1264f, 704f);

            // Warm up all pools/caches
            reg.SyncBuiltIns(state, classic: false);
            for (int e = 0; e < 3; e++)
            {
                smoother.StepWorld(20 + e, 100 + e, new Vector3(e * 10f, 15f, 0f), 18f, 1f / 60f, snap: false);
                smoother.StepScreen(20 + e, new Vector2(400f + e * 200f, 300f), cut: false);
                int n = reg.CollectForBattler(20 + e, ModShow.Battle, rowList);
                for (int i = 0; i < n; i++)
                {
                    BadgeRowLayout.MeasureBadge(rowList[i], 1f, 1f, out float bw, out float bh);
                    items[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = rowList[i].Bare };
                }
                BadgeRowLayout.LayoutRow(items.AsSpan(0, n), 400f + e * 200f, 260f, viewport, 4f, 3f, 0.65f, placed, out Rect bounds);
                BadgeRowLayout.PlaceRowAvoiding(bounds, viewport, keepOuts, 6f, Vector2.zero, true, 0.2f, out _);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            int totalPlaced = 0;
            for (int frame = 0; frame < 60; frame++)
            {
                reg.SyncBuiltIns(state, classic: false);
                for (int e = 0; e < 3; e++)
                {
                    smoother.StepWorld(20 + e, 100 + e, new Vector3(e * 10f, 15f + (frame % 2) * 0.5f, 0f), 18f, 1f / 60f, snap: false);
                    smoother.StepScreen(20 + e, new Vector2(400f + e * 200f, 300f), cut: false);
                    int n = reg.CollectForBattler(20 + e, ModShow.Battle, rowList);
                    for (int i = 0; i < n; i++)
                    {
                        BadgeRowLayout.MeasureBadge(rowList[i], 1f, 1f, out float bw, out float bh);
                        items[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = rowList[i].Bare };
                    }
                    totalPlaced += BadgeRowLayout.LayoutRow(items.AsSpan(0, n), 400f + e * 200f, 260f, viewport, 4f, 3f, 0.65f, placed, out Rect bounds);
                    BadgeRowLayout.PlaceRowAvoiding(bounds, viewport, keepOuts, 6f, Vector2.zero, true, 0.2f, out _);
                }
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(totalPlaced, Is.EqualTo(60 * 3 * 2), "must have laid out 2 badges on each of 3 enemies for 60 frames");
            Assert.That(after - before, Is.EqualTo(0L), "steady-state 3-enemy badge sync + layout + anchor smoothing must allocate 0 bytes/frame");
        }

        [Test]
        public void Api20BadgesValidateInputsEnforcePerBattlerBoundsIsolateModsAndClearOnBattleEndAndReload()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api20-strict-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string modA = Path.Combine(dir, "moda");
                Directory.CreateDirectory(modA);
                File.WriteAllText(Path.Combine(modA, "mod.toml"), "id = \"moda\"\nname = \"Mod A\"\nversion = \"1.0.0\"\napi = 20\nenabled = true\n");
                File.WriteAllText(Path.Combine(modA, "main.lua"), @"
ffxu.on('update', function()
  local e0 = ffxu.state.enemies[1]
  ffxu.log('nodoom=' .. tostring(e0.doom_counter) .. '/' .. tostring(e0.doom_start))
  local okSpaceId = pcall(ffxu.badges.set, 20, 'bad id', { text = 'A' })
  local okLongId = pcall(ffxu.badges.set, 20, string.rep('a', 49), { text = 'A' })
  local okBadCol = pcall(ffxu.badges.set, 20, 'c1', { text = 'A', color = 'notacolor' })
  local okBadHex = pcall(ffxu.badges.set, 20, 'c2', { text = 'A', color = '#zzzzzz' })
  local okBadBg = pcall(ffxu.badges.set, 20, 'c3', { text = 'A', bg = true })
  local okInfPri = pcall(ffxu.badges.set, 20, 'c4', { text = 'A', priority = 1/0 })
  local okBadTxt = pcall(ffxu.badges.set, 20, 'c5', { text = {} })
  ffxu.log('valid=' .. tostring(okSpaceId) .. ',' .. tostring(okLongId) .. ',' .. tostring(okBadCol)
    .. ',' .. tostring(okBadHex) .. ',' .. tostring(okBadBg) .. ',' .. tostring(okInfPri) .. ',' .. tostring(okBadTxt))

  -- Register 8 badges on battler 20 (hits per-mod per-battler cap); 9th must fail; updating existing must succeed
  for i = 1, 8 do
    ffxu.badges.set(20, 'b' .. i, { text = 'T' .. i, priority = i })
  end
  local okCap = pcall(ffxu.badges.set, 20, 'b9', { text = 'T9' })
  local okUpdate = pcall(ffxu.badges.set, 20, 'b1', { text = 'UPDATED' })
  ffxu.log('cap=' .. tostring(okCap) .. ',upd=' .. tostring(okUpdate))
end)
");

                string modB = Path.Combine(dir, "modb");
                Directory.CreateDirectory(modB);
                File.WriteAllText(Path.Combine(modB, "mod.toml"), "id = \"modb\"\nname = \"Mod B\"\nversion = \"1.0.0\"\napi = 20\nenabled = true\n");
                File.WriteAllText(Path.Combine(modB, "main.lua"), @"
ffxu.on('update', function()
  ffxu.badges.set(20, 'b1', { text = 'MODB', priority = 10 })
  local removedOther = ffxu.badges.remove(20, 'b2')
  local clearedCount = ffxu.badges.clear(20)
  ffxu.log('iso=' .. tostring(removedOther) .. ',' .. tostring(clearedCount))
  ffxu.badges.set(20, 'keep', { text = 'STAY' })
end)
");

                var services = new FakeServices();
                var state = new ModState { Battle = true, Update = 1 };
                state.Battlers.Add(new ModBattler
                {
                    Index = 20, Enemy = true, Name = "Ghost",
                    HasStatusMask = true, StatusMask = 0UL, // Doom NOT active, even though +0x5c9 holds monster doom_init=7
                    HasStatusCounters = true, DoomCounter = 0, DoomStart = 7,
                });

                var host = new ModHost(services, state, _ => true, () => 0);
                host.LoadAll(dir, null);
                Assert.That(host.Find("moda").Running, Is.True, host.Find("moda").Error);
                Assert.That(host.Find("modb").Running, Is.True, host.Find("modb").Error);

                host.Fire(ModEvent.Update);

                Assert.That(services.Logs, Does.Contain("moda:nodoom=0/0"), "doom_start must be 0 when Doom status bit is inactive");
                Assert.That(services.Logs, Does.Contain("moda:valid=false,false,false,false,false,false,false"), "invalid badge inputs must be rejected");
                Assert.That(services.Logs, Does.Contain("moda:cap=false,upd=true"), "per-battler cap must reject overflow while allowing updates");
                Assert.That(services.Logs, Does.Contain("modb:iso=false,1"), "mod B remove/clear must only affect mod B's own badges");
                Assert.That(host.Badges.CountForMod("moda"), Is.EqualTo(8), "mod B clear must not delete mod A's badges");
                Assert.That(host.Badges.Find("moda", 20, "b1")?.Text, Is.EqualTo("UPDATED"));
                Assert.That(host.Badges.CountForMod("modb"), Is.EqualTo(1));

                // Reloading mod B clears only mod B's badges
                host.Reload("modb");
                Assert.That(host.Badges.CountForMod("modb"), Is.EqualTo(0), "reloading mod B must clear its badges");
                Assert.That(host.Badges.CountForMod("moda"), Is.EqualTo(8), "reloading mod B must keep mod A's badges");

                // BattleEnd clears all badges even when mod A has no battle_end handler
                state.Battle = false;
                host.Fire(ModEvent.BattleEnd, 5.0, "won");
                Assert.That(host.Badges.CountForMod("moda"), Is.EqualTo(0), "BattleEnd must clear badges from mods without a battle_end handler");
                Assert.That(host.Badges.Badges.Count, Is.EqualTo(0));
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        [Test]
        public void BadgeRowLayoutSingleRowShrinkNeverOverflowsViewportAcrossAspectsAndUiScales()
        {
            // Direct regression: 10 badges in the shrink-to-fit band (minK <= singleRowK < 1.0)
            // Previously singleRowK underestimated gap as safeGap * minK instead of safeGap * k,
            // overflowing viewport.xMax by (n - 1) * safeGap * (k - minK) pixels.
            var narrowViewport = new Rect(8f, 8f, 400f, 300f);
            var shrinkItems = new BadgeRowLayout.BadgeMeasure[10];
            var shrinkPlaced = new BadgeRowLayout.PlacedBadge[10];
            for (int i = 0; i < 10; i++)
                shrinkItems[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = 41f, Height = 22f, Bare = false };
            int shrinkCount = BadgeRowLayout.LayoutRow(shrinkItems, narrowViewport.center.x, 200f,
                narrowViewport, gap: 4f, rowGap: 3f, minScale: 0.65f, shrinkPlaced, out Rect shrinkBounds);
            Assert.That(shrinkCount, Is.EqualTo(10));
            Assert.That(shrinkBounds.xMin, Is.GreaterThanOrEqualTo(narrowViewport.xMin - 0.01f), "single-row shrink left edge");
            Assert.That(shrinkBounds.xMax, Is.LessThanOrEqualTo(narrowViewport.xMax + 0.01f),
                $"single-row shrink must not overflow viewport right edge (got xMax={shrinkBounds.xMax:F2} > {narrowViewport.xMax:F2})");

            // Full aspect (4:3, 16:9, 21:9) x UI scale (1.0, 1.5, 2.0) matrix with 10 badges
            var baseAspects = new (float w, float h, string name)[]
            {
                (1024f, 768f, "4:3"),
                (1920f, 1080f, "16:9"),
                (2560f, 1080f, "21:9"),
            };
            var uiScales = new[] { 1.0f, 1.5f, 2.0f };
            var items = new BadgeRowLayout.BadgeMeasure[10];
            var placed = new BadgeRowLayout.PlacedBadge[10];

            foreach (var (bw0, bh0, aspectName) in baseAspects)
            {
                foreach (float uiScale in uiScales)
                {
                    float panelW = bw0 / uiScale;
                    float panelH = bh0 / uiScale;
                    float scale = Mathf.Max(0.35f, panelH / 1080f);
                    float inset = 8f * scale;
                    var viewport = new Rect(inset, inset, panelW - 2f * inset, panelH - 2f * inset);
                    string tag = $"{aspectName} @ {uiScale:0.0}x ({panelW:0}x{panelH:0})";

                    for (int i = 0; i < 10; i++)
                    {
                        var mb = new ModBadge
                        {
                            Text = i == 0 ? "DOOM 7" : i == 1 ? "" : i == 2 ? "C 7/10" : $"HST {i}",
                            IconPath = i == 1 ? "icon.png" : "",
                            Height = i == 1 ? 24f : 22f,
                            Bare = i == 1,
                        };
                        BadgeRowLayout.MeasureBadge(mb, scale, 1f, out float bw, out float bh);
                        items[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = mb.Bare };
                    }

                    int cnt = BadgeRowLayout.LayoutRow(items, viewport.center.x, viewport.yMin + viewport.height * 0.45f,
                        viewport, 4f * scale, 3f * scale, 0.65f, placed, out Rect bounds);
                    Assert.That(cnt, Is.EqualTo(10), tag);
                    Assert.That(bounds.xMin, Is.GreaterThanOrEqualTo(viewport.xMin - 0.05f), tag);
                    Assert.That(bounds.xMax, Is.LessThanOrEqualTo(viewport.xMax + 0.05f), tag);
                    Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 0.05f), tag);
                    Assert.That(bounds.yMax, Is.LessThanOrEqualTo(viewport.yMax + 0.05f), tag);
                    for (int i = 0; i < cnt; i++)
                        for (int j = i + 1; j < cnt; j++)
                            Assert.That(HudAvoidance.Intersects(placed[i].Rect, placed[j].Rect), Is.False,
                                $"{tag}: badge {i} overlaps {j}");
                }
            }
        }

        [Test]
        public void SmoothedHeadAnchorFollowsRealHorizontalAndFlyingMovesWithoutLagOffsetOrSnapJump()
        {
            const int battler = 20;
            const int idHash = 2020;
            const float height = 18f;
            const float dt = 1f / 60f;

            // 1. Horizontal run (20 units at 25 u/s) then stop: must stay close during run and settle right on target
            var smoother = new OverheadAnchorSmoother();
            Vector3 anchor = smoother.StepWorld(battler, idHash, new Vector3(0f, 16f, 0f), height, dt, snap: false);
            float maxRunLag = 0f;
            for (int f = 1; f <= 48; f++)
            {
                var raw = new Vector3(20f * (f / 48f), 16f, 0f);
                anchor = smoother.StepWorld(battler, idHash, raw, height, dt, snap: false);
                float lag = Vector3.Distance(anchor, raw);
                if (lag > maxRunLag) maxRunLag = lag;
            }
            for (int f = 0; f < 30; f++)
                anchor = smoother.StepWorld(battler, idHash, new Vector3(20f, 16f, 0f), height, dt, snap: false);
            Assert.That(maxRunLag, Is.LessThan(4.0f), $"real run must not lag far behind (got max lag {maxRunLag:F2})");
            Assert.That(Vector3.Distance(anchor, new Vector3(20f, 16f, 0f)), Is.LessThan(0.5f),
                $"stopped battler must not retain permanent horizontal deadzone offset (got {anchor.x:F2} vs 20.00)");

            // 2. Flying UP (+15 units) then holding: no single-frame snap discontinuity when crossing dzDown
            smoother.Clear();
            anchor = smoother.StepWorld(battler, idHash, new Vector3(0f, 10f, 0f), height, dt, snap: false);
            float maxUpStep = 0f;
            Vector3 prev = anchor;
            for (int f = 1; f <= 30; f++)
            {
                var raw = new Vector3(0f, 25f, 0f); // jumped up by 15 units
                anchor = smoother.StepWorld(battler, idHash, raw, height, dt, snap: false);
                float step = Math.Abs(anchor.y - prev.y);
                if (f >= 2 && step > maxUpStep) maxUpStep = step;
                prev = anchor;
            }
            Assert.That(maxUpStep, Is.LessThan(3.5f),
                $"upward tracking must not snap-jump across dzDown (got max step {maxUpStep:F2})");
            Assert.That(Math.Abs(anchor.y - 25f), Is.LessThan(0.5f),
                $"upward flying move must converge to target height (got {anchor.y:F2} vs 25.00)");

            // 3. Flying DOWN (-15 units) then holding: must converge quickly without 1.4s stall at +dzDown
            prev = anchor;
            for (int f = 1; f <= 30; f++)
            {
                var raw = new Vector3(0f, 10f, 0f);
                anchor = smoother.StepWorld(battler, idHash, raw, height, dt, snap: false);
            }
            Assert.That(Math.Abs(anchor.y - 10f), Is.LessThan(0.5f),
                $"downward flying move must converge promptly without deadzone stall (got {anchor.y:F2} vs 10.00)");
        }

        /// <summary>A floating-part monster's head bone (nagi05_a Dark Element, m082): the body stands still while the
        /// head swings ±4 sideways and ±3 up and down a few times a game second. Played at 60 drawn frames a second.</summary>
        private static Vector3 FloatingHead(Vector3 body, double g) =>
            body + new Vector3(
                4f * (float)Math.Sin(2.0 * Math.PI * 1.7 * g),
                18f + 3f * (float)Math.Sin(2.0 * Math.PI * 2.3 * g + 1.0),
                1.5f * (float)Math.Sin(2.0 * Math.PI * 1.1 * g + 0.4));

        /// <summary>Largest frame-to-frame step of the anchor over a still body after it has seen two game seconds.</summary>
        private static float FloatingPartMaxStep(float speed)
        {
            var smoother = new OverheadAnchorSmoother();
            var body = new Vector3(5f, 0f, -3f);
            int warm = (int)Math.Ceiling(2.0 / (speed / 60.0));
            Vector3 prev = default;
            float maxStep = 0f;
            for (int f = 0; f <= warm + 120; f++)
            {
                double g = f * speed / 60.0;
                var a = smoother.StepWorld(21, 777, FloatingHead(body, g), body, 18f, g, snap: false);
                if (f > warm) maxStep = Math.Max(maxStep, Vector3.Distance(a, prev));
                prev = a;
            }
            return maxStep;
        }

        [Test]
        public void FloatingPartAnchorStaysStillAtEverySpeedAndFollowsRealMovesInGameTime()
        {
            // 1. Still body, swinging head: the bar must not dance, and ×4 must not be jumpier than ×1.
            float x1 = FloatingPartMaxStep(1f), x2 = FloatingPartMaxStep(2f), x4 = FloatingPartMaxStep(4f);
            TestContext.WriteLine($"floating part max step: x1 {x1:F4} x2 {x2:F4} x4 {x4:F4}");
            Assert.That(x1, Is.LessThan(0.05f), $"anchor dances at x1 (max step {x1:F3})");
            Assert.That(x2, Is.LessThan(0.05f), $"anchor dances at x2 (max step {x2:F3})");
            Assert.That(x4, Is.LessThan(0.05f), $"anchor dances at x4 (max step {x4:F3})");

            // 2. A real run carries the anchor with the body at once, swing or not.
            var smoother = new OverheadAnchorSmoother();
            var body = new Vector3(0f, 0f, 0f);
            double g = 0.0;
            Vector3 a = default;
            for (int f = 0; f < 150; f++, g += 1.0 / 60.0)
                a = smoother.StepWorld(21, 777, FloatingHead(body, g), body, 18f, g, snap: false);
            Vector3 rest = a - body;
            float maxLag = 0f;
            for (int f = 1; f <= 48; f++, g += 1.0 / 60.0)
            {
                body = new Vector3(20f * (f / 48f), 0f, 0f);
                a = smoother.StepWorld(21, 777, FloatingHead(body, g), body, 18f, g, snap: false);
                maxLag = Math.Max(maxLag, Vector3.Distance(a - body, rest));
            }
            Assert.That(maxLag, Is.LessThan(0.6f), $"a run must carry the anchor with the body (lag {maxLag:F2})");

            // 3. Paused game (time stands still, frames go on): the anchor holds exactly.
            Vector3 held = a;
            for (int f = 0; f < 60; f++)
                a = smoother.StepWorld(21, 777, FloatingHead(body, g) + new Vector3(0f, 0.7f * (f % 2), 0f), body, 18f, g, snap: false);
            Assert.That(Vector3.Distance(a, held), Is.LessThan(1e-4f), "a paused game must not move the anchor");

            // 4. The head really rises 12 over the body and stays: the anchor follows within 0.6 game s.
            smoother.Clear();
            g = 0.0;
            body = Vector3.zero;
            var low = body + new Vector3(0f, 18f, 0f);
            for (int f = 0; f < 60; f++, g += 1.0 / 60.0)
                smoother.StepWorld(21, 777, low, body, 18f, g, snap: false);
            var high = low + new Vector3(0f, 12f, 0f);
            for (int f = 0; f < 36; f++, g += 1.0 / 60.0)
                a = smoother.StepWorld(21, 777, high, body, 18f, g, snap: false);
            Assert.That(Math.Abs(a.y - high.y), Is.LessThan(1.0f), $"rise not followed ({a.y:F2} vs {high.y:F2})");

            // 5. ...and back down: the anchor comes down within 2.5 game s (it holds the crest a little first).
            for (int f = 0; f < 150; f++, g += 1.0 / 60.0)
                a = smoother.StepWorld(21, 777, low, body, 18f, g, snap: false);
            Assert.That(Math.Abs(a.y - low.y), Is.LessThan(0.8f), $"fall not followed ({a.y:F2} vs {low.y:F2})");

            // 6. A new battler in the slot, or a cut, starts on the raw head.
            var other = new Vector3(40f, 9f, 3f);
            Assert.That(smoother.StepWorld(21, 778, other, Vector3.zero, 18f, g, snap: false), Is.EqualTo(other));
            Assert.That(smoother.StepWorld(21, 778, low, body, 18f, g + 1.0 / 60.0, snap: true), Is.EqualTo(low));

            // 7. Steady state allocates nothing.
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 120; f++, g += 1.0 / 60.0)
                for (int b = 0; b < 8; b++)
                    smoother.StepWorld(b, 900 + b, FloatingHead(body, g), body, 18f, g, snap: false);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0L), "floating-part anchor allocates");
        }

        // ---- Lane B429: every floating or amorphous fiend's anchor is a bounded point, at every speed ----
        // The owner (zkrn02 Dark Flan, omeg00 Black Element, build 201): the bars "move around a LOT still". B402's 1.5 s
        // envelope held a fast bob still, but a swing slower than its window (an orbiting element, a flan's slow heave,
        // an irregular mix of both) slid the envelope's middle and top and the anchor rode them: up to 1.1 units a frame
        // at x4 and 10 units across. The motion classes below are the census: the largest step of the anchor a frame
        // (60 fps) over a still body, after 3 game seconds, at x1, x2 and x4.

        /// <summary>Lane B429: the head-over-body swings of the floating/amorphous classes (offset over a still body).</summary>
        private static Vector3 SwingClass(int kind, double g)
        {
            const double Tau = 2.0 * Math.PI;
            switch (kind)
            {
                case 0: // a fast bob (bats, wasps, small elements): B402's case
                    return new Vector3(4f * (float)Math.Sin(Tau * 1.7 * g), 18f + 3f * (float)Math.Sin(Tau * 2.3 * g + 1.0),
                        1.5f * (float)Math.Sin(Tau * 1.1 * g + 0.4));
                case 1: // a slow orbit of parts round the core (elements, Black Element), longer than 1.5 s
                    return new Vector3(6f * (float)Math.Sin(Tau * g / 3.2), 18f + 4f * (float)Math.Sin(Tau * g / 2.7),
                        6f * (float)Math.Cos(Tau * g / 3.2));
                case 2: // irregular: fast, mid and slow swings at once
                    return new Vector3(
                        3f * (float)Math.Sin(Tau * g / 0.7) + 4f * (float)Math.Sin(Tau * g / 2.3 + 1.0) + 5f * (float)Math.Sin(Tau * g / 5.1 + 2.0),
                        18f + 2f * (float)Math.Sin(Tau * g / 1.3) + 3f * (float)Math.Sin(Tau * g / 3.7),
                        2f * (float)Math.Sin(Tau * g / 4.3));
                default: // amorphous heave (flans, puddings): a slow rise and fall with a ripple on it
                    return new Vector3(1.5f * (float)Math.Sin(Tau * g / 2.9),
                        12f + 5f * (float)Math.Sin(Tau * g / 1.9) + 2f * (float)Math.Sin(Tau * g / 0.5),
                        1f * (float)Math.Sin(Tau * g / 3.3));
            }
        }

        private static readonly string[] SwingNames = { "fast bob", "slow orbit", "irregular", "amorphous heave" };

        /// <summary>Lane B429: the anchor's largest step a frame and its whole range, over a still body after 3 game s.</summary>
        internal static void SwingCensus(int kind, float speed, out float maxStep, out float range)
        {
            var smoother = new OverheadAnchorSmoother();
            var body = new Vector3(5f, 0f, -3f);
            int warm = (int)Math.Ceiling(3.0 * 60.0 / speed);
            Vector3 prev = default, first = default;
            maxStep = 0f; range = 0f;
            for (int f = 0; f <= warm + (int)(9.0 * 60.0 / speed); f++)
            {
                double g = f * speed / 60.0;
                var a = smoother.StepWorld(21, 777, body + SwingClass(kind, g), body, 18f, g, snap: false);
                if (f == warm) first = a;
                if (f > warm)
                {
                    maxStep = Math.Max(maxStep, Vector3.Distance(a, prev));
                    range = Math.Max(range, Vector3.Distance(a, first));
                }
                prev = a;
            }
        }

        [Test]
        public void FloatingAndAmorphousAnchorsAreBoundedAtEverySpeed()
        {
            float worst = 0f;
            for (int kind = 0; kind < 4; kind++)
                foreach (float speed in new[] { 1f, 2f, 4f })
                {
                    SwingCensus(kind, speed, out float step, out float range);
                    TestContext.WriteLine($"{SwingNames[kind]} x{speed}: max step {step:F3} units/frame, range {range:F2}");
                    worst = Math.Max(worst, step);
                    // a body 18 units tall: 0.3 units a frame is ~2-3 px on a 1080p battle camera
                    Assert.That(step, Is.LessThan(0.3f), $"{SwingNames[kind]} x{speed}: the anchor steps {step:F3} a frame");
                    Assert.That(range, Is.LessThan(4.5f), $"{SwingNames[kind]} x{speed}: the anchor wanders {range:F2}");
                }
            TestContext.WriteLine($"worst step {worst:F3} units/frame");
        }

        // review B429: the game's speed changes mid-stream (F2/F3 in a battle). The anchor runs on game time, so a change
        // must neither snap it nor make it jumpier than the same swing at a steady speed.
        [Test]
        public void AnchorHoldsItsEnvelopeAcrossSpeedChangesMidStream()
        {
            var speeds = new[] { 1f, 2f, 4f };
            var steady = new float[4];
            for (int kind = 0; kind < 4; kind++)
                foreach (float speed in speeds)
                {
                    SwingCensus(kind, speed, out float step, out _);
                    steady[kind] = Math.Max(steady[kind], step);
                }
            int[] changes = { 1, 4, 2, 1, 4, 2 };
            foreach (int frames in new[] { 15, 30, 60, 180 })   // a change every 0.25, 0.5, 1 or 3 real seconds
                for (int kind = 0; kind < 4; kind++)
                {
                    var smoother = new OverheadAnchorSmoother();
                    var body = new Vector3(5f, 0f, -3f);
                    double g = 0d;
                    Vector3 prev = default, lastFirst = default;
                    float worstAtChange = 0f, worstBetween = 0f, range = 0f;
                    const int warm = 180, settle = 180;
                    int changing = changes.Length * frames;
                    int total = warm + changing + settle;
                    for (int f = 0; f <= total; f++)
                    {
                        int speed = f < warm ? 1 : f < warm + changing ? changes[(f - warm) / frames] : 1;
                        var a = smoother.StepWorld(21, 777, body + SwingClass(kind, g), body, 18f, g, snap: false);
                        string when = $"{SwingNames[kind]}, a change every {frames} frames, frame {f} at x{speed}";
                        Assert.That(float.IsNaN(a.x) || float.IsNaN(a.y) || float.IsNaN(a.z), Is.False, when + ": a finite anchor");
                        if (f > warm)
                        {
                            float step = Vector3.Distance(a, prev);
                            int since = f - warm;
                            // the first frames after a change, the last of them included: a change must not jump
                            if (since % frames <= 6 && since < changing) worstAtChange = Math.Max(worstAtChange, step);
                            else worstBetween = Math.Max(worstBetween, step);
                        }
                        int inLast = f - warm - changing;   // frames since the last change (back to x1)
                        if (inLast == 0) lastFirst = a;
                        else if (inLast >= settle / 2) range = Math.Max(range, Vector3.Distance(a, lastFirst));
                        prev = a;
                        g += speed / 60.0;
                    }
                    string what = $"{SwingNames[kind]}, a change every {frames} frames";
                    Assert.That(worstAtChange, Is.LessThanOrEqualTo(steady[kind] * 1.5f + 1e-3f),
                        what + $": no jump at a speed change ({worstAtChange:F3} units a frame; the steady worst is {steady[kind]:F3})");
                    Assert.That(range, Is.LessThan(4.5f), what + $": back at x1 the anchor stays in its envelope ({range:F2})");
                    TestContext.WriteLine($"{what}: worst at a change {worstAtChange:F3}, between changes {worstBetween:F3}, settled range {range:F2}");
                }
        }

        [Test]
        public void SteadyStateCaptureAndRonsoModsAllocateZeroBytesPerUpdate()
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))
                || !Directory.Exists(Path.Combine(bundledRoot, "ronso-hint")))
                Assert.Ignore("bundled mods missing");

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-badge-alloc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var services = new FakeServices();
                var state = new ModState { Battle = true, ArenaKnown = true, CaptureReady = true, KimahriJoined = true, Update = 1 };
                for (int e = 0; e < 3; e++)
                {
                    state.Battlers.Add(new ModBattler
                    {
                        Index = 20 + e, Enemy = true, Name = "Enemy " + e, ArenaId = e, Captures = e,
                        RonsoRage = e == 1 ? 0x306f : 0, MonsterId = 0x1032 + e,
                        HasStatusMask = true, StatusMask = e == 1 ? (1UL << BattleStatuses.BitDoom) : 0UL,
                        HasStatusCounters = true, DoomCounter = e == 1 ? 7 : 0, DoomStart = 7,
                    });
                }

                var host = new ModHost(services, state,
                    id => (id == "capture-helper" || id == "ronso-hint") ? true : (bool?)false, () => 0);
                host.LoadAll(dir, bundledRoot);
                host.Fire(ModEvent.Update); // initial sync unregisters update handlers
                host.Badges.SyncBuiltIns(state, classic: false);
                Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(3));
                Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(1));
                Assert.That(host.Handles(ModEvent.Update), Is.False, "neither badge mod runs per-update");

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int u = 2; u <= 61; u++)
                {
                    state.Update = u;
                    host.Fire(ModEvent.Update);
                    host.Badges.SyncBuiltIns(state, classic: false);
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.That(after - before, Is.EqualTo(0L),
                    "capture-helper + ronso-hint + built-in Doom must allocate 0 B across 60 steady battle updates");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        [Test]
        public void BadgeLayoutAndAvoidanceRejectUnlaidNaNViewportAndRecoverFromNaNPrevOffset()
        {
            // Regression: a freshly attached VisualElement has layout=(NaN, NaN, NaN, NaN) on frame 0 before UI Toolkit
            // runs its first layout pass (e.g. ModHudView recreated by TickBuiltInBadgesOnly after TurnOff).
            // Because (NaN <= 1f) is false in IEEE-754, NaN slipped into LayoutRow and poisoned _badgeAvoid permanently.
            var items = new[]
            {
                new BadgeRowLayout.BadgeMeasure { Index = 0, Width = 62f, Height = 24f, Bare = false },
            };
            var placed = new BadgeRowLayout.PlacedBadge[1];
            var unlaidViewport = new Rect(float.NaN, float.NaN, float.NaN, float.NaN);
            int unlaidCount = BadgeRowLayout.LayoutRow(items, float.NaN, float.NaN, unlaidViewport, 4f, 3f, 0.65f, placed, out Rect unlaidBounds);
            Assert.That(unlaidCount, Is.EqualTo(0), "unlaid NaN viewport must not emit NaN badge rects");

            var validViewport = new Rect(8f, 8f, 1584f, 1184f);
            int validCount = BadgeRowLayout.LayoutRow(items, 750f, 300f, validViewport, 4f, 3f, 0.65f, placed, out Rect baseBounds);
            Assert.That(validCount, Is.EqualTo(1));

            // Even if a previous offset were NaN, PlaceRowAvoiding and StepOffset must recover to finite coordinates
            var nanPrev = new Vector2(float.NaN, float.NaN);
            var stepped = HudAvoidance.StepOffset(nanPrev, new Vector2(0f, -12f), wasPlaced: true, motion: 0.25f);
            Assert.That(float.IsFinite(stepped.x) && float.IsFinite(stepped.y), Is.True, "StepOffset must recover from NaN prevOffset");

            Rect avoided = BadgeRowLayout.PlaceRowAvoiding(baseBounds, validViewport, ReadOnlySpan<HudKeepOut>.Empty,
                4f, nanPrev, wasPlaced: true, motion: 0.25f, out Vector2 newOff);
            Assert.That(float.IsFinite(avoided.x) && float.IsFinite(avoided.y), Is.True,
                $"PlaceRowAvoiding must return finite rect even if prevOffset was NaN (got {avoided})");
            Assert.That(float.IsFinite(newOff.x) && float.IsFinite(newOff.y), Is.True,
                $"PlaceRowAvoiding must return finite newOffset (got {newOff})");
        }
    }
}
