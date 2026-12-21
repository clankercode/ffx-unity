// FFXU (lane B381, baaj-underwater): a developer census of the underwater look, room by room and frame by frame.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Field.ClickToMove;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane B381, developer builds: <c>--underwater-census=DIR</c> visits rooms and writes, for each, one line a frame
    /// of what the underwater look and the game's screen layers did (<c>DIR/frames-TAG.tsv</c>) and one summary line
    /// (<c>DIR/rooms.tsv</c>). It answers the two questions of the lane: does the look reach anything above the room's
    /// water (<c>dry</c>: the share of the view above the surface that the look draws on), and does anything over the
    /// screen jump back and forth from one frame to the next (<c>flash</c>: the whole view's and the worst cell's
    /// brightness, there and back within two frames).
    /// <list type="bullet">
    /// <item><c>--underwater-census-rooms=SAVE:MAP[:ENT][@X,Z[;X,Z...]][+dive],...</c>: each room from a developer save
    /// (the save's own room when MAP is 0; MAP may be a room code, lchb05); <c>@</c> walks the leader through the
    /// given field points (x, z, as the bug report gives them) with the game's stick, <c>+dive</c> holds the dive key
    /// while it walks, <c>+swim[S]</c> swims forward and dives for S seconds (14; Up 2 s, then Dive 1.2 s, again, as
    /// <c>--selftest-swim-hint</c> does) before it measures.</item>
    /// <item><c>--underwater-census-seconds=S</c> (4): the shortest measured window (a walk runs inside it and may
    /// make it longer); <c>--underwater-census-walk=S</c> (12): the longest walk to one point;
    /// <c>--underwater-census-fps=N</c>: the frame rate (vsync off); <c>--underwater-census-still</c>: walk first,
    /// then measure standing.</item>
    /// <item><c>--underwater-census-looks=rem,cla</c>: each room once per look (F7's switch); pictures with
    /// <c>--shot-dir</c>.</item>
    /// <item><c>--underwater-census-clip=N</c>: the first N frames of each window as JPGs too (for a 60 fps clip).</item>
    /// </list>
    /// Each frame's brightness comes from a 64x36 copy of the screen read back without stalling the frame. Passive
    /// apart from the walk: it never changes the look's numbers. Exits 0 when every room was reached.
    /// </summary>
    internal sealed class UnderwaterCensus : MonoBehaviour
    {
        private const int DiveKey = 0x2d, UpKey = 0xc8;
        private const int Gx = 16, Gy = 9, Sw = 64, Sh = 36;

        private sealed class Room
        {
            public int Save, Map, Entrance;
            public string? Code;
            public readonly List<Vector2> Walk = new();
            public bool Dive;
            public double Swim;
            public string Spec = "";
        }

        private readonly List<Room> _rooms = new();
        private string _dir = "";
        private double _seconds = 4, _walkSeconds = 12;
        private int _clip;
        private string[] _looks = { "rem" };
        private string? _shotDir;
        private RenderTexture? _full, _small;
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        // the frame log (one row a frame, filled when the read-back lands)
        private readonly List<float[]> _luma = new();
        private int _pendingReads;
        private bool _walking, _walkFirst;

        /// <summary>Dev builds only: release builds never install or run the census.</summary>
        internal static bool Allowed(bool isDev, string? dirArg) => isDev && !string.IsNullOrWhiteSpace(dirArg);

        /// <summary>
        /// Resolves <paramref name="arg"/> relative to <paramref name="root"/> and rejects any path that escapes
        /// <paramref name="root"/> (prevents <c>..</c> or external absolute paths from writing outside the run's data folder).
        /// </summary>
        internal static string? ResolveDirInRoot(string root, string? arg)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(arg)) return null;
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = Path.GetFullPath(Path.IsPathRooted(arg) ? arg : Path.Combine(fullRoot, arg))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string prefix = fullRoot + Path.DirectorySeparatorChar;
            return candidate.Equals(fullRoot, StringComparison.Ordinal) || candidate.StartsWith(prefix, StringComparison.Ordinal)
                ? candidate : null;
        }

        /// <summary>Strips path separators and dots so tags built from room codes or look arguments cannot traverse folders.</summary>
        internal static string SafeSegment(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "unknown";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                sb.Append((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' ? c : '_');
            }
            return sb.Length > 0 ? sb.ToString() : "unknown";
        }

        /// <summary>Combines <paramref name="child"/> under <paramref name="dir"/> and rejects any path outside <paramref name="dir"/>.</summary>
        internal static string? ResolveChildPath(string dir, string child)
        {
            if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(child)) return null;
            string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullChild = Path.GetFullPath(Path.Combine(fullDir, child));
            return fullChild.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? fullChild : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? dir = GameSettings.Arg("underwater-census");
            if (!Allowed(BuildFlavor.IsDev, dir) || GameHost.Instance == null) return;
            string? resolvedDir = ResolveDirInRoot(Paths.Data, dir);
            if (resolvedDir == null)
            {
                Debug.LogError($"ffx underwater census: refusing output dir outside data folder: {dir}");
                return;
            }
            string? rawShotDir = GameSettings.Arg("shot-dir");
            string? resolvedShotDir = null;
            if (!string.IsNullOrWhiteSpace(rawShotDir))
            {
                resolvedShotDir = ResolveDirInRoot(Paths.Data, rawShotDir);
                if (resolvedShotDir == null)
                {
                    Debug.LogError($"ffx underwater census: refusing shot dir outside data folder: {rawShotDir}");
                    return;
                }
            }
            var go = new GameObject("FFXU underwater census");
            DontDestroyOnLoad(go);
            var c = go.AddComponent<UnderwaterCensus>();
            c._dir = resolvedDir;
            c._seconds = Math.Max(1, GameSettings.Float("underwater-census-seconds", 4));
            c._walkSeconds = Math.Max(1, GameSettings.Float("underwater-census-walk", 12));
            c._clip = Mathf.Clamp(GameSettings.Int("underwater-census-clip", 0), 0, 600);
            c._looks = (GameSettings.Arg("underwater-census-looks") ?? "rem").Split(',', StringSplitOptions.RemoveEmptyEntries);
            c._shotDir = resolvedShotDir;
            c._walkFirst = GameSettings.Flag("underwater-census-still");
            // the owner's frame rate (bjyt08: 119 fps at x2); --fps-cap is for --selftest-* runs only
            if (GameSettings.Int("underwater-census-fps", 0) is > 0 and var fps) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = fps; }
            foreach (var spec in (GameSettings.Arg("underwater-census-rooms") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (ParseRoom(spec.Trim()) is { } r) c._rooms.Add(r);
        }

        /// <summary><c>SAVE:MAP[:ENT][@X,Z[;X,Z]][+dive]</c>, or null.</summary>
        private static Room? ParseRoom(string spec)
        {
            var r = new Room { Spec = spec };
            string head = spec;
            int swim = head.LastIndexOf("+swim", StringComparison.Ordinal);
            if (swim >= 0)
            {
                string secs = head.Substring(swim + 5);
                r.Swim = secs.Length > 0 && double.TryParse(secs, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? s : 14;
                head = head.Substring(0, swim);
            }
            if (head.EndsWith("+dive", StringComparison.Ordinal)) { r.Dive = true; head = head.Substring(0, head.Length - 5); }
            int at = head.IndexOf('@');
            if (at >= 0)
            {
                foreach (var point in head.Substring(at + 1).Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var xz = point.Split(':');
                    if (xz.Length == 1) xz = point.Split('/');
                    if (xz.Length == 2 && float.TryParse(xz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(xz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                        r.Walk.Add(new Vector2(x, z));
                }
                head = head.Substring(0, at);
            }
            var p = head.Split(':');
            if (p.Length < 2 || !int.TryParse(p[0], out r.Save)) return null;
            // MAP is a number, or a room code (lchb05) looked up in the room graph, as --falling-water-warp does
            if (!int.TryParse(p[1], out r.Map)) { r.Code = p[1]; r.Map = -1; }
            if (p.Length >= 3) int.TryParse(p[2], out r.Entrance);
            return r;
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 600);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Late()) { Finish(false, "no host"); yield break; }
            if (_rooms.Count == 0) { Finish(false, "no rooms (--underwater-census-rooms)"); yield break; }
            Directory.CreateDirectory(_dir);
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;

            var rooms = new StringBuilder();
            rooms.AppendLine("spec\tlook\tmap\tlevel\twhy\twater\tsurface\teye_y\tframes\tlook_frames\tgated_frames\tabove_mean\tdry_mean\tdry_max\tlook_flips\t"
                + "why_flips\tuw_draws_max\tuw_flips\tgrid_flips\twhole_step_max\tcell_flash\tcell_step_p99\tstatus");
            if (_rooms.Exists(x => x.Code != null))
            {
                var task = FFXU.Runtime.DebugTools.RoomGraphData.LoadAsync(host.Game!, host.GameDirectory ?? Paths.Game, Paths.Data, "us");
                while (!task.IsCompleted && !Late()) yield return null;
                if (task.IsCompleted && !task.IsFaulted)
                    foreach (var x in _rooms)
                        if (x.Code != null)
                            foreach (var g in task.Result.Model.Rooms)
                                if (g.Level.EndsWith("/" + x.Code + "/", StringComparison.OrdinalIgnoreCase)) { x.Map = g.Map; break; }
            }
            int reached = 0, loaded = -1;
            for (int i = 0; i < _rooms.Count && !Late(); i++)
            {
                var r = _rooms[i];
                if (r.Map < 0) { rooms.AppendLine($"{r.Spec}\t-\t-1\t\t\t\t\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tno room named {r.Code}"); continue; }
                if (r.Save > 0 && (r.Save != loaded || r.Map == 0 || host.View.Current?.World.PlayerControl != true))
                {
                    string? err = null;
                    yield return Fire.FireCensusSelfTest.LoadDevSave(host, r.Save, Late, e => err = e);
                    if (err != null) { rooms.AppendLine($"{r.Spec}\t-\t{r.Map}\t\t\t\t\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tsave:{err}"); continue; }
                    loaded = r.Save;
                    while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
                }
                if (r.Map > 0 && host.View.Current?.World.Map != r.Map)
                {
                    if (!host.Game.RequestMapJump(r.Map, r.Entrance))
                    {
                        rooms.AppendLine($"{r.Spec}\t-\t{r.Map}\t\t\t\t\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\trefused:{host.Game.LastError}");
                        loaded = -1;
                        continue;
                    }
                    var grace = new WarpWait.ControlOrGrace(2.5);
                    double until = Time.realtimeSinceStartupAsDouble + 14;
                    while (!Late() && Time.realtimeSinceStartupAsDouble < until
                        && !(grace.Step(host, r.Map, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 }))
                        yield return null;
                    if (!WarpWait.IsReady(host, r.Map))
                    {
                        rooms.AppendLine($"{r.Spec}\t-\t{r.Map}\t\t\t\t\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\ttimeout");
                        loaded = -1;
                        continue;
                    }
                }
                yield return Wait(1.0);
                // --underwater-census-still: walk there first, then measure standing (the owner's spot)
                if (_walkFirst && r.Walk.Count > 0) { _walking = true; yield return Walk(host, r); yield return Wait(1.0); }
                if (r.Swim > 0) { yield return Swim(host, r.Swim); yield return Wait(1.5); }
                reached++;
                foreach (var look in _looks)
                {
                    bool classic = look.StartsWith("cla", StringComparison.Ordinal);
                    if (LiveLook.Classic != classic) { LiveLook.Set(classic, "underwater census"); yield return Wait(1.0); }
                    string tag = Tag(host, r, look);
                    // the walk (if any) runs inside the measured window: a flash may show only while the view moves
                    _walking = !_walkFirst && r.Walk.Count > 0;
                    if (_walking) StartCoroutine(Walk(host, r));
                    yield return Measure(host, r, look, tag, rooms);
                    if (_shotDir != null) yield return Picture(tag);
                }
                if (LiveLook.Classic) { LiveLook.Set(false, "underwater census"); yield return Wait(.5); }
            }
            File.WriteAllText(Path.Combine(_dir, "rooms.tsv"), rooms.ToString());
            Finish(reached == _rooms.Count, $"{reached} of {_rooms.Count} room(s) reached; {_dir}");
        }

        private static string Tag(GameHost host, Room r, string look)
        {
            string level = host.View.Current?.World.Level ?? "";
            string code = level.TrimEnd('/');
            code = SafeSegment(code.Substring(code.LastIndexOf('/') + 1));
            string ent = r.Entrance > 0 ? $"-e{r.Entrance}" : "";
            return $"{code}-{r.Map}{ent}{(r.Walk.Count > 0 ? "-walk" : "")}{(r.Dive ? "-dive" : "")}{(r.Swim > 0 ? "-swim" : "")}-{SafeSegment(look)}";
        }

        private static IEnumerator Wait(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        /// <summary>Walks the leader through the room's points with the game's stick (the dive key held for <c>+dive</c>).</summary>
        private IEnumerator Walk(GameHost host, Room r)
        {
            string? held = null; // lane B588: not while a room hold stops the game; the cap fails the census
            yield return WarpWait.UntilGameRunning(host, why => held = why);
            if (held != null) { Finish(false, $"walk in {r.Spec}: {held}"); yield break; }
            string level = host.View.Current?.World.Level ?? "";
            if (r.Dive) host.Game!.ScanInput(DiveKey, true);
            try
            {
                foreach (var point in r.Walk)
                {
                    double began = Time.realtimeSinceStartupAsDouble, anchorAt = began;
                    Vector3 anchor = LeaderField(host);
                    string end = "given up";
                    while (true)
                    {
                        yield return null;
                        var s = host.View.Current;
                        if (s == null || s.World.Level != level || !s.World.PlayerControl) { end = "lost the control or the room"; break; }
                        Vector3 p = LeaderField(host);
                        float dx = point.x - p.x, dz = point.y - p.z, dist = Mathf.Sqrt(dx * dx + dz * dz);
                        if (dist < 6) { end = "arrived"; break; }
                        var cam = StateView3D.ClassicCamera;
                        if (cam == null) { end = "no camera"; break; }
                        // field space is scene space with y flipped (GameStateView.FieldPoint): x and z carry over
                        var dir = new Vector2(dx / dist, dz / dist);
                        GameInput.SyntheticStick = ClickToMoveMath.StickForDirection(dir, dist, CameraMath.Flat(cam.transform.forward),
                            CameraMath.Flat(cam.transform.right), false);
                        double now = Time.realtimeSinceStartupAsDouble;
                        if ((p - anchor).sqrMagnitude >= 16) { anchor = p; anchorAt = now; }
                        else if (now - anchorAt > 2) { end = $"stopped {dist:F0} units short"; break; }
                        if (now - began > _walkSeconds) { end = $"gave up {dist:F0} units short"; break; }
                    }
                    GameInput.SyntheticStick = Vector2.zero;
                    var q = LeaderField(host);
                    Debug.Log(FormattableString.Invariant(
                        $"ffx underwater census: walk to ({point.x:F0}, {point.y:F0}) {end}, at ({q.x:F1}, {q.y:F1}, {q.z:F1})"));
                }
            }
            finally
            {
                GameInput.SyntheticStick = Vector2.zero;
                if (r.Dive) host.Game!.ScanInput(DiveKey, false);
                _walking = false;
            }
        }

        /// <summary>Swims forward 2 s, then dives 1.2 s, and again for the given seconds, then lets go (a swim room's
        /// view below its surface; the keys and steps of <c>--selftest-swim-hint</c>).</summary>
        private IEnumerator Swim(GameHost host, double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            try
            {
                for (int i = 0; Time.realtimeSinceStartupAsDouble < end; i++)
                {
                    bool up = i % 2 == 0;
                    host.Game!.ScanInput(UpKey, up);
                    host.Game!.ScanInput(DiveKey, !up);
                    yield return Wait(up ? 2.0 : 1.2);
                }
            }
            finally
            {
                host.Game?.ScanInput(UpKey, false);
                host.Game?.ScanInput(DiveKey, false);
                var q = LeaderField(host);
                Debug.Log(FormattableString.Invariant($"ffx underwater census: swam to ({q.x:F1}, {q.y:F1}, {q.z:F1})"));
            }
        }

        /// <summary>The leader's place in field space (as the bug report gives it).</summary>
        private static Vector3 LeaderField(GameHost host)
        {
            foreach (var f in host.View.Actors())
                if (f.Actor.Player) return GameStateView.FieldPoint(f.Root.Origin);
            return Vector3.zero;
        }

        /// <summary>
        /// One window: per frame the look's strength and reason, the game's water bits, the overlay draws hidden, the
        /// grid's tint, the eye's height against the surface, the share of the view above the surface the look draws on,
        /// and (when the read-back lands) the brightness of a 16x9 grid of cells.
        /// </summary>
        private IEnumerator Measure(GameHost host, Room r, string look, string tag, StringBuilder rooms)
        {
            var uw = UnderwaterRuntime.Instance;
            var fx = EffectsRuntime.Instance;
            var log = new StringBuilder();
            log.AppendLine("frame\tt\tupdate\tstrength\twhy\twater\tuw_draws\tlisted\tgrid\tuntinted\ttint\tsurface\teye_y\tdry_share\tfx_draws\tblend\tatone\twhole_luma\tclip");
            _luma.Clear();
            int frames = 0, lookFrames = 0, lookFlips = 0, whyFlips = 0, uwFlips = 0, gridFlips = 0, uwMax = 0;
            float dryMax = 0; double drySum = 0, aboveSum = 0; int gatedFrames = 0;
            string lastWhy = "", why0 = ""; bool lastOn = false, lastGrid = false; int lastUw = -1;
            string? clipDir = _clip > 0 && _shotDir != null ? ResolveChildPath(_shotDir, "clip-" + tag) : null;
            if (clipDir != null) Directory.CreateDirectory(clipDir);
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (_walking || Time.realtimeSinceStartupAsDouble - t0 < _seconds)
            {
                yield return new WaitForEndOfFrame();
                var s = host.View.Current;
                if (s == null) continue;
                float strength = uw?.Strength ?? 0;
                string why = uw?.Sense.Why ?? "";
                int water = uw?.Sense.Water ?? -1;
                int uwDraws = fx?.Draw.UnderwaterDraws ?? 0, listed = fx?.Draw.ListedUnderwaterDraws ?? 0;
                bool grid = fx?.Distortion.Visible ?? false, untinted = fx?.Distortion.Untinted ?? false;
                var cam = StateView3D.ClassicCamera;
                float? surface = uw?.Sense.Surface;
                float eye = cam != null ? cam.transform.position.y : 0;
                // with the surface gate on, the look draws nothing above the surface: the share it reaches there is 0
                bool gated = uw != null && UnderwaterParams.GateOf(uw.Sense).x > .5f;
                if (gated) gatedFrames++;
                float above = cam != null && surface is { } sy ? DryShare(cam, sy) : 0;
                float dry = strength > 0 && !gated ? above * strength : 0;
                aboveSum += above;
                int row = ReadBack(frames, clipDir != null && frames < _clip ? clipDir : null);
                if (frames == 0) why0 = why;
                if (frames > 0)
                {
                    if ((strength > 0) != lastOn) lookFlips++;
                    if (why != lastWhy) whyFlips++;
                    if (uwDraws != lastUw) uwFlips++;
                    if (grid != lastGrid) gridFlips++;
                }
                lastOn = strength > 0; lastWhy = why; lastUw = uwDraws; lastGrid = grid;
                uwMax = Math.Max(uwMax, uwDraws);
                if (strength > 0) lookFrames++;
                drySum += dry; dryMax = Mathf.Max(dryMax, dry);
                Color tint = default;
                var c = fx?.Draw.Capture;
                if (c != null && grid && c.DistortionVertices > 0)
                {
                    for (int k = 0; k < c.DistortionVertices; k++) tint += c.DistortionColours[k];
                    tint /= c.DistortionVertices;
                }
                log.Append(frames).Append('\t').Append(F(Time.realtimeSinceStartupAsDouble - t0)).Append('\t').Append(s.Update)
                    .Append('\t').Append(F(strength)).Append('\t').Append(why.Length == 0 ? "-" : why).Append('\t').Append(water)
                    .Append('\t').Append(uwDraws).Append('\t').Append(listed).Append('\t').Append(grid ? 1 : 0).Append('\t').Append(untinted ? 1 : 0)
                    .Append('\t').Append(FormattableString.Invariant($"{tint.r:F2},{tint.g:F2},{tint.b:F2},{tint.a:F2}"))
                    .Append('\t').Append(surface is { } sv ? F(sv) : "-").Append('\t').Append(F(eye)).Append('\t').Append(F(dry))
                    .Append('\t').Append(c?.Draws.Count ?? 0).Append('\t').Append(fx?.Draw.Blended ?? 0).Append('\t').Append(fx != null && fx.Draw.AtOneActive ? 1 : 0)
                    .Append('\t').Append("@").Append(row).Append('\t').Append(clipDir != null && frames < _clip ? 1 : 0).AppendLine();
                frames++;
            }
            // the read-backs land a frame or two later
            double wait = Time.realtimeSinceStartupAsDouble + 2;
            while (System.Threading.Volatile.Read(ref _pendingReads) > 0 && Time.realtimeSinceStartupAsDouble < wait) yield return null;
            var (wholeMax, cellFlash, cellP99, wholeRows) = Flicker();
            // put each frame's whole-view brightness in its row
            string text = log.ToString();
            for (int k = 0; k < wholeRows.Length; k++) text = text.Replace("\t@" + k + "\t", "\t" + F(wholeRows[k]) + "\t");
            if (ResolveChildPath(_dir, $"frames-{tag}.tsv") is { } framesPath) File.WriteAllText(framesPath, text);
            // every frame's 16x9 cells (brightness 0..255), for locating a flash by place and frame
            var cellsText = new StringBuilder(_luma.Count * Gx * Gy * 6);
            for (int k = 0; k < _luma.Count; k++)
            {
                for (int c = 0; c < Gx * Gy; c++) { if (c > 0) cellsText.Append('\t'); cellsText.Append(_luma[k][c].ToString("F1", CultureInfo.InvariantCulture)); }
                cellsText.AppendLine();
            }
            if (ResolveChildPath(_dir, $"cells-{tag}.tsv") is { } cellsPath) File.WriteAllText(cellsPath, cellsText.ToString());
            var w = host.View.Current?.World;
            string line = FormattableString.Invariant(
                $"{r.Spec}\t{look}\t{w?.Map}\t{w?.Level}\t{(why0.Length == 0 ? "-" : why0)}\t{uw?.Sense.Water ?? -1}\t{(uw?.Sense.Surface is { } su ? su.ToString("F1", CultureInfo.InvariantCulture) : "-")}\t{(StateView3D.ClassicCamera is { } cc ? cc.transform.position.y : 0):F1}\t{frames}\t{lookFrames}\t{gatedFrames}\t{(frames > 0 ? aboveSum / frames : 0):F3}\t{(frames > 0 ? drySum / frames : 0):F3}\t{dryMax:F3}\t{lookFlips}\t{whyFlips}\t{uwMax}\t{uwFlips}\t{gridFlips}\t{wholeMax:F2}\t{cellFlash}\t{cellP99:F2}\tok");
            rooms.AppendLine(line);
            Debug.Log("ffx underwater census: " + line.Replace('\t', ' '));
        }

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>
        /// The share of the view whose pixel lies above the water surface (by a coarse grid of view rays against the
        /// plane, not the depth): what the look would reach above the water at full strength. The camera above the
        /// surface counts every ray that does not reach it.
        /// </summary>
        internal static float DryShare(Camera cam, float surface)
        {
            int above = 0, n = 0;
            for (int y = 0; y < 9; y++)
                for (int x = 0; x < 16; x++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3((x + .5f) / 16, (y + .5f) / 9, 0));
                    n++;
                    bool eyeAbove = ray.origin.y > surface;
                    // a ray from above that goes down crosses the surface; what it meets before that is above water
                    if (eyeAbove && ray.direction.y >= 0) above++;
                    else if (eyeAbove)
                    {
                        // the scene's depth is not read here: the nearest hit is assumed to lie at the surface or below
                        // only when the ray reaches the surface within the camera's far plane
                        float tHit = (surface - ray.origin.y) / ray.direction.y;
                        if (tHit > cam.farClipPlane) above++;
                    }
                }
            return n > 0 ? (float)above / n : 0;
        }

        /// <summary>Asks for this frame's screen at 64x36; returns the row index it fills.</summary>
        private int ReadBack(int frame, string? clipDir)
        {
            int w = Screen.width, h = Screen.height;
            if (_full == null || _full.width != w || _full.height != h)
            {
                if (_full != null) { _full.Release(); Destroy(_full); }
                _full = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            }
            int cw = clipDir != null ? Math.Max(w / 2, 1) : Sw, ch = clipDir != null ? Math.Max(h / 2, 1) : Sh;
            _small ??= new RenderTexture(Sw, Sh, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_full);
            var target = _small;
            RenderTexture? clip = null;
            if (clipDir != null) { clip = RenderTexture.GetTemporary(cw, ch, 0, RenderTextureFormat.ARGB32); Graphics.Blit(_full, clip); }
            Graphics.Blit(_full, target);
            int row = _luma.Count;
            _luma.Add(new float[Gx * Gy + 1]);
            System.Threading.Interlocked.Increment(ref _pendingReads);
            bool flip = _flip;
            AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, req =>
            {
                try
                {
                    if (req.hasError || row >= _luma.Count) return;
                    var px = req.GetData<byte>();
                    var cells = _luma[row];
                    double whole = 0;
                    for (int y = 0; y < Sh; y++)
                        for (int x = 0; x < Sw; x++)
                        {
                            int i = (y * Sw + x) * 4;
                            float l = .2126f * px[i] + .7152f * px[i + 1] + .0722f * px[i + 2];
                            int yy = flip ? Sh - 1 - y : y;
                            cells[(yy * Gy / Sh) * Gx + x * Gx / Sw] += l / ((Sw / Gx) * (Sh / Gy));
                            whole += l;
                        }
                    cells[Gx * Gy] = (float)(whole / (Sw * Sh));
                }
                finally { System.Threading.Interlocked.Decrement(ref _pendingReads); }
            });
            if (clip != null)
            {
                string path = Path.Combine(clipDir!, frame.ToString("0000", CultureInfo.InvariantCulture) + ".jpg");
                System.Threading.Interlocked.Increment(ref _pendingReads);
                AsyncGPUReadback.Request(clip, 0, TextureFormat.RGBA32, req =>
                {
                    try
                    {
                        if (req.hasError) return;
                        var bytes = req.GetData<byte>().ToArray();
                        if (flip) TextureAnimations.FlipRows(bytes, cw, ch);
                        File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(bytes, GraphicsFormat.R8G8B8A8_UNorm, (uint)cw, (uint)ch, 0, 90));
                    }
                    finally { System.Threading.Interlocked.Decrement(ref _pendingReads); }
                });
                RenderTexture.ReleaseTemporary(clip);
            }
            return row;
        }

        /// <summary>
        /// The window's flicker: the largest frame-to-frame step of the whole view's brightness (0..255), the number of
        /// there-and-back steps over 3/255 in any cell (both 1-frame reversals and 2-frame single-update drops at high
        /// frame rates such as 120 fps at x2), and the 99th percentile of the cells' steps.
        /// </summary>
        private (float WholeMax, int CellFlash, float CellP99, float[] Whole) Flicker() => ComputeFlicker(_luma);

        internal static (float WholeMax, int CellFlash, float CellP99, float[] Whole) ComputeFlicker(IReadOnlyList<float[]> luma)
        {
            int n = luma.Count;
            var whole = new float[n];
            for (int i = 0; i < n; i++) whole[i] = luma[i][Gx * Gy];
            float wholeMax = 0;
            for (int i = 1; i < n; i++) wholeMax = Mathf.Max(wholeMax, Mathf.Abs(whole[i] - whole[i - 1]));
            int flash = 0;
            var steps = new List<float>(n * Gx * Gy);
            for (int c = 0; c < Gx * Gy; c++)
                for (int i = 1; i < n; i++)
                {
                    float a = luma[i][c] - luma[i - 1][c];
                    steps.Add(Mathf.Abs(a));
                    if (i + 1 < n)
                    {
                        float b = luma[i + 1][c] - luma[i][c];
                        if (Mathf.Abs(a) > 3 && Mathf.Abs(b) > 3 && Mathf.Sign(a) != Mathf.Sign(b))
                        {
                            flash++;
                        }
                        else if (i + 2 < n && Mathf.Abs(a) > 3 && Mathf.Abs(b) <= 1.5f)
                        {
                            float b2 = luma[i + 2][c] - luma[i + 1][c];
                            if (Mathf.Abs(b2) > 3 && Mathf.Sign(a) != Mathf.Sign(b2)) flash++;
                        }
                    }
                }
            FloatSort.Sort(steps);
            float p99 = steps.Count > 0 ? steps[Math.Min(steps.Count - 1, (int)(steps.Count * .99))] : 0;
            return (wholeMax, flash, p99, whole);
        }

        private IEnumerator Picture(string tag)
        {
            string? shotPath = _shotDir != null ? ResolveChildPath(_shotDir, $"census-{tag}.png") : null;
            if (shotPath == null) yield break;
            Directory.CreateDirectory(_shotDir!);
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(shotPath, rgb.EncodeToPNG());
                Destroy(rgb);
            }
            finally { Destroy(rgba); }
        }

        private void OnDestroy()
        {
            if (_full != null) { _full.Release(); Destroy(_full); }
            if (_small != null) { _small.Release(); Destroy(_small); }
        }

        private void Finish(bool pass, string note)
        {
            Debug.Log($"ffx underwater census: {(pass ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
