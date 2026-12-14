// FFXU (lane B47, tutorial-text): reproduces and verifies battle tutorial and field message window placement.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-tutorial-text</c>: logs every message window (id, state, mode, flags, captured X/Y,
    /// <see cref="MessageWindowFrame"/> fields, drawn bounds and text) and captures a screenshot per distinct window.
    /// With <c>--loadpack</c> on Besaid road (<c>bsil07</c>), walks down the road to trigger the Wakka/Lulu battle
    /// tutorials and drives them forward. With <c>--tutorial-watch=S</c>, watches the loaded scene for S seconds
    /// without walking (for field-scene verification).
    /// </summary>
    internal sealed class TutorialTextTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, SwitchKey = 0x10; // Enter, X, Up, Down, Left, Right, Q (L1)
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly SelfTestProgress _stall = new("TutorialText");

        private readonly MessageWindows _frames = new();
        private readonly Dictionary<int, string> _lastLogged = new();
        private readonly Dictionary<int, double> _openSince = new();
        private readonly HashSet<string> _shotKeys = new();
        private readonly bool[] _arrows = new bool[4];

        private string _dir = "";
        private int _shots, _wantBattles, _battlesStarted, _battlesEnded, _wantShots;
        private double _seconds, _deadline, _nextTap, _fightSince;
        private uint _tapAt;
        private bool _done, _watch, _oaka, _inBattle, _walking, _walkStarted, _rikkuNoGrenades;
        private string _menuSeen = "", _lastHelp = "", _lastStatus = "", _oakaFirstRaw = "";
        private int _oakaStage;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-tutorial-text"))
                new GameObject("Tutorial text check").AddComponent<TutorialTextTest>();
        }

        private void Start()
        {
            _oaka = GameSettings.Flag("oaka-check");
            _watch = GameSettings.Arg("tutorial-watch") != null;
            _seconds = GameSettings.Int("tutorial-watch", GameSettings.Int("tutorial-seconds", _oaka ? 90 : 180));
            _wantBattles = GameSettings.Int("tutorial-battles", 2);
            _wantShots = GameSettings.Int("tutorial-max-shots", 30);
            string arg = GameSettings.Arg("tutorial-shots") ?? "tutorial-text";
            _dir = Path.GetFullPath(Path.IsPathRooted(arg) ? arg : Path.Combine(Paths.Data, arg));
            Directory.CreateDirectory(_dir);
            Debug.Log($"ffx tutorial-text: started (watch={_watch}, seconds={_seconds:F0}, battles={_wantBattles}, dir={_dir})");
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.StartupPackPending || host.View.Current is not { } s) return;

            string step = _watch ? "watch" : _oaka ? $"oaka stage {_oakaStage}" : _inBattle ? $"battle {_battlesStarted}" : _walking ? "walk" : "field";
            if (_stall.Check(now, step, s.Update, "the tutorial scene to keep updating"))
            { Finish(false, _stall.Message); return; }
            if (_deadline == 0) _deadline = now + _seconds;

            ObserveMessages(ui, s, game, now);

            if (s.World.Battle && !_inBattle)
            {
                _inBattle = true;
                _battlesStarted++;
                _fightSince = now;
                Debug.Log($"ffx tutorial-text: entered battle #{_battlesStarted} level={s.World.Level} map={s.World.Map} event={s.World.Event} update={s.Update}");
            }
            else if (!s.World.Battle && _inBattle)
            {
                _inBattle = false;
                _battlesEnded++;
                _walkStarted = false;
                Debug.Log($"ffx tutorial-text: left battle #{_battlesEnded} level={s.World.Level} map={s.World.Map} update={s.Update}");
                if (!_watch && _battlesEnded >= _wantBattles)
                {
                    Finish(true, $"completed {_battlesEnded} battle(s), captured {_shots} window picture(s)");
                    return;
                }
            }

            if (now >= _deadline || (_wantShots > 0 && _shots >= _wantShots))
            {
                Finish(_shots > 0, $"finished after {_shots} window picture(s), {_battlesStarted} battle(s) started, {_battlesEnded} ended");
                return;
            }

            if (_oaka)
            {
                DriveOaka(host, ui, s, now);
                return;
            }

            if (_watch)
            {
                // Watch mode: confirm through dialogue once captured so multiple subtitles can be inspected.
                if (now >= _nextTap && s.Messages.Exists(m => m.State == 2 && HasSettled(m.Window, now, 0.9))
                    && SelfTestInput.TapIfIdle(host, Confirm, 2))
                {
                    _nextTap = now + 1.0;
                }
                return;
            }

            if (_inBattle)
            {
                DriveBattle(host, s, now);
                return;
            }

            if (!_walking && !s.World.MapLoading && !s.World.MapChange && s.World.PlayerControl && !_walkStarted
                && s.World.Level.Contains("bsil07") && PlayerAt(s, out _))
            {
                _walkStarted = true;
                StartCoroutine(WalkToTutorial(host));
            }
            else if (!_walking && !s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange && now >= _nextTap
                && SelfTestInput.TapIfIdle(host, Confirm, 2))
            {
                _nextTap = now + 0.8;
            }
        }

        private void DriveOaka(GameHost host, Ui ui, Snapshot s, double now)
        {
            // Check if any open message window shows the number-entry cursor ({10:5e})
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                string raw = ui.GameText.Message(s, m);
                if (!raw.Contains("{10:5e}")) continue;
                Steer(host, Vector3.zero, 1);
                if (_oakaStage == 0 && HasSettled(m.Window, now, 0.35))
                {
                    _oakaFirstRaw = raw;
                    _oakaStage = 1;
                    string f1 = Path.Combine(_dir, $"oaka-digit-1-u{s.Update}.png");
                    ScreenCapture.CaptureScreenshot(f1);
                    Debug.Log($"ffx tutorial-text: oaka digit 1 shot {Path.GetFileName(f1)} win={m.Window} choice={m.Choice} raw=\"{raw.Replace('\n', ' ')}\"");
                    host.TapUpdates(Left, 2);
                    _nextTap = now + 0.8;
                    return;
                }
                if (_oakaStage == 1)
                {
                    if (raw != _oakaFirstRaw)
                    {
                        _oakaStage = 2;
                        string f2 = Path.Combine(_dir, $"oaka-digit-2-u{s.Update}.png");
                        ScreenCapture.CaptureScreenshot(f2);
                        Debug.Log($"ffx tutorial-text: oaka digit 2 shot {Path.GetFileName(f2)} win={m.Window} choice={m.Choice} raw=\"{raw.Replace('\n', ' ')}\"");
                        Finish(true, "captured O'aka number entry cursor on two different digits");
                        return;
                    }
                    if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Right, 2))
                    {
                        _nextTap = now + 0.8;
                    }
                    return;
                }
                return;
            }

            if (s.World.MapLoading || s.World.MapChange) return;

            // If a choice window is open (e.g. O'aka's menu), pick the row mentioning "Lend" or confirm.
            if (ui.Messages.Choices is { ShownRows: > 0 } choices && now >= _nextTap)
            {
                Steer(host, Vector3.zero, 1);
                int want = 0;
                for (int i = 0; i < choices.ShownRows; i++)
                {
                    string rowText = choices.RowText(i);
                    if (rowText.IndexOf("lend", StringComparison.OrdinalIgnoreCase) >= 0) { want = i; break; }
                }
                bool tapped = choices.Cursor >= 0 && choices.Cursor != want
                    ? SelfTestInput.TapIfIdle(host, choices.Cursor < want ? Down : Up, 1)
                    : SelfTestInput.TapIfIdle(host, Confirm, 2);
                if (tapped) _nextTap = now + 0.7;
                return;
            }

            // Dialogue without player control: confirm through it.
            if (!s.World.PlayerControl)
            {
                Steer(host, Vector3.zero, 1);
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 2)) _nextTap = now + 0.7;
                return;
            }

            // Walk toward the nearest non-player actor (O'aka in slik02) and talk to him.
            if (!PlayerAt(s, out var me)) return;
            Vector3 target = default;
            float best = float.MaxValue;
            foreach (var a in s.Actors)
            {
                if (a.Player || !a.Drawn) continue;
                var pos = GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2]));
                float d = Flat(pos - me).magnitude;
                if (d < best) { best = d; target = pos; }
            }
            if (best < float.MaxValue)
            {
                if (best > 18f)
                {
                    host.Capture(this, true);
                    Steer(host, Flat(target - me), 1);
                }
                else
                {
                    Steer(host, Vector3.zero, 1);
                    if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 2)) _nextTap = now + 0.7;
                }
            }
        }

        private bool HasSettled(int window, double now, double minAge) =>
            _openSince.TryGetValue(window, out double since) && now - since >= minAge;

        private void ObserveMessages(Ui ui, Snapshot s, FfxGame game, double now)
        {
            bool hasFrames = game.ReadMessageWindows(s.Update, _frames);
            var present = new HashSet<int>();
            foreach (var m in s.Messages)
            {
                if (m.State == 0) continue;
                present.Add(m.Window);
                var f = hasFrames && m.Window < MessageWindows.Count ? _frames.Frames[m.Window] : default;
                string raw = ui.GameText.Message(s, m);
                string clean = MessageView.Clean(raw).Replace('\n', ' ');
                if (clean.Length == 0) continue;
                if (m.State == 2)
                {
                    if (!_openSince.ContainsKey(m.Window)) _openSince[m.Window] = now;
                }
                else
                {
                    _openSince.Remove(m.Window);
                }

                string bounds = ui.Messages.BoundsForTest(m.Window, out var panel, out var view)
                    ? string.Format(CultureInfo.InvariantCulture, "panel=({0:F1},{1:F1},{2:F1}x{3:F1}) view=({4:F0}x{5:F0})",
                        panel.x, panel.y, panel.width, panel.height, view.x, view.y)
                    : "panel=none";
                string shortText = clean.Length > 72 ? clean.Substring(0, 72) : clean;
                string summary = string.Format(CultureInfo.InvariantCulture,
                    "state={0} mode=0x{1:x2} flags=0x{2:x4} capXY=({3},{4}) choice={5} frame=(known={6} kind={7} state={8} open={9:F2} albhed={10} anchor={11} pos=({12},{13}) rect=({14:F1},{15:F1},{16:F1},{17:F1})) {18} text=\"{19}\"",
                    m.State, m.Mode, m.Flags, m.X, m.Y, m.Choice,
                    f.Known, f.Kind, f.State, f.Openness, f.AlBhed, f.Anchor, f.PosX, f.PosY,
                    f.RectX0, f.RectY0, f.RectX1, f.RectY1, bounds, shortText);

                if (!_lastLogged.TryGetValue(m.Window, out var prev) || prev != summary)
                {
                    _lastLogged[m.Window] = summary;
                    Debug.Log($"ffx tutorial-text: u={s.Update} battle={s.World.Battle} level={s.World.Level} win={m.Window} {summary}");
                }

                // Capture once the window is fully open and settled for 0.35 s
                float opacity = ui.Messages.OpacityForTest(m.Window);
                if (m.State == 2 && opacity >= 0.9f && HasSettled(m.Window, now, 0.35))
                {
                    string key = $"{s.World.Battle}:{m.Window}:{clean}";
                    if (_shotKeys.Add(key) && _shots < _wantShots)
                    {
                        _shots++;
                        string tag = s.World.Battle ? $"b{_battlesStarted}" : "field";
                        string file = Path.Combine(_dir, $"{_shots:D2}-{tag}-w{m.Window}-u{s.Update}.png");
                        ScreenCapture.CaptureScreenshot(file);
                        Debug.Log($"ffx tutorial-text: shot {Path.GetFileName(file)} win={m.Window} capXY=({m.X},{m.Y}) {bounds} text=\"{shortText}\"");
                    }
                }
            }
            foreach (int w in new List<int>(_openSince.Keys))
                if (!present.Contains(w)) _openSince.Remove(w);

            if (s.World.Battle)
            {
                string help = ui.GameText.BattleHelp(s);
                if (help != _lastHelp)
                {
                    _lastHelp = help;
                    if (help.Length > 0) Debug.Log($"ffx tutorial-text: u={s.Update} battle_help=\"{help.Replace('\n', ' ')}\"");
                }
                string status = ui.GameText.BattleStatus(s);
                if (status != _lastStatus)
                {
                    _lastStatus = status;
                    if (status.Length > 0) Debug.Log($"ffx tutorial-text: u={s.Update} battle_status=\"{status.Replace('\n', ' ')}\"");
                }
            }
        }

        private void DriveBattle(GameHost host, Snapshot s, double now)
        {
            if (unchecked(s.Update - _tapAt) < 10) return;
            // If any message window is open, wait until we've captured it, then confirm to dismiss tutorial boxes.
            bool anyOpenMsg = false;
            bool readyToConfirmMsg = false;
            foreach (var m in s.Messages)
            {
                if (m.State == 2)
                {
                    anyOpenMsg = true;
                    if (HasSettled(m.Window, now, 1.0)) readyToConfirmMsg = true;
                }
            }
            if (anyOpenMsg && s.Menus.BattleWindow == 0)
            {
                _fightSince = now;
                if (readyToConfirmMsg && now >= _nextTap)
                {
                    host.TapUpdates(Confirm, 2);
                    _tapAt = s.Update;
                    _nextTap = now + 1.0;
                }
                return;
            }
            // If an explainer box is open alongside the battle menu, wait briefly so its screenshot lands before acting.
            if (anyOpenMsg && !readyToConfirmMsg) return;

            // Battle end screen: confirm through it.
            if (s.Menus.BattleEnd.Open)
            {
                _fightSince = now;
                if (now >= _nextTap)
                {
                    host.TapUpdates(Confirm, 2);
                    _tapAt = s.Update;
                    _nextTap = now + 0.6;
                }
                return;
            }

            if (now < _nextTap) return;
            var menu = s.Menus;
            int press = Confirm;
            if (!menu.BattleTarget.Open && menu.BattleWindow != 0 && menu.BattleIds.Length >= 2)
            {
                // For Lulu (character 5), prefer Black Magic -> Thunder/Fire so Water Flan dies quickly.
                if (menu.BattleCharacter == 5 && menu.BattleDepth == 0)
                {
                    int row = FindRow(menu, "Black Magic");
                    if (row >= 0 && menu.BattleCursor != row)
                        press = menu.BattleCursor < row ? Down : Up;
                }
                else if (menu.BattleCharacter == 5 && menu.BattleDepth == 1)
                {
                    int row = FindRow(menu, "Thunder");
                    if (row < 0) row = FindRow(menu, "Fire");
                    if (row >= 0 && menu.BattleCursor != row)
                        press = menu.BattleCursor < row ? Down : Up;
                }
                // For Rikku (character 6), prefer Special -> Use -> Grenade while she has grenades; once empty, back out and Attack.
                else if (menu.BattleCharacter == 6 && !_rikkuNoGrenades && menu.BattleDepth == 0)
                {
                    int row = FindRow(menu, "Special");
                    if (row < 0) row = FindRow(menu, "Use");
                    if (row >= 0 && menu.BattleCursor != row)
                        press = menu.BattleCursor < row ? Down : Up;
                }
                else if (menu.BattleCharacter == 6 && !_rikkuNoGrenades && menu.BattleDepth == 1)
                {
                    int row = FindRow(menu, "Use");
                    if (row < 0) row = FindRow(menu, "Grenade");
                    if (row >= 0 && menu.BattleCursor != row)
                        press = StepTwoColumn(menu.BattleCursor, row);
                }
                else if (menu.BattleCharacter == 6 && menu.BattleDepth == 2)
                {
                    int row = FindRow(menu, "Grenade");
                    if (row < 0) { _rikkuNoGrenades = true; press = Cancel; }
                    else if (menu.BattleCursor != row)
                        press = StepTwoColumn(menu.BattleCursor, row);
                }
                else if (menu.BattleCharacter == 6 && _rikkuNoGrenades && menu.BattleDepth > 0)
                {
                    press = Cancel;
                }
                else if (menu.BattleDepth == 0 && menu.BattleCursor != 0)
                {
                    press = Up;
                }
            }

            string seen = $"{menu.BattleCharacter}/{menu.BattleDepth}/{menu.BattleCursor}/{menu.BattleTarget.Open}/{menu.BattleWindow}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            if (menu.BattleWindow == 0 || !settled || BattleData.Shared.View.ActingActor != BattleView.NoActor)
                _fightSince = now;
            else if (now - _fightSince > SelfTestProgress.DefaultStallSeconds)
            {
                // Tutorial might be waiting for L1 (Switch) or Confirm
                var rows = new List<string>();
                if (BattleData.Shared.Text is { } txt)
                    for (int i = 0; 2 * i + 1 < menu.BattleIds.Length; i++)
                        rows.Add(txt.Kernel(menu.BattleIds[2 * i] | (menu.BattleIds[2 * i + 1] << 8)));
                Debug.Log($"ffx tutorial-text: battle menu idle at {seen} rows=[{string.Join(", ", rows)}], trying Switch (L1)");
                host.TapUpdates(SwitchKey, 2);
                _tapAt = s.Update;
                _nextTap = now + 0.8;
                _fightSince = now;
                return;
            }
            if (press == Confirm && menu.BattleWindow != 0 && !settled) return;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
            _nextTap = now + 0.7;
        }

        private static int StepTwoColumn(int cursor, int target)
        {
            if ((cursor & 1) != (target & 1)) return (target & 1) > (cursor & 1) ? Right : Left;
            return (target >> 1) > (cursor >> 1) ? Down : Up;
        }

        private static int FindRow(Menus m, string name)
        {
            if (BattleData.Shared.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (string.Equals(text.Kernel(id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private IEnumerator WalkToTutorial(GameHost host)
        {
            _walking = true;
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            if (data?.Walk == null || !PlayerAt(s0, out var start) || data.Exits.Length == 0)
            {
                Debug.LogWarning($"ffx tutorial-text: cannot plan walk in {from} (exits={data?.Exits.Length ?? 0})");
                _walking = false;
                yield break;
            }

            // Pick the exit furthest from our spawn point (down Besaid road, away from where we entered).
            MapExit goal = data.Exits[0];
            float bestDist = -1;
            for (int i = 0; i < data.Exits.Length; i++)
            {
                float d = Flat(data.Exits[i].Middle - start).magnitude;
                Debug.Log($"ffx tutorial-text: exit[{i}] maps=[{string.Join("/", data.Exits[i].Maps)}] at {data.Exits[i].Middle:F0} dist={d:F1}");
                if (d > bestDist) { bestDist = d; goal = data.Exits[i]; }
            }

            var way = Route(data.Walk, start, goal.Middle);
            if (way.Count == 0)
            {
                Debug.LogWarning($"ffx tutorial-text: no walk-mesh route in {from}");
                _walking = false;
                yield break;
            }
            Debug.Log($"ffx tutorial-text: walking {way.Count} steps in {from} from {start:F0} toward {goal.Middle:F0}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble, tapped = 0;
            int flips = 0;
            while (!_done && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                if (s.World.Battle)
                {
                    Steer(host, Vector3.zero, side);
                    host.Capture(this, false);
                    _walking = false;
                    yield break;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p))
                {
                    Steer(host, Vector3.zero, side);
                    if (now - tapped > 0.7 && SelfTestInput.TapIfIdle(host, Confirm, 2)) tapped = now;
                    progressed = now;
                    yield return null;
                    continue;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = Flat(way[way.Count - 1] - p).magnitude + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (now - progressed > 4)
                {
                    if (++flips > 3)
                    {
                        Steer(host, Vector3.zero, side);
                        host.Capture(this, false);
                        Finish(false, $"walk stuck at {p:F0} step {near}/{way.Count} in {from}");
                        yield break;
                    }
                    side = -side; best = float.MaxValue; progressed = now;
                }
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
        }

        private static bool PlayerAt(Snapshot s, out Vector3 at)
        {
            foreach (var a in s.Actors)
                if (a.Player) { at = GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2])); return true; }
            at = default;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > 0.38f);
            Hold(host, 1, ahead < -0.38f);
            Hold(host, 2, across < -0.38f);
            Hold(host, 3, across > 0.38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * 0.5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3f;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3f;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = (s0 >= 0 && s1 >= 0 && s2 >= 0) || (s0 <= 0 && s1 <= 0 && s2 <= 0);
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) =>
            (p.x - b.x) * (a.z - b.z) - (a.x - b.x) * (p.z - b.z);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (GameHost.Instance is { } host)
            {
                Steer(host, Vector3.zero, 1);
                host.Capture(this, false);
            }
            string line = $"ffx selftest: tutorial-text {(ok ? "PASS" : "FAIL")}: {detail} (pictures in {_dir})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Quit(ok));
        }

        private static IEnumerator Quit(bool ok)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
