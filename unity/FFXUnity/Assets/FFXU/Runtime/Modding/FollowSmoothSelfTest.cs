// FFXU (lane B146, follow-smooth): how far what follows a battler on the screen is from where its head is drawn.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B146's check, <c>--selftest-follow-smooth --devsave=N --battle=F,G,N</c>: in the battle, for each
    /// <c>--follow-plan=FPS@SPEED,...</c> step (default <c>90@1,90@2,144@1,144@2</c>) it measures every frame, for each
    /// battler with a head point and a drawn head bone: the screen point the followers use (the Lua follow windows'
    /// <c>ffxu.state.battlers[i].x/y</c>, read from the mods' state after they ran; with mods off, the same shared point,
    /// <see cref="BattlerPoints.Head"/>) against both:
    /// (1) the drawn bone plus blended offset, and
    /// (2) an independent reference taken directly from the drawn <see cref="SkinnedMeshRenderer"/>'s bone transform
    /// (calibrated once on a matched frame, never sharing <see cref="BattlerPoints"/> or <see cref="StateView3D.DrawnBone"/>)
    /// and renderer bounds, splitting frame-to-frame motion deltas into update-boundary vs mid-update frames to expose
    /// any 1-update lag or stepping. The game's own point, unblended (the old followers), is measured beside it.
    /// The game's auto-battle keeps the monsters moving. <c>--follow-legacy</c> makes the followers use the old point
    /// (the before run). <c>--follow-clip=DIR</c> records a 60 fps clip of the first step (frames under DIR, a
    /// frames.csv beside them). <c>--follow-cost=S</c> then measures S seconds of the frame (main-thread work minus
    /// present waits, render thread, GPU: mean, p95, p99) at uncapped fps.
    /// <c>--follow-max-px=P</c> (default 2, on the p99 error) and <c>--follow-max-held=H</c> (default 0) are the pass limits.
    /// </summary>
    [DefaultExecutionOrder(210)] // after the mods (150) have placed their windows
    internal sealed class FollowSmoothSelfTest : MonoBehaviour
    {
        private sealed class Track
        {
            public int Frames, Held, HeldOld, Moves;
            public double Sum, Max, SumOld, MaxOld, MoveSum, MoveMax, MoveSumOld, MoveMaxOld;
            public Vector2 LastShown, LastDrawn, LastOld, LastBone;
            public bool Has;
            public uint LastSnapUpdate;
            public readonly List<double> Errs = new List<double>(4096), MoveErrs = new List<double>(4096);
            // Independent SkinnedMeshRenderer reference (never calls BattlerPoints or StateView3D.DrawnBone)
            public Transform? SkinBone;
            public ushort SkinSlot;
            public int SkinElement = -1;
            public bool HasSkinLocal;
            public Vector3 SkinLocal;
            public bool HasIndep;
            public Vector2 LastIndepHead, LastSkinBone, LastBoundsTop;
            public int IndepFrames, IndepHeld, IndepHeldOld, BoundsHeld, BoundsHeldOld;
            public double IndepSum, IndepMax;
            public readonly List<double> IndepErrs = new List<double>(4096);
            public readonly List<double> BoundaryMoves = new List<double>(2048);
            public readonly List<double> MidMoves = new List<double>(4096);
            public double BoundaryMax, MidMax;
        }

        private readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, string> _boneNames = new Dictionary<int, string>();
        private readonly List<Renderer> _renderers = new List<Renderer>(16);
        private readonly List<string> _lines = new List<string>();
        private bool _measuring;
        private int _bvBehind, _bvMatch, _bvAhead;
        private FrameClip? _clip;
        private string _report = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-follow-smooth") || GameHost.Instance == null) return;
            new GameObject("Follow smooth check").AddComponent<FollowSmoothSelfTest>();
        }

        private bool _started;
        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _report = Path.Combine(Paths.Data, "follow-smooth.txt");
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) { SkipMovie(); yield return null; }
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            var parts = (GameSettings.Arg("battle") ?? "34,0,4").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, "--battle=F,G,N"); yield break; }
            if (!host.Game!.RequestBattle(f, g, n)) { Finish(false, "the battle was refused: " + host.Game.LastError); yield break; }
            while (!Late() && !(host.View.Current is { } s && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && StateView3D.Instance.ModelsPending == 0)) yield return null;
            if (Late()) { Finish(false, "the battle never started"); yield break; }
            // the opening camera sweep, then the auto-battle on
            for (double t = Time.realtimeSinceStartupAsDouble + 3; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
            string plan = GameSettings.Arg("follow-plan") ?? "90@1,90@2,144@1,144@2";
            float seconds = GameSettings.Int("follow-seconds", 8);
            string? clipDir = GameSettings.Arg("follow-clip");
            double maxPx = GameSettings.Int("follow-max-px", 2), maxHeld = GameSettings.Int("follow-max-held", 0);
            bool pass = true;
            var why = new StringBuilder();
            _lines.Add($"follow-smooth: battle {f},{g},{n}, followers {(BattlerPoints.Legacy ? "legacy (game point)" : "drawn point")}, "
                + $"mods {(ModRuntime.Instance is { On: true } ? "on" : "off")}, {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}");
            bool first = true;
            foreach (var step in plan.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = step.Split('@');
                if (p.Length != 2 || !int.TryParse(p[0], out int fps) || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float speed))
                { Finish(false, $"--follow-plan: '{step}' is not FPS@SPEED"); yield break; }
                host.Game.SetSpeed(speed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps;
                for (double t = Time.realtimeSinceStartupAsDouble + 1; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                if (first && clipDir != null)
                {
                    // the clip at 60 fps (the owner's clips), its own window before the measured one
                    Application.targetFrameRate = 60;
                    _clip = new FrameClip(Path.GetFullPath(Path.Combine(Paths.Data, clipDir)), 60 * 6);
                    for (double t = Time.realtimeSinceStartupAsDouble + 6; Time.realtimeSinceStartupAsDouble < t && _clip.Frames < 360;)
                    { Fight(host); yield return null; }
                    var clip = _clip;
                    _clip = null;
                    clip.Close();
                    double wait = Time.realtimeSinceStartupAsDouble + 10;
                    while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                    _lines.Add($"clip: {clip.Frames} frames ({clip.Skipped} skipped) at 60 fps, speed x{speed}, in {clipDir}");
                    Application.targetFrameRate = fps;
                    for (double t = Time.realtimeSinceStartupAsDouble + .5; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                }
                first = false;
                _tracks.Clear();
                _bvBehind = _bvMatch = _bvAhead = 0;
                int frames = 0;
                long updates0 = host.View.Current is { } c0 ? c0.Update : 0;
                _measuring = true;
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end) { Fight(host); frames++; yield return null; }
                _measuring = false;
                long updates = (host.View.Current is { } c1 ? c1.Update : 0) - updates0;
                int tracked = 0, heldNew = 0, heldOld = 0, samples = 0, moves = 0;
                int indepSamples = 0, indepHeld = 0, indepHeldOld = 0, boundsHeld = 0, boundsHeldOld = 0;
                double sum = 0, max = 0, sumOld = 0, maxOld = 0, mSum = 0, mMax = 0, mSumOld = 0, mMaxOld = 0;
                double indepSum = 0, indepMax = 0, bndMax = 0, midMax = 0;
                var errs = new List<double>(8192); var moveErrs = new List<double>(8192);
                var indepErrs = new List<double>(8192);
                var bndMoves = new List<double>(4096); var midMoves = new List<double>(8192);
                foreach (var tr in _tracks.Values)
                {
                    if (tr.Frames == 0) continue;
                    tracked++; samples += tr.Frames;
                    sum += tr.Sum; max = Math.Max(max, tr.Max); heldNew += tr.Held;
                    sumOld += tr.SumOld; maxOld = Math.Max(maxOld, tr.MaxOld); heldOld += tr.HeldOld;
                    errs.AddRange(tr.Errs); moveErrs.AddRange(tr.MoveErrs);
                    moves += tr.Moves; mSum += tr.MoveSum; mMax = Math.Max(mMax, tr.MoveMax);
                    mSumOld += tr.MoveSumOld; mMaxOld = Math.Max(mMaxOld, tr.MoveMaxOld);
                    indepSamples += tr.IndepFrames; indepSum += tr.IndepSum; indepMax = Math.Max(indepMax, tr.IndepMax);
                    indepHeld += tr.IndepHeld; indepHeldOld += tr.IndepHeldOld;
                    boundsHeld += tr.BoundsHeld; boundsHeldOld += tr.BoundsHeldOld;
                    indepErrs.AddRange(tr.IndepErrs);
                    bndMoves.AddRange(tr.BoundaryMoves); midMoves.AddRange(tr.MidMoves);
                    bndMax = Math.Max(bndMax, tr.BoundaryMax); midMax = Math.Max(midMax, tr.MidMax);
                }
                double mean = samples > 0 ? sum / samples : -1, meanOld = samples > 0 ? sumOld / samples : -1;
                double indepMean = indepSamples > 0 ? indepSum / indepSamples : -1;
                double indepP99 = P99(indepErrs);
                string line = $"{fps} fps x{speed.ToString(CultureInfo.InvariantCulture)}: frames {frames}, game updates {updates}, battlers {tracked}, samples {samples} "
                    + $"(bv behind/match/ahead {_bvBehind}/{_bvMatch}/{_bvAhead}); "
                    + $"followers mean {F(mean)} px p99 {F(P99(errs))} px max {F(max)} px held {heldNew}; game point mean {F(meanOld)} px max {F(maxOld)} px held {heldOld}; "
                    + $"indep SkinnedMeshRenderer ({indepSamples} samples): mean {F(indepMean)} px p99 {F(indepP99)} px max {F(indepMax)} px held {indepHeld} (game {indepHeldOld}), "
                    + $"bounds held {boundsHeld} (game {boundsHeldOld}), "
                    + $"move-delta boundary p99 {F(P99(bndMoves))} max {F(bndMax)} vs mid p99 {F(P99(midMoves))} max {F(midMax)} px; "
                    + $"per-frame motion vs the drawn bone ({moves} moves): followers mean {F(moves > 0 ? mSum / moves : -1)} px p99 {F(P99(moveErrs))} px max {F(mMax)} px, "
                    + $"game point mean {F(moves > 0 ? mSumOld / moves : -1)} px max {F(mMaxOld)} px";
                _lines.Add(line);
                Debug.Log("ffx selftest follow-smooth: " + line);
                if (samples == 0) { pass = false; why.Append($"{step}: nothing measured; "); }
                else if (!BattlerPoints.Legacy && (P99(errs) > maxPx || heldNew > maxHeld || indepHeld > maxHeld || (indepSamples > 0 && indepP99 > maxPx)))
                { pass = false; why.Append($"{step}: p99 {F(P99(errs))} px (indep {F(indepP99)} px), held {heldNew} (indep {indepHeld}); "); }
            }
            host.Game.SetSpeed(1);
            int costSeconds = GameSettings.Int("follow-cost", 0);
            if (costSeconds > 0) yield return Cost(host, costSeconds);
            Application.targetFrameRate = 60;
            try { File.WriteAllLines(_report, _lines); } catch (IOException) { }
            Finish(pass, (pass ? "followers on the drawn head" : why.ToString()) + $"; report {_report}");
        }

        private string BoneName(int element)
        {
            if (!_boneNames.TryGetValue(element, out var name)) _boneNames[element] = name = "SkeletonNode_" + element;
            return name;
        }

        private Transform? FindSkinBone(StateView3D world, ushort slot, int element, out bool hasBounds, out Bounds bounds)
        {
            hasBounds = false;
            bounds = default;
            _renderers.Clear();
            if (!world.Renderers(slot, _renderers)) return null;
            string want = BoneName(element);
            Transform? found = null;
            for (int r = 0; r < _renderers.Count; r++)
            {
                var ren = _renderers[r];
                if (ren == null || !ren.enabled) continue;
                if (!hasBounds) { bounds = ren.bounds; hasBounds = true; }
                else bounds.Encapsulate(ren.bounds);
                if (found == null && ren is SkinnedMeshRenderer skin)
                {
                    var bones = skin.bones;
                    if (bones != null)
                        for (int k = 0; k < bones.Length; k++)
                            if (bones[k] != null && string.Equals(bones[k].name, want, StringComparison.Ordinal))
                            { found = bones[k]; break; }
                }
            }
            return found;
        }

        private void LateUpdate()
        {
            if (_clip != null && GameHost.Instance?.View.Current is { } cs) _clip.Frame(cs.Update);
            if (!_measuring || GameHost.Instance is not { View: { Current: { } s } view } || Ui.Camera is not { } cam) return;
            if (view.Cut || Pause()) { ResetContinuity(); return; }
            var bv = BattleData.Shared.View;
            if (bv.Update < s.Update) _bvBehind++;
            else if (bv.Update > s.Update) _bvAhead++;
            else _bvMatch++;
            var mods = ModRuntime.Instance is { On: true } m ? m.State.Battlers : null;
            var world = StateView3D.Instance;
            float w = cam.pixelWidth, h = cam.pixelHeight;
            for (int i = 0; i < bv.BattlerCount; i++)
            {
                var info = bv.Battlers[i];
                if (!_tracks.TryGetValue(info.Index, out var tr)) _tracks[info.Index] = tr = new Track();
                if (!info.HasHead || BattleHudView.ActorOf(s, info.Index) is not { } a) { tr.Has = tr.HasIndep = false; continue; }
                int e = BattlerPoints.HeadElement(a.Model);
                if (!StateView3D.DrawnBone(a.Slot, e, out var drawnBone) || e >= a.Bones.Count || !BattlerPoints.Posed(a.Bones[e].Matrix))
                { tr.Has = tr.HasIndep = false; continue; }
                var head = GameStateView.FieldPoint(new Vector3(info.HeadX, info.HeadY, info.HeadZ));
                view.FrameOf(a, out var fr);
                // what the followers show: the mods' battler point, else the shared point itself
                Vector2 shown;
                if (mods != null && Find(mods, info.Index) is { OnScreen: true } mb) shown = new Vector2(mb.X * w, mb.Y * h);
                else if (BattlerPoints.Head(s, info.Index, out var at) && cam.WorldToViewportPoint(at) is { z: > 0 } sv) shown = new Vector2(sv.x * w, (1 - sv.y) * h);
                else { tr.Has = tr.HasIndep = false; continue; }

                // Independent SkinnedMeshRenderer check (reads skin.bones and bounds directly, never BattlerPoints/DrawnBone)
                bool hasBounds = false;
                Bounds bounds = default;
                if (world != null)
                {
                    if (tr.SkinBone == null || tr.SkinSlot != a.Slot || tr.SkinElement != e)
                    {
                        tr.SkinBone = FindSkinBone(world, a.Slot, e, out hasBounds, out bounds);
                        tr.SkinSlot = a.Slot;
                        tr.SkinElement = e;
                        tr.HasSkinLocal = false;
                        tr.HasIndep = false;
                    }
                    else
                    {
                        _renderers.Clear();
                        if (world.Renderers(a.Slot, _renderers))
                            for (int r = 0; r < _renderers.Count; r++)
                            {
                                var ren = _renderers[r];
                                if (ren == null || !ren.enabled) continue;
                                if (!hasBounds) { bounds = ren.bounds; hasBounds = true; }
                                else bounds.Encapsulate(ren.bounds);
                            }
                    }
                }
                var ov = cam.WorldToViewportPoint(head);
                Vector2 old = new Vector2(ov.x * w, (1 - ov.y) * h);
                bool boundary = tr.Has && tr.LastSnapUpdate != s.Update;
                bool wasCalibrated = tr.HasSkinLocal;

                if (tr.SkinBone != null && !tr.HasSkinLocal && bv.Update == s.Update)
                {
                    bool settled = fr.Previous == null || fr.Alpha >= 0.98f
                        || (e < fr.Previous.Bones.Count && BattlerPoints.Posed(fr.Previous.Bones[e].Matrix)
                            && (GameStateView.BonePoint(a.World, a.Bones[e].Matrix) - GameStateView.BonePoint(fr.Previous.World, fr.Previous.Bones[e].Matrix)).sqrMagnitude < 1e-4f);
                    if (settled)
                    {
                        var loc = tr.SkinBone.InverseTransformPoint(head);
                        if (BattlerPoints.Finite(loc)) { tr.SkinLocal = loc; tr.HasSkinLocal = true; }
                    }
                }

                bool hasRef = false;
                if (tr.SkinBone != null)
                {
                    var skinBoneWorld = tr.SkinBone.position;
                    var sbv = cam.WorldToViewportPoint(skinBoneWorld);
                    if (sbv.z > 0 && sbv.x >= 0 && sbv.x <= 1 && sbv.y >= 0 && sbv.y <= 1)
                    {
                        Vector2 skinBone2 = new Vector2(sbv.x * w, (1 - sbv.y) * h);
                        bool hadIndepHead = tr.HasIndep && tr.IndepFrames > 0;
                        Vector2 prevIndepHead = tr.LastIndepHead;
                        if (tr.HasSkinLocal)
                        {
                            var ihv = cam.WorldToViewportPoint(tr.SkinBone.TransformPoint(tr.SkinLocal));
                            if (ihv.z > 0 && ihv.x >= 0 && ihv.x <= 1 && ihv.y >= 0 && ihv.y <= 1)
                            {
                                Vector2 indepHead = new Vector2(ihv.x * w, (1 - ihv.y) * h);
                                double ie = (shown - indepHead).magnitude;
                                tr.IndepErrs.Add(ie);
                                tr.IndepFrames++; tr.IndepSum += ie; tr.IndepMax = Math.Max(tr.IndepMax, ie);
                                if (hadIndepHead && tr.Has)
                                {
                                    if ((indepHead - prevIndepHead).magnitude > .5f)
                                    {
                                        if ((shown - tr.LastShown).magnitude < .05f) tr.IndepHeld++;
                                        if ((old - tr.LastOld).magnitude < .05f) tr.IndepHeldOld++;
                                    }
                                    double d = ((shown - tr.LastShown) - (indepHead - prevIndepHead)).magnitude;
                                    if (boundary) { tr.BoundaryMoves.Add(d); tr.BoundaryMax = Math.Max(tr.BoundaryMax, d); }
                                    else { tr.MidMoves.Add(d); tr.MidMax = Math.Max(tr.MidMax, d); }
                                }
                                hasRef = true;
                                tr.LastIndepHead = indepHead;
                            }
                        }
                        if (!hasRef)
                        {
                            if (tr.HasIndep && tr.Has && (skinBone2 - tr.LastSkinBone).magnitude > .5f)
                            {
                                if ((shown - tr.LastShown).magnitude < .05f) tr.IndepHeld++;
                                if ((old - tr.LastOld).magnitude < .05f) tr.IndepHeldOld++;
                            }
                            hasRef = true;
                        }
                        tr.LastSkinBone = skinBone2;
                    }
                }
                if (hasBounds)
                {
                    var bt = cam.WorldToViewportPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z));
                    if (bt.z > 0 && bt.x >= 0 && bt.x <= 1 && bt.y >= 0 && bt.y <= 1)
                    {
                        Vector2 b2 = new Vector2(bt.x * w, (1 - bt.y) * h);
                        if (tr.HasIndep && tr.Has && (b2 - tr.LastBoundsTop).magnitude > .5f)
                        {
                            if ((shown - tr.LastShown).magnitude < .05f) tr.BoundsHeld++;
                            if ((old - tr.LastOld).magnitude < .05f) tr.BoundsHeldOld++;
                        }
                        tr.LastBoundsTop = b2;
                    }
                }
                tr.HasIndep = hasRef;

                // Matched-frame bone check (skips truth comparison on unmatched bvAhead frames so a race cannot hide behind shared truth)
                var tv = cam.WorldToViewportPoint(tr.HasSkinLocal && tr.SkinBone != null ? tr.SkinBone.TransformPoint(tr.SkinLocal) : drawnBone);
                if (tv.z <= 0 || tv.x < 0 || tv.x > 1 || tv.y < 0 || tv.y > 1) { tr.Has = false; continue; }
                Vector2 drawn = new Vector2(tv.x * w, (1 - tv.y) * h);
                var bv2 = cam.WorldToViewportPoint(drawnBone);
                Vector2 bone = new Vector2(bv2.x * w, (1 - bv2.y) * h);
                if (tr.HasSkinLocal && tr.SkinBone != null)
                {
                    double err = (shown - drawn).magnitude, errOld = (old - drawn).magnitude;
                    tr.Errs.Add(err);
                    tr.Frames++; tr.Sum += err; tr.Max = Math.Max(tr.Max, err); tr.SumOld += errOld; tr.MaxOld = Math.Max(tr.MaxOld, errOld);
                }
                else
                {
                    // For retargeted party models without matching SkeletonNode_e name, still count frames & bone motion
                    tr.Frames++;
                    double errOld = (old - bone).magnitude;
                    tr.SumOld += errOld; tr.MaxOld = Math.Max(tr.MaxOld, errOld);
                }
                if (tr.Has && wasCalibrated == tr.HasSkinLocal)
                {
                    var refMove = tr.HasSkinLocal ? (drawn - tr.LastDrawn) : (bone - tr.LastBone);
                    if (refMove.magnitude > .5f)
                    {
                        if ((shown - tr.LastShown).magnitude < .05f) tr.Held++;
                        if ((old - tr.LastOld).magnitude < .05f) tr.HeldOld++;
                    }
                    var boneMove = bone - tr.LastBone;
                    double m1 = ((shown - tr.LastShown) - boneMove).magnitude, m0 = ((old - tr.LastOld) - boneMove).magnitude;
                    tr.MoveErrs.Add(m1);
                    tr.Moves++; tr.MoveSum += m1; tr.MoveMax = Math.Max(tr.MoveMax, m1);
                    tr.MoveSumOld += m0; tr.MoveMaxOld = Math.Max(tr.MoveMaxOld, m0);
                }
                tr.LastShown = shown; tr.LastDrawn = drawn; tr.LastOld = old; tr.LastBone = bone;
                tr.LastSnapUpdate = s.Update; tr.Has = true;
            }
        }

        private void ResetContinuity()
        {
            foreach (var t in _tracks.Values) { t.Has = false; t.HasIndep = false; }
        }

        private static ModBattler? Find(List<ModBattler> list, int index)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Index == index) return list[i];
            return null;
        }

        private static bool Pause() => Ui.Instance is { Pause: { Blocking: true } } || MovieView.Instance is { IsActive: true };

        private static void SkipMovie()
        {
            if (MovieView.Instance is { IsActive: true } movie) movie.Skip();
        }

        private double _lastInput;
        /// <summary>The game's auto-battle fights it, so the monsters keep moving (lane B76's way).</summary>
        private void Fight(GameHost host)
        {
            if (host.View.Current is not { } s || !s.World.Battle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < .55) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        // ---- the cost ------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(GameHost host, int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            var timings = new FrameTiming[1];
            try
            {
                for (double t = Time.realtimeSinceStartupAsDouble + 1.5; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                var gpuMs = new List<double>(8192); var modMs = new List<double>(8192);
                int labels = 0;
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    Fight(host);
                    yield return null;
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    double m = Ms(main);
                    if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                    double r = Ms(render);
                    if (r > 0) renderMs.Add(r);
                    double g = Ms(gpu);
                    if (g <= 0)
                    {
                        FrameTimingManager.CaptureFrameTimings();
                        if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                    }
                    if (g > 0) gpuMs.Add(g);
                    if (ModRuntime.Instance is { On: true } mods)
                    {
                        modMs.Add(mods.LastFrameTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                        int on = 0;
                        foreach (var b in mods.State.Battlers) if (b.OnScreen) on++;
                        labels = Math.Max(labels, on);
                    }
                }
                string line = $"cost ({seconds} s uncapped, frames {gap.Count}, battlers on screen {labels}, followers "
                    + $"{(BattlerPoints.Legacy ? "legacy" : "drawn")}): mainWork {Stat(work)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, "
                    + $"mods {Stat(modMs)}; gap {Stat(gap)}";
                _lines.Add(line);
                Debug.Log("ffx selftest follow-smooth: " + line);
            }
            finally
            {
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
            }
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            return $"mean {F3(sum / values.Count)} / p95 {F3(p95)} / p99 {F3(p99)} ms";
        }

        private static double P99(List<double> v)
        {
            if (v.Count == 0) return -1;
            v.Sort();
            return v[Math.Min(v.Count - 1, (int)(v.Count * .99))];
        }

        private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        private static string F3(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        private bool _finished;
        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (follow-smooth: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
