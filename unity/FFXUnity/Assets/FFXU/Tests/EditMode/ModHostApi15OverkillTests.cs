// FFXU (lane B328, lua-overkill): EditMode tests for Mod API 15 overkill thresholds/left, Sensor/NO_OVERKILL/scanned
// state, Sensor-gated vs always-available raw battler twins, 88-byte FXBV parsing, and steady-frame allocation.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModHostApi15OverkillTests
    {
        private string _dir;
        private FakeModServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-api15-overkill-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new FakeModServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        // ---- FXBV 88-byte wire parsing -----------------------------------------------------------------------------

        private static byte[] BuildFxbv(
            int battlerSize,
            int index,
            byte flags,
            byte extraFlags,
            ulong statusMask,
            int overkillThreshold,
            int overkillLeft)
        {
            var b = new List<byte>();
            void U16(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }
            void U32(uint v) { U16((int)(v & 0xffff)); U16((int)(v >> 16)); }
            void U64(ulong v) { U32((uint)(v & 0xffffffffu)); U32((uint)(v >> 32)); }

            // FXBV v6 header (76 bytes)
            U32(0x56425846); U16(6); U16(76); U32(77);
            b.Add(1); b.Add(0); b.Add(0xff); b.Add(3);
            U32(0); U16(0x3000); b.Add(0); b.Add(0);
            U32(0); U16(0xffff); b.Add(1); b.Add(0); // 1 battler, 0 turns
            U16(0); U16(0); U32(0);
            b.Add((byte)battlerSize); b.Add(0); b.Add(0); b.Add(8); U32(0);
            b.Add(0); b.Add(0); U16(0);
            for (int i = 0; i < 16; i++) b.Add(0);
            b.Add(0); b.Add(44); b.Add(20); b.Add(0);
            b.Add(0); b.Add(0); b.Add(0); b.Add(2); // battle_active = 1

            int start = b.Count;
            b.Add((byte)index);
            b.Add(flags);
            b.Add(0x14);
            b.Add(0);
            U16(index >= 20 ? 0x1046 : index);
            U16(index >= 20 ? 10 : index);
            b.Add(0); b.Add(4); b.Add(10); b.Add(extraFlags);
            b.Add((byte)'F'); b.Add((byte)'o'); b.Add((byte)'e'); b.Add((byte)'1');
            while (b.Count < start + 52) b.Add(0);
            b.Add(12); b.Add(20); b.Add(0); b.Add(1);
            for (int k = 0; k < 4; k++) b.AddRange(BitConverter.GetBytes(0f));
            if (battlerSize >= 80) U64(statusMask);
            if (battlerSize >= 88)
            {
                U32(unchecked((uint)overkillThreshold));
                U32(unchecked((uint)overkillLeft));
            }
            while (b.Count < start + battlerSize) b.Add(0);
            return b.ToArray();
        }

        [Test]
        public void BattleViewParses88ByteOverkillFieldsSensorHiddenAndScanBit()
        {
            ulong scanMask = 1UL << BattleStatuses.BitScan;
            var wire88 = BuildFxbv(88, index: 20, flags: 0x11, extraFlags: 4 | 2, statusMask: scanMask,
                overkillThreshold: 1200, overkillLeft: 350);
            var view = new BattleView();
            Assert.That(view.Parse(wire88, wire88.Length), Is.True);
            var b = view.Find(20);
            Assert.That(b, Is.Not.Null);
            Assert.That(b.HasOverkillValues, Is.True);
            Assert.That(b.OverkillThreshold, Is.EqualTo(1200));
            Assert.That(b.OverkillLeft, Is.EqualTo(350));
            Assert.That(b.SensorHidden, Is.True);
            Assert.That(b.OverkillSpent, Is.True);
            Assert.That(b.Overkill, Is.True);
            Assert.That(b.Scanned, Is.True);

            // Backward compatibility: older 80-byte records parse cleanly with zeroes
            var wire80 = BuildFxbv(80, index: 20, flags: 0x11, extraFlags: 1, statusMask: 0UL,
                overkillThreshold: 999, overkillLeft: 999);
            var oldView = new BattleView();
            Assert.That(oldView.Parse(wire80, wire80.Length), Is.True);
            var oldB = oldView.Find(20);
            Assert.That(oldB.HasOverkillValues, Is.False);
            Assert.That(oldB.OverkillThreshold, Is.EqualTo(0));
            Assert.That(oldB.OverkillLeft, Is.EqualTo(0));
            Assert.That(oldB.SensorHidden, Is.False);
            Assert.That(oldB.OverkillFlag, Is.True);
            Assert.That(oldB.Scanned, Is.False);
        }

        [Test]
        public void IsRevealedRespectsPartySensorHiddenAndScanRules()
        {
            // Party is always revealed
            Assert.That(ModRuntime.IsRevealed(enemy: false, partySensor: false, sensorHidden: true, scanned: false), Is.True);
            // Normal enemy without Sensor or Scan: hidden
            Assert.That(ModRuntime.IsRevealed(enemy: true, partySensor: false, sensorHidden: false, scanned: false), Is.False);
            // Normal enemy with Sensor: revealed
            Assert.That(ModRuntime.IsRevealed(enemy: true, partySensor: true, sensorHidden: false, scanned: false), Is.True);
            // Sensor-hidden enemy (+0x5b8 bit 3) with Sensor alone: still hidden
            Assert.That(ModRuntime.IsRevealed(enemy: true, partySensor: true, sensorHidden: true, scanned: false), Is.False);
            // Sensor-hidden enemy once Scanned: revealed even without Sensor
            Assert.That(ModRuntime.IsRevealed(enemy: true, partySensor: false, sensorHidden: true, scanned: true), Is.True);
        }

        [Test]
        public void ResolveScannedResetsPerSlotOnReinforcementAndSupportsFallback()
        {
            var cache = new bool[BattleView.MaxBattlers + 1];

            // Slot 20 and slot 21 both scanned via live StatusMask BitScan
            Assert.That(ModRuntime.ResolveScanned(true, true, false, SensorState.NoActor, 20, cache), Is.True);
            Assert.That(ModRuntime.ResolveScanned(true, true, false, SensorState.NoActor, 21, cache), Is.True);
            Assert.That(cache[20], Is.True);
            Assert.That(cache[21], Is.True);

            // Reinforcement spawns in slot 20 with BitScan clear -> resets slot 20 only; slot 21 stays scanned
            Assert.That(ModRuntime.ResolveScanned(true, false, false, SensorState.NoActor, 20, cache), Is.False);
            Assert.That(cache[20], Is.False);
            Assert.That(cache[21], Is.True);
            Assert.That(ModRuntime.IsRevealed(enemy: true, partySensor: false, sensorHidden: false, scanned: cache[20]), Is.False);

            // Active Scan window marks only its target actor while open
            Assert.That(ModRuntime.ResolveScanned(true, false, true, 20, 20, cache), Is.True);
            Assert.That(cache[20], Is.True);
            Assert.That(ModRuntime.ResolveScanned(true, false, true, 20, 22, cache), Is.False);
            Assert.That(cache[22], Is.False);

            // Older library without StatusMask falls back to cache
            Assert.That(ModRuntime.ResolveScanned(false, false, false, SensorState.NoActor, 21, cache), Is.True);
            Assert.That(ModRuntime.ResolveScanned(false, false, false, SensorState.NoActor, 22, cache), Is.False);
        }

        [Test]
        public void OutsideBattleFlagsAreFalseAndHideTransitionClearsGatedOverkill()
        {
            WriteMod("lifecycle-probe", 15, @"
local function fmt(v) return v == nil and 'nil' or tostring(v) end
ffxu.on('update', function()
  local s = ffxu.state
  local e = s.enemies[1]
  local tail = e and (fmt(e.revealed) .. ',' .. fmt(e.overkill_threshold) .. '/' .. fmt(e.raw_overkill_threshold)
    .. ',' .. fmt(e.overkill_left) .. '/' .. fmt(e.raw_overkill_left)) or 'none'
  ffxu.log(fmt(s.battle) .. ':' .. fmt(s.sensor) .. ',' .. fmt(s.no_overkill) .. '|' .. tail)
end)
");
            // Initial state outside battle: sensor and no_overkill are false
            _state.Battle = false;
            _state.Sensor = false;
            _state.NoOverkill = false;
            var host = new ModHost(_services, _state, _ => true, () => 0);
            host.LoadAll(_dir, null);
            Assert.That(host.Find("lifecycle-probe").Running, Is.True, host.Find("lifecycle-probe").Error);
            _state.Update = 1;
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("lifecycle-probe");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("false:false,false|none"));

            // Enter battle with Sensor and NO_OVERKILL, revealed enemy
            _state.Battle = true;
            _state.Sensor = true;
            _state.NoOverkill = false;
            _state.Battlers.Add(new ModBattler
            {
                Index = 20, Name = "Flan", Enemy = true, Revealed = true, Scanned = false,
                Hp = 400, MaxHp = 400, OverkillThreshold = 473, OverkillLeft = 473,
            });
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(logs[logs.Count - 1], Is.EqualTo("true:true,false|true,473/473,473/473"));

            // Sensor turns off (revealed: true -> false): gated overkill returns to nil, raw stays set
            _state.Sensor = false;
            var e = _state.Battlers[0];
            e.Revealed = false;
            _state.Battlers[0] = e;
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            Assert.That(logs[logs.Count - 1], Is.EqualTo("true:false,false|false,nil/473,nil/473"));

            // Enemy takes partial hit while hidden: raw_overkill_left updates, gated overkill_left stays nil
            e.Hp = 300;
            e.OverkillLeft = 373;
            _state.Battlers[0] = e;
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(logs[logs.Count - 1], Is.EqualTo("true:false,false|false,nil/473,nil/373"));

            // Leave battle: sensor and no_overkill reset to false
            _state.Battle = false;
            _state.Sensor = false;
            _state.NoOverkill = false;
            _state.Battlers.Clear();
            _state.Update = 5;
            host.Fire(ModEvent.Update);
            Assert.That(logs[logs.Count - 1], Is.EqualTo("false:false,false|none"));
        }

        // ---- Mod API 15: raw vs gated fields, Sensor / NO_OVERKILL / scanned, Lua mod ------------------------------

        [Test]
        public void LuaModReadsAllApi15FieldsAcrossUnrevealedSensorScanOverkillAndNoOverkill()
        {
            WriteMod("overkill-probe", 15, @"
local function fmt(v) return v == nil and 'nil' or tostring(v) end
ffxu.on('update', function()
  local s = ffxu.state
  local lines = { 'state:' .. fmt(s.sensor) .. ',' .. fmt(s.no_overkill) }
  for _, b in ipairs(s.battlers) do
    lines[#lines + 1] = table.concat({
      'b' .. b.index,
      'e=' .. fmt(b.enemy),
      'rev=' .. fmt(b.revealed),
      'scan=' .. fmt(b.scanned),
      'hp=' .. fmt(b.hp) .. '/' .. fmt(b.raw_hp),
      'mhp=' .. fmt(b.max_hp) .. '/' .. fmt(b.raw_max_hp),
      'mp=' .. fmt(b.mp) .. '/' .. fmt(b.raw_mp),
      'mmp=' .. fmt(b.max_mp) .. '/' .. fmt(b.raw_max_mp),
      'lim=' .. fmt(b.limit) .. '/' .. fmt(b.raw_limit),
      'mlim=' .. fmt(b.limit_max) .. '/' .. fmt(b.raw_limit_max),
      'ok=' .. fmt(b.overkill),
      'okt=' .. fmt(b.overkill_threshold) .. '/' .. fmt(b.raw_overkill_threshold),
      'okl=' .. fmt(b.overkill_left) .. '/' .. fmt(b.raw_overkill_left),
    }, ' ')
  end
  ffxu.log(table.concat(lines, ' | '))
end)
");
            _state.Battle = true;
            _state.Sensor = false;
            _state.NoOverkill = false;
            _state.Battlers.Add(new ModBattler
            {
                Index = 0, Name = "Tidus", Enemy = false, Revealed = true, Scanned = false,
                Hp = 520, MaxHp = 520, Mp = 12, MaxMp = 12, Limit = 8, LimitMax = 20, LimitBar = false,
                Overkill = false, OverkillThreshold = 0, OverkillLeft = 0,
            });
            _state.Battlers.Add(new ModBattler
            {
                Index = 20, Name = "Garuda", Enemy = true, Revealed = false, Scanned = false,
                Hp = 1400, MaxHp = 1800, Mp = 40, MaxMp = 60, Limit = 7, LimitMax = 20, LimitBar = false,
                Overkill = false, OverkillThreshold = 1500, OverkillLeft = 1500,
            });

            var host = new ModHost(_services, _state, _ => true, () => 0);
            host.LoadAll(_dir, null);
            Assert.That(host.Find("overkill-probe").Running, Is.True, host.Find("overkill-probe").Error);

            // Step 1: Unrevealed enemy without Sensor
            _state.Update = 1;
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("overkill-probe");
            string step1 = logs[logs.Count - 1];
            Assert.That(step1, Does.Contain("state:false,false"));
            // Party member: revealed=true, scanned=false, all raw and gated match, overkill threshold/left = 0
            Assert.That(step1, Does.Contain("b0 e=false rev=true scan=false hp=520/520 mhp=520/520 mp=12/12 mmp=12/12 lim=8/8 mlim=20/20 ok=false okt=0/0 okl=0/0"));
            // Unrevealed enemy: gated hp/mp/limit/overkill_* are nil; all raw_* are populated
            Assert.That(step1, Does.Contain("b20 e=true rev=false scan=false hp=nil/1400 mhp=nil/1800 mp=nil/40 mmp=nil/60 lim=nil/7 mlim=nil/20 ok=false okt=nil/1500 okl=nil/1500"));

            // Step 2: Party Sensor turns on (revealed=true, scanned=false), enemy takes partial hit (left=900), limit_bar turns on
            _state.Sensor = true;
            var e = _state.Battlers[1];
            e.Revealed = true;
            e.Hp = 800;
            e.OverkillLeft = 900;
            e.LimitBar = true;
            _state.Battlers[1] = e;
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            string step2 = logs[logs.Count - 1];
            Assert.That(step2, Does.Contain("state:true,false"));
            Assert.That(step2, Does.Contain("b20 e=true rev=true scan=false hp=800/800 mhp=1800/1800 mp=40/40 mmp=60/60 lim=7/7 mlim=20/20 ok=false okt=1500/1500 okl=900/900"));

            // Step 3: Sensor turns off, enemy was Scanned (revealed=true, scanned=true), overkill reached (overkill=true, left=0)
            _state.Sensor = false;
            e.Scanned = true;
            e.Revealed = true;
            e.Hp = 0;
            e.Dead = true;
            e.Overkill = true;
            e.OverkillLeft = 0;
            _state.Battlers[1] = e;
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            string step3 = logs[logs.Count - 1];
            Assert.That(step3, Does.Contain("state:false,false"));
            Assert.That(step3, Does.Contain("b20 e=true rev=true scan=true hp=0/0 mhp=1800/1800 mp=40/40 mmp=60/60 lim=7/7 mlim=20/20 ok=true okt=1500/1500 okl=0/0"));

            // Step 4: NO_OVERKILL battle (threshold and left are 0 on both gated and raw)
            _state.NoOverkill = true;
            e.Overkill = false;
            e.OverkillThreshold = 0;
            e.OverkillLeft = 0;
            _state.Battlers[1] = e;
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            string step4 = logs[logs.Count - 1];
            Assert.That(step4, Does.Contain("state:false,true"));
            Assert.That(step4, Does.Contain("ok=false okt=0/0 okl=0/0"));
        }

        [Test]
        public void Api14ModDoesNotSeeApi15FieldsAndApi15TablesAreReadOnly()
        {
            WriteMod("old-api14", 14, @"
ffxu.on('update', function()
  local s = ffxu.state
  local e = s.enemies[1]
  ffxu.log(table.concat({
    tostring(s.sensor), tostring(s.no_overkill),
    tostring(e.scanned), tostring(e.raw_mp), tostring(e.raw_max_mp),
    tostring(e.raw_limit), tostring(e.raw_limit_max),
    tostring(e.overkill_threshold), tostring(e.raw_overkill_threshold),
    tostring(e.overkill_left), tostring(e.raw_overkill_left),
    tostring(e.raw_hp), tostring(e.overkill),
  }, ','))
end)
");
            WriteMod("ro-api15", 15, @"
ffxu.on('update', function()
  local ok1 = pcall(function() ffxu.state.sensor = true end)
  local ok2 = pcall(function() ffxu.state.enemies[1].raw_overkill_threshold = 1 end)
  ffxu.log(tostring(ok1) .. ',' .. tostring(ok2))
end)
");
            _state.Battle = true;
            _state.Sensor = true;
            _state.NoOverkill = true;
            _state.Battlers.Add(new ModBattler
            {
                Index = 20, Name = "Dingo", Enemy = true, Revealed = true, Scanned = true,
                Hp = 100, MaxHp = 125, Mp = 5, MaxMp = 10, Limit = 3, LimitMax = 10, LimitBar = true,
                Overkill = true, OverkillThreshold = 200, OverkillLeft = 50,
            });
            var host = new ModHost(_services, _state, _ => true, () => 0);
            host.LoadAll(_dir, null);
            Assert.That(host.Find("old-api14").Running, Is.True, host.Find("old-api14").Error);
            Assert.That(host.Find("ro-api15").Running, Is.True, host.Find("ro-api15").Error);
            _state.Update = 1;
            host.Fire(ModEvent.Update);

            var oldLogs = _services.Logs("old-api14");
            Assert.That(oldLogs[oldLogs.Count - 1], Is.EqualTo("nil,nil,nil,nil,nil,nil,nil,nil,nil,nil,nil,100,true"));
            var roLogs = _services.Logs("ro-api15");
            Assert.That(roLogs[roLogs.Count - 1], Is.EqualTo("false,false"));
        }

        [Test]
        public void Api15SteadyFrameAllocatesNothingAndMatchesApi14WhenHeadsMove()
        {
            // 1. Steady frame (no handler for update/frame, unchanged state) allocates 0 bytes via AllocCounter
            WriteMod("steady", 15, "ffxu.on('battle_start', function() end)");
            _state.Battle = true;
            _state.Sensor = true;
            _state.NoOverkill = false;
            for (int i = 0; i < 4; i++)
            {
                _state.Battlers.Add(new ModBattler
                {
                    Index = i < 2 ? i : 18 + i, Name = "b" + i, Enemy = i >= 2, Revealed = i != 2, Scanned = i == 3,
                    Hp = 500, MaxHp = 600, Mp = 20, MaxMp = 30, Limit = 4, LimitMax = 20, LimitBar = i == 3,
                    OverkillThreshold = i >= 2 ? 400 : 0, OverkillLeft = i >= 2 ? 250 : 0,
                    OnScreen = true, InFront = true, X = 0.5f, Y = 0.5f,
                });
            }
            var steadyHost = new ModHost(_services, _state, _ => true, () => 0);
            steadyHost.LoadAll(_dir, null);
            Assert.That(steadyHost.Find("steady").Running, Is.True, steadyHost.Find("steady").Error);
            steadyHost.Fire(ModEvent.BattleStart);
            Assert.That(Allocations.Least(() =>
            {
                if (steadyHost.Handles(ModEvent.Frame)) steadyHost.Fire(ModEvent.Frame, 0.016);
                steadyHost.Fire(ModEvent.Update);
            }), Is.EqualTo(0), "steady API 15 frame must allocate 0 blocks");

            // Also verify via AllocCounter.TotalBytes() directly on steady state
            Assert.That(AllocCounter.Available, Is.True);
            long bestBytes = long.MaxValue;
            for (int run = 0; run < 5; run++)
            {
                long start = AllocCounter.TotalBytes();
                steadyHost.Fire(ModEvent.Update);
                long delta = AllocCounter.Since(start);
                if (delta < bestBytes) bestBytes = delta;
            }
            Assert.That(bestBytes, Is.EqualTo(0), "steady API 15 update allocates 0 bytes");
            steadyHost.UnloadAll();

            // 2. When only battler heads move, API 15 allocates no more blocks than API 14
            int MoveBlocks(int api)
            {
                string root = Path.Combine(_dir, "move-api" + api);
                Directory.CreateDirectory(root);
                string folder = Path.Combine(root, "probe");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "mod.toml"),
                    $"id = \"probe\"\nname = \"probe\"\nversion = \"1.0\"\napi = {api}\n");
                File.WriteAllText(Path.Combine(folder, "main.lua"), "ffxu.on('update', function() end)");
                var host = new ModHost(_services, _state, _ => true, () => 0);
                host.LoadAll(root, null);
                Assert.That(host.Find("probe").Running, Is.True, host.Find("probe").Error);
                int frame = 0;
                void Step()
                {
                    for (int k = 0; k < 20; k++)
                    {
                        frame++;
                        for (int i = 0; i < _state.Battlers.Count; i++)
                        {
                            var b = _state.Battlers[i];
                            b.X = 0.25f + (frame % 97) * 0.005f;
                            b.Y = 0.25f + (frame % 89) * 0.005f;
                            _state.Battlers[i] = b;
                        }
                        _state.Update = frame;
                        host.Fire(ModEvent.Update);
                    }
                }
                Step();
                int blocks = Allocations.Least(Step);
                host.UnloadAll();
                return blocks;
            }
            int api14 = MoveBlocks(14), api15 = MoveBlocks(15);
            Assert.That(api15, Is.EqualTo(api14), $"API 15 allocated {api15} blocks vs API 14's {api14}");
        }

        private void WriteMod(string id, int api, string lua)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0\"\napi = {api}\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private sealed class FakeModServices : IModServices
        {
            private readonly Dictionary<string, List<string>> _logs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public List<string> Logs(string id) => _logs.TryGetValue(id, out var l) ? l : new List<string>();
            public void Log(string modId, string text, bool error)
            {
                if (!_logs.TryGetValue(modId, out var l)) _logs[modId] = l = new List<string>();
                l.Add(text);
            }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public void Toast(string modId, string text, bool error) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "none"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "none"; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }
        }
    }
}
