// FFXU (lane B614, mp-encounters): live self-check of mod API 63 on a field whose battles come quickly: random battles off for
// a walk and back when the mod is stopped, a held battle that starts by itself, a refused warp and one that goes.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-encounters --devsave=64 --mods --allow-network-mods --assume-focus [--encounters-warp=ROOM,ENTRANCE]</c>
    /// (developer save 64: Bikanel, room 137). A throwaway mod, written into the run's own mods folder, walks the leader in a
    /// circle (<c>ffxu.loop</c>) and does what the check asks by the <c>key</c> event. The F3 booster is set to its "ten times"
    /// step, so that a walk of <see cref="WalkUnits"/> without a battle says something. The room's own weights and
    /// those of a room not entered are read first. Steps, each with an <c>ffx encounters:</c> line:
    /// <list type="number">
    /// <item>off: the walk meets no battle, and the game's own switch still says on;</item>
    /// <item>the mod is stopped: the next walk, by a second mod that switches nothing, meets one;</item>
    /// <item>hold: the roll's battle is told and waits about 8 s, then starts by itself;</item>
    /// <item>warp: refused in that battle, to rooms no mod may name (title, reset, Eternal Calm, 0 to 2, game over, the dead
    /// end 365, leftovers) and to an entrance the room lacks; then one that arrives.</item>
    /// </list>
    /// </summary>
    internal sealed class EncountersSelfTest : MonoBehaviour
    {
        private const string Off = "encounters-off", Hold = "encounters-hold";
        private const int EncounterBooster = 0x3d; // F3
        private const float WalkUnits = 600, MostWalkUnits = 6000;
        private const double StuckSeconds = 5;
        private const int NotEntered = 97; // a room with random battles that this run never enters
        private bool _started, _done;
        private string _said = "";
        private float _walked, _x, _z;
        private bool _placed;
        private double _moved;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-encounters")) return;
            var test = new GameObject("Encounters check").AddComponent<EncountersSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string mods = Path.Combine(Paths.Data, "selftest-encounters-mods"), bundled = Path.Combine(Paths.Data, "selftest-encounters-bundled");
            try
            {
                foreach (var folder in new[] { mods, bundled }) if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.CreateDirectory(bundled);
                foreach (string id in new[] { Off, Hold })
                {
                    string dir = Path.Combine(mods, id);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "mod.toml"),
                        $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = 63\nnet = true\nshared_battle = true\n");
                    File.WriteAllText(Path.Combine(dir, "main.lua"), Lua);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the mods folders: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = mods;
            ModRuntime.BundledOverride = bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-encounters-stores");
        }

        /// <summary>Each order's answer goes into the store, where the check reads it.</summary>
        private const string Lua = @"
local function answer(...)
  local t = {...}
  for i = 1, select('#', ...) do t[i] = tostring(t[i]) end
  ffxu.store.said = table.concat(t, ' ')
  ffxu.log(ffxu.store.said)
end
local orders = {
  off = function() return ffxu.encounters.set(false) end,
  hold = function() return ffxu.encounters.hold(true) end,
  enabled = function() return ffxu.encounters.enabled() end,
  walk = function() return ffxu.loop.start{ radius = 40 } end,
  stand = function() return ffxu.loop.stop() end,
  zone = function()
    local z, why = ffxu.encounters.zone()
    if not z then return z, why end
    local n = 0
    for _, g in ipairs(z.groups) do n = n + #g.formations end
    return z.room, z.map, #z.groups, n
  end,
}
-- the weights of a room's first group
local function weights(room)
  local z, why = ffxu.encounters.zone(room)
  if not z or not z.groups[1] then return nil, why end
  local t = {}
  for i, f in ipairs(z.groups[1].formations) do t[i] = f.weight end
  return table.concat(t, ' ')
end
ffxu.on('key', function(order)
  local of = order:match('^weights (%d+)$')
  if of then return answer(order, weights(tonumber(of))) end
  local room, entrance = order:match('^warp (%d+) (%d+)$')
  if room then return answer(order, ffxu.field.warp(tonumber(room), tonumber(entrance))) end
  answer(order, orders[order]())
end)
ffxu.on('encounter_roll', function(label, seconds)
  ffxu.store.rolls = (ffxu.store.rolls or 0) + 1
  ffxu.store.label = label
  ffxu.log('encounter_roll', label, seconds)
end)
";

        private void Update()
        {
            if (_started || _done || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            SelfTestSteps.Start(this, Run(host), GameSettings.Int("selftest-timeout", 300), detail => Finish(false, detail));
        }

        private static double Now => Time.realtimeSinceStartupAsDouble;
        private static ModHost? Mods => ModRuntime.Instance is { On: true } rt ? rt.Host : null;

        private static void Say(FormattableString line) => Debug.Log("ffx encounters: " + line.ToString(CultureInfo.InvariantCulture));

        /// <summary>Tells mod <paramref name="id"/> to do <paramref name="order"/>; what it answered is in <see cref="_said"/>.</summary>
        private bool Order(string id, string order)
        {
            _said = "";
            if (Mods is not { } mods || mods.Find(id) is not { Running: true } m) { _said = id + " does not run"; return false; }
            mods.BoundKey(id, order);
            _said = m.Store?.Get("said").CastToString() ?? "";
            return _said.StartsWith(order + " true", StringComparison.Ordinal);
        }

        private int Rolls() => (int)(Mods?.Find(Hold)?.Store?.Get("rolls").CastToNumber() ?? 0);

        private static bool Field(GameHost host) => host.View.Current is { } s && s.Save.Valid && !s.World.Battle && s.World.PlayerControl
            && !s.World.MapLoading && !s.World.MapChange && !s.World.SceneLoading && !s.World.Fading && s.Messages.Count == 0
            && StateView3D.Instance is { LoadHolding: false } view && view.MapLevel == s.World.Level;

        private static bool InBattle(GameHost host) => host.View.Current is { World: { Battle: true } };

        private IEnumerator Until(Func<bool> met, double seconds)
        {
            for (double end = Now + seconds; !met() && Now < end;) yield return null;
        }

        /// <summary>The leader's way over the ground since the last call; a jump no walk makes counts nothing.</summary>
        private void Walk()
        {
            if (ModRuntime.Instance is not { State: { HasLeader: true } st }) { _placed = false; return; }
            float dx = st.LeaderX - _x, dz = st.LeaderZ - _z, step = Mathf.Sqrt(dx * dx + dz * dz);
            if (_placed && step > 0.01f && step < 20) { _walked += step; _moved = Now; }
            (_x, _z, _placed) = (st.LeaderX, st.LeaderZ, true);
        }

        /// <summary>Lets <paramref name="id"/> walk its circle until <paramref name="until"/>, a battle or a leader who stands
        /// still; what ended it, or null.</summary>
        private IEnumerator Circle(GameHost host, string id, Func<bool> until, Action<string?> ended)
        {
            yield return Until(() => Field(host), 30);
            yield return Until(() => Order(id, "walk"), 10);
            if (Mods is not { LoopActive: true }) { ended("the walk did not start: " + _said); yield break; }
            _walked = 0; _placed = false; _moved = Now;
            string? why = null;
            while (!until())
            {
                Walk();
                if (InBattle(host)) { why = "battle"; break; }
                if (Now - _moved > StuckSeconds) { why = FormattableString.Invariant($"the leader stands still after {_walked:F0} units ({Mods?.LoopLastEnd})"); break; }
                yield return null;
            }
            Order(id, "stand");
            ended(why);
        }

        private IEnumerator Leave(GameHost host)
        {
            // the battle has to be up before it can be left
            for (double next = 0, end = Now + 60; Now < end && !Field(host);)
            {
                if (InBattle(host) && Now >= next) { host.Game.RequestBattleLeave(); next = Now + 3; }
                yield return null;
            }
        }

        private IEnumerator Run(GameHost host)
        {
            yield return Until(() => Field(host) && Mods != null, SelfTestProgress.BootStallSeconds);
            if (!Field(host) || Mods == null) { Finish(false, "no field with the player's control and running mods"); yield break; }
            int room = host.View.Current.World.Map;
            for (double end = Now + 20, next = 0; Now < end && !(host.Game.TryEncounters(out var e) && e.Mode == 2);)
            {
                if (Now >= next) { SelfTestInput.TapIfIdle(host, EncounterBooster, 3); next = Now + 0.6; }
                yield return null;
            }
            if (!host.Game.TryEncounters(out var s) || s.Mode != 2) { Finish(false, $"the encounter booster is at {s.Mode}, wanted 2"); yield break; }
            Order(Off, "zone");
            Say($"room {room}, {_said} (room, encounter map, groups, formations); game {s.GameOn}, booster {s.Mode}, gear {s.GearOn}");
            foreach (int of in new[] { room, NotEntered })
            {
                Order(Off, FormattableString.Invariant($"weights {of}"));
                Say($"in room {room}: {_said}");
                if (_said.IndexOfAny("123456789".ToCharArray(), FormattableString.Invariant($"weights {of} ").Length) < 0) { Finish(false, "no weight above 0: " + _said); yield break; }
            }

            // 1. off for a walk
            if (!Order(Off, "off")) { Finish(false, _said); yield break; }
            Order(Off, "enabled");
            string enabled = _said;
            string? why = null;
            yield return Circle(host, Off, () => _walked >= WalkUnits, w => why = w);
            host.Game.TryEncounters(out s);
            Say($"off: {_walked:F0} units, ended by {why ?? "the check"}; {enabled}; game {s.GameOn}, off {s.Off}");
            if (why != null || s.GameOn != 1 || s.Off != 1 || enabled != "enabled false " + Off) { Finish(false, "random battles off: " + (why ?? enabled)); yield break; }

            // 2. the mod stops: they come again
            Mods!.StopModForTest(Off);
            host.Game.TryEncounters(out s);
            Order(Hold, "enabled");
            Say($"mod stopped: {_said}; off {s.Off}");
            if (s.Off != 0 || _said != "enabled true") { Finish(false, "after the stop: " + _said); yield break; }
            yield return Circle(host, Hold, () => _walked >= MostWalkUnits, w => why = w);
            Say($"on again: {_walked:F0} units, ended by {why ?? "the check"}; held {Rolls()}");
            if (why != "battle" || Rolls() != 0) { Finish(false, "random battles back: " + (why ?? "none came")); yield break; }
            yield return Leave(host);

            // 3. a held one starts by itself
            if (!Order(Hold, "hold")) { Finish(false, _said); yield break; }
            yield return Circle(host, Hold, () => _walked >= MostWalkUnits || Rolls() > 0, w => why = w);
            double told = Now;
            host.Game.TryEncounters(out s);
            Say($"hold: {_walked:F0} units, told {Rolls()}, ended by {why ?? "the check"}; label 0x{s.Label:x}, {s.LeftMs} ms left, battle {InBattle(host)}");
            if (Rolls() != 1 || why != null || s.LeftMs == 0) { Finish(false, "no battle was held: " + (why ?? "none came")); yield break; }
            Order(Hold, FormattableString.Invariant($"warp {room} 0"));
            Say($"while it waits: {_said}");
            bool refused = _said.Contains(" false ");
            yield return Until(() => InBattle(host), 20);
            double waited = Now - told;
            Say($"held battle: started by itself after {waited:F1} s, scene 0x{host.Game.BattleScene():x}, told {Rolls()}");
            // the limit is 8 s; the rest is the battle's own load
            if (!InBattle(host) || waited < 6 || Rolls() != 1 || !refused) { Finish(false, $"the held battle: {waited:F1} s, warp refused {refused}"); yield break; }

            // 4. warps
            // twice: on the battle's first frame, where the mods' own state may be a frame behind and the native gate says no
            // in its own words, and a second later
            for (int ask = 0; ask < 2; ask++)
            {
                Order(Hold, FormattableString.Invariant($"warp {room} 0"));
                Say($"in the battle: {_said}");
                if (!_said.EndsWith("false in a battle", StringComparison.Ordinal) && (ask > 0 || !_said.EndsWith("false cannot warp during a battle", StringComparison.Ordinal)))
                {
                    Finish(false, "a warp in a battle: " + _said);
                    yield break;
                }
                yield return new WaitForSecondsRealtime(1);
            }
            yield return Leave(host);
            yield return Until(() => Field(host), 30);
            foreach (string to in new[] { "23 0", "399 0", "393 0", "398 0", "0 0", "1 0", "2 0", "292 0", "365 0", "230 0", "240 0", "321 0", "352 0",
                FormattableString.Invariant($"{room} 200") })
            {
                Order(Hold, "warp " + to);
                Say($"in the field: {_said}");
                // "room N ...": the target is refused, not the moment
                if (!_said.Contains(" false room ")) { Finish(false, "a warp that had to be refused: " + _said); yield break; }
            }
            string[] target = (GameSettings.Arg("encounters-warp") ?? "136,1").Split(',');
            if (target.Length != 2 || !int.TryParse(target[0], out int toRoom) || !int.TryParse(target[1], out int toEntrance)) { Finish(false, "--encounters-warp takes ROOM,ENTRANCE"); yield break; }
            yield return Until(() => Order(Hold, FormattableString.Invariant($"warp {toRoom} {toEntrance}")), 10);
            string went = _said;
            yield return Until(() => Field(host) && host.View.Current.World.Map == toRoom, 60);
            var w2 = host.View.Current!.World;
            Say($"{went}: in room {w2.Map}, entrance {w2.Entrance}, {w2.Level}");
            if (w2.Map != toRoom || w2.Entrance != toEntrance || !Field(host)) { Finish(false, "the warp: " + went); yield break; }
            Finish(true, "off for a walk and back with the mod's stop, a held battle by itself, warps refused and taken");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-encounters: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
