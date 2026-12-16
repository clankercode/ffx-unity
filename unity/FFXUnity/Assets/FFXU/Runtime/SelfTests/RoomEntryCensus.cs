// FFXU (lane B479, kami04-texture-flashes): a developer census of the frames right after a room change.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Underwater;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B479, developer builds: <c>--selftest-room-entry=DIR</c> enters rooms and records every frame from the one
    /// whose level is the new room's until <c>--room-entry-seconds</c> (3) after the room is first shown. It is B248's
    /// battle-return census (<see cref="TextureCensus"/>) moved to room entries: per entry, <c>DIR/TAG/census.csv</c>
    /// (new or re-made textures and render textures, each frame's share of strongly saturated pixels), the frames over
    /// 0.2% saved with the effect draws shown in them (<c>fx-flagged.txt</c>), and a frame log
    /// (<c>DIR/frames-TAG.tsv</c>: the capture, how many of its draws the growth and entry holds kept back, the
    /// loading cover, the whole view's brightness), with one line per entry in <c>DIR/rooms.tsv</c> (the flicker of a
    /// 16x9 grid of cells, as <see cref="UnderwaterCensus"/> measures it).
    /// <list type="bullet">
    /// <item><c>--room-entry-rooms=SPEC,...</c>; a SPEC is <c>SAVE:MAP[:ENT]</c> (load the developer save, then jump to
    /// MAP by entrance ENT), <c>SAVE&gt;MAP</c> (walk out of the save's room to MAP) or <c>SAVE:FROM[:ENT]&gt;MAP</c> (jump
    /// to FROM, then walk to MAP). A map may be a room code (<c>kami04</c>).</item>
    /// <item><c>--room-entry-looks=rem,cla</c> and <c>--room-entry-speeds=1,1.5</c>: each entry once per look and
    /// speed (the save is loaded again for each).</item>
    /// <item><c>--room-entry-clip=N</c>: the first N frames of each entry as a clip (<c>DIR/clip-TAG/</c>; use
    /// <c>--fps-cap=60</c> for a 60 fps clip).</item>
    /// </list>
    /// Passive apart from the walk, the look and the speed. Exits 0 when every entry was reached.
    /// </summary>
    internal sealed class RoomEntryCensus : MonoBehaviour
    {
        private const int Gx = 16, Gy = 9, Sw = 64, Sh = 36;

        internal sealed class Entry
        {
            public int Save, Map = -1, Entrance, To = -1;
            public string? MapCode, ToCode;
            public string Spec = "";
            /// <summary>The room the entry is measured in: the walk's target, or the jump's room.</summary>
            public int Target => To >= 0 ? To : Map;
        }

        private readonly List<Entry> _entries = new();
        private string _dir = "";
        private double _seconds = 3;
        private int _clip;
        private string[] _looks = { "rem" };
        private double[] _speeds = { 1 };
        private RenderTexture? _small;
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        private readonly List<float[]> _luma = new();
        private int _pendingReads;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? dir = GameSettings.Arg("selftest-room-entry");
            if (!UnderwaterCensus.Allowed(BuildFlavor.IsDev, dir) || GameHost.Instance == null) return;
            string? resolved = UnderwaterCensus.ResolveDirInRoot(Paths.Data, dir);
            if (resolved == null)
            {
                Debug.LogError($"ffx room entry census: refusing output dir outside data folder: {dir}");
                SelfTestExit.Quit(2);
                return;
            }
            var go = new GameObject("FFXU room entry census");
            DontDestroyOnLoad(go);
            var c = go.AddComponent<RoomEntryCensus>();
            c._dir = resolved;
            c._seconds = Math.Max(0.5, GameSettings.Float("room-entry-seconds", 3));
            c._clip = Mathf.Clamp(GameSettings.Int("room-entry-clip", 0), 0, 900);
            c._looks = (GameSettings.Arg("room-entry-looks") ?? "rem").Split(',', StringSplitOptions.RemoveEmptyEntries);
            c._speeds = ParseSpeeds(GameSettings.Arg("room-entry-speeds"));
            foreach (var spec in (GameSettings.Arg("room-entry-rooms") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (ParseEntry(spec.Trim()) is { } e) c._entries.Add(e);
        }

        internal static double[] ParseSpeeds(string? arg)
        {
            var list = new List<double>();
            foreach (var s in (arg ?? "1").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 && v <= 8) list.Add(v);
            return list.Count > 0 ? list.ToArray() : new[] { 1.0 };
        }

        /// <summary><c>SAVE:MAP[:ENT]</c>, <c>SAVE&gt;MAP</c> or <c>SAVE:FROM[:ENT]&gt;MAP</c>, or null.</summary>
        internal static Entry? ParseEntry(string spec)
        {
            var e = new Entry { Spec = spec };
            string head = spec;
            int walk = head.IndexOf('>');
            if (walk >= 0)
            {
                string to = head.Substring(walk + 1);
                if (to.Length == 0) return null;
                if (!int.TryParse(to, NumberStyles.Integer, CultureInfo.InvariantCulture, out e.To)) { e.ToCode = to; e.To = -2; }
                head = head.Substring(0, walk);
            }
            var p = head.Split(':');
            if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Save) || e.Save <= 0) return null;
            if (p.Length >= 2)
            {
                if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Map)) { e.MapCode = p[1]; e.Map = -2; }
                if (p.Length >= 3 && !int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Entrance)) return null;
            }
            else if (walk < 0) return null; // neither a jump nor a walk
            return e;
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 900);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Late()) { Finish(false, "no host"); yield break; }
            if (_entries.Count == 0) { Finish(false, "no entries (--room-entry-rooms)"); yield break; }
            Directory.CreateDirectory(_dir);
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;

            if (_entries.Exists(x => x.MapCode != null || x.ToCode != null))
            {
                var task = DebugTools.RoomGraphData.LoadAsync(host.Game!, host.GameDirectory ?? Paths.Game, Paths.Data, "us");
                while (!task.IsCompleted && !Late()) yield return null;
                if (task.IsCompleted && !task.IsFaulted)
                    foreach (var g in task.Result.Model.Rooms)
                        foreach (var x in _entries)
                        {
                            if (x.MapCode != null && g.Level.EndsWith("/" + x.MapCode + "/", StringComparison.OrdinalIgnoreCase)) x.Map = g.Map;
                            if (x.ToCode != null && g.Level.EndsWith("/" + x.ToCode + "/", StringComparison.OrdinalIgnoreCase)) x.To = g.Map;
                        }
            }

            var rooms = new StringBuilder();
            rooms.AppendLine("tag\tspec\tlook\tspeed\tlevel\tframes\tshown_at\tflagged\tnew_textures\tremade\tsaturated_rts\t"
                + "whole_step_max\tcell_flash\tcell_step_p99\tspike_frames\tspike_max\tunwritten_max\tstatus");
            var walker = RoomAnimTest.Walker(gameObject);
            int reached = 0, total = 0;
            foreach (var e in _entries)
                foreach (var look in _looks)
                    foreach (double speed in _speeds)
                    {
                        if (Late()) break;
                        total++;
                        string tag = Tag(e, look, speed);
                        string? err = null;
                        if (e.Map == -2 || e.To == -2) { rooms.AppendLine($"{tag}\t{e.Spec}\t{look}\t{F(speed)}\t\t0\t\t\t\t\t\t\t\t\t\t\t\tno room named {e.MapCode ?? e.ToCode}"); continue; }
                        yield return FireLoad(host, e.Save, Late, x => err = x);
                        if (err != null) { rooms.AppendLine($"{tag}\t{e.Spec}\t{look}\t{F(speed)}\t\t0\t\t\t\t\t\t\t\t\t\t\t\tsave:{err}"); continue; }
                        bool classic = look.StartsWith("cla", StringComparison.Ordinal);
                        if (LiveLook.Classic != classic) { LiveLook.Set(classic, "room entry census"); yield return Wait(1.0); }
                        host.Game!.SetSpeed(speed);
                        // a walk that starts in another room: jump there first, then walk in from it
                        if (e.To >= 0 && e.Map >= 0)
                        {
                            yield return Jump(host, e.Map, e.Entrance, Late, x => err = x);
                            if (err != null) { rooms.AppendLine($"{tag}\t{e.Spec}\t{look}\t{F(speed)}\t\t0\t\t\t\t\t\t\t\t\t\t\t\tjump:{err}"); continue; }
                            yield return Wait(1.0);
                        }
                        string from = host.View.Current?.World.Level ?? "";
                        if (e.To >= 0)
                        {
                            // a random battle on the way would end the census of this entry: encounters off (F3)
                            for (int tries = 0; tries < 6 && host.View.Current?.Boosters.Encounters != 0 && !Late(); tries++)
                            {
                                SelfTestInput.TapIfIdle(host, 0x3d, 3);
                                yield return Wait(0.6);
                            }
                            _walking = true;
                            StartCoroutine(WalkThen(walker.Walk(host, new List<int> { e.To }, Late)));
                        }
                        else if (!host.Game.RequestMapJump(e.Map, e.Entrance))
                        {
                            rooms.AppendLine($"{tag}\t{e.Spec}\t{look}\t{F(speed)}\t\t0\t\t\t\t\t\t\t\t\t\t\t\trefused:{host.Game.LastError}");
                            continue;
                        }
                        bool ok = false;
                        yield return Measure(host, e, from, look, speed, tag, rooms, Late, r => ok = r);
                        // the walk goes on until the room is settled: the next entry waits for it
                        while (_walking && !Late()) yield return null;
                        if (walker.Error != null) Debug.Log($"ffx room entry census: walk {tag}: {walker.Error}");
                        if (ok) reached++;
                    }
            host.Game.SetSpeed(1);
            if (LiveLook.Classic) LiveLook.Set(false, "room entry census");
            File.WriteAllText(Path.Combine(_dir, "rooms.tsv"), rooms.ToString());
            Finish(reached == total && total > 0, $"{reached} of {total} entr(ies) reached; {_dir}");
        }

        private bool _walking;

        private IEnumerator WalkThen(IEnumerator walk)
        {
            try { yield return walk; }
            finally { _walking = false; }
        }

        private static IEnumerator FireLoad(GameHost host, int save, Func<bool> late, Action<string?> onError)
        {
            string? err = null;
            yield return Looks.Fire.FireCensusSelfTest.LoadDevSave(host, save, late, e => err = e);
            if (err == null) while (!late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
            onError(err ?? (late() ? "timed out" : null));
        }

        private static IEnumerator Jump(GameHost host, int map, int entrance, Func<bool> late, Action<string?> onError)
        {
            if (!host.Game!.RequestMapJump(map, entrance)) { onError(host.Game.LastError); yield break; }
            var grace = new WarpWait.ControlOrGrace(2.5);
            double until = Time.realtimeSinceStartupAsDouble + 20;
            while (!late() && Time.realtimeSinceStartupAsDouble < until
                && !(grace.Step(host, map, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 }))
                yield return null;
            onError(WarpWait.IsReady(host, map) ? null : "timeout");
        }

        private static string Tag(Entry e, string look, double speed)
        {
            string room = e.To >= 0 || e.ToCode != null ? (e.ToCode ?? e.To.ToString(CultureInfo.InvariantCulture)) : (e.MapCode ?? e.Map.ToString(CultureInfo.InvariantCulture));
            string how = e.To >= 0 || e.ToCode != null ? $"walk-from-{(e.Map >= 0 || e.MapCode != null ? e.MapCode ?? e.Map.ToString(CultureInfo.InvariantCulture) : "save")}" : $"jump-e{e.Entrance}";
            return UnderwaterCensus.SafeSegment($"s{e.Save}-{room}-{how}-{look}-x{speed.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', 'p')}");
        }

        private static IEnumerator Wait(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        /// <summary>
        /// Waits for the level to leave <paramref name="from"/>, then records every frame until the census's seconds
        /// after the entered room is first shown (at most 25 s).
        /// </summary>
        private IEnumerator Measure(GameHost host, Entry e, string from, string look, double speed, string tag, StringBuilder rooms,
            Func<bool> late, Action<bool> done)
        {
            double until = Time.realtimeSinceStartupAsDouble + (e.To >= 0 ? 60 : 20);
            while (!late() && Time.realtimeSinceStartupAsDouble < until && (host.View.Current?.World.Level ?? from) == from) yield return null;
            if ((host.View.Current?.World.Level ?? from) == from)
            {
                rooms.AppendLine($"{tag}\t{e.Spec}\t{look}\t{F(speed)}\t\t0\t\t\t\t\t\t\t\t\t\t\t\tno room change");
                done(false);
                yield break;
            }
            string level = host.View.Current!.World.Level;
            string? sub = UnderwaterCensus.ResolveChildPath(_dir, tag);
            if (sub == null) { done(false); yield break; }
            var census = new TextureCensus(sub);
            census.Baseline();
            string? clipDir = _clip > 0 ? UnderwaterCensus.ResolveChildPath(_dir, "clip-" + tag) : null;
            var clip = clipDir != null ? new FrameClip(clipDir, _clip) : null;
            var fx = EffectsRuntime.Instance;
            var log = new StringBuilder();
            log.AppendLine("frame\tt\tupdate\tmap\tcover\tshown\tcapture\tdraws\tgrowth_held\tunwritten\tblended\tatone\twhole_luma");
            _luma.Clear();
            int frames = 0, shownAt = -1, unwrittenMax = 0;
            double t0 = Time.realtimeSinceStartupAsDouble, shownT = -1;
            while (!late() && Time.realtimeSinceStartupAsDouble - t0 < 25 && (shownT < 0 || Time.realtimeSinceStartupAsDouble - shownT < _seconds))
            {
                yield return new WaitForEndOfFrame();
                var s = host.View.Current;
                if (s == null) continue;
                // the census follows the entered room only: a walk may go on into a third room, a scene may move on
                if (s.World.Level != level) break;
                bool cover = WarpWait.CoverUp;
                bool shown = WarpWait.IsReady(host, s.World.Map);
                if (shown && shownT < 0) { shownT = Time.realtimeSinceStartupAsDouble; shownAt = frames; }
                clip?.Frame(s.Update);
                census.Scan(1, "entry", s.Update);
                census.EffectDraws(1, "entry");
                census.ScreenFrame(1, "entry", s.Update);
                int row = ReadBack();
                var view = fx?.Draw;
                int unwritten = view?.UnwrittenWithheld ?? 0;
                if (shown) unwrittenMax = Math.Max(unwrittenMax, unwritten);
                log.Append(frames).Append('\t').Append(F(Time.realtimeSinceStartupAsDouble - t0)).Append('\t').Append(s.Update)
                    .Append('\t').Append(s.World.Map).Append('\t').Append(cover ? 1 : 0).Append('\t').Append(shown ? 1 : 0)
                    .Append('\t').Append(view?.Capture.Update ?? 0).Append('\t').Append(view?.Capture.Draws.Count ?? 0)
                    .Append('\t').Append(view?.GrowthHeld ?? 0).Append('\t').Append(unwritten)
                    .Append('\t').Append(view?.Blended ?? 0).Append('\t').Append(view != null && view.AtOneActive ? 1 : 0)
                    .Append("\t@").Append(row).AppendLine();
                frames++;
            }
            clip?.Close();
            // the read-backs land a frame or two later
            double wait = Time.realtimeSinceStartupAsDouble + 3;
            while ((System.Threading.Volatile.Read(ref _pendingReads) > 0 || census.Pending > 0 || (clip?.Pending ?? 0) > 0)
                && Time.realtimeSinceStartupAsDouble < wait)
                yield return null;
            var (wholeMax, cellFlash, cellP99, whole) = UnderwaterCensus.ComputeFlicker(_luma);
            var (spikeFrames, spikeMax) = Spikes(_luma, shownAt, SpikeStep);
            string text = log.ToString();
            var framesText = new StringBuilder(text.Length + 64);
            foreach (var line in text.Split('\n'))
            {
                if (line.Length == 0) continue;
                int at = line.LastIndexOf("\t@", StringComparison.Ordinal);
                if (at >= 0 && int.TryParse(line.Substring(at + 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) && k < whole.Length)
                    framesText.Append(line, 0, at).Append('\t').Append(F(whole[k])).Append('\n');
                else framesText.Append(line).Append('\n');
            }
            if (UnderwaterCensus.ResolveChildPath(_dir, $"frames-{tag}.tsv") is { } framesPath) File.WriteAllText(framesPath, framesText.ToString());
            var cells = new StringBuilder(_luma.Count * Gx * Gy * 6);
            foreach (var r in _luma)
            {
                for (int c = 0; c < Gx * Gy; c++) { if (c > 0) cells.Append('\t'); cells.Append(r[c].ToString("F1", CultureInfo.InvariantCulture)); }
                cells.Append('\n');
            }
            if (UnderwaterCensus.ResolveChildPath(_dir, $"cells-{tag}.tsv") is { } cellsPath) File.WriteAllText(cellsPath, cells.ToString());
            string summary = $"census new={census.NewTextures} remade={census.Remade} saturatedRts={census.Saturated} saturatedFrames={census.FlaggedFrames}";
            string line1 = FormattableString.Invariant(
                $"{tag}\t{e.Spec}\t{look}\t{speed:0.##}\t{level}\t{frames}\t{shownAt}\t{census.FlaggedFrames}\t{census.NewTextures}\t{census.Remade}\t{census.Saturated}\t{wholeMax:F2}\t{cellFlash}\t{cellP99:F2}\t{spikeFrames}\t{spikeMax:F1}\t{unwrittenMax}\t{(shownAt >= 0 ? "ok" : "never shown")}");
            census.Close(summary);
            rooms.AppendLine(line1);
            Debug.Log("ffx room entry census: " + line1.Replace('\t', ' '));
            done(shownAt >= 0);
        }

        /// <summary>Lane B479: a cell brighter or darker than both its frame before and after by this much is a spike.</summary>
        internal const float SpikeStep = 12f;

        /// <summary>
        /// Lane B479: one-frame flashes after the room is shown: frames where some 1/144 cell of the view differs from both
        /// the frame before and the frame after by at least <paramref name="step"/> (0-255 luma), the same way. A cut,
        /// a fade or a camera move changes cells once and stays, so it is no spike; a frame of wrong texture is.
        /// B479 review: at 60 fps one capture drawn without a blend stays on screen for two frames, so where a cell's
        /// next frame (or the one before) is within the step of it, the frame beyond that one is its neighbour: a bad
        /// capture held for two frames counts as two spike frames, while a fade's held stairs still don't.
        /// Returns how many frames spiked and the largest spike.
        /// </summary>
        internal static (int frames, float max) Spikes(IReadOnlyList<float[]> luma, int shownAt, float step, int cells = Gx * Gy)
        {
            int frames = 0; float max = 0;
            int first = Math.Max(0, shownAt);
            for (int t = first + 1; t + 1 < luma.Count; t++)
            {
                float[] a = luma[t - 1], b = luma[t], c = luma[t + 1];
                float[]? a2 = t - 2 >= first ? luma[t - 2] : null, c2 = t + 2 < luma.Count ? luma[t + 2] : null;
                bool hit = false;
                for (int k = 0; k < cells; k++)
                {
                    float before = a[k], after = c[k];
                    if (a2 != null && Math.Abs(b[k] - before) < step) before = a2[k];
                    if (c2 != null && Math.Abs(b[k] - after) < step) after = c2[k];
                    float d1 = b[k] - before, d2 = b[k] - after;
                    if (d1 * d2 <= 0) continue;
                    float m = Math.Min(Math.Abs(d1), Math.Abs(d2));
                    if (m < step) continue;
                    hit = true;
                    if (m > max) max = m;
                }
                if (hit) frames++;
            }
            return (frames, max);
        }

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>Asks for this frame's screen at 64x36 (16x9 cells of brightness, and the whole view's); returns its row.</summary>
        private int ReadBack()
        {
            int w = Screen.width, h = Screen.height;
            var full = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            _small ??= new RenderTexture(Sw, Sh, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
            Graphics.Blit(full, _small);
            RenderTexture.ReleaseTemporary(full);
            int row = _luma.Count;
            _luma.Add(new float[Gx * Gy + 1]);
            System.Threading.Interlocked.Increment(ref _pendingReads);
            bool flip = _flip;
            var cellsRow = _luma[row];
            AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, req =>
            {
                try
                {
                    if (req.hasError) return;
                    var px = req.GetData<byte>();
                    double whole = 0;
                    for (int y = 0; y < Sh; y++)
                        for (int x = 0; x < Sw; x++)
                        {
                            int i = (y * Sw + x) * 4;
                            float l = .2126f * px[i] + .7152f * px[i + 1] + .0722f * px[i + 2];
                            int yy = flip ? Sh - 1 - y : y;
                            cellsRow[(yy * Gy / Sh) * Gx + x * Gx / Sw] += l / ((Sw / Gx) * (Sh / Gy));
                            whole += l;
                        }
                    cellsRow[Gx * Gy] = (float)(whole / (Sw * Sh));
                }
                finally { System.Threading.Interlocked.Decrement(ref _pendingReads); }
            });
            return row;
        }

        private void OnDestroy()
        {
            if (_small != null) { _small.Release(); Destroy(_small); }
        }

        private void Finish(bool pass, string note)
        {
            Debug.Log($"ffx room entry census: {(pass ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
