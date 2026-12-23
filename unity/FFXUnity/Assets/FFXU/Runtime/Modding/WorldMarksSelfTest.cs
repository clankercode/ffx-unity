// FFXU (lane B602, mp-world-marks): live self-check of mod API 62's marks: when the world labels are hidden, and a ping's end.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-world-marks --devsave=7 --mods --assume-focus [--battle=F,G,N] [--world-marks-room=MAP]</c>: a throwaway
    /// mod, written into the run's own mods folder, stands a label over the leader's place and sets a ping with
    /// <c>ttl = 2</c>, 60 updates later, in each room it gets control in. The check reads the labels' alpha every frame: 1 in the field; 0 while
    /// the Esc menu is open; 0 through a room load (to MAP, default 17, Besaid village), then 1 again there; 0 in a battle
    /// (default 8,0,4). The ping is read 1.5 s after it was set (half faded) and at 2.5 s (gone).
    /// </summary>
    internal sealed class WorldMarksSelfTest : MonoBehaviour
    {
        private const string ModId = "world-marks-check";
        private bool _started, _done;
        /// <summary>Frames in the state watched, those that drew a label in it, and how long it has held.</summary>
        private int _held, _wrong, _run;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-world-marks")) return;
            var test = new GameObject("World marks check").AddComponent<WorldMarksSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string mods = Path.Combine(Paths.Data, "selftest-world-marks-mods"), bundled = Path.Combine(Paths.Data, "selftest-world-marks-bundled");
            try
            {
                foreach (var folder in new[] { mods, bundled }) if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.CreateDirectory(bundled);
                string dir = Path.Combine(mods, ModId);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "mod.toml"), $"id = \"{ModId}\"\nname = \"World marks check\"\nversion = \"1.0.0\"\napi = 62\n");
                File.WriteAllText(Path.Combine(dir, "main.lua"), @"
local early, why = ffxu.world.label{ x = 0, y = 0, z = 0, text = 'too early' }
ffxu.log('at load', tostring(early), tostring(why))
local made, updates
ffxu.on('update', function()
  local s = ffxu.state
  if not s.control or not s.leader or not s.leader.x then return end
  local l = s.leader
  if s.map == made then
    updates = updates + 1
    if updates == 60 then ffxu.map_markers.set('ping', { room = made, x = l.x + 20, y = l.y, z = l.z, icon = 'ping', ttl = 2 }) end
    return
  end
  made, updates = s.map, 0
  ffxu.world.label{ room = made, x = l.x, y = l.y - 20, z = l.z, text = 'Room ' .. made, icon = 'player' }
end)
");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the mods folders: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = mods;
            ModRuntime.BundledOverride = bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-world-marks-stores");
        }

        private void Update()
        {
            if (_started || _done || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static float Alpha => ModRuntime.Instance?.WorldLabelsView?.Alpha ?? 0;
        private static int Shown => ModRuntime.Instance?.WorldLabelsView?.ShownLabels ?? 0;
        private static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>One frame of a state that must hide the labels. The state may begin after the mods' own tick: its first two frames are not judged.</summary>
        private void Hidden(bool state)
        {
            _run = state ? _run + 1 : 0;
            if (_run <= 2) return;
            _held++;
            if (Alpha > 0) _wrong++;
        }

        /// <summary>The game loads a room, the loading screen is up, or the room drawn is not yet the one the game is in.</summary>
        private static bool Leaving(GameHost host) => host.View.Current is { } s
            && (s.World.MapLoading || s.World.MapChange || FFXU.Runtime.Setup.LoadingScreen.Instance is { Shown: true }
                || StateView3D.Instance is { } view && view.MapLevel != s.World.Level);

        private string _load = "";
        /// <summary>One line whenever what the game says of the load changes.</summary>
        private void LogLoad(GameHost host)
        {
            if (host.View.Current is not { } s) return;
            var w = s.World;
            string now = $"map {w.Map} level {w.Level} drawn {StateView3D.Instance?.MapLevel} change {w.MapChange} map-load {w.MapLoading} scene-load {w.SceneLoading} "
                + $"characters {w.CharactersLoading != 0} fading {w.Fading} control {w.PlayerControl} screen {FFXU.Runtime.Setup.LoadingScreen.Instance is { Shown: true }} "
                + $"label {(Alpha > 0 ? "on" : "off")} shown {Shown}";
            if (now == _load) return;
            _load = now;
            Debug.Log($"ffx world-marks: load frame {Time.frameCount} update {s.Update}: {now}");
        }

        private string HiddenResult(string what)
        {
            string said = string.Format(CultureInfo.InvariantCulture, "{0}: {1} frames, {2} with a label", what, _held, _wrong);
            Debug.Log("ffx world-marks: " + said);
            bool ok = _held > 0 && _wrong == 0;
            _held = _wrong = _run = 0;
            return ok ? null : said;
        }

        private IEnumerator Until(Func<bool> met, double seconds)
        {
            for (double end = Now + seconds; !met() && Now < end;) yield return null;
        }

        private IEnumerator Run(GameHost host)
        {
            bool Field() => Ui.Instance is { Pause: { Warm: true, Blocking: false } } && host.View.Current is { } s && s.Save.Valid
                && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;
            bool Labelled(int room) => Field() && host.View.Current.World.Map == room && Alpha >= 1 && Shown == 1;

            // the ping first, from the moment the mod set it: the Esc menu may still be warming up then
            ModRuntime mods = null;
            ModMapMarker ping = null;
            yield return Until(() => (mods = ModRuntime.Instance) != null && (ping = mods.Host?.Markers.Find(ModId, "ping")) != null, SelfTestProgress.BootStallSeconds);
            if (ping == null) { Finish(false, "the check's mod set no ping (no field with the player's control?)"); yield break; }
            double set = ping.Until - ping.Ttl;
            var drawn = new MapMarkerList(MarkerMesh.Capacity);
            int PingAlpha()
            {
                drawn.Clear();
                mods.Host.Markers.Collect(drawn);
                for (int i = 0; i < drawn.Count; i++) if (drawn[i].Icon == MarkerKind.Mod && drawn[i].Look == MarkerKind.Ping) return drawn[i].Colour.a;
                return 0;
            }
            int whole = PingAlpha();
            yield return Until(() => mods.Host.Markers.Clock() >= set + 1.5, 5);
            double at = mods.Host.Markers.Clock() - set;
            int half = PingAlpha();
            int want = (int)(255 * ModMarkerRegistry.Fade(ping.Until, set + at));
            yield return Until(() => mods.Host.Markers.Clock() >= set + 2.5, 5);
            int gone = PingAlpha();
            string said = string.Format(CultureInfo.InvariantCulture, "ping ttl 2: alpha {0} at first, {1} at {2:F2} s, {3} at 2.5 s, held {4}",
                whole, half, at, gone, mods.Host.Markers.Find(ModId, "ping") != null);
            Debug.Log("ffx world-marks: " + said);
            if (whole < 250 || half <= 0 || half >= 200 || Mathf.Abs(half - want) > 12 || gone != 0 || mods.Host.Markers.Find(ModId, "ping") != null)
            { Finish(false, said); yield break; }

            // the field
            yield return Until(Field, 30);
            if (!Field()) { Finish(false, "no field with the player's control"); yield break; }
            int first = host.View.Current.World.Map;
            yield return Until(() => Labelled(first), 10);
            if (!Labelled(first)) { Finish(false, $"in the field: alpha {Alpha}, {Shown} labels drawn"); yield break; }
            Debug.Log($"ffx world-marks: field, room {first}: alpha {Alpha}, {Shown} label");

            // the Esc menu, held for a second
            var pause = Ui.Instance.Pause;
            pause.Open(host, host.Game, false);
            yield return Until(() => pause.Blocking, 5);
            for (double end = Now + 1; Now < end;) { Hidden(pause.Blocking); yield return null; }
            pause.Resume();
            if (HiddenResult("Esc menu") is { } menu) { Finish(false, menu); yield break; }
            yield return Until(() => Labelled(first), 10);
            if (!Labelled(first)) { Finish(false, $"after the Esc menu: alpha {Alpha}, {Shown} labels drawn"); yield break; }

            // a room load
            int room = GameSettings.Int("world-marks-room", 17);
            yield return Until(() => string.IsNullOrEmpty(host.Game.MapJumpRefusal(room, 0)), 30);
            if (!host.Game.RequestMapJump(room, 0)) { Finish(false, $"the jump to {room} was refused: {host.Game.LastError}"); yield break; }
            for (double end = Now + 60; Now < end && !Labelled(room);)
            {
                Hidden(Leaving(host));
                LogLoad(host);
                yield return null;
            }
            if (HiddenResult("room load") is { } load) { Finish(false, load); yield break; }
            if (!Labelled(room)) { Finish(false, $"in room {room}: alpha {Alpha}, {Shown} labels drawn"); yield break; }
            Debug.Log($"ffx world-marks: room {room}: alpha {Alpha}, {Shown} label");

            // a battle
            var p = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
            if (p.Length != 3 || !int.TryParse(p[0], out int f) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int n)) { Finish(false, "--battle takes F,G,N"); yield break; }
            if (!host.Game.RequestBattle(f, g, n)) { Finish(false, "the battle was refused: " + host.Game.LastError); yield break; }
            yield return Until(() => host.View.Current is { } s && s.World.Battle, 30);
            for (double end = Now + 4; Now < end;) { Hidden(host.View.Current is { } s && s.World.Battle); yield return null; }
            if (HiddenResult("battle") is { } battle) { Finish(false, battle); yield break; }
            Finish(true, "labels hidden in the Esc menu, a room load and a battle; the ping faded and went");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-world-marks: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
