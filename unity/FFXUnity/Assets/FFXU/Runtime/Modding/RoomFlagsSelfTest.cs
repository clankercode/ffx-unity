// FFXU (lane B445, room-flags): live self-check for the bundled Room Flags mod on a developer save in the Via Purifico
// gate room (map 198, bvyt09). Esc › Mods lists the room's flags; "Set 1 & reload" closes the gate (the game's own
// one-way flag save+0x1f8, which its line sensor w65 sets behind the player), "Set 0 & reload" opens it again. Each
// step checks the save byte through the room_flags state and that the gate's map group moved, and takes a picture of
// the room and one of the gate from a fixed free-camera spot.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B445 live check:
    /// <c>--selftest-room-flags --devsave=73 --mods --language=en --assume-focus --mute [--room-flags-shots=DIR]</c>.
    /// </summary>
    internal sealed class RoomFlagsSelfTest : MonoBehaviour
    {
        private const string ModId = "room-flags";
        private const int GateMap = 198; // bvyt0900, Via Purifico
        private const int GateOffset = 0x1f8; // save+0x1f8: closes the gate in map group 8 (w21); set by line sensor w65
        private const uint GateGroup = 8; // WorkerSetType4(8): the meshes' m_groupID, not the SceneObject id
        private const string GateRowId = "flag-1f8";

        private string _folder = "", _bundled = "", _stores = "", _shotsDir = "";
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private uint _frameAtClick;
        private SelfTestInput _input;
        private Bounds? _gateOpen;
        private Vector3 _gateAt, _gateSide;
        private float _gateReach;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-room-flags") && GameSettings.Arg("selftest-room-flags") == null) return;
            var test = new GameObject("Room flags check").AddComponent<RoomFlagsSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-room-flags-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-room-flags-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-room-flags-stores");
            string shots = GameSettings.Arg("room-flags-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "room-flags-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            try { test.Prepare(); }
            catch (Exception e)
            {
                test.Finish(false, "preparing the room-flags copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._stores;
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores, _shotsDir })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string toml = File.ReadAllText(Path.Combine(src, "mod.toml"));
            if (!toml.Contains("enabled = false")) throw new IOException("room-flags mod.toml lacks 'enabled = false'");
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(dst, "mod.toml"), toml.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(src, "main.lua"), Path.Combine(dst, "main.lua"));
        }

        private void Start()
        {
            // Lane B543: anything thrown before the steps run would end the check with no verdict line: a FAIL line then.
            try { Begin(); }
            catch (Exception e) { Finish(false, "the check did not start: " + e.GetType().Name + ": " + e.Message); }
        }

        private void Begin()
        {
            if (_done) return;
            _input = new SelfTestInput("RoomFlags");
            var host = GameHost.Instance;
            _host = host;
            if (host == null) { Finish(false, "no GameHost"); return; }
            SelfTestSteps.Start(this, Run(host), GameSettings.Int("selftest-timeout", 300), detail => Finish(false, detail));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = true;

            // 1. field control in the gate room, the mod running, the gate flag listed
            yield return WaitField(host, deadline);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true })
            { Finish(false, "room-flags mod is not running"); yield break; }
            int map = host.View.Current.World.Map;
            if (map != GateMap) { Finish(false, $"the devsave is in room {map}, not the Via Purifico gate room {GateMap}"); yield break; }
            var state = RoomFlags(mods);
            if (state == null || (bool?)state["ready"] != true) { Finish(false, "room_flags not ready: " + state); yield break; }
            Log($"field ready: map={map} event={state["event"]} entrance={state["entrance"]} flags={Count(state)}: {Describe(state)}");
            int? start = FlagValue(state, GateOffset);
            if (start == null) { Finish(false, $"save+0x{GateOffset:x} is not listed for room {map}"); yield break; }
            var objStart = Objects(host);
            Log($"gate flag at start: {start}; {objStart.Count} map objects");
            yield return Shot("01-field-start");
            if (start == 0) _gateOpen = GateBounds(host);

            // 2. Esc › Mods: the gate row, then "Set 1 & reload" (the gate the game closes behind the player)
            yield return Press(ui, "Set 1 & reload");
            if (_done) yield break;
            yield return WaitReload(host, deadline);
            if (_done) yield break;
            state = RoomFlags(mods);
            if (FlagValue(state, GateOffset) != 1) { Finish(false, "after Set 1 & reload the flag reads " + FlagValue(state, GateOffset)); yield break; }
            yield return WaitSeconds(3.0); // the room's scripts place the gate
            var objClosed = Objects(host);
            Log($"closed: flag=1 entrance={state["entrance"]}; moved since start: {Moved(objStart, objClosed)}");
            yield return Shot("03-field-gate-closed");
            yield return GateShots(host, "03b-gate-closed", closed: true);
            if (_done) yield break;

            // 3. Esc › Mods again: "Set 0 & reload" opens it
            yield return Press(ui, "Set 0 & reload");
            if (_done) yield break;
            yield return WaitReload(host, deadline);
            if (_done) yield break;
            state = RoomFlags(mods);
            if (FlagValue(state, GateOffset) != 0) { Finish(false, "after Set 0 & reload the flag reads " + FlagValue(state, GateOffset)); yield break; }
            yield return WaitSeconds(3.0);
            var objOpen = Objects(host);
            string moved = Moved(objClosed, objOpen);
            Log($"open: flag=0 entrance={state["entrance"]}; moved since closed: {moved}");
            yield return Shot("05-field-gate-open");
            yield return GateShots(host, "05b-gate-open", closed: false);
            if (_done) yield break;
            if (moved == "none") { Finish(false, "no map object moved or changed visibility between the closed and open gate"); yield break; }
            if (!moved.Contains($"(group {GateGroup})", StringComparison.Ordinal))
            { Finish(false, $"map group {GateGroup} (the gate) did not move between closed and open: {moved}"); yield break; }

            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"room {map}: save+0x{GateOffset:x} {start} -> 1 (Set 1 & reload) -> 0 (Set 0 & reload) from Esc › Mods; "
                + $"objects moved closed->open: {moved}; stills in {_shotsDir}");
        }

        // ---- the Mods page ------------------------------------------------------------------------------------------

        private IEnumerator Press(Ui ui, string buttonText)
        {
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open the Esc menu"); yield break; }
            for (int i = 0; i < 12 && ui.Pause.Cursor != (int)PauseView.HomeRow.Mods; i++) yield return _input.Tap(Key.UpArrow);
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Mods) { Finish(false, "Mods row unreachable"); yield break; }
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            if (ui.Pause.Screen != "Mods") { Finish(false, "Mods page did not open"); yield break; }
            yield return WaitFrames(6);
            var mp = ui.Pause.ModsViewForTest;
            if (mp.Current == ModActionsView.Level.Mods)
            {
                int g = FindRow(mp, "Room Flags");
                if (g < 0) { Finish(false, "Room Flags not listed on the Mods page"); yield break; }
                mp.Select(g, true);
                yield return WaitFrames(6);
            }
            mp.SetSectionCollapsedForTest("flags", false);
            yield return Wait(() => FindRow(mp, "save+0x1f8") >= 0, 5.0);
            int row = FindRow(mp, "save+0x1f8");
            if (row < 0) { Finish(false, "the gate row is not on the Mods page: " + Rows(mp)); yield break; }
            mp.Select(row, false);
            yield return WaitFrames(8);
            Log($"Mods page row {row}: '{mp.RowText(row)}'");
            yield return Shot(buttonText.StartsWith("Set 1", StringComparison.Ordinal) ? "02-mods-before-close" : "04-mods-before-open");
            var buttons = mp.RowButtonsForTest(row);
            int index = -1;
            var names = new StringBuilder();
            for (int i = 0; i < buttons.Count; i++)
            {
                names.Append(i == 0 ? "" : ", ").Append(buttons[i].text);
                if (buttons[i].text == buttonText) index = i;
            }
            if (index < 0) { Finish(false, $"no '{buttonText}' button on the gate row ({names})"); yield break; }
            _frameAtClick = GameHost.Instance?.View.Current?.World.EventFrame ?? 0;
            if (!mp.ClickButtonForTest(row, index)) { Finish(false, $"could not click '{buttonText}'"); yield break; }
            Log($"clicked '{buttonText}' (buttons: {names})");
            yield return WaitFrames(4);
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);
            yield return Wait(() => !ui.Pause.Blocking, 3.0);
            if (ui.Pause.Blocking) Finish(false, "Esc menu did not close");
        }

        private static int FindRow(ModActionsView page, string needle)
        {
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains(needle)) return i;
            return -1;
        }

        private static string Rows(ModActionsView page)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < page.RowCount; i++) sb.Append(i == 0 ? "" : " | ").Append(page.RowText(i));
            return sb.ToString();
        }

        // ---- the room's state ---------------------------------------------------------------------------------------

        private static JObject RoomFlags(ModRuntime mods)
        {
            if (!mods.SaveEditorState("room_flags", out string json) || string.IsNullOrEmpty(json)) return null;
            try { return JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        private static int Count(JObject state) => state?["flags"] is JArray a ? a.Count : 0;

        private static int? FlagValue(JObject state, int offset)
        {
            if (state?["flags"] is not JArray flags) return null;
            foreach (var f in flags)
                if ((int?)f["save_offset"] == offset) return (int?)f["value"];
            return null;
        }

        private static string Describe(JObject state)
        {
            var sb = new StringBuilder();
            if (state?["flags"] is JArray flags)
                foreach (var f in flags)
                    sb.Append(sb.Length == 0 ? "" : "; ").Append((string)f["label"]).Append(" save+0x")
                        .Append(((int?)f["save_offset"] ?? 0).ToString("x", CultureInfo.InvariantCulture)).Append('=')
                        .Append((int?)f["value"]).Append((bool?)f["one_way"] == true ? " one-way" : "");
            return sb.ToString();
        }

        /// <summary>
        /// Each map object's first mesh: its world matrix, whether any of its meshes is drawn, and its map group (the
        /// mesh's m_groupID, what WorkerSetType4 binds; the object id is m_objID, another numbering).
        /// </summary>
        private static Dictionary<uint, (float[] world, bool drawn, uint group)> Objects(GameHost host)
        {
            var d = new Dictionary<uint, (float[], bool, uint)>();
            if (host.View.Current?.Objects is not { } objects) return d;
            foreach (var o in objects)
            {
                if (o.Meshes.Count == 0) continue;
                bool drawn = false;
                foreach (var m in o.Meshes) drawn |= m.Drawn;
                d[o.Id] = ((float[])o.Meshes[0].World.Clone(), drawn, o.Meshes[0].Layer);
            }
            return d;
        }

        private static string Moved(Dictionary<uint, (float[] world, bool drawn, uint group)> a,
            Dictionary<uint, (float[] world, bool drawn, uint group)> b)
        {
            var sb = new StringBuilder();
            foreach (var kv in b)
            {
                if (!a.TryGetValue(kv.Key, out var before)) continue;
                float d = 0;
                for (int i = 0; i < 12; i++) d = Math.Max(d, Math.Abs(before.world[i] - kv.Value.world[i]));
                if (d < 0.01f && before.drawn == kv.Value.drawn) continue;
                sb.Append(sb.Length == 0 ? "" : ", ").Append("obj ").Append(kv.Key)
                    .Append(" (group ").Append(kv.Value.group).Append(") Δ").Append(d.ToString("0.##", CultureInfo.InvariantCulture));
                if (before.drawn != kv.Value.drawn) sb.Append(kv.Value.drawn ? " shown" : " hidden");
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        /// <summary>The world bounds of the gate's drawn meshes (map group 8), or null.</summary>
        private static Bounds? GateBounds(GameHost host)
        {
            var view = StateView3D.Instance;
            Bounds? gate = null;
            if (view == null || host.View.Current?.Objects is not { } objects) return null;
            foreach (var o in objects)
                for (int k = 0; k < o.Meshes.Count; k++)
                {
                    if (o.Meshes[k].Layer != GateGroup || !view.TryGetObjectTransform(o.Id, k, out var t, out _, out _)) continue;
                    if (t == null || !t.TryGetComponent<Renderer>(out var r)) continue;
                    if (gate is { } g) { g.Encapsulate(r.bounds); gate = g; } else gate = r.bounds;
                }
            return gate;
        }

        /// <summary>
        /// The gate's doorway from two fixed free-camera spots, one on each side. The spots are set at the closed step
        /// from the closed gate's bounds, so the closed and open pictures frame the same place.
        /// The closed gate must sit lower than the open one (worker 21 lowers it into the doorway). The game is held
        /// while the free camera is drawn.
        /// </summary>
        private IEnumerator GateShots(GameHost host, string name, bool closed)
        {
            var modes = FFXU.Runtime.Cameras.CameraModes.Instance;
            if (modes == null) { Finish(false, "no camera modes for the gate picture"); yield break; }
            if (GateBounds(host) is not { } now) { Finish(false, $"no drawn mesh in map group {GateGroup} to frame"); yield break; }
            if (closed)
            {
                if (_gateOpen is not { } open) { Finish(false, "no open-gate bounds from the start (the devsave's gate was not open)"); yield break; }
                Log($"gate group {GateGroup}: open centre {open.center:F2} size {open.size:F2}; closed centre {now.center:F2} size {now.size:F2}");
                if (now.center.y >= open.center.y - 0.01f)
                { Finish(false, $"the closed gate is not lower than the open one ({now.center.y:F2} vs {open.center.y:F2})"); yield break; }
                // aim at the doorway (the closed gate): shut it fills the frame, open the doorway is empty
                _gateAt = now.center;
                _gateReach = Mathf.Max(now.extents.magnitude * 1.5f, 2f);
                // across the gate's thin axis, so each spot faces one side of it
                _gateSide = now.size.x < now.size.z ? Vector3.right : Vector3.forward;
            }
            else if (_gateReach <= 0) { Finish(false, "the gate camera was not set at the closed step"); yield break; }
            modes.Ask(FFXU.Runtime.Cameras.CameraMode.Free);
            yield return Wait(() => modes.Drawn == FFXU.Runtime.Cameras.CameraMode.Free, 5.0);
            if (modes.Drawn != FFXU.Runtime.Cameras.CameraMode.Free) { Finish(false, "the free camera was not drawn"); yield break; }
            yield return WaitFrames(2);
            foreach (var (side, tag) in new[] { (1f, "a"), (-1f, "b") })
            {
                var eye = _gateAt + _gateSide * (side * _gateReach) + Vector3.up * (_gateReach * 0.15f);
                modes.PlaceFreeForTest(eye, _gateAt);
                yield return WaitFrames(10);
                yield return Shot($"{name}-{tag}");
            }
            modes.Ask(FFXU.Runtime.Cameras.CameraMode.Game);
            yield return Wait(() => modes.Drawn == FFXU.Runtime.Cameras.CameraMode.Game, 5.0);
            yield return WaitFrames(4);
        }

        // ---- waits --------------------------------------------------------------------------------------------------

        private static bool FieldReady(Snapshot s) => s != null && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
            && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu;

        private IEnumerator WaitField(GameHost host, double deadline)
        {
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "timed out waiting for field control"); yield break; }
                if (host.Started && host.Game != null && FieldReady(host.View.Current))
                {
                    if (since < 0) since = now;
                    if (now - since > 1.0) yield break;
                }
                else since = -1;
                yield return null;
            }
        }

        /// <summary>
        /// The room re-enters within 10 s of the click (a load or change seen, or the event's frame count started
        /// again: the reload can finish while the Esc menu is still closing), then is shown with control again.
        /// </summary>
        private IEnumerator WaitReload(GameHost host, double deadline)
        {
            double until = Time.realtimeSinceStartupAsDouble + 10.0;
            bool left = false;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                var w = host.View.Current?.World;
                if (w != null && (w.MapLoading || w.MapChange || w.SceneLoading || w.EventFrame < _frameAtClick)) { left = true; break; }
                yield return null;
            }
            if (!left) { Finish(false, $"the room did not reload within 10 s (event frame {host.View.Current?.World.EventFrame}, at the click {_frameAtClick}): " + host.Game?.LastError); yield break; }
            Log($"reload seen: event frame {_frameAtClick} -> {host.View.Current?.World.EventFrame}");
            yield return WaitField(host, deadline);
            if (_done) yield break;
            if (host.View.Current.World.Map != GateMap) Finish(false, "reloaded into room " + host.View.Current.World.Map);
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex == null) yield break;
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(tex.GetPixels32());
            rgb.Apply();
            File.WriteAllBytes(Path.Combine(_shotsDir, name + ".png"), rgb.EncodeToPNG());
            Destroy(tex);
            Destroy(rgb);
            Log("picture " + name);
        }

        private static IEnumerator Wait(Func<bool> ready, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static void Log(string msg) => Debug.Log("ffx selftest room-flags: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest room-flags: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
