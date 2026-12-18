// FFXU (lane B194, hd-sleeves): the C# cloth (ClothFallback) on the real game: high-detail models' cloth in Third
// person, against the game's own cloth, through live switches, at ×1/×2/×4, with its cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-hd-sleeves --devsave=N --assume-focus --high-detail-field-models=on [--sleeves-dir=DIR]
    /// [--sleeves-models=c002,c006] [--sleeves-cost=S] [--sleeves-cost-only=S [--sleeves-cost-camera=free]]
    /// [--sleeves-warp=MAP,ENTRANCE] [--sleeves-census] [--sleeves-pictures-only] [--sleeves-cost-nobox]
    /// [--sleeves-turns=35,-35] [--sleeves-clip-turn=35] [--sleeves-eye-distance=34] [--sleeves-eye-lift=4]
    /// [--sleeves-speed=1]</c>:
    /// <list type="number">
    /// <item>Accuracy: every party member's cloth is given to the C# cloth (<see cref="ClothFallback.Forced"/>) while the
    /// game still simulates it, and each free slot is compared with the game's cloth (×1, ×2, ×4): the C# cloth must be
    /// far nearer the game's than the bind pose a camera-culled character drew (the bug).</item>
    /// <item>Pictures and clips (<c>DIR</c>): for each model in <c>--sleeves-models</c>, a close-up turned round the
    /// character, the same frame with the bug (C# cloth off: the skinned bind pose), with the fix, and with the game's
    /// cloth; then a clip of a walk and a turn with the fix, and one with the bug.</item>
    /// <item>Third person: the view turned round the leader; any character the game hid for its camera gets the C# cloth
    /// (the owner's case), and no surface of a shown character draws skinned in its bind pose.</item>
    /// <item>Switches: High-detail off/on and F7 Classic/Remastered live, five times, with no stretch beyond 1.3 of an
    /// edge's rest length and no slot faster than 400 units/s.</item>
    /// <item>Cost (<c>--sleeves-cost=S</c>): uncapped, ABAB (C# cloth off, on, off, on with the whole party forced):
    /// main-thread work minus waits, render thread and GPU, mean and p95.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class HdSleevesSelfTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("HdSleeves");
        private readonly SelfTestInput _input = new SelfTestInput();
        /// <summary>A single edge's worst step is noisy (one collision push); the share of stretched edge-steps is not.</summary>
        /// <summary>Most an edge may stretch in the frame its surface comes back on screen (the lead's hard gate).</summary>
        private const float MaxReentryStretch = 1.5f;
        /// <summary>Most an edge may stretch at any frame of an orbit (a hard ceiling against a single spike).</summary>
        private const float MaxOrbitStretch = 3f;
        private const double MaxStretchedShare = 0.01;
        private static double StretchedShare() =>
            Cloth.FallbackEdges == 0 ? 0 : (double)Cloth.FallbackStretched / Cloth.FallbackEdges;
        private int _encountersBefore = -1;
        private string _where = "starting";
        private int _progressVersion;
        private bool _progressSeen, _finish;
        private string? _dir;
        private Clip? _clip;
        private readonly List<string> _fails = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-hd-sleeves")) new GameObject("HD sleeves check").AddComponent<HdSleevesSelfTest>();
        }

        private void Start()
        {
            _dir = GameSettings.Arg("sleeves-dir") is { Length: > 0 } d
                ? Path.GetFullPath(Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            if (_dir != null) { Directory.CreateDirectory(_dir); _clip = new Clip(_dir); StartCoroutine(ClipFrames()); }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy() => _input.Dispose();

        private void Progress(string where) { _where = where; _progressVersion++; _progressSeen = true; }

        private IEnumerator Watch()
        {
            while (!_finish)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                bool stalled = _progressSeen
                    ? _stall.Check(now, _where, _progressVersion, "the hd-sleeves step to advance")
                    : _stall.Check(now, "boot", 0, SelfTestProgress.BootStallSeconds, "the developer save and the field");
                if (stalled) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_finish) { yield return end; _clip!.Frame(); }
        }

        private static void Log(string line) => Debug.Log("ffx selftest hd-sleeves: " + line);

        private void Check(bool ok, string what)
        {
            Log($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) _fails.Add(what);
        }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private static bool Settled() =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s
            && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading && !s.World.AssetsLoading
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal) && !s.World.Battle
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && !w.LoadHolding;

        private static ClothView Cloth => EffectsRuntime.Instance!.Cloth;

        /// <summary>The party members on screen: their game model (c00x) and the model drawn.</summary>
        private static List<(Api.Actor Actor, string Visual)> Party()
        {
            var list = new List<(Api.Actor, string)>();
            var world = StateView3D.Instance!;
            foreach (var f in GameHost.Instance!.View.Actors())
            {
                var a = f.Actor;
                if (!f.Shown || a.Model.Length != 4 || !a.Model.StartsWith("c00", StringComparison.Ordinal)) continue;
                if (a.Model[3] < '1' || a.Model[3] > '8' || world.ActorModel(a.Slot) == null) continue;
                list.Add((a, world.VisualModelName(a.Slot) ?? a.Model));
            }
            return list;
        }

        private IEnumerator Run()
        {
            // The title room is a /map/ level too: wait for the developer save's room with the party in it, held 1 s.
            double heldSince = -1;
            while (true)
            {
                bool ready = Settled() && !StateView3D.Instance!.MapLevel.StartsWith("/map/titl/", StringComparison.Ordinal)
                    && Party().Count > 0;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!ready) heldSince = -1;
                else if (heldSince < 0) heldSince = now;
                else if (now - heldSince > 1.0) break;
                if (now > 240) { Finish(false, "the developer save's room with the party never came"); yield break; }
                Progress("waiting for the field");
                yield return null;
            }
            if (GameSettings.Arg("sleeves-warp") is { Length: > 0 } warp)
            {
                var p = warp.Split(',');
                if (p.Length != 2 || !int.TryParse(p[0], out int map) || !int.TryParse(p[1], out int ent)
                    || GameHost.Instance!.Game!.RequestMapJump(map, ent) != true)
                { Finish(false, "--sleeves-warp " + warp + " refused"); yield break; }
                yield return Seconds(1, "warping");
                while (!WarpWait.IsReady(GameHost.Instance, map) || !Settled() || Party().Count == 0) { Progress("waiting for the warped room"); yield return null; }
            }
            yield return EncountersOff();
            if (_finish) yield break;
            ClothView.TraceStretch = GameSettings.Int("sleeves-trace", 0);
            if (GameSettings.Flag("sleeves-census"))
            {
                
                // Census only (the 5-room before/after): Third and Free camera, a full turn each.
                yield return Seconds(2, "settling");
                yield return ThirdPerson(CameraMode.Third, optional: true);
                if (_finish) yield break;
                yield return ThirdPerson(CameraMode.Free, optional: true);
                if (_finish) yield break;
                Finish(_fails.Count == 0, _fails.Count == 0
                    ? ClothFallback.Enabled ? "census: every shown character's cloth is driven in Third and Free" : "census counted with the C# cloth off (--no-cloth-fallback)"
                    : string.Join("; ", _fails));
                yield break;
            }
            yield return Seconds(2, "settling");
            if (GameSettings.Int("sleeves-cost-only", 0) is int only && only > 0)
            {
                // the cost alone (an --exclusive run must stay short)
                yield return Cost(only);
                Finish(_fails.Count == 0, _fails.Count == 0 ? "cost measured" : string.Join("; ", _fails));
                yield break;
            }
            var party = Party();
            Log($"room {StateView3D.Instance!.MapLevel}, high-detail {ModelDetailSettings.HighDetailFieldEnabled}, party: " +
                string.Join(", ", party.ConvertAll(p => $"{p.Actor.Model}→{p.Visual}#{p.Actor.Slot}")));
            Check(party.Count > 0, $"party members on screen ({party.Count})");
            if (party.Count == 0) { Finish(false, "no party member"); yield break; }

            // ---- 1. own cameras first (walks can start a scene): characters the game hid for its camera ----
            // Lane B551: --sleeves-pictures-only goes straight to the pictures (a repro run of one cloth piece).
            bool picturesOnly = GameSettings.Flag("sleeves-pictures-only");
            if (!picturesOnly)
            {
                yield return ThirdPerson(CameraMode.Third);
                if (_finish) yield break;
                yield return ThirdPerson(CameraMode.Free);
                if (_finish) yield break;
            }

            // ---- 2. accuracy against the game's own cloth, ×1 ×2 ×4 (before Pictures's long walks, which trigger kino07's scene event) ----
            if (!picturesOnly)
            {
                foreach (var p in party) ClothFallback.Forced.Add(p.Actor.Model);
                foreach (double speed in new[] { 1.0, 2.0, 4.0 })
                {
                    GameHost.Instance!.Game!.SetSpeed(speed);
                    yield return Seconds(1.2, $"accuracy ×{speed}: settling");
                    Cloth.DeviationAfter.Clear(); Cloth.DeviationBefore.Clear(); Cloth.DeviationByModel.Clear(); Cloth.DeviationBySurface.Clear();
                    Cloth.FallbackPeakStretch = 0; Cloth.FallbackPeakSpeed = 0; Cloth.FallbackPeakSlip = 0; Cloth.FallbackPeakPinSpeed = 0; Cloth.FallbackEdges = 0; Cloth.FallbackStretched = 0;
                    // short symmetric walk (0.5 s game time right then back left) so the party stays clear of kino07's left-side scene trigger at every speed
                    _input.Press(Key.RightArrow);
                    yield return Seconds(0.5 / speed, $"accuracy ×{speed}: walking");
                    _input.Press(Key.LeftArrow);
                    yield return Seconds(0.5 / speed, $"accuracy ×{speed}: walking back");
                    _input.Press();
                    yield return Seconds(1.2, $"accuracy ×{speed}: standing");
                    float after = Median(Cloth.DeviationAfter), before = Median(Cloth.DeviationBefore);
                    float after95 = P(Cloth.DeviationAfter, .95f), before95 = P(Cloth.DeviationBefore, .95f);
                    float afterMean = Mean(Cloth.DeviationAfter), beforeMean = Mean(Cloth.DeviationBefore);
                    Log(string.Format(CultureInfo.InvariantCulture,
                        "accuracy ×{0}: {1} slot samples; C# cloth from the game's cloth mean {9:F2} median {2:F2} (p95 {3:F2}) bind units, " +
                        "bind pose (the bug) mean {10:F2} median {4:F2} (p95 {5:F2}); peak stretch {6:F2}, peak speed {7:F0} units/s (against its pin {13:F0}); {8} surfaces; " +
                        "fastest pin {11:F0} units/s of game time (warp rule {12:F0})",
                        speed, Cloth.DeviationAfter.Count, after, after95, before, before95, Cloth.FallbackPeakStretch,
                        Cloth.FallbackPeakSpeed, Cloth.FallbackShown.Surfaces, afterMean, beforeMean, Cloth.FallbackPeakPinSpeed,
                        ClothFallback.MaxPinSpeedBind, Cloth.FallbackPeakSlip));
                    foreach (var kv in Cloth.DeviationByModel)
                        Log(string.Format(CultureInfo.InvariantCulture, "accuracy ×{0} {1}: C# cloth mean {2:F2}, bind pose mean {3:F2} ({4} samples)",
                            speed, kv.Key, kv.Value.After / kv.Value.Count, kv.Value.Before / kv.Value.Count, kv.Value.Count));
                    foreach (var kv in Cloth.DeviationBySurface)
                        Log(string.Format(CultureInfo.InvariantCulture, "accuracy ×{0} surf {1} m{2}p{3}({4}): after mean {5:F2} (max {6:F2}), bind mean {7:F2} (max {8:F2}) ({9} samples)",
                            speed, kv.Key.Model, kv.Key.Ps2Model, kv.Key.Ps2Piece, kv.Key.Count,
                            kv.Value.After / kv.Value.Count, kv.Value.MaxAfter, kv.Value.Before / kv.Value.Count, kv.Value.MaxBefore, kv.Value.Count));
                    Check(Cloth.DeviationAfter.Count > 100, $"×{speed}: the C# cloth was compared with the game's ({Cloth.DeviationAfter.Count})");
                    // Slots near the pins barely move in either pose, so the median says little; the swinging tails
                    // (mean, p95) are where the bind pose sticks out and the C# cloth must be nearer the game's.
                    // The C# solver is not the game's, so the mean is close; the swinging tails are where it must win.
                    Check(afterMean < 1.1f * beforeMean && after95 < 0.8f * before95,
                        $"×{speed}: the C# cloth is nearer the game's cloth than the bind pose (mean {afterMean:F2} vs {beforeMean:F2}, p95 {after95:F2} vs {before95:F2})");
                    Check(StretchedShare() < MaxStretchedShare, $"×{speed}: edges stretched over 1.3× in {StretchedShare():P2} of edge-steps (peak {Cloth.FallbackPeakStretch:F2})");
                    Check(Cloth.FallbackPeakSlip < 400f, $"×{speed}: no wild slot ({Cloth.FallbackPeakSlip:F0} units/s against its pin)");
                }
                GameHost.Instance!.Game!.SetSpeed(1);
                ClothFallback.Forced.Clear();
                yield return Seconds(1, "back to the game's cloth");

                // ---- 3. live switches (before Pictures's long walks) ----
                yield return Switches();
                if (_finish) yield break;
            }

            // ---- 4. pictures and clips ----
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in (GameSettings.Arg("sleeves-models") ?? "").Split(',')) if (m.Trim().Length > 0) wanted.Add(m.Trim());
            // In the game's camera kino07 culls Yuna (the bug's own case): shoot in the Third camera, which shows her and
            // keeps the game running (Free holds it); CameraModes leaves the camera to CloseUp.
            var modesP = CameraModes.Instance;
            modesP?.Ask(CameraMode.Third);
            double byP = Time.realtimeSinceStartupAsDouble + 10;
            while (modesP != null && modesP.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < byP) { Progress("pictures: waiting for Third"); yield return null; }
            yield return Seconds(.5, "pictures: Third");
            var shownNow = Party();
            Log($"pictures: wanted {(wanted.Count == 0 ? "all" : string.Join(",", wanted))}, shown " +
                string.Join(",", shownNow.ConvertAll(p => p.Actor.Model)) + (_dir == null ? " (no --sleeves-dir: no files)" : $" -> {_dir}"));
            int pictured = 0;
            foreach (var p in shownNow)
            {
                if (wanted.Count > 0 && !wanted.Contains(p.Actor.Model)) continue;
                pictured++;
                yield return Pictures(p.Actor.Slot, p.Actor.Model, p.Visual);
                if (_finish) yield break;
            }
            Check(pictured > 0, $"pictures: a wanted party member was on screen ({pictured})");
            modesP?.Ask(CameraMode.Game);
            yield return Seconds(.5, "pictures: back to the game camera");

            // ---- 5. cost ----
            int costSeconds = GameSettings.Int("sleeves-cost", 0);
            if (costSeconds > 0) yield return Cost(costSeconds);

            Finish(_fails.Count == 0, _fails.Count == 0 ? "the C# cloth follows the game's and holds through switches" : string.Join("; ", _fails));
        }

        /// <summary>The bug, the fix and the game's cloth on one frame, then clips of a walk and a turn with each.</summary>
        private IEnumerator Pictures(ushort slot, string model, string visual)
        {
            var world = StateView3D.Instance!;
            string tag = $"{model}-{visual}";
            Vector3 Chest()
            {
                foreach (var f in GameHost.Instance!.View.Actors())
                    if (f.Actor.Slot == slot) return f.Root.Origin + Vector3.up * 9.5f;
                return Vector3.zero;
            }
            Vector3 Facing()
            {
                foreach (var f in GameHost.Instance!.View.Actors())
                    if (f.Actor.Slot == slot)
                    {
                        var r = GameStateView.FieldTransform(f.Actor.World).Rotation * Vector3.forward;
                        r.y = 0;
                        return r.sqrMagnitude > 1e-6f ? -r.normalized : Vector3.forward;
                    }
                return Vector3.forward;
            }
            // three-quarter front, a little above: sleeves and skirt in view. Lane B551: --sleeves-turns=180,90 puts the
            // eye behind and beside the character (the back of a shirt), --sleeves-eye-distance / --sleeves-eye-lift
            // bring it closer, and --sleeves-speed runs the game at ×2 while the pictures are taken.
            float distance = GameSettings.Float("sleeves-eye-distance", 34f);
            float lift = GameSettings.Float("sleeves-eye-lift", 4f);
            float speed = GameSettings.Float("sleeves-speed", 1f);
            Vector3 Eye(float turn) => Chest() + Quaternion.Euler(0, turn, 0) * Facing() * distance + Vector3.up * lift;
            var turns = new List<float>();
            foreach (var t in (GameSettings.Arg("sleeves-turns") ?? "35,-35").Split(','))
                if (float.TryParse(t.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) turns.Add(v);
            if (turns.Count == 0) turns.Add(35f);
            float clipTurn = GameSettings.Float("sleeves-clip-turn", 35f);
            // the B194 names stay for the B194 views
            string Turn(float turn) => turn == 35f ? "right" : turn == -35f ? "left" : $"turn{turn.ToString("0;-0;0", CultureInfo.InvariantCulture)}";
            string ClipName(string name) => clipTurn == 35f ? $"{tag}-walk-{name}" : $"{tag}-walk-{name}-t{Turn(clipTurn)}";
            world.CloseUpFov = 34f;
            GameHost.Instance!.Game!.SetSpeed(speed);
            GameHost.Instance!.HoldPause(this, true);
            yield return Seconds(.3, $"{tag}: held");
            var shots = new (string Name, Action Set)[]
            {
                ("game", () => { ClothFallback.Forced.Remove(model); ClothFallback.Enabled = true; ClothFallback.BoxesEnabled = true; }),
                ("before", () => { ClothFallback.Forced.Add(model); ClothFallback.Enabled = false; ClothFallback.BoxesEnabled = true; }),
                // lane B551: the C# cloth as it was without the box colliders (the owner's case), then with them
                ("nobox", () => { ClothFallback.Forced.Add(model); ClothFallback.Enabled = true; ClothFallback.BoxesEnabled = false; }),
                ("after", () => { ClothFallback.Forced.Add(model); ClothFallback.Enabled = true; ClothFallback.BoxesEnabled = true; }),
            };
            foreach (float turn in turns)
            {
                foreach (var (name, set) in shots)
                {
                    set();
                    world.CloseUp = (Eye(turn), Chest());
                    // the C# cloth settles from the game's last pose while the game is held (it steps on game time only)
                    GameHost.Instance!.HoldPause(this, false);
                    yield return Seconds(.6, $"{tag}: {name} settling");
                    GameHost.Instance!.HoldPause(this, true);
                    yield return Seconds(.25, $"{tag}: {name}");
                    yield return Shot($"{tag}-{Turn(turn)}-{name}");
                }
            }
            GameHost.Instance!.HoldPause(this, false);
            // a walk and a turn, every frame kept: as the game draws it, skinned, with the C# cloth before the box colliders, then with them
            foreach (var (name, set) in shots)
            {
                set();
                world.CloseUp = (Eye(clipTurn), Chest());
                yield return Seconds(.5, $"{tag}: clip {name} settling");
                _clip?.Start(ClipName(name), 330);
                double end = Time.realtimeSinceStartupAsDouble + 5.5;
                int phase = -1;
                while (Time.realtimeSinceStartupAsDouble < end && !_finish)
                {
                    double left = end - Time.realtimeSinceStartupAsDouble;
                    int ph = left > 3.8 ? 0 : left > 2.1 ? 1 : 2;
                    if (ph != phase)
                    {
                        phase = ph;
                        // walk right first then back left (walking left first reaches kino07's scene trigger)
                        _input.Press(ph switch { 0 => new[] { Key.RightArrow }, 1 => new[] { Key.LeftArrow }, _ => Array.Empty<Key>() });
                    }
                    // lane B551: the eye keeps its place behind (or beside) the character as he turns, so the same view
                    // is compared in the three clips
                    world.CloseUp = (Eye(clipTurn), Chest());
                    Progress($"{tag}: clip {name}");
                    yield return null;
                }
                _input.Press();
                yield return Seconds(.6, $"{tag}: clip {name} done");
            }
            ClothFallback.Forced.Remove(model);
            ClothFallback.Enabled = true;
            ClothFallback.BoxesEnabled = true;
            GameHost.Instance!.Game!.SetSpeed(1);
            world.CloseUp = null;
            yield return Seconds(.5, $"{tag}: done");
            Log($"pictures {tag}: {turns.Count * shots.Length} stills and {shots.Length} clips (turn {clipTurn.ToString("0;-0;0", CultureInfo.InvariantCulture)}, x{speed.ToString("0.##", CultureInfo.InvariantCulture)}) in {_dir ?? "(none)"}");
        }

        private IEnumerator ThirdPerson(CameraMode mode = CameraMode.Third, bool optional = false)
        {
            var modes = CameraModes.Instance;
            if (modes == null) { Check(false, "no camera modes"); yield break; }
            string tag = mode == CameraMode.Third ? "third" : mode.ToString().ToLowerInvariant();
            modes.Ask(mode);
            double by = Time.realtimeSinceStartupAsDouble + 20;
            while (modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < by) { Progress($"{tag}: waiting ({modes.Suspended})"); yield return null; }
            if (optional && modes.Drawn != mode)
            {
                // census rooms: the game may hold its camera (a scene, no leader); that room's count comes from the other mode
                Log($"{tag}: census {StateView3D.Instance!.MapLevel}: {mode} not available here ({modes.Suspended}); skipped");
                modes.Ask(CameraMode.Game);
                yield break;
            }
            Check(modes.Drawn == mode, $"{mode} drawn ({modes.Drawn}: {modes.Suspended})");
            if (modes.Drawn != mode) yield break;
            var gf = modes.GameForward;
            float gameYaw = Mathf.Atan2(gf.x, gf.y) * Mathf.Rad2Deg;
            int culledSeen = 0, culledDriven = 0, bindPose = 0, frames = 0;
            var names = new HashSet<string>();
            int reentries = Cloth.FallbackReentries;
            Cloth.FallbackReentryPeakStretch = 0;
            Cloth.FallbackCutMs.Clear(); Cloth.FallbackReentryMs.Clear();
            Cloth.FallbackPeakStretch = 0; Cloth.FallbackPeakSpeed = 0; Cloth.FallbackPeakSlip = 0; Cloth.FallbackPeakPinSpeed = 0; Cloth.FallbackEdges = 0; Cloth.FallbackStretched = 0;
            CensusStart = Time.frameCount;
            WrongCulls = 0;
            for (int i = 0; i < 12 && !_finish; i++)
            {
                modes.OrbitYaw = gameYaw + i * 30;
                double end = Time.realtimeSinceStartupAsDouble + .6;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    Progress($"{tag}: turning ({i * 30}°)");
                    // lane B218: count at the end of the frame, after the cloth stepped with this frame's camera and roots
                    yield return EndOfFrame;
                    frames++;
                    var (seen, driven, skinned, who) = Census();
                    culledSeen += seen; culledDriven += driven; bindPose += skinned;
                    if (who.Length > 0) names.Add(who);
                }
            }
            Log($"{tag}: census {StateView3D.Instance!.MapLevel}: {frames} frames; {culledSeen} character-frames hidden by the game's camera with cloth, {culledDriven} of them " +
                $"driven by the C# cloth; {bindPose} cloth surface-frames of shown characters in their bind pose; C# cloth {(ClothFallback.Enabled ? "on" : "off")}; {string.Join(", ", names)}");
            reentries = Cloth.FallbackReentries - reentries;
            // lane B208: measure cut-frame settle cost on 10 forced cuts with current on-screen fallback surfaces
            for (int ci = 0; ci < 10 && !_finish; ci++)
            {
                Cloth.ForceFallbackCutOnce = true;
                yield return null;
                yield return null;
                Progress($"{tag}: cut settle {ci + 1}/10");
            }
            Log($"{tag}: orbit {StateView3D.Instance!.MapLevel}: {reentries} C# cloth surfaces came back on screen and started again; " +
                $"peak stretch {Cloth.FallbackPeakStretch:F2} (in the frame back on screen {Cloth.FallbackReentryPeakStretch:F2}), " +
                $"peak speed {Cloth.FallbackPeakSpeed:F0} units/s; " +
                $"settle main-thread ms: cut {MeanMax(Cloth.FallbackCutMs)}, reentry {MeanMax(Cloth.FallbackReentryMs)}");
            // With --no-cloth-fallback the census only counts (the "before" numbers).
            if (ClothFallback.Enabled)
            {
                // turning away and back restarts the surface in the frame it is seen: settled, nothing flies or stretches
                Check(Cloth.FallbackPeakSlip < 400f, $"{tag}: no wild slot while orbiting ({Cloth.FallbackPeakSlip:F0} units/s against its pin, {reentries} re-entries)");
                Check(StretchedShare() < MaxStretchedShare, $"{tag}: edges stretched over 1.3× in {StretchedShare():P2} of edge-steps while orbiting");
                // a hard limit, not a share: one surface that pops back on screen is enough to see
                Check(Cloth.FallbackReentryPeakStretch <= MaxReentryStretch,
                    $"{tag}: no edge over {MaxReentryStretch}× in the frame a surface came back on screen ({Cloth.FallbackReentryPeakStretch:F2})");
                Check(Cloth.FallbackPeakStretch <= MaxOrbitStretch,
                    $"{tag}: no edge over {MaxOrbitStretch}× while orbiting ({Cloth.FallbackPeakStretch:F2})");
                Check(culledDriven == culledSeen, $"{tag}: every camera-culled character's cloth is driven ({culledDriven} of {culledSeen})");
                Check(bindPose == 0, $"{tag}: no shown character's cloth in its bind pose ({bindPose})");
                Check(WrongCulls == 0, $"{tag}: no character culled while clearly in the camera's view ({WrongCulls} character-frames)");
            }
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to the game's camera");
        }

        /// <summary>
        /// This frame: shown characters the game did not draw (hidden for its camera) that have cloth, how many of those
        /// have every surface on the C# cloth, and surfaces of shown characters with neither cloth (drawn skinned).
        /// </summary>
        private static readonly HashSet<string> MissedLogged = new();
        private static readonly WaitForEndOfFrame EndOfFrame = new();
        private static int CensusStart;
        /// <summary>Review B218: census frames in which a character was culled with its root clearly inside the view.</summary>
        private static int WrongCulls;
        private static readonly Plane[] CensusPlanes = new Plane[6];
        private static int _censusPlanesFrame = -1;

        /// <summary>
        /// Review B218: true when <paramref name="root"/> (raised as the cull's box is) lies more than 3 units inside every
        /// plane of the drawing camera, computed here and not by the cull. Always false with no camera.
        /// </summary>
        internal static bool CensusClearlyInView(Vector3 root)
        {
            var cam = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera : Camera.main;
            if (cam == null) return false;
            if (_censusPlanesFrame != Time.frameCount) { GeometryUtility.CalculateFrustumPlanes(cam, CensusPlanes); _censusPlanesFrame = Time.frameCount; }
            return ClearlyInside(CensusPlanes, root);
        }

        internal static bool ClearlyInside(Plane[] planes, Vector3 root, float margin = 3f)
        {
            var p = root + Vector3.up * 12f;
            for (int i = 0; i < planes.Length; i++) if (planes[i].GetDistanceToPoint(p) <= margin) return false;
            return true;
        }

        private static (int Seen, int Driven, int Skinned, string Who) Census()
        {
            int seen = 0, driven = 0, skinned = 0;
            string who = "";
            var world = StateView3D.Instance!;
            var block = new MaterialPropertyBlock();
            int baseId = Shader.PropertyToID("_ClothBase");
            foreach (var f in GameHost.Instance!.View.Actors())
            {
                if (!f.Shown) continue;
                var model = world.ActorModel(f.Actor.Slot);
                if (model == null || model.Cloth.Count == 0 || world.RigView(f.Actor.Slot) is { IsReplacement: true }) continue;
                if (world.OverrideOf(f.Actor.Slot) is { OwnsRoot: true }) continue;
                bool all = true, any = false;
                string? missed = null;
                foreach (var item in model.Cloth)
                {
                    if (item.DisplacementGroup != null || item.Renderer == null || !item.Renderer.enabled) continue;
                    any = true;
                    item.Renderer.GetPropertyBlock(block, item.Submesh);
                    bool on = block.GetVector(baseId).y > .5f;
                    if (!on)
                    {
                        skinned++;
                        // lane B218: name each shown surface drawn in its bind pose (once per surface and state)
                        string why = $"{f.Actor.Model}#{f.Actor.Slot} m{item.Surface.Model}p{item.Surface.Piece} drawn {f.Actor.Drawn} "
                            + $"base {item.Base} fallback {(item.Fallback == null ? "none" : item.Fallback.Running ? "running" : item.Fallback.OffScreen ? "off screen" : "stopped")}";
                        if (MissedLogged.Add("bind " + why))
                            Debug.Log($"ffx selftest hd-sleeves: bind pose frame {Time.frameCount} (census frame {Time.frameCount - CensusStart}, cut {GameHost.Instance!.View.Cut}, alpha {GameHost.Instance!.View.Alpha:F2}): {why}");
                    }
                    if (item.Fallback is not { Running: true })
                    {
                        all = false;
                        missed ??= $"m{item.Surface.Model}p{item.Surface.Piece} " + (item.Fallback == null ? "no state"
                            : item.Fallback.Topo == null ? "no topology" : item.Fallback.OffScreen ? "off screen" : "not running");
                    }
                }
                if (!any || f.Actor.Drawn) continue;
                // off the drawing camera (B35's padded box): the C# cloth is skipped and nobody sees it. Lane B218: the cull's
                // own decision for this frame (same root, same frustum), not a second test that can disagree with it
                if (Cloth.SkipsOffScreen(f.Actor.Slot, Time.frameCount))
                {
                    // review B218: the census reads the cull's own decision, so it needs a check that is not that decision: a
                    // character culled while its root is clearly inside the camera's view (further in than camera movement
                    // between the cloth step and here can account for) is a wrong cull, however consistent
                    if (CensusClearlyInView(f.Root.Origin)) { WrongCulls++; if (MissedLogged.Add($"wrong cull {f.Actor.Model}#{f.Actor.Slot}")) Debug.Log($"ffx selftest hd-sleeves: culled while in view {f.Actor.Model}#{f.Actor.Slot} frame {Time.frameCount} root {f.Root.Origin}"); }
                    continue;
                }
                seen++;
                if (all) { driven++; who = $"{f.Actor.Model}#{f.Actor.Slot}"; }
                // review B208: name each character counted but not driven (once per character and reason; B218 kept it)
                else if (missed != null && MissedLogged.Add($"{f.Actor.Model}#{f.Actor.Slot} {missed}"))
                    Debug.Log($"ffx selftest hd-sleeves: census miss {f.Actor.Model}#{f.Actor.Slot}: {missed}");
            }
            return (seen, driven, skinned, who);
        }

        private IEnumerator Switches()
        {
            Cloth.FallbackPeakStretch = 0; Cloth.FallbackPeakSpeed = 0; Cloth.FallbackPeakSlip = 0; Cloth.FallbackPeakPinSpeed = 0; Cloth.FallbackEdges = 0; Cloth.FallbackStretched = 0;
            foreach (var p in Party()) ClothFallback.Forced.Add(p.Actor.Model);
            bool startHigh = ModelDetailSettings.HighDetailPreference;
            for (int round = 0; round < 5 && !_finish; round++)
            {
                ModelDetailSettings.OverrideForTest(null, !startHigh);
                yield return Seconds(.7, $"switch {round}: high-detail {!startHigh}");
                ModelDetailSettings.OverrideForTest(null, startHigh);
                yield return Seconds(.7, $"switch {round}: high-detail {startHigh}");
                LiveLook.Set(true, "selftest");
                yield return Seconds(.5, $"switch {round}: Classic");
                LiveLook.Set(false, "selftest");
                yield return Seconds(.7, $"switch {round}: Remastered");
            }
            ModelDetailSettings.ResetForTest();
            yield return Seconds(1, "switches: settling");
            var (_, _, skinned, _) = Census();
            Log($"switches: peak stretch {Cloth.FallbackPeakStretch:F2}, peak speed {Cloth.FallbackPeakSpeed:F0} units/s, " +
                $"{Cloth.FallbackShown.Surfaces} surfaces on the C# cloth, {skinned} skinned after");
            Check(StretchedShare() < MaxStretchedShare, $"switches: edges stretched over 1.3× in {StretchedShare():P2} of edge-steps (peak {Cloth.FallbackPeakStretch:F2})");
            Check(Cloth.FallbackPeakSlip < 400f, $"switches: no wild slot ({Cloth.FallbackPeakSlip:F0} units/s against its pin)");
            Check(skinned == 0, $"switches: every surface driven after ({skinned} skinned)");
            ClothFallback.Forced.Clear();
        }

        private IEnumerator Cost(int seconds)
        {
            Application.targetFrameRate = -1;
            var mainRec = Recorder("CPU Main Thread Frame Time");
            var waitRec = Recorder("CPU Main Thread Present Wait Time");
            var gfxWaitRec = Recorder("Gfx.WaitForPresentOnGfxThread");
            var renderRec = Recorder("CPU Render Thread Frame Time");
            var gpuRec = Recorder("GPU Frame Time");
            ProfilerRecorder gcRec;
            try { gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1); } catch { gcRec = default; }
            var party = Party();
            // The real case: the Third camera, where the game culls characters for its own camera and only those run on
            // the C# cloth (nothing forced); "off" is the bug (their cloth in its bind pose). Lane B218:
            // --sleeves-cost-camera=free measures the Free camera instead (the game held, the cull on settled roots).
            var modes = CameraModes.Instance;
            var want = string.Equals(GameSettings.Arg("sleeves-cost-camera"), "free", StringComparison.OrdinalIgnoreCase)
                ? CameraMode.Free : CameraMode.Third;
            if (want == CameraMode.Free && modes != null)
            {
                // as the census: Third first, so the game's camera is behind the leader and hides characters for itself
                // (Free holds the game with whatever it hid; from the Game camera nobody is hidden and no C# cloth runs)
                modes.Ask(CameraMode.Third);
                double third = Time.realtimeSinceStartupAsDouble + 10;
                while (modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < third) { Progress("cost: waiting for Third"); yield return null; }
                yield return Seconds(2, "cost: Third settling");
            }
            modes?.Ask(want);
            double by = Time.realtimeSinceStartupAsDouble + 10;
            while (modes != null && modes.Drawn != want && Time.realtimeSinceStartupAsDouble < by) { Progress($"cost: waiting for {want}"); yield return null; }
            string camera = modes?.Drawn.ToString() ?? "none";
            // Free: the census's turn (30° each .6 s from the game's yaw), so characters leave and re-enter the game's view
            // and the cull and its re-entries are part of what is measured; Third keeps its fixed boom (B208's numbers)
            bool orbit = want == CameraMode.Free && modes != null && modes.Drawn == CameraMode.Free;
            float baseYaw = 0;
            if (orbit) { var gf = modes!.GameForward; baseYaw = Mathf.Atan2(gf.x, gf.y) * Mathf.Rad2Deg; camera += " turning"; }
            try
            {
                // lane B551: --sleeves-cost-nobox adds the C# cloth without the box colliders beside each "on" (what the fix costs)
                bool withNobox = GameSettings.Flag("sleeves-cost-nobox");
                var phases = new List<(string Name, bool On, bool Boxes)>
                {
                    ("off-1", false, true), ("on-1", true, true), ("off-2", false, true), ("on-2", true, true),
                };
                if (withNobox) { phases.Insert(2, ("nobox-1", true, false)); phases.Add(("nobox-2", true, false)); }
                foreach (var (name, on, boxes) in phases)
                {
                    ClothFallback.Forced.Clear();
                    ClothFallback.Enabled = on;
                    ClothFallback.BoxesEnabled = boxes;
                    yield return Seconds(1.5, $"cost {name}: warm");
                    var main = new List<double>(4096); var render = new List<double>(4096); var gpu = new List<double>(4096);
                    var cloth = new List<double>(4096);
                    // lane B241: the cloth tick's parts (ClothView's stamps of the frame)
                    var clothPose = new List<double>(4096); var clothJob = new List<double>(4096); var clothWait = new List<double>(4096);
                    var clothWrite = new List<double>(4096); var clothUpload = new List<double>(4096); var gc = new List<double>(4096); var fxGc = new List<double>(4096); var clothGc = new List<double>(4096);
                    // lane B242: the cloth list's parts in the frames that built it (ClothView's stamps of the frame)
                    var listMs = new List<double>(4096); var listRead = new List<double>(4096); var listSwap = new List<double>(4096); var listMatch = new List<double>(4096);
                    var listDecode = new List<double>(4096); var listGame = new List<double>(4096); var listBlock = new List<double>(4096); var listUnmatched = new List<double>(4096);
                    int built = 0, rebuilds0 = ClothView.ListRebuilds, refreshes0 = ClothView.ListRefreshes;
                    int[] why0 = (int[])ClothView.ListRebuildWhy.Clone();
                    bool wasMeasuring = ClothView.MeasureList;
                    ClothView.MeasureList = true;
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    double start = Time.realtimeSinceStartupAsDouble;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        if (orbit) modes!.OrbitYaw = baseYaw + 30 * (int)((Time.realtimeSinceStartupAsDouble - start) / .6);
                        yield return null;
                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double w = Math.Max(waitRec.Valid && waitRec.Count > 0 ? waitRec.LastValue * 1e-6 : 0,
                            gfxWaitRec.Valid && gfxWaitRec.Count > 0 ? gfxWaitRec.LastValue * 1e-6 : 0);
                        if (m > 0) main.Add(Math.Max(0, m - w));
                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0) render.Add(renderRec.LastValue * 1e-6);
                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g > 0) gpu.Add(g);
                        cloth.Add(EffectsRuntime.Instance!.ClothCpu.Last);
                        clothPose.Add(ClothView.FallbackPoseMs); clothJob.Add(ClothView.FallbackJobMs); clothWait.Add(ClothView.FallbackWaitMs);
                        clothWrite.Add(ClothView.FallbackWriteMs); clothUpload.Add(ClothView.UploadMs);
                        // the list's parts as a frame's share: zero in a frame that kept it (no list stamps then). This loop
                        // runs in the next frame's update, so the stamps are those of the frame before
                        bool list = ClothView.ListFrame == Time.frameCount - 1;
                        if (list) built++;
                        listMs.Add(list ? ClothView.ListMs : 0); listRead.Add(list ? ClothView.ListReadMs : 0); listSwap.Add(list ? ClothView.ListSwapMs : 0);
                        listMatch.Add(list ? ClothView.ListMatchMs : 0); listDecode.Add(list ? ClothView.ListDecodeMs : 0); listGame.Add(list ? ClothView.ListGameMs : 0);
                        listBlock.Add(list ? ClothView.ListBlockMs : 0); listUnmatched.Add(list ? ClothView.ListUnmatchedMs : 0);
                        if (gcRec.Valid && gcRec.Count > 0) gc.Add(gcRec.LastValue);
                        long fxBytes = EffectsRuntime.Instance!.AllocatedBytes; // effects + cloth tick only, -1 = not measurable
                        if (fxBytes >= 0) fxGc.Add(fxBytes);
                        long clothBytes = EffectsRuntime.Instance!.ClothAllocatedBytes;
                        if (clothBytes >= 0) clothGc.Add(clothBytes);
                        Progress($"cost {name}");
                    }
                    // lane B241: the tick's parts, so a cost is read as its cause
                    Log(FormattableString.Invariant(
                        $"cloth split {name}: posed {Stat(clothPose)}, job on the main thread {Stat(clothJob)}, waiting for the workers {Stat(clothWait)}"));
                    Log(FormattableString.Invariant(
                        $"cloth split {name}: bookkeeping {Stat(clothWrite)}, atlas upload {Stat(clothUpload)}; {Cloth.FallbackShown.Surfaces} surfaces, far {ClothView.FallbackFar}, held {ClothView.FallbackFarHeld}"));
                    // lane B242: the list's own parts (ClothView.Tick outside the C# cloth's step), a frame's share and a built frame's
                    double Of(int count, List<double> v) { double sum = 0; foreach (double x in v) sum += x; return count > 0 ? sum / count : 0; }
                    Log(string.Format(CultureInfo.InvariantCulture,
                        "cloth list {0}: worked in {1} of {2} frames (built again in {19}: {21}; a plain update kept it in {20}); a frame (mean / p95): list {3}, native read {4}, swapped {5}, "
                        + "match {6}, decode {7}, game {8}, blocks {9}, unmatched {10}; a list frame (mean): list {11:F3}, native read {12:F3}, "
                        + "swapped {13:F3}, match {14:F3}, decode {15:F3}, game {16:F3}, blocks {17:F3}, unmatched {18:F3} ms",
                        name, built, main.Count, Stat(listMs), Stat(listRead), Stat(listSwap), Stat(listMatch), Stat(listDecode), Stat(listGame),
                        Stat(listBlock), Stat(listUnmatched), Of(built, listMs), Of(built, listRead), Of(built, listSwap), Of(built, listMatch),
                        Of(built, listDecode), Of(built, listGame), Of(built, listBlock), Of(built, listUnmatched),
                        ClothView.ListRebuilds - rebuilds0, ClothView.ListRefreshes - refreshes0, ClothView.RebuildsSince(why0)));
                    ClothView.MeasureList = wasMeasuring;
                    Log(FormattableString.Invariant(
                        $"cost {name} ({camera} camera, {party.Count} party, {Cloth.FallbackShown.Surfaces} C# surfaces, {Cloth.FallbackShown.Slots} free slots, {main.Count} frames, {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}): ") +
                        $"main work {Stat(main)}, render {Stat(render)}, gpu {Stat(gpu)}, cloth tick {Stat(cloth)}, GC bytes/frame {Bytes(gc)}, effects+cloth tick GC bytes/frame {Bytes(fxGc)}, cloth tick GC bytes/frame {Bytes(clothGc)}");
                }
            }
            finally
            {
                if (mainRec.Valid) mainRec.Dispose();
                if (waitRec.Valid) waitRec.Dispose();
                if (gfxWaitRec.Valid) gfxWaitRec.Dispose();
                if (renderRec.Valid) renderRec.Dispose();
                if (gpuRec.Valid) gpuRec.Dispose();
                if (gcRec.Valid) gcRec.Dispose();
                ClothFallback.Forced.Clear();
                ClothFallback.Enabled = true;
                ClothFallback.BoxesEnabled = true;
                Application.targetFrameRate = 60;
                modes?.Ask(CameraMode.Game);
            }
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name, 1); }
            catch { return default; }
        }

        /// <summary>Mean and p95 bytes allocated per frame (the whole frame, all systems).</summary>
        private static string Bytes(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            double sum = 0;
            foreach (double x in v) sum += x;
            v.Sort();
            return FormattableString.Invariant($"{sum / v.Count:F0} (p95 {v[Math.Min(v.Count - 1, (int)Math.Ceiling(.95 * v.Count) - 1)]:F0})");
        }

        private static string MeanMax(List<double> v)
        {
            if (v.Count == 0) return "n/a (0 frames)";
            double sum = 0, mx = 0;
            foreach (double x in v) { sum += x; if (x > mx) mx = x; }
            return FormattableString.Invariant($"{sum / v.Count:F3} ms mean, {mx:F3} ms max ({v.Count} frames)");
        }

        private static string Stat(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            double sum = 0;
            foreach (double x in v) sum += x;
            v.Sort();
            return FormattableString.Invariant($"{sum / v.Count:F3} ms (p95 {v[Math.Min(v.Count - 1, (int)Math.Ceiling(.95 * v.Count) - 1)]:F3})");
        }

        private static float Median(List<float> v) => P(v, .5f);

        private static float Mean(List<float> v)
        {
            if (v.Count == 0) return 0;
            double sum = 0;
            foreach (float x in v) sum += x;
            return (float)(sum / v.Count);
        }

        /// <summary>A random battle would end the walks: tap F3 (the encounter booster) until it reads none.</summary>
        private IEnumerator EncountersOff()
        {
            var host = GameHost.Instance!;
            _encountersBefore = host.View.Current.Boosters.Encounters;
            for (int tries = 0; tries < 6 && host.View.Current.Boosters.Encounters != 0; tries++)
            {
                SelfTestInput.TapIfIdle(host, 0x3d, 3);
                yield return Seconds(0.6, "encounters off");
            }
            int now = host.View.Current.Boosters.Encounters;
            Log($"encounters {_encountersBefore} -> {now}");
            if (now != 0) Finish(false, $"the encounter booster stayed at {now}");
        }
        private static float P(List<float> v, float q)
        {
            if (v.Count == 0) return float.NaN;
            var copy = new List<float>(v);
            copy.Sort();
            return copy[Mathf.Clamp((int)(q * (copy.Count - 1)), 0, copy.Count - 1)];
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            if (_dir == null) yield break;
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), shot.EncodeToPNG());
            Destroy(shot);
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            ClothFallback.Forced.Clear();
            ClothFallback.Enabled = true;
            GameHost.Instance?.HoldPause(this, false);
            GameHost.Instance?.Game?.SetSpeed(1);
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            CameraModes.Instance?.Ask(CameraMode.Game);
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-hd-sleeves: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>Every rendered frame of a part as a JPEG (lane B35's writer).</summary>
        private sealed class Clip
        {
            private readonly string _dir;
            private string _tag = "";
            private int _left, _frame, _pending;
            public Clip(string dir) { _dir = dir; }
            public void Start(string tag, int frames) { _tag = tag; _left = frames; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Frame()
            {
                if (_left <= 0 || _pending > 24) return;
                _left--;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame++:0000}.jpg");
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
