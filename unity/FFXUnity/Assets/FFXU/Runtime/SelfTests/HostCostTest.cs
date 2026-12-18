// FFXU (lane N3, host-cost): where the game's main thread spends a frame, per scene and speed.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-host-cost=PLAN</c> (implies <c>--host-cost</c>): one measurement per entry of PLAN, each
    /// <c>save[b]@speed</c> (<c>1@1,15@1,7b@1,7b@4</c>), for <c>--host-cost-seconds=6</c> each. A save other than the one
    /// loaded is loaded first and left to settle; <c>b</c> measures in a fresh battle (<c>--host-cost-battle=3,0,0</c>,
    /// which the game's auto-battle fights). Per entry it logs the host's timing (<c>ffxu_timing</c>: updates and
    /// update_ms) with its per-update spread (p95, from one window per drawn frame), the game's ticks per update, and
    /// where the main thread spent each frame (<c>ffxu_host_cost</c>: frame, animate, update, render, flip, the time
    /// outside the frame, the main thread's CPU and <c>Sg_CanSpeedUp</c>'s answers). The host's sampler writes each
    /// entry's samples under the run's data folder (<c>host-cost/samples.ENTRY.*</c>). A scene that never settles fails
    /// within the timeout. <c>--host-cost-clip=DIR</c> (under the run's data folder unless rooted) holds the frame rate at
    /// 60 and keeps every rendered frame of each entry's window as a JPEG (<c>DIR/ENTRY/NNNN.jpg</c>, with
    /// <c>DIR/frames.csv</c>: the update and time of each), to see that the characters move: not a timing run.
    /// </summary>
    internal sealed class HostCostTest : MonoBehaviour
    {
        private string _plan = "";
        private bool _started;
        private double _lastInput;
        private ClipWriter? _clip;
        private readonly SelfTestProgress _stall = new("HostCost");
        private string _stage = "host-cost start", _stageWait = "the host-cost setup";
        private double _stageLimit = 60;
        private int _stageVersion;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-host-cost") is not { Length: > 0 } plan || GameHost.Instance == null) return;
            new GameObject("Host cost check").AddComponent<HostCostTest>()._plan = plan;
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private static IEnumerator Wait(double seconds, Action? each = null)
        {
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < seconds;)
            {
                each?.Invoke();
                yield return null;
            }
        }

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(Watch());
            Stage("host-cost first save", 60, "the first developer save to settle");
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            var game = host.Game!;
            if (game.HostCost() is not { Length: > 0 })
            {
                Finish(false, "the native side reports nothing: the plug-in lacks ffxu_host_cost or FFXU_HOST_COST was not set");
                yield break;
            }
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
            if (Late()) { Finish(false, "the first save never settled"); yield break; }
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = GameSettings.Int("host-cost-fps", 120);
            if (GameSettings.Arg("host-cost-clip") is { Length: > 0 } clipDir)
            {
                _clip = new ClipWriter(Path.GetFullPath(Path.IsPathRooted(clipDir) ? clipDir : Path.Combine(Paths.Data, clipDir)));
                Application.targetFrameRate = 60;
            }
            float seconds = GameSettings.Int("host-cost-seconds", 6);
            int loaded = GameSettings.Int("devsave", 0);
            var summary = new StringBuilder();
            foreach (var entry in _plan.Split(','))
            {
                var p = entry.Split('@');
                bool battle = p[0].EndsWith("b", StringComparison.Ordinal);
                if (p.Length != 2 || !int.TryParse(p[0].TrimEnd('b'), out int save)
                    || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
                {
                    Finish(false, $"--selftest-host-cost: '{entry}' is not save[b]@speed");
                    yield break;
                }
                game.SetSpeed(1);
                Stage($"host-cost {entry} load", 60, "the requested developer save to settle");
                if (save != loaded || (!battle && host.View.Current is { World: { Battle: true } }))
                {
                    if (!game.RequestDevSave(save)) { Finish(false, $"developer save {save} was refused: {game.LastError}"); yield break; }
                    loaded = save;
                    yield return Wait(1);
                    while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl && !host.View.Current.World.Battle)) yield return null;
                    if (Late()) { Finish(false, $"developer save {save} never settled"); yield break; }
                    yield return Wait(1);
                }
                if (battle && host.View.Current is { World: { Battle: false } })
                {
                    // Lane B456: the battle is asked for from a field the player stands in, not the frame the battle flag
                    // falls, and the game's answer ends the wait. Open: in the field a battle had returned to the game
                    // left the request unanswered (4 runs of 7b@1,7b@2,7b@4: the flag it raises stays up and is never
                    // taken, asked at the flag's fall and from the settled field alike) and a developer save asked for
                    // there never settled (4 runs); such a plan now fails in 10 s with the game's answer beside the state.
                    Stage($"host-cost {entry} field", 60, "the field to come back after the battle");
                    double fieldAt = Time.realtimeSinceStartupAsDouble, nextTrace = fieldAt + 2;
                    while (!Late() && !(host.View.Current is { } f && FieldBack(f, ViewCurrent(f), host.Game?.SaveScreen ?? 1)))
                    {
                        yield return null;
                        if (Time.realtimeSinceStartupAsDouble < nextTrace) continue;
                        nextTrace = Time.realtimeSinceStartupAsDouble + 2;
                        Debug.Log(WaitLine(host, entry, "field wait", fieldAt, null));
                    }
                    if (Late()) { Finish(false, $"the field never came back ({WaitLine(host, entry, "field wait", fieldAt, null)})"); yield break; }
                    Stage($"host-cost {entry} battle", 60, "the battle to start");
                    var b = (GameSettings.Arg("host-cost-battle") ?? "3,0,0").Split(',');
                    if (b.Length != 3 || !int.TryParse(b[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int field)
                        || !int.TryParse(b[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group)
                        || !int.TryParse(b[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int formation))
                    {
                        Finish(false, "--host-cost-battle: '" + string.Join(",", b) + "' is not FIELD,GROUP,FORMATION");
                        yield break;
                    }
                    // The game thread answers a request in this queue (started, refused: a battle is running, or given up
                    // after 600 updates): read what is there from before, so the wait logs only this request's answer
                    // (lane B545: what was there goes to whoever asked for it, through the shared drain).
                    RequestAnswers.Take(game.RequestResults);
                    if (!game.RequestBattle(field, group, formation)) { Finish(false, "the battle was refused: " + game.LastError); yield break; }
                    double askedAt = Time.realtimeSinceStartupAsDouble;
                    nextTrace = askedAt + 2;
                    string answer = "";
                    // B456 review: every answer read is kept here for the trace; the queue is read in one place only, so
                    // the trace line can never take a refusal the wait has not seen.
                    var answers = new List<string>();
                    while (!Late() && !(host.View.Current is { } w && w.World.Battle && StateView3D.Instance?.MapLevel == w.World.Level
                        && StateView3D.Instance.ModelsPending == 0))
                    {
                        yield return null;
                        // The game thread answers the request in this queue: a refusal, or a battle it gave up waiting for,
                        // ends the wait at once, with the game's state beside it (the stall used to sit out its whole 60 s).
                        string[] read = RequestAnswers.Take(game.RequestResults);
                        answers.AddRange(read);
                        answer = Refused(read);
                        if (answer.Length > 0) break;
                        if (Time.realtimeSinceStartupAsDouble < nextTrace) continue;
                        nextTrace = Time.realtimeSinceStartupAsDouble + 2;
                        Debug.Log(WaitLine(host, entry, "battle wait", askedAt, answers));
                    }
                    if (answer.Length > 0)
                    { Finish(false, $"the battle was not started: {answer} ({WaitLine(host, entry, "battle wait", askedAt, answers)})"); yield break; }
                    if (Late()) { Finish(false, $"the battle never started ({WaitLine(host, entry, "battle wait", askedAt, answers)})"); yield break; }
                    yield return Wait(1.2, () => Fight(host));
                }
                game.SetSpeed(speed);
                yield return Wait(.75, () => Fight(host));
                string name = FormattableString.Invariant($"save{save}{(battle ? "b" : "")}-x{speed:0.##}");
                Stage($"host-cost {name} measure", Math.Max(15, seconds + 10), "the host-cost measurement");
                var measured = new List<string>();
                yield return Measure(host, name, seconds, measured);
                string line = measured.Count > 0 ? measured[0] : "";
                if (line.Length == 0) { Finish(false, name + ": nothing measured"); yield break; }
                Debug.Log("ffx selftest host-cost: " + line);
                summary.Append(line).Append(" | ");
            }
            game.SetSpeed(1);
            Finish(true, summary.ToString());
        }

        /// <summary>
        /// Lane B456: whether a battle may be asked for now: the game runs no battle, the player has control, no map
        /// change, scene load or map load is under way, the game's save screen is closed, and the 3D view shows the
        /// game's level with all its models in. A battle flag that has only just fallen says none of this yet.
        /// </summary>
        internal static bool FieldBack(Snapshot s, bool viewCurrent, int saveScreen) =>
            !s.World.Battle && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading
            && saveScreen == 0 && viewCurrent;

        /// <summary>Lane B456: <see cref="FieldBack"/>'s view half, from the live 3D view.</summary>
        private static bool ViewCurrent(Snapshot s) =>
            StateView3D.Instance is { } view && view.MapLevel == s.World.Level && view.ModelsPending == 0;

        /// <summary>
        /// Lane B456, review B545: the game thread's refusal of <em>this</em> battle request among its answers
        /// (<c>err ...</c>: a battle it refused or gave up waiting for), or an empty string while it has none: another
        /// kind's refusal (a save, a warp) is not this wait's failure.
        /// </summary>
        internal static string Refused(string[] answers)
        {
            foreach (string answer in RequestAnswers.ForKind(answers, StateOverlay.BattleKinds))
                if (RequestAnswers.IsRefusal(answer)) return answer;
            return "";
        }

        /// <summary>
        /// Lane B456: the state a wait for the field or for a battle looks at, for the log (every 2 s while it waits, and
        /// in its failure line): the game's battle flag and level, what the 3D view has loaded and still waits for, the
        /// room's own loading flags, who has control, and the game thread's answers to requests made since (as the battle
        /// wait read them: this line never reads the queue itself, B456 review).
        /// </summary>
        private static string WaitLine(GameHost host, string entry, string what, double since, List<string>? answers)
        {
            var s = host.View.Current;
            var view = StateView3D.Instance;
            var w = s?.World;
            var line = new StringBuilder(240);
            line.Append("ffx selftest host-cost: ").Append(entry).Append(": ").Append(what).Append(' ')
                .Append((Time.realtimeSinceStartupAsDouble - since).ToString("F1", CultureInfo.InvariantCulture)).Append(" s: battle=")
                .Append(w?.Battle).Append(" level=").Append(w?.Level).Append(" viewLevel=").Append(view?.MapLevel)
                .Append(" modelsPending=").Append(view?.ModelsPending).Append(" mapChange=").Append(w?.MapChange)
                .Append(" sceneLoading=").Append(w?.SceneLoading).Append(" mapLoading=").Append(w?.MapLoading)
                .Append(" control=").Append(w?.PlayerControl).Append(" paused=").Append(w?.Paused).Append(" update=").Append(s?.Update)
                .Append(" speed=").Append((host.Game?.Speed ?? 0).ToString("0.##", CultureInfo.InvariantCulture)).Append(" event=").Append(w?.Event)
                .Append("; requests: ").Append(answers == null ? "" : string.Join(" | ", answers));
            return line.ToString();
        }

        /// <summary>In a battle, the game's auto-battle fights it.</summary>
        private void Fight(GameHost host)
        {
            if (host.View.Current is not { } s || !s.World.Battle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < .55) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        private IEnumerator Measure(GameHost host, string name, float seconds, List<string> result)
        {
            var game = host.Game!;
            game.Timing();
            game.HostCost();
            double ticksFrom = LastTicks(game);
            long updateFrom = host.View.Current?.Update ?? 0;
            var updateMs = new List<double>();
            double updates = 0, updateSum = 0, start = Time.realtimeSinceStartupAsDouble;
            _clip?.Start(name);
            var endOfFrame = new WaitForEndOfFrame();
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                Fight(host);
                if (_clip != null)
                {
                    yield return endOfFrame;
                    if (host.View.Current is { } shown) _clip.Frame(shown.Update);
                }
                yield return null;
                if (game.Timing() is { } window && Field(window, "updates") is double n && n > 0)
                {
                    // a window of one drawn frame: its mean is one update's cost when one ran
                    if (Field(window, "update_ms") is double cost)
                    {
                        if (n == 1) updateMs.Add(cost);
                        updateSum += cost * n;
                    }
                    updates += n;
                }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            string cost2 = game.HostCost(name);
            double ticks = LastTicks(game) - ticksFrom;
            long drawnUpdates = (host.View.Current?.Update ?? 0) - updateFrom;
            updateMs.Sort();
            double p95 = updateMs.Count > 0 ? updateMs[Math.Min(updateMs.Count - 1, (int)(updateMs.Count * .95))] : 0;
            result.Add(FormattableString.Invariant(
                $"{name}: {elapsed:F2} s, {updates:F0} updates ({updates / elapsed:F1}/s, snapshots {drawnUpdates}), update_ms mean {(updates > 0 ? updateSum / updates : 0):F1} p95 {p95:F1} (of {updateMs.Count} single-update windows), {ticks:F0} ticks ({ticks / elapsed:F1}/s, {(updates > 0 ? ticks / updates : 0):F2} per update), speed asked {game.Speed:0.##} running {game.RunningSpeed:0.##}; {cost2}"));
        }

        private static double LastTicks(Interop.FfxGame game)
        {
            var t = game.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        /// <summary>The number after <paramref name="key"/> in a <c>key value</c> line (null when absent).</summary>
        internal static double? Field(string line, string key)
        {
            int at = (" " + line).IndexOf(" " + key + " ", StringComparison.Ordinal);
            if (at < 0) return null;
            at += key.Length + 1;
            int end = line.IndexOf(' ', at);
            return double.TryParse(end < 0 ? line.Substring(at) : line.Substring(at, end - at), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        }

        private void Finish(bool pass, string why)
        {
            _finished = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (host-cost: {why})");
            StartCoroutine(Quit(pass));
        }

        private IEnumerator Quit(bool pass)
        {
            // a clip's last frames are read back and written on worker threads: wait for them (10 s at most)
            if (_clip != null)
            {
                for (double t = Time.realtimeSinceStartupAsDouble; _clip.Pending > 0 && Time.realtimeSinceStartupAsDouble - t < 10;)
                    yield return null;
                _clip.Close();
            }
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>Every rendered frame of an entry as a JPEG, with the update it shows (lane R5's writer).</summary>
        private sealed class ClipWriter
        {
            private readonly string _dir;
            private readonly StreamWriter _csv;
            private string _tag = "";
            private int _frame, _pending;

            public ClipWriter(string dir)
            {
                _dir = dir;
                Directory.CreateDirectory(dir);
                _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("clip,frame,update,real_time_s");
            }

            /// <summary>Frames read back or encoded but not yet written.</summary>
            public int Pending => System.Threading.Volatile.Read(ref _pending);

            /// <summary>Notes the frames still unwritten and closes <c>frames.csv</c>.</summary>
            public void Close()
            {
                if (Pending > 0) _csv.WriteLine($"# {Pending} frames still unwritten at quit");
                _csv.Dispose();
            }

            public void Start(string tag)
            {
                _tag = tag;
                _frame = 0;
                Directory.CreateDirectory(Path.Combine(_dir, tag));
            }

            public void Frame(long update)
            {
                if (Pending > 24) { _csv.WriteLine($"{_tag},skipped,{update},{Time.realtimeSinceStartupAsDouble:F4}"); return; }
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame:0000}.jpg");
                _csv.WriteLine($"{_tag},{_frame},{update},{Time.realtimeSinceStartupAsDouble:F4}");
                _frame++;
                System.Threading.Interlocked.Increment(ref _pending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }
        }
    }
}
