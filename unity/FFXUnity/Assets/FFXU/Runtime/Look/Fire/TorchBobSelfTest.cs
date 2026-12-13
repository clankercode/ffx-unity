// FFXU (lane B97, torch-bob): diagnostic logger and 60 fps clip capture for Remastered torches/fires across speeds.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class TorchBobSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;

        private string _outDir = "";
        private bool _clip;
        private bool _campfire;
        private bool _classicShot;
        private int _framesPerPhase = 180;
        private int _fps = 60;
        private int _clipScale = 1;
        private float _settleSeconds = 2.0f;
        private string _always1xMode = "both";
        private double[] _speeds = { 1.0, 2.0, 4.0 };
        private int _jumpMap = -1;
        private int _jumpEntrance;
        private string? _battleArg;
        private bool _vfxCullCheck;
        private float _walkSeconds;
        private float _turnDeg = 180f;
        private int _vfxCostSeconds;
        private string? _giveFirestrike;
        private string? _party;
        private int _weaponShots;
        private int _weaponTrack;
        private bool _weaponLive;
        private bool _done;

        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _queue =
            new ConcurrentQueue<(string, byte[], int, int)>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        private Thread? _encoder;
        private volatile bool _stop;
        private int _pending;

        private readonly FireSource[] _srcBuf = new FireSource[1 + FireDetector.MaxDetected];
        private readonly Dictionary<uint, string> _seedNames = new Dictionary<uint, string>();

        internal static void Install(FireRuntime runtime)
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-torch-bob");
            if (string.IsNullOrEmpty(dir)) return;
            var test = runtime.gameObject.AddComponent<TorchBobSelfTest>();
            test._outDir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            test._clip = GameSettings.Flag("torch-bob-clip");
            test._campfire = GameSettings.Flag("torch-bob-campfire");
            test._classicShot = GameSettings.Flag("torch-bob-classic-shot");
            test._framesPerPhase = Math.Max(10, GameSettings.Int("torch-bob-frames", 180));
            test._fps = GameSettings.Int("torch-bob-fps", 60);
            test._clipScale = Math.Max(1, GameSettings.Int("torch-bob-scale", 1));
            if (float.TryParse(GameSettings.Arg("torch-bob-settle"), NumberStyles.Float, CultureInfo.InvariantCulture, out float settle) && settle >= 0f)
                test._settleSeconds = settle;
            test._always1xMode = GameSettings.Arg("torch-bob-always1x") ?? (test._clip ? "on" : "both");
            if (GameSettings.Arg("torch-bob-speeds") is { Length: > 0 } sp)
            {
                var list = new List<double>();
                foreach (var tok in sp.Split(','))
                    if (double.TryParse(tok.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                        list.Add(v);
                if (list.Count > 0) test._speeds = list.ToArray();
            }
            if (GameSettings.Arg("torch-bob-map") is { Length: > 0 } mapArg)
            {
                var parts = mapArg.Split(',');
                if (ParseInt(parts[0], out int m)) test._jumpMap = m;
                if (parts.Length > 1 && ParseInt(parts[1], out int e)) test._jumpEntrance = e;
            }
            test._battleArg = GameSettings.Arg("battle");
            test._vfxCullCheck = GameSettings.Flag("torch-bob-vfx-cull-check");
            if (float.TryParse(GameSettings.Arg("torch-bob-walk"), NumberStyles.Float, CultureInfo.InvariantCulture, out float walk) && walk > 0f)
                test._walkSeconds = walk;
            if (float.TryParse(GameSettings.Arg("torch-bob-turn"), NumberStyles.Float, CultureInfo.InvariantCulture, out float turn))
                test._turnDeg = turn;
            test._vfxCostSeconds = Math.Max(0, GameSettings.Int("torch-bob-vfx-cost", 0));
            // lane B178: the weapon-fire check (battle only)
            test._giveFirestrike = GameSettings.Arg("give-firestrike");
            test._party = GameSettings.Arg("party");
            test._weaponShots = Math.Max(0, GameSettings.Int("torch-bob-weapon-shots", 0));
            // lane B276: per-frame weapon-flame track (frames per phase)
            test._weaponTrack = Math.Max(0, GameSettings.Int("torch-bob-weapon-track", 0));
            // lane B276 (B253 follow-up 1): F7 mid-battle and a second battle, live
            test._weaponLive = GameSettings.Flag("torch-bob-weapon-live");
        }

        /// <summary>Lane B178: "2,5" → {2, 5} (character save indices), null when empty or unreadable.</summary>
        internal static byte[]? ParseChrs(string? list)
        {
            if (string.IsNullOrEmpty(list)) return null;
            var parts = list!.Split(',');
            if (parts.Length > 8) return null;
            var bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!ParseInt(parts[i], out int c) || c < 0 || c > 17) return null; else bytes[i] = (byte)c;
            return bytes;
        }

        private static bool ParseInt(string s, out int v)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy()
        {
            _stop = true;
            _wake.Set();
        }

        private static void HideHudOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private sealed class FireStats
        {
            public string Id = "";
            public int Samples;
            public float BaseYMin = float.MaxValue, BaseYMax = float.MinValue;
            public float BaseXMin = float.MaxValue, BaseXMax = float.MinValue;
            public float BaseZMin = float.MaxValue, BaseZMax = float.MinValue;
            public float RadMin = float.MaxValue, RadMax = float.MinValue;
            public float HtMin = float.MaxValue, HtMax = float.MinValue;
            public float RawMinYMin = float.MaxValue, RawMinYMax = float.MinValue;
            public float RawMaxYMin = float.MaxValue, RawMaxYMax = float.MinValue;
            public float RawSpanYMin = float.MaxValue, RawSpanYMax = float.MinValue;
            public float RawBaseYMin = float.MaxValue, RawBaseYMax = float.MinValue;
            public float ScreenYMin = float.MaxValue, ScreenYMax = float.MinValue;
            public Vector3 LastVp;
            public bool HasRaw;
            public int MaxDraws;
            public int MinDraws = int.MaxValue;

            public void AddFire(in FireSource s, Vector3 vp, int screenH)
            {
                Samples++;
                if (s.Base.y < BaseYMin) BaseYMin = s.Base.y;
                if (s.Base.y > BaseYMax) BaseYMax = s.Base.y;
                if (s.Base.x < BaseXMin) BaseXMin = s.Base.x;
                if (s.Base.x > BaseXMax) BaseXMax = s.Base.x;
                if (s.Base.z < BaseZMin) BaseZMin = s.Base.z;
                if (s.Base.z > BaseZMax) BaseZMax = s.Base.z;
                if (s.Radius < RadMin) RadMin = s.Radius;
                if (s.Radius > RadMax) RadMax = s.Radius;
                if (s.Height < HtMin) HtMin = s.Height;
                if (s.Height > HtMax) HtMax = s.Height;
                LastVp = vp;
                float sy = vp.y * screenH;
                if (vp.z > 0f)
                {
                    if (sy < ScreenYMin) ScreenYMin = sy;
                    if (sy > ScreenYMax) ScreenYMax = sy;
                }
            }

            public void AddRaw(float minY, float maxY, float spanY, int draws)
            {
                HasRaw = true;
                float rawBaseY = minY + spanY * 0.12f;
                if (minY < RawMinYMin) RawMinYMin = minY;
                if (minY > RawMinYMax) RawMinYMax = minY;
                if (maxY < RawMaxYMin) RawMaxYMin = maxY;
                if (maxY > RawMaxYMax) RawMaxYMax = maxY;
                if (spanY < RawSpanYMin) RawSpanYMin = spanY;
                if (spanY > RawSpanYMax) RawSpanYMax = spanY;
                if (rawBaseY < RawBaseYMin) RawBaseYMin = rawBaseY;
                if (rawBaseY > RawBaseYMax) RawBaseYMax = rawBaseY;
                if (draws > MaxDraws) MaxDraws = draws;
                if (draws < MinDraws) MinDraws = draws;
            }
        }

        private struct RawBucket
        {
            public string Id;
            public Vector3 Min, Max;
            public int Draws, Verts;
            public string Tex;
            public ulong Key;
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Late()) { Finish(false, "game never started or loadpack timed out"); yield break; }

            var effects = EffectsRuntime.Instance;
            var fireRt = FireRuntime.Instance;
            if (effects == null || fireRt == null) { Finish(false, "EffectsRuntime or FireRuntime missing"); yield break; }

            HideHudOverlays();
            Directory.CreateDirectory(_outDir);

            if (_campfire)
            {
                yield return IntroFireSelfTest.EnterNewGameCampfire(host, effects, fireRt, Late);
                if (Late()) { Finish(false, "timed out reaching New Game campfire"); yield break; }
            }
            else
            {
                // Wait until past title/logo screens into an actual /map/ room.
                while (!Late())
                {
                    var s = host.View.Current;
                    var w = StateView3D.Instance;
                    if (s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                        && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                        && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap)
                        break;
                    yield return null;
                }
                if (Late()) { Finish(false, $"timed out waiting for room (map={host.View.Current?.World.Map}, level={host.View.Current?.World.Level})"); yield break; }
            }

            Debug.Log($"ffxu torch-bob: landed on map={host.View.Current!.World.Map} level={host.View.Current.World.Level} event={host.View.Current.World.Event} ef={host.View.Current.World.EventFrame} ctrl={host.View.Current.World.PlayerControl}");

            if (_jumpMap >= 0 && host.View.Current!.World.Map != _jumpMap)
            {
                // Wait briefly for player control if the initial load is settling.
                double ctrlWait = Time.realtimeSinceStartupAsDouble + 8.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < ctrlWait && !host.View.Current!.World.PlayerControl)
                    yield return null;
                if (!host.Game.RequestMapJump(_jumpMap, _jumpEntrance))
                {
                    Finish(false, $"RequestMapJump({_jumpMap}, {_jumpEntrance}) failed: {host.Game.LastError}");
                    yield break;
                }
                while (!Late())
                {
                    var s = host.View.Current;
                    var w = StateView3D.Instance;
                    if (s != null && s.World.Map == _jumpMap && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                        break;
                    yield return null;
                }
                if (Late()) { Finish(false, $"timed out jumping to map {_jumpMap} (at {host.View.Current?.World.Map})"); yield break; }
                Debug.Log($"ffxu torch-bob: jumped to map={host.View.Current!.World.Map} level={host.View.Current.World.Level} ef={host.View.Current.World.EventFrame}");
            }

            if (!string.IsNullOrEmpty(_battleArg))
            {
                var parts = _battleArg.Split(',');
                if (parts.Length == 3 && ParseInt(parts[0], out int bf) && ParseInt(parts[1], out int bg) && ParseInt(parts[2], out int bn))
                {
                    // lane B178: the party and gear Firestrike, queued before the battle so they are in place for it
                    if (_party is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++)
                            if (!byte.TryParse(party.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                            { Finish(false, $"--party={party}: use 16 hex digits"); yield break; }
                        if (!host.Game.SetBattleParty(bytes)) { Finish(false, "--party not written: " + host.Game.LastError); yield break; }
                    }
                    if (_giveFirestrike != null)
                    {
                        if (ParseChrs(_giveFirestrike) is not { } chrs) { Finish(false, $"--give-firestrike={_giveFirestrike}: use CHR[,CHR...] (0-17)"); yield break; }
                        if (!host.Game.SelfCheckGiveFirestrike(chrs)) { Finish(false, "Firestrike refused: " + host.Game.LastError); yield break; }
                    }
                    if (!host.Game.RequestBattle(bf, bg, bn))
                    {
                        Finish(false, $"RequestBattle({_battleArg}) failed: {host.Game.LastError}");
                        yield break;
                    }
                    while (!Late() && (host.View.Current == null || !host.View.Current.World.Battle || host.View.Current.World.MapChange))
                        yield return null;
                    if (Late()) { Finish(false, "timed out entering battle"); yield break; }
                    Debug.Log($"ffxu torch-bob: entered battle {_battleArg} level={host.View.Current!.World.Level}");
                }
            }

            // Settle so fire detection and hidden-card registration are established.
            double probeWinWorstMain = 0;
            int probeWinWorstFrame = -1;
            int probeWinActiveFrames = 0;
            using (var settleMain = _vfxCullCheck && _vfxCostSeconds > 0
                ? ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time", 1) : default)
            using (var settleWait = _vfxCullCheck && _vfxCostSeconds > 0
                ? ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time", 1) : default)
            {
                for (double t0 = Time.realtimeSinceStartupAsDouble; !Late() && Time.realtimeSinceStartupAsDouble - t0 < _settleSeconds;)
                {
                    yield return null;
                    if (_vfxCullCheck && _vfxCostSeconds > 0 && fireRt.ScreenProbeLastActiveFrame >= Time.frameCount - 1)
                    {
                        double m = settleMain.LastValue * 1e-6;
                        double wt = settleWait.LastValue * 1e-6;
                        double mw = Math.Max(0.0, m - Math.Max(0.0, wt));
                        probeWinActiveFrames++;
                        if (mw > probeWinWorstMain) { probeWinWorstMain = mw; probeWinWorstFrame = Time.frameCount; }
                    }
                }
            }
            if (Late()) { Finish(false, "timed out settling"); yield break; }

            if (_vfxCullCheck)
            {
                yield return RunVfxCullCheck(host, effects, fireRt, Late, probeWinWorstMain, probeWinWorstFrame, probeWinActiveFrames);
                yield break;
            }

            if (_weaponShots > 0)
            {
                yield return RunWeaponFireCheck(host, effects, fireRt, Late);
                yield break;
            }

            if (_weaponTrack > 0)
            {
                yield return RunWeaponTrack(host, effects, fireRt, Late, finish: !_weaponLive);
                if (_weaponLive && !_done) yield return RunWeaponLive(host, fireRt, Late);
                yield break;
            }

            DumpCaptureDraws(effects.Draw, Path.Combine(_outDir, "draws-dump.txt"), host.View.Current!);
            yield return CapturePng(Path.Combine(_outDir, "overview.png"));

            if (_classicShot)
            {
                FireLook.Override = false;
                EffectReplacements.SetEnabled(FireLook.Setting, false);
                for (int i = 0; i < 6; i++) yield return null;
                yield return CapturePng(Path.Combine(_outDir, "classic.png"));
                FireLook.Override = true;
                EffectReplacements.SetEnabled(FireLook.Setting, true);
                for (int i = 0; i < 6; i++) yield return null;
                yield return CapturePng(Path.Combine(_outDir, "remastered.png"));
                FireLook.Override = null;
            }

            var phases = new List<(string Name, double Speed, bool Always1x)>();
            if (_always1xMode == "both" || _always1xMode == "on")
                foreach (var sp in _speeds) phases.Add(($"x{sp:0.#}_at1on", sp, true));
            if (_always1xMode == "both" || _always1xMode == "off")
                foreach (var sp in _speeds) phases.Add(($"x{sp:0.#}_at1off", sp, false));

            if (_clip)
            {
                _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "torch-bob clip encoder" };
                _encoder.Start();
            }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _fps;

            var summary = new StringBuilder();
            summary.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "map={0} level={1} event={2} fps_target={3} frames_per_phase={4} screen={5}x{6}",
                host.View.Current!.World.Map, host.View.Current.World.Level, host.View.Current.World.Event,
                _fps, _framesPerPhase, Screen.width, Screen.height));

            try
            {
                using var jsonl = new StreamWriter(Path.Combine(_outDir, "frames.jsonl"), false, Encoding.UTF8);
                foreach (var phase in phases)
                {
                    if (Late()) { Finish(false, $"timed out before phase {phase.Name}"); yield break; }
                    AlwaysAtOne.Forced = phase.Always1x;
                    host.Game.SetSpeed(phase.Speed);
                    // Wait 0.75s so RunningSpeedNow (0.25s cache) and cursor/blend settle at the new speed.
                    for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 0.75;)
                        yield return null;

                    string? clipDir = _clip ? Path.Combine(_outDir, $"clip-{phase.Name}") : null;
                    yield return RunPhase(phase.Name, phase.Speed, phase.Always1x, host, effects, fireRt, jsonl, summary, clipDir);
                }
            }
            finally
            {
                AlwaysAtOne.Forced = null;
                host.Game.SetSpeed(1.0);
            }

            File.WriteAllText(Path.Combine(_outDir, "summary.txt"), summary.ToString());

            if (_clip)
            {
                double drainEnd = Time.realtimeSinceStartupAsDouble + 60.0;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
            }

            Finish(true, $"map={host.View.Current!.World.Map} level={host.View.Current.World.Level} phases={phases.Count} out={_outDir}");
        }

        private IEnumerator RunVfxCullCheck(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late,
            double probeWinWorstMain = 0, int probeWinWorstFrame = -1, int probeWinActiveFrames = 0)
        {
            var modes = CameraModes.Instance;
            if (modes == null || host.Game == null) { Finish(false, "CameraModes or Game unavailable"); yield break; }

            var sb = new StringBuilder();
            var game = host.Game;
            try
            {
                if (_walkSeconds > 0f)
                {
                    host.Tap(0xC8, _walkSeconds); // Up arrow: walk forward into the room so the game camera cuts deeper
                    for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < _walkSeconds + 0.6;)
                        yield return null;
                }

                // 1. Third person turned by _turnDeg (e.g. 180 deg to face fires behind the game camera).
                modes.Ask(CameraMode.Third);
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble - t0 < 5.0;)
                    yield return null;
                float targetYaw = Mathf.Repeat(modes.OrbitYaw + _turnDeg, 360f);
                modes.OrbitYaw = targetYaw;
                CameraModes.ForceNoVfxCullBypass = false;
                ulong b0 = game.FxCullBypassed;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.7;)
                {
                    modes.OrbitYaw = targetYaw;
                    yield return null;
                }
                ulong bOn = game.FxCullBypassed - b0;
                int firesOn = fireRt.Fire!.ActiveFires;
                int drawsOn = effects.Draw!.Capture.Draws.Count;
                yield return CapturePng(Path.Combine(_outDir, "vfx-cull-on.png"));
                string lineOn = $"third bypass=on: fires={firesOn} draws={drawsOn} bypassedDelta={bOn} yaw={targetYaw:F0}";
                sb.AppendLine(lineOn);
                Debug.Log("ffxu vfx-cull: " + lineOn);

                // Toggle ONLY the VFX cull bypass off (same Third person view & characters).
                CameraModes.ForceNoVfxCullBypass = true;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.4;)
                {
                    modes.OrbitYaw = targetYaw;
                    yield return null;
                }
                ulong b1 = game.FxCullBypassed;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.5;)
                {
                    modes.OrbitYaw = targetYaw;
                    yield return null;
                }
                ulong bOff = game.FxCullBypassed - b1;
                int firesOff = fireRt.Fire!.ActiveFires;
                int drawsOff = effects.Draw!.Capture.Draws.Count;
                yield return CapturePng(Path.Combine(_outDir, "vfx-cull-off.png"));
                string lineOff = $"third bypass=off: fires={firesOff} draws={drawsOff} bypassedDelta={bOff} yaw={targetYaw:F0}";
                sb.AppendLine(lineOff);
                Debug.Log("ffxu vfx-cull: " + lineOff);

                // 2. First person with bypass on.
                CameraModes.ForceNoVfxCullBypass = false;
                modes.Ask(CameraMode.First);
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && modes.Drawn != CameraMode.First && Time.realtimeSinceStartupAsDouble - t0 < 5.0;)
                    yield return null;
                ulong bf0 = game.FxCullBypassed;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.6;)
                    yield return null;
                string lineFirst = $"first bypass=on: fires={fireRt.Fire!.ActiveFires} draws={effects.Draw!.Capture.Draws.Count} bypassedDelta={game.FxCullBypassed - bf0}";
                sb.AppendLine(lineFirst);
                Debug.Log("ffxu vfx-cull: " + lineFirst);

                // 3. Game camera: bypass MUST be off (delta == 0).
                modes.Ask(CameraMode.Game);
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && modes.Drawn != CameraMode.Game && Time.realtimeSinceStartupAsDouble - t0 < 5.0;)
                    yield return null;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.3;)
                    yield return null;
                ulong bg0 = game.FxCullBypassed;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.6;)
                    yield return null;
                ulong bgDelta = game.FxCullBypassed - bg0;
                string lineGame = $"game camera: fires={fireRt.Fire!.ActiveFires} draws={effects.Draw!.Capture.Draws.Count} bypassedDelta={bgDelta}";
                sb.AppendLine(lineGame);
                Debug.Log("ffxu vfx-cull: " + lineGame);

                // 4. Free camera entered directly from Game: bypass turns on and steps 1 update so culled fires appear.
                ulong bfr0 = game.FxCullBypassed;
                modes.Ask(CameraMode.Free);
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && modes.Drawn != CameraMode.Free && Time.realtimeSinceStartupAsDouble - t0 < 5.0;)
                    yield return null;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.5;)
                    yield return null;
                string lineFree = $"free from game: fires={fireRt.Fire!.ActiveFires} draws={effects.Draw!.Capture.Draws.Count} bypassedDelta={game.FxCullBypassed - bfr0} paused={game.IsPaused}";
                sb.AppendLine(lineFree);
                Debug.Log("ffxu vfx-cull: " + lineFree);

                // 5. Optional isolated cost measurement in Third person (bypass off vs on, uncapped).
                if (_vfxCostSeconds > 0)
                {
                    modes.Ask(CameraMode.Third);
                    for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble - t0 < 5.0;)
                        yield return null;
                    modes.OrbitYaw = targetYaw;
                    int prevRate = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 1);
                    using var main = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time", 1);
                    using var render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 1);
                    using var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time", 1);

                    foreach (bool bypassOn in new[] { false, true })
                    {
                        CameraModes.ForceNoVfxCullBypass = !bypassOn;
                        for (double w0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - w0 < 1.0;)
                        {
                            modes.OrbitYaw = targetYaw;
                            yield return null;
                        }
                        var mainWork = new List<double>(1024);
                        var renderMs = new List<double>(1024);
                        var gpuMs = new List<double>(1024);
                        ulong bc0 = game.FxCullBypassed;
                        int pb0 = fireRt.ScreenProbeBatches;
                        int pw0 = fireRt.ScreenProbeWorkFrames;
                        double pt0 = fireRt.ScreenProbeTotalMs;
                        double startT = Time.realtimeSinceStartupAsDouble;
                        while (!late() && Time.realtimeSinceStartupAsDouble - startT < _vfxCostSeconds)
                        {
                            modes.OrbitYaw = targetYaw;
                            yield return null;
                            double m = main.LastValue * 1e-6;
                            double wt = wait.LastValue * 1e-6;
                            double r = render.LastValue * 1e-6;
                            double g = gpu.LastValue * 1e-6;
                            if (m > 0) mainWork.Add(Math.Max(0.0, m - Math.Max(0.0, wt)));
                            if (r > 0) renderMs.Add(r);
                            if (g > 0) gpuMs.Add(g);
                        }
                        double elapsed = Math.Max(1e-3, Time.realtimeSinceStartupAsDouble - startT);
                        ulong bcDelta = game.FxCullBypassed - bc0;
                        int pbDelta = fireRt.ScreenProbeBatches - pb0;
                        int pwDelta = fireRt.ScreenProbeWorkFrames - pw0;
                        double ptDelta = fireRt.ScreenProbeTotalMs - pt0;
                        string costLine = string.Format(CultureInfo.InvariantCulture,
                            "cost bypass={0}: n={1} mainWork={2} render={3} gpu={4} fires={5} draws={6} bypassed={7} ({8:F0}/s) probeBatchesDelta={9} probeWorkFramesDelta={10} probeMsDelta={11:F3}",
                            bypassOn ? "on" : "off", mainWork.Count,
                            FmtStats(mainWork), FmtStats(renderMs), FmtStats(gpuMs),
                            fireRt.Fire!.ActiveFires, effects.Draw!.Capture.Draws.Count, bcDelta, bcDelta / elapsed,
                            pbDelta, pwDelta, ptDelta);
                        sb.AppendLine(costLine);
                        Debug.Log("ffxu vfx-cull: " + costLine);
                    }
                    string probeLine = string.Format(CultureInfo.InvariantCulture,
                        "probe: batches={0} probes={1} failures={2} workFrames={3} totalMs={4:F3} maxFrameMs={5:F3} (frame {6}, ensure={7:F3} flush={8:F3} poll={9:F3}) settleWorstMainMs={10:F3} (frame {11}, activeFrames={12})",
                        fireRt.ScreenProbeBatches, fireRt.ScreenProbeCount, fireRt.ScreenProbeFailures,
                        fireRt.ScreenProbeWorkFrames, fireRt.ScreenProbeTotalMs,
                        fireRt.ScreenProbeMaxFrameMs, fireRt.ScreenProbeMaxFrame,
                        fireRt.ScreenProbeMaxEnsureMs, fireRt.ScreenProbeMaxFlushMs, fireRt.ScreenProbeMaxPollMs,
                        probeWinWorstMain, probeWinWorstFrame, probeWinActiveFrames);
                    sb.AppendLine(probeLine);
                    Debug.Log("ffxu fire-screen-cost: " + probeLine);
                    QualitySettings.vSyncCount = prevVsync;
                    Application.targetFrameRate = prevRate;
                }

                File.WriteAllText(Path.Combine(_outDir, "vfx-cull-report.txt"), sb.ToString());
                Finish(bgDelta == 0 && bOn > 0, $"vfx-cull check done (fires off={firesOff} on={firesOn}, gameBypass={bgDelta})");
            }
            finally
            {
                CameraModes.ForceNoVfxCullBypass = false;
                modes.Ask(CameraMode.Game);
            }
        }

        private static string FmtStats(List<double> samples)
        {
            if (samples.Count == 0) return "n/a";
            samples.Sort();
            double sum = 0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            double mean = sum / samples.Count;
            double p50 = samples[(int)((samples.Count - 1) * 0.50)];
            double p95 = samples[(int)((samples.Count - 1) * 0.95)];
            double p99 = samples[(int)((samples.Count - 1) * 0.99)];
            return string.Format(CultureInfo.InvariantCulture, "mean={0:F3}ms p50={1:F3}ms p95={2:F3}ms p99={3:F3}ms", mean, p50, p95, p99);
        }

        private IEnumerator RunPhase(string phaseName, double requestedSpeed, bool always1x,
            GameHost host, EffectsRuntime effects, FireRuntime fireRt,
            StreamWriter jsonl, StringBuilder summary, string? clipDir)
        {
            var stats = new Dictionary<string, FireStats>(StringComparer.Ordinal);
            var rawBuckets = new List<RawBucket>(32);
            var sb = new StringBuilder(2048);

            RenderTexture? rt = null;
            RenderTexture? small = null;
            if (clipDir != null) Directory.CreateDirectory(clipDir);

            double tStart = Time.realtimeSinceStartupAsDouble;
            int uniqueRevs = 0;
            int lastRev = -1;
            int uniqueUpdates = 0;
            uint lastCapUpdate = uint.MaxValue;

            try
            {
                for (int f = 0; f < _framesPerPhase; f++)
                {
                    yield return new WaitForEndOfFrame();
                    var draw = effects.Draw;
                    var snap = host.View.Current;
                    var cam = StateView3D.ClassicCamera;
                    if (draw == null || snap == null) continue;

                    if (draw.Revision != lastRev) { lastRev = draw.Revision; uniqueRevs++; }
                    if (draw.Capture.Update != lastCapUpdate) { lastCapUpdate = draw.Capture.Update; uniqueUpdates++; }

                    // Refresh seed->name mapping from detected ids.
                    _seedNames[0x5A4E4B44u] = FireReplacement.CampfireKey;
                    var detIds = fireRt.DetectedIds;
                    for (int i = 0; i < detIds.Count; i++)
                    {
                        string id = detIds[i];
                        _seedNames[FireDetector.HashId(id)] = id;
                    }

                    // Collect raw capture bounds for every warm additive -fp draw (matching FireDetector's id grouping).
                    CollectRawFireBuckets(draw, rawBuckets);
                    for (int i = 0; i < rawBuckets.Count; i++)
                    {
                        var rb = rawBuckets[i];
                        _seedNames[FireDetector.HashId(rb.Id)] = rb.Id;
                    }

                    int activeCount = fireRt.Fire != null ? fireRt.Fire.CopyActiveSources(_srcBuf) : 0;

                    sb.Clear();
                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        "{{\"phase\":\"{0}\",\"f\":{1},\"t\":{2:F4},\"dt\":{3:F4},\"reqSpeed\":{4:F2},\"runSpeed\":{5:F2},\"at1\":{6},\"rev\":{7},\"capUpd\":{8},\"snapUpd\":{9},\"alpha\":{10:F3},\"clock\":{11:F4},\"blendW\":{12:F3},\"fires\":[",
                        phaseName, f, Time.realtimeSinceStartupAsDouble - tStart, Time.unscaledDeltaTime,
                        requestedSpeed, RunningSpeedNow.Of(host.Game), always1x ? "true" : "false",
                        draw.Revision, draw.Capture.Update, snap.Update, host.View.Alpha,
                        fireRt.Fire?.Clock ?? 0.0, draw.BlendWeight));

                    int screenH = Screen.height;
                    for (int i = 0; i < activeCount; i++)
                    {
                        var s = _srcBuf[i];
                        if (!_seedNames.TryGetValue(s.Seed, out var id)) id = $"seed-{s.Seed:x8}";
                        Vector3 vp = cam != null ? cam.WorldToViewportPoint(s.Base) : Vector3.zero;
                        if (!stats.TryGetValue(id, out var st)) stats[id] = st = new FireStats { Id = id };
                        st.AddFire(s, vp, screenH);

                        if (i > 0) sb.Append(',');
                        sb.Append(string.Format(CultureInfo.InvariantCulture,
                            "{{\"id\":\"{0}\",\"base\":[{1:F4},{2:F4},{3:F4}],\"r\":{4:F4},\"h\":{5:F4},\"vp\":[{6:F3},{7:F3},{8:F1}]}}",
                            id, s.Base.x, s.Base.y, s.Base.z, s.Radius, s.Height, vp.x, vp.y, vp.z));
                    }

                    sb.Append("],\"raw\":[");
                    for (int i = 0; i < rawBuckets.Count; i++)
                    {
                        var rb = rawBuckets[i];
                        float spanX = rb.Max.x - rb.Min.x;
                        float spanY = rb.Max.y - rb.Min.y;
                        float spanZ = rb.Max.z - rb.Min.z;
                        if (!stats.TryGetValue(rb.Id, out var st)) stats[rb.Id] = st = new FireStats { Id = rb.Id };
                        st.AddRaw(rb.Min.y, rb.Max.y, spanY, rb.Draws);

                        if (i > 0) sb.Append(',');
                        sb.Append(string.Format(CultureInfo.InvariantCulture,
                            "{{\"id\":\"{0}\",\"draws\":{1},\"verts\":{2},\"min\":[{3:F3},{4:F3},{5:F3}],\"max\":[{6:F3},{7:F3},{8:F3}],\"span\":[{9:F3},{10:F3},{11:F3}]}}",
                            rb.Id, rb.Draws, rb.Verts,
                            rb.Min.x, rb.Min.y, rb.Min.z,
                            rb.Max.x, rb.Max.y, rb.Max.z,
                            spanX, spanY, spanZ));
                    }
                    sb.Append("]}");
                    jsonl.WriteLine(sb.ToString());

                    if (clipDir != null)
                    {
                        int w = Screen.width, h = Screen.height;
                        if (rt == null || rt.width != w || rt.height != h)
                        {
                            if (rt != null) { rt.Release(); Destroy(rt); }
                            if (small != null) { small.Release(); Destroy(small); }
                            rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                            small = new RenderTexture(Mathf.Max(w / _clipScale, 1), Mathf.Max(h / _clipScale, 1), 0, RenderTextureFormat.ARGB32);
                        }
                        ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                        Graphics.Blit(rt, small);
                        string path = Path.Combine(clipDir, $"{f:0000}.jpg");
                        int sw = small!.width, sh = small.height;
                        Interlocked.Increment(ref _pending);
                        AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                        {
                            if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                            _queue.Enqueue((path, r.GetData<byte>().ToArray(), sw, sh));
                            _wake.Set();
                        });
                    }
                }
            }
            finally
            {
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (small != null) { small.Release(); Destroy(small); }
            }

            double elapsed = Time.realtimeSinceStartupAsDouble - tStart;
            string hdr = string.Format(CultureInfo.InvariantCulture,
                "ffxu torch-bob phase {0}: frames={1} elapsed={2:F2}s ({3:F1} fps) revs={4} capUpdates={5} fires={6}",
                phaseName, _framesPerPhase, elapsed, _framesPerPhase / Math.Max(elapsed, 1e-4), uniqueRevs, uniqueUpdates, stats.Count);
            Debug.Log(hdr);
            summary.AppendLine(hdr);

            var keys = new List<string>(stats.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys)
            {
                var st = stats[k];
                float baseYRange = st.Samples > 0 ? st.BaseYMax - st.BaseYMin : -1f;
                float baseXRange = st.Samples > 0 ? st.BaseXMax - st.BaseXMin : -1f;
                float baseZRange = st.Samples > 0 ? st.BaseZMax - st.BaseZMin : -1f;
                float rawMinYRange = st.HasRaw ? st.RawMinYMax - st.RawMinYMin : -1f;
                float rawMaxYRange = st.HasRaw ? st.RawMaxYMax - st.RawMaxYMin : -1f;
                float rawSpanYRange = st.HasRaw ? st.RawSpanYMax - st.RawSpanYMin : -1f;
                float rawBaseYRange = st.HasRaw ? st.RawBaseYMax - st.RawBaseYMin : -1f;
                float screenYRange = st.ScreenYMax >= st.ScreenYMin ? st.ScreenYMax - st.ScreenYMin : -1f;
                string line = string.Format(CultureInfo.InvariantCulture,
                    "  {0}: n={1}/{2} baseY=[{3:F3}..{4:F3}] dY={5:F4} dX={6:F4} dZ={7:F4} r=[{8:F2}..{9:F2}] h=[{10:F2}..{11:F2}] rawMinY_d={12:F4} rawMaxY_d={13:F4} rawSpanY_d={14:F4} rawBaseY_d={15:F4} draws={16}..{17} scrY_d={18:F2}px vp=({19:F2},{20:F2},z={21:F1})",
                    st.Id, st.Samples, _framesPerPhase,
                    st.Samples > 0 ? st.BaseYMin : 0f, st.Samples > 0 ? st.BaseYMax : 0f,
                    baseYRange, baseXRange, baseZRange,
                    st.Samples > 0 ? st.RadMin : 0f, st.Samples > 0 ? st.RadMax : 0f,
                    st.Samples > 0 ? st.HtMin : 0f, st.Samples > 0 ? st.HtMax : 0f,
                    rawMinYRange, rawMaxYRange, rawSpanYRange, rawBaseYRange,
                    st.HasRaw ? st.MinDraws : 0, st.HasRaw ? st.MaxDraws : 0,
                    screenYRange, st.LastVp.x, st.LastVp.y, st.LastVp.z);
                Debug.Log("ffxu torch-bob:" + line);
                summary.AppendLine(line);
            }
        }

        private static void CollectRawFireBuckets(EffectDrawView draw, List<RawBucket> output)
        {
            output.Clear();
            var frame = draw.Capture;
            int vertLimit = Math.Min(frame.Positions.Length, frame.Colours.Length);
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass != EffectDrawView.PassMain || d.LineList || visible < 4 || d.IndexCount < 6 || d.First < 0 || d.IndexFirst < 0) continue;
                string? id = draw.IdOf(i);
                if (id == null || id.IndexOf("-fp", StringComparison.Ordinal) < 0) continue;
                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);
                if (!additive) continue;

                Vector3 dMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float rSum = 0f, gSum = 0f, bSum = 0f;
                int valid = 0;
                int idxEnd = Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length);
                for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                {
                    int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                    if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                    if ((uint)i0 >= (uint)visible || (uint)i1 >= (uint)visible || (uint)i2 >= (uint)visible) continue;
                    int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                    if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                    var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                    if (!EffectDrawView.ValidPoint(p0) || !EffectDrawView.ValidPoint(p1) || !EffectDrawView.ValidPoint(p2)) continue;
                    if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                    var c0 = frame.Colours[v0]; var c1 = frame.Colours[v1]; var c2 = frame.Colours[v2];
                    if (EffectDrawView.Unset(c0) || EffectDrawView.Unset(c1) || EffectDrawView.Unset(c2)) continue;
                    AccumulateRawVertex(p0, c0, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                    AccumulateRawVertex(p1, c1, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                    AccumulateRawVertex(p2, c2, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                }
                if (valid < 3) continue;
                float r = rSum / valid, g = gSum / valid, b = bSum / valid;
                if (r < 0.28f || r <= b * 1.65f || g < b * 1.05f || g > r * 1.05f) continue;

                int idx = -1;
                for (int k = 0; k < output.Count; k++)
                    if (string.Equals(output[k].Id, id, StringComparison.Ordinal)) { idx = k; break; }
                if (idx < 0)
                {
                    output.Add(new RawBucket { Id = id, Min = dMin, Max = dMax, Draws = 1, Verts = valid, Tex = d.Texture ?? "", Key = d.Key });
                }
                else
                {
                    var bk = output[idx];
                    bk.Min = Vector3.Min(bk.Min, dMin);
                    bk.Max = Vector3.Max(bk.Max, dMax);
                    bk.Draws++;
                    bk.Verts += valid;
                    output[idx] = bk;
                }
            }
        }

        private static void AccumulateRawVertex(in Vector3 p, in Color c,
            ref Vector3 dMin, ref Vector3 dMax,
            ref float rSum, ref float gSum, ref float bSum, ref int valid)
        {
            if (p.x < dMin.x) dMin.x = p.x;
            if (p.y < dMin.y) dMin.y = p.y;
            if (p.z < dMin.z) dMin.z = p.z;
            if (p.x > dMax.x) dMax.x = p.x;
            if (p.y > dMax.y) dMax.y = p.y;
            if (p.z > dMax.z) dMax.z = p.z;
            rSum += c.r; gSum += c.g; bSum += c.b;
            valid++;
        }

        private static void DumpCaptureDraws(EffectDrawView draw, string path, FFXU.Api.Snapshot snap)
        {
            var frame = draw.Capture;
            var sb = new StringBuilder(8192);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "map={0} level={1} rev={2} update={3} totalDraws={4}",
                snap.World.Map, snap.World.Level, draw.Revision, frame.Update, frame.Draws.Count));
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                string? id = draw.IdOf(i);
                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);
                int visible = d.VisibleVertices;
                int end = Math.Min(d.First + visible, frame.Positions.Length);
                Vector3 dMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
                int valid = 0;
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p)) continue;
                    var c = frame.Colours[v];
                    if (EffectDrawView.Unset(c)) continue;
                    dMin = Vector3.Min(dMin, p);
                    dMax = Vector3.Max(dMax, p);
                    rSum += c.r; gSum += c.g; bSum += c.b; aSum += c.a;
                    valid++;
                }
                float r = valid > 0 ? rSum / valid : 0f;
                float g = valid > 0 ? gSum / valid : 0f;
                float b = valid > 0 ? bSum / valid : 0f;
                float a = valid > 0 ? aSum / valid : 0f;
                Vector3 span = valid > 0 ? dMax - dMin : Vector3.zero;
                float horiz = Mathf.Max(span.x, span.z);
                float aspect = horiz > 1e-4f ? span.y / horiz : 0f;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "draw[{0}] id={1} key=0x{2:x16} pass={3} flags=0x{4:x} add={5} line={6} v={7}(ok={8}) idx={9} rgb=({10:F2},{11:F2},{12:F2},a={13:F2}) min=({14:F2},{15:F2},{16:F2}) max=({17:F2},{18:F2},{19:F2}) span=({20:F2},{21:F2},{22:F2}) asp={23:F2} tex={24}",
                    i, id ?? "(null)", d.Key, d.Pass, d.Flags, additive ? 1 : 0, d.LineList ? 1 : 0,
                    visible, valid, d.IndexCount, r, g, b, a,
                    valid > 0 ? dMin.x : 0f, valid > 0 ? dMin.y : 0f, valid > 0 ? dMin.z : 0f,
                    valid > 0 ? dMax.x : 0f, valid > 0 ? dMax.y : 0f, valid > 0 ? dMax.z : 0f,
                    span.x, span.y, span.z, aspect, d.Texture ?? ""));
            }
            File.WriteAllText(path, sb.ToString());
        }

        /// <summary>
        /// Lane B178 (<c>--torch-bob-weapon-shots=N</c>, battle only): N held moments, a few seconds apart. At each the
        /// game is paused, the battle's weapon-fire census is written (every draw the game owns as weapon fire, by
        /// character, with its drawn and unset vertices; every held weapon with its state and where FFXU shows it;
        /// every Remastered flame base and how far it lies outside its weapon), then the same frame is pictured in
        /// both looks. Writes <c>weapon-census.txt</c> and <c>shot-NN-classic.png</c> / <c>shot-NN-remastered.png</c>;
        /// passes when the census ran (it judges nothing: the pictures and numbers are the evidence).
        /// </summary>
        private IEnumerator RunWeaponFireCheck(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            var game = host.Game!;
            float gap = 2.5f;
            if (float.TryParse(GameSettings.Arg("torch-bob-weapon-gap"), NumberStyles.Float, CultureInfo.InvariantCulture, out float g) && g > 0f)
                gap = g;
            bool attack = GameSettings.Flag("torch-bob-attack");
            var census = new StringBuilder(16384);
            census.AppendLine(string.Format(CultureInfo.InvariantCulture, "battle={0} level={1} screen={2}x{3} pinned={4} shots={5} gap={6:F1}s",
                _battleArg, host.View.Current!.World.Level, Screen.width, Screen.height, LiveLook.Pinned, _weaponShots, gap));
            foreach (var line in game.RequestResults()) census.Append("request: ").AppendLine(line);
            int flamesTotal = 0, flamesOutside = 0, fireDraws = 0, unsetVerts = 0;
            double attackAt = Time.realtimeSinceStartupAsDouble + 1.0;
            for (int shot = 0; shot < _weaponShots; shot++)
            {
                // run the battle on between shots; --torch-bob-attack confirms each party turn's first command (Attack)
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < gap;)
                {
                    if (attack && Time.realtimeSinceStartupAsDouble > attackAt && host.View.Current is { } s && s.Menus.BattleWindow != 0)
                    {
                        host.TapUpdates(s.Menus.BattleDepth == 0 && s.Menus.BattleCursor != 0 ? 0xc8 : 0x1c, 1);
                        attackAt = Time.realtimeSinceStartupAsDouble + 0.45;
                    }
                    yield return null;
                }
                if (late()) { Finish(false, $"timed out before weapon shot {shot}"); yield break; }
                if (host.View.Current is not { } snap || !snap.World.Battle) { census.AppendLine($"shot {shot}: battle over"); break; }
                // in Remastered the owner words are fetched (they are only while Remastered weapon fire is active)
                LiveLook.Set(false, "torch-bob weapon census");
                for (int i = 0; i < 4; i++) yield return null;
                game.SetPaused(true);
                for (int i = 0; i < 6; i++) yield return null;
                snap = host.View.Current!;
                census.AppendLine(string.Format(CultureInfo.InvariantCulture, "--- shot {0:D2} update={1} rev={2} draws={3} paused={4}",
                    shot, snap.Update, effects.Draw.Revision, effects.Draw.Capture.Draws.Count, game.IsPaused));
                var (draws, unset) = WeaponFireDrawCensus(effects.Draw, census);
                fireDraws += draws; unsetVerts += unset;
                var (flames, outside) = WeaponCensus(snap, fireRt, census);
                flamesTotal += flames; flamesOutside += outside;
                yield return CapturePng(Path.Combine(_outDir, $"shot-{shot:D2}-remastered.png"));
                LiveLook.Set(true, "torch-bob weapon census");
                for (int i = 0; i < 6; i++) yield return null;
                yield return CapturePng(Path.Combine(_outDir, $"shot-{shot:D2}-classic.png"));
                LiveLook.Set(false, "torch-bob weapon census");
                game.SetPaused(false);
            }
            string summary = $"weapon-fire draws={fireDraws} unset/origin verts={unsetVerts} flames={flamesTotal} outside-weapon={flamesOutside}";
            census.AppendLine(summary);
            // --torch-bob-weapon-cost=S: S seconds uncapped with Remastered weapon fire off, then on, in the same
            // running battle (attacks continue): main-thread work less present waits, render thread, GPU
            int costSeconds = Math.Max(0, GameSettings.Int("torch-bob-weapon-cost", 0));
            if (costSeconds > 0 && host.View.Current is { } cs && cs.World.Battle)
            {
                int prevRate = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 1);
                using var main = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time", 1);
                using var render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 1);
                using var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time", 1);
                bool keep = FireLook.WeaponFireEnabled;
                try
                {
                    foreach (bool on in new[] { false, true, false, true })
                    {
                        FireLook.WeaponFireEnabled = on;
                        for (double w0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - w0 < 1.0;)
                            yield return null;
                        var mainWork = new List<double>(4096);
                        var renderMs = new List<double>(4096);
                        var gpuMs = new List<double>(4096);
                        int flamesSeen = 0;
                        for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < costSeconds;)
                        {
                            if (attack && Time.realtimeSinceStartupAsDouble > attackAt && host.View.Current is { } s && s.Menus.BattleWindow != 0)
                            {
                                host.TapUpdates(s.Menus.BattleDepth == 0 && s.Menus.BattleCursor != 0 ? 0xc8 : 0x1c, 1);
                                attackAt = Time.realtimeSinceStartupAsDouble + 0.45;
                            }
                            yield return null;
                            double m = main.LastValue * 1e-6, wt = wait.LastValue * 1e-6;
                            double r = render.LastValue * 1e-6, gg = gpu.LastValue * 1e-6;
                            if (m > 0) mainWork.Add(Math.Max(0.0, m - Math.Max(0.0, wt)));
                            if (r > 0) renderMs.Add(r);
                            if (gg > 0) gpuMs.Add(gg);
                            flamesSeen = Math.Max(flamesSeen, fireRt.Fire?.ActiveWeaponFires ?? 0);
                        }
                        string line = string.Format(CultureInfo.InvariantCulture,
                            "cost weapon-fire={0}: n={1} mainWork {2} render {3} gpu {4} max-flames={5}",
                            on ? "on" : "off", mainWork.Count, FmtStats(mainWork), FmtStats(renderMs), FmtStats(gpuMs), flamesSeen);
                        census.AppendLine(line);
                        Debug.Log("ffxu weapon-fire " + line);
                    }
                }
                finally
                {
                    FireLook.WeaponFireEnabled = keep;
                    QualitySettings.vSyncCount = prevVsync;
                    Application.targetFrameRate = prevRate;
                }
            }
            File.WriteAllText(Path.Combine(_outDir, "weapon-census.txt"), census.ToString());
            Finish(true, summary + $" out={_outDir}");
        }

        /// <summary>
        /// Lane B276 (<c>--torch-bob-weapon-track=FRAMES</c>, battle only): for each speed of <c>--torch-bob-speeds</c>
        /// (default 1, 1.5, 2) FRAMES rendered frames at 60 fps, attacking with <c>--torch-bob-attack</c>. Every frame
        /// writes one line of <c>weapon-track.jsonl</c> per shown weapon of a character with weapon fire: the weapon's
        /// own line as drawn (<see cref="StateView3D.WeaponLine"/>: grip and tip), its Remastered flame (a sheet's two ends,
        /// a plume's base, the lean) and how far each lies off the blade, in world units and in pixels. With
        /// <c>--torch-bob-clip</c> the frames are also saved (<c>clip-weapon-xS/NNNN.jpg</c>). Writes a per-speed summary
        /// to <c>weapon-track.txt</c>; passes when frames were tracked (the numbers are the evidence).
        /// </summary>
        private IEnumerator RunWeaponTrack(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late, bool finish = true)
        {
            var game = host.Game!;
            var world = StateView3D.Instance;
            if (world == null) { Finish(false, "no StateView3D"); yield break; }
            bool attack = GameSettings.Flag("torch-bob-attack");
            double[] speeds = GameSettings.Arg("torch-bob-speeds") is { Length: > 0 } ? _speeds : new[] { 1.0, 1.5, 2.0 };
            if (_clip)
            {
                _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "torch-bob clip encoder" };
                _encoder.Start();
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _fps;
            var summary = new StringBuilder(4096);
            summary.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "battle={0} level={1} screen={2}x{3} look={4} attack={5} frames={6} fps={7}",
                _battleArg, host.View.Current!.World.Level, Screen.width, Screen.height, LiveLook.Classic ? "classic" : "remastered",
                attack, _weaponTrack, _fps));
            var buf = new FireSource[1 + FireDetector.MaxDetected + WeaponFireTracker.MaxWeaponSources];
            var sb = new StringBuilder(2048);
            var prevMid = new Dictionary<ushort, (Vector3 Blade, Vector3 Flame, Vector3 Lean, int Frame)>();
            double attackAt = Time.realtimeSinceStartupAsDouble + 0.5;
            int tracked = 0;
            RenderTexture? rt = null, small = null;
            using var jsonl = new StreamWriter(Path.Combine(_outDir, "weapon-track.jsonl"), false, new UTF8Encoding(false));
            try
            {
                foreach (double speed in speeds)
                {
                    game.SetSpeed(speed);
                    for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 0.75;)
                        yield return null;
                    string phase = string.Format(CultureInfo.InvariantCulture, "x{0:0.##}", speed);
                    string? clipDir = _clip ? Path.Combine(_outDir, "clip-weapon-" + phase) : null;
                    if (clipDir != null) Directory.CreateDirectory(clipDir);
                    var offRoot = new List<double>(); var offTip = new List<double>(); var offLine = new List<double>();
                    var offPx = new List<double>(); var leanStep = new List<double>(); var gain = new List<double>();
                    prevMid.Clear();
                    double tStart = Time.realtimeSinceStartupAsDouble;
                    for (int f = 0; f < _weaponTrack; f++)
                    {
                        if (late()) { Finish(false, $"timed out in weapon track {phase}"); yield break; }
                        if (attack && Time.realtimeSinceStartupAsDouble > attackAt && host.View.Current is { } s0 && s0.Menus.BattleWindow != 0)
                        {
                            host.TapUpdates(s0.Menus.BattleDepth == 0 && s0.Menus.BattleCursor != 0 ? 0xc8 : 0x1c, 1);
                            attackAt = Time.realtimeSinceStartupAsDouble + 0.45;
                        }
                        yield return new WaitForEndOfFrame();
                        var snap = host.View.Current;
                        var cam = StateView3D.ClassicCamera;
                        if (snap == null || !snap.World.Battle) break;
                        var fire = fireRt.Fire;
                        int n = fire != null ? fire.CopyActiveSources(buf) : 0;
                        float dt = Time.unscaledDeltaTime;
                        sb.Clear();
                        sb.Append(string.Format(CultureInfo.InvariantCulture,
                            "{{\"phase\":\"{0}\",\"f\":{1},\"t\":{2:F4},\"dt\":{3:F4},\"speed\":{4:F2},\"span\":{5:F0},\"alpha\":{6:F3},\"snapUpd\":{7},\"capUpd\":{8},\"rev\":{9},\"fdt\":{10:F4},\"gt\":{11:F5},\"cut\":{12},\"w\":[",
                            phase, f, Time.realtimeSinceStartupAsDouble - tStart, dt, speed, host.View.Span, host.View.Alpha,
                            snap.Update, effects.Draw.Capture.Update, effects.Draw.Revision, fire?.FrameDt ?? 0f,
                            host.View.Previous is { } pv ? pv.GameTime + (snap.GameTime - pv.GameTime) * host.View.Alpha : snap.GameTime,
                            host.View.Cut ? 1 : 0));
                        bool firstW = true;
                        foreach (var a in snap.Actors)
                        {
                            if (a.Kind != 4 || WeaponFireTracker.IsArmourModel(a.Model)) continue;
                            if (!world.WeaponLine(a.Slot, out var part, out var lg, out var ltp, out _) || part == null) continue;
                            Vector3 grip = part.TransformPoint(lg), tip = part.TransformPoint(ltp);
                            uint seed = 0x57455000u ^ ((uint)(ushort)a.Parent << 8) ^ a.Slot;
                            int si = -1;
                            for (int i = 0; i < n; i++) if (buf[i].IsWeaponFire && buf[i].Seed == seed) { si = i; break; }
                            Vector3 bladeMid = 0.5f * (grip + tip);
                            if (!firstW) sb.Append(',');
                            firstW = false;
                            sb.Append(string.Format(CultureInfo.InvariantCulture,
                                "{{\"slot\":{0},\"chr\":{1},\"model\":\"{2}\",\"grip\":[{3:F3},{4:F3},{5:F3}],\"tip\":[{6:F3},{7:F3},{8:F3}]",
                                a.Slot, a.Parent, a.Model, grip.x, grip.y, grip.z, tip.x, tip.y, tip.z));
                            if (si >= 0)
                            {
                                var src = buf[si];
                                Vector3 e0 = src.Base - src.BladeHalf, e1 = src.Base + src.BladeHalf;
                                // the root is the sheet end nearer the grip
                                if ((e1 - grip).sqrMagnitude < (e0 - grip).sqrMagnitude) { var tmp = e0; e0 = e1; e1 = tmp; }
                                float dRoot = DistToSegment(e0, grip, tip), dTip = DistToSegment(e1, grip, tip);
                                float dLine = DistToSegment(src.Base, grip, tip);
                                float px = cam != null ? Mathf.Max(PxToSegment(cam, e0, grip, tip), PxToSegment(cam, e1, grip, tip)) : -1f;
                                sb.Append(string.Format(CultureInfo.InvariantCulture,
                                    ",\"sheet\":{0},\"base\":[{1:F3},{2:F3},{3:F3}],\"half\":[{4:F3},{5:F3},{6:F3}],\"lean\":[{7:F3},{8:F3},{9:F3}],\"h\":{10:F3},\"dRoot\":{11:F3},\"dTip\":{12:F3},\"dLine\":{13:F3},\"px\":{14:F1},\"gripToRoot\":{15:F3},\"tipToTip\":{16:F3}",
                                    src.BladeSheet ? 1 : 0, src.Base.x, src.Base.y, src.Base.z, src.BladeHalf.x, src.BladeHalf.y, src.BladeHalf.z,
                                    src.Lean.x, src.Lean.y, src.Lean.z, src.Height, dRoot, dTip, dLine, px,
                                    (e0 - grip).magnitude, (e1 - tip).magnitude));
                                offRoot.Add(dRoot); offTip.Add(dTip); offLine.Add(dLine);
                                if (px >= 0f) offPx.Add(px);
                                if (prevMid.TryGetValue(a.Slot, out var pm) && pm.Frame == f - 1 && dt > 1e-4f)
                                {
                                    float bladeSpeed = (bladeMid - pm.Blade).magnitude / dt;
                                    leanStep.Add((src.Lean - pm.Lean).magnitude);
                                    if (bladeSpeed > 0.5f) gain.Add(src.Lean.magnitude / bladeSpeed);
                                    sb.Append(string.Format(CultureInfo.InvariantCulture, ",\"bladeV\":{0:F3},\"flameV\":{1:F3}",
                                        bladeSpeed, (src.Base - pm.Flame).magnitude / dt));
                                }
                                prevMid[a.Slot] = (bladeMid, src.Base, src.Lean, f);
                            }
                            sb.Append('}');
                            tracked++;
                        }
                        sb.Append("]}");
                        jsonl.WriteLine(sb.ToString());
                        if (clipDir != null) CaptureClipFrame(ref rt, ref small, Path.Combine(clipDir, $"{f:0000}.jpg"));
                    }
                    double elapsed = Time.realtimeSinceStartupAsDouble - tStart;
                    string line = string.Format(CultureInfo.InvariantCulture,
                        "{0}: {1:F1} fps root-off {2} tip-off {3} middle-off {4} px-off {5} lean-step {6} lean/blade-speed {7}",
                        phase, _weaponTrack / Math.Max(elapsed, 1e-3), Dist(offRoot), Dist(offTip), Dist(offLine), Dist(offPx), Dist(leanStep), Dist(gain));
                    summary.AppendLine(line);
                    Debug.Log("ffxu weapon-track " + line);
                }
            }
            finally
            {
                game.SetSpeed(1.0);
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (small != null) { small.Release(); Destroy(small); }
            }
            File.WriteAllText(Path.Combine(_outDir, "weapon-track.txt"), summary.ToString());
            if (_clip)
            {
                double drainEnd = Time.realtimeSinceStartupAsDouble + 60.0;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
            }
            if (finish || tracked == 0) Finish(tracked > 0, $"weapon track: {tracked} weapon-frames out={_outDir}");
            else Debug.Log($"ffxu weapon-track: {tracked} weapon-frames");
        }

        /// <summary>
        /// Lane B276 (<c>--torch-bob-weapon-live</c>, after the track; B253 follow-up 1): live, in this battle,
        /// (a) F7 to Classic and back: no Remastered weapon flame while Classic, and every burning weapon's flame back on
        /// its blade within <see cref="LiveBackFrames"/> drawn frames of the switch back; (b) the battle won and a second
        /// one asked for: every burning weapon's flame on its blade again, its trail starting from rest (lean under
        /// <see cref="LiveRestLean"/> on the first frame it is drawn). Writes <c>weapon-live.txt</c>.
        /// </summary>
        private IEnumerator RunWeaponLive(GameHost host, FireRuntime fireRt, Func<bool> late)
        {
            var game = host.Game!;
            var world = StateView3D.Instance!;
            var log = new StringBuilder(1024);
            var buf = new FireSource[1 + FireDetector.MaxDetected + WeaponFireTracker.MaxWeaponSources];
            bool ok = true;
            game.SetSpeed(1.0);
            for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 1.0;) yield return null;

            // (a) F7 mid-battle
            if (LiveLook.Switchable)
            {
                LiveLook.Set(true, "torch-bob weapon-live");
                int classicFlames = 0;
                for (int f = 0; f < 30 && !late(); f++)
                {
                    yield return new WaitForEndOfFrame();
                    classicFlames = Math.Max(classicFlames, CountWeaponFlames(fireRt, buf));
                }
                LiveLook.Set(false, "torch-bob weapon-live");
                int backAt = -1;
                float worst = 0f;
                for (int f = 0; f < 60 && !late(); f++)
                {
                    yield return new WaitForEndOfFrame();
                    int on = MeasureOnBlade(host, world, fireRt, buf, out float off, out _);
                    if (on > 0 && backAt < 0) backAt = f;
                    if (on > 0) worst = Mathf.Max(worst, off);
                }
                bool pass = classicFlames == 0 && backAt >= 0 && backAt <= LiveBackFrames && worst <= LiveOffBlade;
                ok &= pass;
                log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "f7: {0} classic-weapon-flames={1} back-after-frames={2} worst-root-off={3:F3}",
                    pass ? "PASS" : "FAIL", classicFlames, backAt, worst));
            }
            else log.AppendLine("f7: skipped (look pinned)");

            // (b) leave the battle and enter a fresh one
            string[] parts = (_battleArg ?? "").Split(',');
            bool asked = false;
            if (parts.Length == 3 && ParseInt(parts[0], out int bf) && ParseInt(parts[1], out int bg) && ParseInt(parts[2], out int bn))
            {
                // won through the game's own end-of-battle path, then confirmed through the results (as FoliageSelfTest)
                game.RequestBattleWin();
                double winAt = Time.realtimeSinceStartupAsDouble, nextTap = winAt + 0.4;
                while (!late())
                {
                    var cur = host.View.Current;
                    if (cur != null && !cur.World.Battle && cur.World.PlayerControl && !cur.Menus.BattleEnd.Open
                        && cur.Menus.MainMask == 0 && !cur.World.MapChange) break;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winAt > 3.0)
                    { game.RequestBattleWin(); winAt = now; }
                    else if (now >= nextTap) { host.TapUpdates(0x1c, 2); nextTap = now + 0.35; }
                    yield return null;
                }
                for (double t0 = Time.realtimeSinceStartupAsDouble; !late() && Time.realtimeSinceStartupAsDouble - t0 < 1.0;) yield return null;
                asked = !late() && game.RequestBattle(bf, bg, bn);
            }
            if (asked)
            {
                while (!late() && (host.View.Current is not { } s3 || !s3.World.Battle || s3.World.MapChange)) yield return null;
                int firstAt = -1;
                float firstLean = -1f, worst = 0f;
                for (int f = 0; f < 600 && !late(); f++)
                {
                    yield return new WaitForEndOfFrame();
                    int on = MeasureOnBlade(host, world, fireRt, buf, out float off, out float lean);
                    if (on == 0) continue;
                    if (firstAt < 0) { firstAt = f; firstLean = lean; }
                    worst = Mathf.Max(worst, off);
                    if (f - firstAt > 120) break;
                }
                bool pass = firstAt >= 0 && worst <= LiveOffBlade && firstLean <= LiveRestLean;
                ok &= pass;
                log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "re-enter: {0} first-flame-frame={1} first-lean={2:F3} worst-root-off={3:F3}",
                    pass ? "PASS" : "FAIL", firstAt, firstLean, worst));
            }
            else { ok = false; log.AppendLine("re-enter: FAIL (could not leave and re-enter the battle: " + game.LastError + ")"); }
            File.WriteAllText(Path.Combine(_outDir, "weapon-live.txt"), log.ToString());
            Debug.Log("ffxu weapon-live:\n" + log);
            Finish(ok, "weapon live: " + log.ToString().Replace('\n', ';'));
        }

        private const int LiveBackFrames = 2;
        private const float LiveOffBlade = 0.05f, LiveRestLean = 0.05f;

        private static int CountWeaponFlames(FireRuntime fireRt, FireSource[] buf)
        {
            int n = fireRt.Fire != null ? fireRt.Fire.CopyActiveSources(buf) : 0, c = 0;
            for (int i = 0; i < n; i++) if (buf[i].IsWeaponFire) c++;
            return c;
        }

        /// <summary>How many shown weapons have their flame drawn this frame; the farthest any sheet end or plume base
        /// lies off its weapon's line (<paramref name="worstOff"/>) and the longest lean (<paramref name="maxLean"/>).</summary>
        private static int MeasureOnBlade(GameHost host, StateView3D world, FireRuntime fireRt, FireSource[] buf,
            out float worstOff, out float maxLean)
        {
            worstOff = 0f; maxLean = 0f;
            if (host.View.Current is not { } snap || !snap.World.Battle) return 0;
            int n = fireRt.Fire != null ? fireRt.Fire.CopyActiveSources(buf) : 0, on = 0;
            foreach (var a in snap.Actors)
            {
                if (a.Kind != 4 || WeaponFireTracker.IsArmourModel(a.Model)) continue;
                if (!world.WeaponLine(a.Slot, out var part, out var lg, out var ltp, out _) || part == null) continue;
                Vector3 grip = part.TransformPoint(lg), tip = part.TransformPoint(ltp);
                uint seed = 0x57455000u ^ ((uint)(ushort)a.Parent << 8) ^ a.Slot;
                for (int i = 0; i < n; i++)
                {
                    if (!buf[i].IsWeaponFire || buf[i].Seed != seed) continue;
                    var src = buf[i];
                    float off = Mathf.Max(DistToSegment(src.Base - src.BladeHalf, grip, tip), DistToSegment(src.Base + src.BladeHalf, grip, tip));
                    worstOff = Mathf.Max(worstOff, off);
                    maxLean = Mathf.Max(maxLean, src.Lean.magnitude);
                    on++;
                    break;
                }
            }
            return on;
        }

        private void CaptureClipFrame(ref RenderTexture? rt, ref RenderTexture? small, string path)
        {
            int w = Screen.width, h = Screen.height;
            if (rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (small != null) { small.Release(); Destroy(small); }
                rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                small = new RenderTexture(Mathf.Max(w / _clipScale, 1), Mathf.Max(h / _clipScale, 1), 0, RenderTextureFormat.ARGB32);
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            Graphics.Blit(rt, small);
            int sw = small!.width, sh = small.height;
            Interlocked.Increment(ref _pending);
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
            {
                if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                _queue.Enqueue((path, r.GetData<byte>().ToArray(), sw, sh));
                _wake.Set();
            });
        }

        /// <summary>Lane B276: a point's distance from the segment a-b.</summary>
        internal static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float t = l2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / l2) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        private static float PxToSegment(Camera cam, Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 sp = cam.WorldToScreenPoint(p), sa = cam.WorldToScreenPoint(a), sb = cam.WorldToScreenPoint(b);
            if (sp.z <= 0f || sa.z <= 0f || sb.z <= 0f) return -1f;
            sp.z = sa.z = sb.z = 0f;
            return DistToSegment(sp, sa, sb);
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n=0";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            return string.Format(CultureInfo.InvariantCulture, "n={0} mean={1:F3} p95={2:F3} max={3:F3}",
                v.Count, sum / v.Count, v[(int)((v.Count - 1) * 0.95)], v[v.Count - 1]);
        }

        /// <summary>
        /// Lane B178: every capture draw the game owns as weapon fire (owner kind 5): character, serial, vertex counts
        /// (drawn, unset colour, at the origin), the drawn vertices' bounds. Returns the draws and unset/origin vertices.
        /// </summary>
        private static (int Draws, int Unset) WeaponFireDrawCensus(EffectDrawView draw, StringBuilder sb)
        {
            var frame = draw.Capture;
            int draws = 0, unsetTotal = 0;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                uint owner = draw.FxOwner(i);
                if (owner >> 24 != EffectReplacements.KindWeaponFire) continue;
                draws++;
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                int end = Math.Min(d.First + visible, frame.Positions.Length);
                int ok = 0, unset = 0, origin = 0;
                Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    var c = frame.Colours[v];
                    if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(c) || float.IsNaN(p.x)) { unset++; continue; }
                    if (p.sqrMagnitude < 1e-6f) origin++;
                    ok++;
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                unsetTotal += unset + origin;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "fire-draw[{0}] chr={1} serial={2} id={3} v={4} ok={5} unset={6} origin={7} min=({8:F2},{9:F2},{10:F2}) max=({11:F2},{12:F2},{13:F2})",
                    i, owner & 0xff, (owner >> 8) & 0xffff, draw.IdOf(i) ?? "-", visible, ok, unset, origin,
                    ok > 0 ? min.x : 0f, ok > 0 ? min.y : 0f, ok > 0 ? min.z : 0f, ok > 0 ? max.x : 0f, ok > 0 ? max.y : 0f, ok > 0 ? max.z : 0f));
            }
            return (draws, unsetTotal);
        }

        /// <summary>
        /// Lane B178: every held weapon (actor kind 4) with its holder, bone, the game's hidden bits, whether FFXU shows
        /// it in the world and its bounds; then every Remastered weapon flame (the last sources) and how far its base
        /// lies outside the nearest shown weapon's bounds. Returns the flames and those more than 1 unit outside.
        /// </summary>
        private static (int Flames, int Outside) WeaponCensus(FFXU.Api.Snapshot snap, FireRuntime fireRt, StringBuilder sb)
        {
            var world = StateView3D.Instance;
            var shown = new List<Bounds>(8);
            foreach (var a in snap.Actors)
            {
                if (a.Kind != 4) continue;
                bool isShown = false;
                Bounds b = default;
                float elong = 0f;
                if (world != null) isShown = world.WeaponShown(a.Slot, out b, out elong);
                Transform? root = world?.ActorRoot(a.Slot);
                if (isShown) shown.Add(b);
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "weapon slot={0} holder={1} bone={2} model={3} hidden=0x{4:x2} drawn={5} root={6} layer={7} shown={8} centre=({9:F2},{10:F2},{11:F2}) size=({12:F2},{13:F2},{14:F2}) elong={15:F1}",
                    a.Slot, a.Parent, a.ParentBone, a.Model, a.Hidden, a.Drawn ? 1 : 0,
                    root != null ? root.position.ToString("F2") : "-", root != null ? root.gameObject.layer : -1, isShown ? 1 : 0,
                    b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z, elong));
            }
            fireRt.DescribeWeaponFires(sb);
            var fire = fireRt.Fire;
            if (fire == null) return (0, 0);
            var buf = new FireSource[1 + FireDetector.MaxDetected + WeaponFireTracker.MaxWeaponSources];
            int n = fire.CopyActiveSources(buf);
            int weapons = Math.Min(fire.ActiveWeaponFires, n), outside = 0;
            for (int i = n - weapons; i < n; i++)
            {
                var s = buf[i];
                float best = OutsideShown(shown, s.Base);
                // lane B253: a blade sheet's two ends must be on the weapon too, not only its middle
                if (s.BladeSheet)
                    best = Mathf.Max(best, Mathf.Max(OutsideShown(shown, s.Base - s.BladeHalf), OutsideShown(shown, s.Base + s.BladeHalf)));
                if (best > 1f) outside++;
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "flame base=({0:F2},{1:F2},{2:F2}) r={3:F2} h={4:F2} outside-weapon={5}",
                    s.Base.x, s.Base.y, s.Base.z, s.Radius, s.Height, shown.Count == 0 ? "no-weapon-shown" : best.ToString("F2", CultureInfo.InvariantCulture)));
                if (s.BladeSheet)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, " sheet half={0:F2} lean=({1:F2},{2:F2},{3:F2})",
                        s.BladeHalf.magnitude, s.Lean.x, s.Lean.y, s.Lean.z));
                sb.AppendLine();
            }
            return (weapons, outside);
        }

        private static float OutsideShown(List<Bounds> shown, Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var b in shown) best = Mathf.Min(best, Mathf.Sqrt(b.SqrDistance(p)));
            return best;
        }

        private static IEnumerator CapturePng(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var px = tex.GetPixels32();
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(px);
            rgb.Apply();
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(tex);
        }

        private void EncodeLoop()
        {
            while (!_stop || !_queue.IsEmpty)
            {
                _wake.WaitOne(250);
                while (_queue.TryDequeue(out var item))
                {
                    try
                    {
                        if (_flip) FlipRows(item.Pixels, item.Width * 4, item.Height);
                        var jpg = ImageConversion.EncodeArrayToJPG(item.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)item.Width, (uint)item.Height, 0, 92);
                        File.WriteAllBytes(item.Path, jpg);
                    }
                    catch (Exception e) { Debug.LogWarning($"ffxu torch-bob: {item.Path}: {e.Message}"); }
                    Interlocked.Decrement(ref _pending);
                }
            }
        }

        private static void FlipRows(byte[] pixels, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(pixels, top * stride, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom * stride, pixels, top * stride, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom * stride, stride);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _stop = true;
            _wake.Set();
            Debug.Log($"ffx selftest torch-bob: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
