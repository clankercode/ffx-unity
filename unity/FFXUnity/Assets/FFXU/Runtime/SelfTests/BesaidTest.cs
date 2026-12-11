// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DebugView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: LateUpdate readiness and end-of-frame PNG.
#nullable enable
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class BesaidTest
    {
        private readonly StateView3D _world;
        private readonly string? _shot;
        private readonly bool _besaid, _hold, _logTexSizes, _pack;
        private readonly double _deadline, _createdAt;
        private readonly long _absoluteHold;
        private bool _pauseRequested;
        private long _holdAt = -1;
        private double _heldSince = -1;
private bool _slowed, _done, _packWaitLogged, _packDrawn;
        private double _packLoadedAt = -1;
        private long _packProgress = long.MinValue;
        /// <summary>
        /// B133 review: once the startup pack's load has answered, how long a <c>--shot --loadpack</c> waits for the
        /// loaded room to be drawn (a pack that lands in a battle, a cutscene that keeps its fade, the title) before it
        /// fails and says what it waited for, rather than running to <c>--selftest-timeout</c>. The room-load limit
        /// of lane B128's stall rule, restarted while the map, the drawn level or the pending models change.
        /// </summary>
        private const double PackDrawnSeconds = SceneLoadStallSeconds;
        private readonly SelfTestProgress _stall = new("Besaid");
        // A cold developer-save load (map, then model/morph imports) can legitimately take longer than the default
        // 5 s stall window; the overall --selftest-timeout remains the last resort (lane B128).
        private const double SceneLoadStallSeconds = 60;
        private BesaidTest(StateView3D world, string? shot, bool besaid)
        {
            _world = world; _shot = shot; _besaid = besaid;
            _hold = shot != null && GameSettings.Flag("hold-shot");
            _pack = GameSettings.Arg("loadpack") != null;
            _logTexSizes = GameSettings.Flag("log-tex-sizes");
            _createdAt = Time.realtimeSinceStartupAsDouble;
            _absoluteHold = _hold && long.TryParse(GameSettings.Arg("hold-update"), out var update) ? update : -1;
            _deadline = _createdAt + GameSettings.Int("selftest-timeout", 180);
        }
        internal static bool WantsShot => GameSettings.Arg("shot") != null;
        /// <summary>The title the startup pack loads from (GameHost.TickStartupPack).</summary>
        private const int TitleMap = 0x17;
        internal static BesaidTest? Create(StateView3D world)
        {
            var shot = GameSettings.Arg("shot"); bool test = GameSettings.Flag("selftest-besaid");
            return shot != null || test ? new BesaidTest(world,shot,test) : null;
        }
        internal static bool CanStartHold(long target, int modelsPending) => target >= 0 || modelsPending == 0;

        internal void Tick(GameHost host)
        {
            if (_done) return;
            double time = Time.realtimeSinceStartupAsDouble;
            if (time >= _deadline)
            {
                Finish(false, $"timed out (level={_world.MapLevel}, models={_world.Posed.Models}, posed={_world.Posed.PosedBones}, objects={_world.ObjectsPlaced})");
                return;
            }
            if (host.View.Current is not { } s) return;
            bool packWaiting = _pack && (host.StartupPackPending || s.World.Map == TitleMap);
            bool sceneLoading = packWaiting || !MapPrefetch.IsMapLevel(s.World.Level) || _world.MapLevel != s.World.Level
                || !CanStartHold(-1, _world.ModelsPending)
                || (_besaid && (s.World.Map != 70 || !s.World.PlayerControl || _world.Posed.PosedBones <= 40
                    || _world.ObjectsPlaced == 0 || _world.Morphed.Meshes == 0));
            if (_stall.Check(time, $"besaid map {s.World.Map} models {_world.Posed.Models}", s.Update,
                    sceneLoading ? SceneLoadStallSeconds : SelfTestProgress.DefaultStallSeconds, "the Besaid scene to load"))
            { Finish(false, _stall.Message); return; }
            if (_pack && _shot != null && !_packDrawn && !host.StartupPackPending)
            {
                // the window restarts while the load still moves (another map, a newly drawn level, models arriving)
                long progress = SelfTestProgress.Combine(SelfTestProgress.Combine(s.World.Map, _world.ModelsPending),
                    (_world.MapLevel ?? "").GetHashCode());
                if (_packLoadedAt < 0 || progress != _packProgress) { _packLoadedAt = time; _packProgress = progress; }
                else if (time - _packLoadedAt > PackDrawnSeconds)
                {
                    var fx = Effects.EffectsRuntime.Instance;
                    Finish(false, $"--loadpack shot: the loaded room was not drawn: nothing moved for {PackDrawnSeconds:F0} s after the load "
                        + $"(map {s.World.Map}, level {s.World.Level}, drawn level {_world.MapLevel}, models pending {_world.ModelsPending}, "
                        + $"hold={_world.LoadHolding}, fading={s.World.Fading}, mapChange={s.World.MapChange}, sceneLoading={s.World.SceneLoading}, "
                        + $"mapLoading={s.World.MapLoading}, assetsLoading={s.World.AssetsLoading}, charactersLoading={s.World.CharactersLoading}, "
                        + $"black={fx?.Fade.OverlayBlackAlpha:F2})");
                    return;
                }
            }
            if (_absoluteHold >= 0 && CanStartHold(_absoluteHold, _world.ModelsPending) && !HoldExact(host, s.Update, time)) return;
            if (!MapPrefetch.IsMapLevel(s.World.Level) || _world.MapLevel != s.World.Level) return;
            if (_besaid && (s.World.Map != 70 || !s.World.PlayerControl || _world.Posed.PosedBones <= 40 || _world.ObjectsPlaced == 0 || _world.Morphed.Meshes == 0)) return;
            if (!CanStartHold(-1, _world.ModelsPending)) return;
            if (_shot != null)
            {
                // --shot --loadpack: GameHost's startup load is still running while the saved map's level is already
                // in the snapshots (TickStartupPack only clears StartupPackPending when the native load answers).
                // A --devsave shot never gets here before the room is drawn: its load holds the game
                // (RoomLoadHold), which a startup pack suppresses. Wait for the same "room drawn" condition:
                // the load finished, no map/scene/character load, no load hold, and no fade still over the picture.
                bool loading = host.StartupPackPending || s.World.Map == TitleMap || _world.LoadHolding || s.World.Fading
                    || s.World.MapChange || s.World.SceneLoading || s.World.MapLoading || s.World.AssetsLoading
                    || s.World.CharactersLoading != 0;
                var fx = Effects.EffectsRuntime.Instance;
                bool faded = fx != null && fx.Fade.OverlayBlackAlpha > 0.02f;
                if (_pack && (loading || faded))
                {
                    if (!_packWaitLogged)
                    {
                        _packWaitLogged = true;
                        Debug.Log($"ffx selftest: --loadpack shot waits for the room to be drawn "
                            + $"(startup={host.StartupPackPending}, title={s.World.Map == TitleMap}, hold={_world.LoadHolding}, fading={s.World.Fading}, "
                            + $"mapChange={s.World.MapChange}, sceneLoading={s.World.SceneLoading}, mapLoading={s.World.MapLoading}, "
                            + $"assetsLoading={s.World.AssetsLoading}, charactersLoading={s.World.CharactersLoading}, "
                            + $"fade={fx?.Fade.Visible}, black={fx?.Fade.OverlayBlackAlpha:F2})");
                    }
                    return;
                }
                if (host.StartupPackPending || _world.LoadHolding) return;
                _packDrawn = true;
            }
            if (_hold)
            {
                if (_heldSince < 0)
                {
                    if (_holdAt < 0) _holdAt = s.Update + 150;
                    if (s.Update < _holdAt)
                    {
                        if (!_slowed && s.Update >= _holdAt - 30) { _slowed = true; host.Game?.SetSpeed(.25); }
                        return;
                    }
                    host.View.HoldAtCurrent();
                    if (_slowed) host.Game?.SetSpeed(1);
                    _heldSince = time;
                    Debug.Log($"ffx selftest: hold: held at update {s.Update}");
                }
                if (time < _heldSince + .5) return;
            }
            if (_logTexSizes) LogTexAuditSummary(host, s.World.Level, time - _createdAt);
            string note = $"{s.World.Level} shown, {_world.Posed.Models} character model(s) posed ({_world.Posed.PosedBones} bones), "
                + $"{_world.ObjectsPlaced} object mesh(es) placed by the game ({_world.ObjectsUnmatched} without a mesh), "
                + $"{_world.Morphed.Meshes} morphing mesh(es) ({_world.Morphed.Moved} with a weight)";
            if (_shot == null) Finish(true,note);
            else { _done = true; _world.StartCoroutine(Capture(_shot,note)); }
        }
        // Model imports run in the renderer. Park the native game before the
        // absolute target, then step the exact remainder even if Unity skips frames.
        private bool HoldExact(GameHost host, long update, double time)
        {
            if (_heldSince >= 0) return true;
            if (host.Game is not { } game || update < _absoluteHold - 30) return false;
            if (!_pauseRequested)
            {
                host.HoldPause(this, true);
                _pauseRequested = true;
            }
            if (!game.IsPaused || game.SnapshotUpdate != update) return false;
            if (update > _absoluteHold)
            {
                Finish(false, $"missed hold update {_absoluteHold} (parked at {update})");
                return false;
            }
            if (update < _absoluteHold)
            {
                if (!game.Step((uint)(_absoluteHold - update))) Finish(false, "could not step to hold update");
                return false;
            }
            host.View.HoldAtCurrent();
            _heldSince = time;
            Debug.Log($"ffx selftest: hold: held at update {update}");
            return true;
        }

        /// <summary>
        /// Lane B67: runs at the held update before the picture is taken (the live-look check presses F7 there and
        /// takes its own pictures); null in every other run.
        /// </summary>
        internal static Func<IEnumerator>? BeforeCapture;

        private IEnumerator Capture(string path, string note)
        {
            if (BeforeCapture != null) yield return BeforeCapture();
            yield return new WaitForEndOfFrame();
            Texture2D? texture = null, rgb = null;
            try
            {
                path = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                texture = ScreenCapture.CaptureScreenshotAsTexture();
                // The classic intermediate alpha is a blend channel, not screenshot transparency.
                rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(texture.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest: picture {path}");
                if (Looks.LiveLook.Classic)
                {
                    // World/post currently have only the Classic path. Check that the Classic
                    // camera and effects runtime actually exist for the captured frame.
                    string look = StateView3D.ClassicCamera != null ? "classic" : "unavailable";
                    string effects = Effects.EffectsRuntime.Instance is not { } runtime ? "unavailable"
                        : runtime.HasActiveReplacement ? "remastered" : "classic";
                    Debug.Log($"ffxu classic checkpoint: look={look} effects={effects}");
                    if (look != "classic" || effects != "classic")
                    {
                        Finish(false, "Classic capture requires the Classic world and Classic effects");
                        yield break;
                    }
                }
                Finish(true,note);
            }
            catch (Exception e) { Finish(false,e.Message); }
            finally
            {
                if (texture != null) UnityEngine.Object.Destroy(texture);
                if (rgb != null) UnityEngine.Object.Destroy(rgb);
            }
        }
        private static void LogTexAuditSummary(GameHost host, string level, double elapsedSeconds)
        {
            var r = host.Game != null ? HostMemoryWatch.Parse(host.Game.HostMemory) : null;
            if (r != null)
            {
                Debug.Log($"ffxu tex-audit: readback render_q={r.render_texture_quality} settings_quality={r.settings_quality} " +
                    $"settings_tq={r.settings_texture_quality} heap_mb={r.heap_used / 1048576.0:F2} mapped_mb={r.mapped / 1048576.0:F2}");
            }
            Debug.Log($"ffxu tex-audit: room_ready level={level} elapsed_s={elapsedSeconds:F3}");
            long rssKb = -1, hwmKb = -1, vramKib = -1, gttKib = -1, cardVramBytes = -1;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            try
            {
                foreach (var line in File.ReadLines("/proc/self/status"))
                {
                    if (line.StartsWith("VmRSS:", StringComparison.Ordinal)) rssKb = ParseFirstLong(line);
                    else if (line.StartsWith("VmHWM:", StringComparison.Ordinal)) hwmKb = ParseFirstLong(line);
                }
                var seenClients = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                long vramSum = 0, gttSum = 0;
                bool anyDrm = false;
                if (Directory.Exists("/proc/self/fdinfo"))
                {
                    foreach (var fd in Directory.EnumerateFiles("/proc/self/fdinfo"))
                    {
                        string clientId = "";
                        long vram = -1, gtt = -1;
                        try
                        {
                            foreach (var line in File.ReadLines(fd))
                            {
                                if (line.StartsWith("drm-client-id:", StringComparison.Ordinal)) clientId = line.Substring(14).Trim();
                                else if (line.StartsWith("drm-memory-vram:", StringComparison.Ordinal)) vram = ParseMemoryKib(line);
                                else if (line.StartsWith("drm-memory-gtt:", StringComparison.Ordinal)) gtt = ParseMemoryKib(line);
                            }
                        }
                        catch { }
                        if (clientId.Length > 0 && (vram >= 0 || gtt >= 0) && seenClients.Add(clientId))
                        {
                            anyDrm = true;
                            if (vram > 0) vramSum += vram;
                            if (gtt > 0) gttSum += gtt;
                        }
                    }
                }
                if (anyDrm) { vramKib = vramSum; gttKib = gttSum; }
                if (Directory.Exists("/sys/class/drm"))
                {
                    foreach (var card in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
                    {
                        var p = Path.Combine(card, "device", "mem_info_vram_used");
                        if (File.Exists(p) && long.TryParse(File.ReadAllText(p).Trim(), out long b)) { cardVramBytes = b; break; }
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning($"ffxu tex-audit: proc_mem: {e.Message}"); }
#endif
            Debug.Log($"ffxu tex-audit: proc_mem rss_kb={rssKb} hwm_kb={hwmKb} vram_kib={vramKib} gtt_kib={gttKib} card_vram_bytes={cardVramBytes}");
        }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        private static long ParseFirstLong(string line)
        {
            int i = 0;
            while (i < line.Length && !char.IsDigit(line[i])) i++;
            int start = i;
            while (i < line.Length && char.IsDigit(line[i])) i++;
            return i > start && long.TryParse(line.Substring(start, i - start), out long v) ? v : -1;
        }

        private static long ParseMemoryKib(string line)
        {
            long v = ParseFirstLong(line);
            if (v < 0) return -1;
            if (line.IndexOf("MiB", StringComparison.OrdinalIgnoreCase) >= 0) return v * 1024;
            if (line.IndexOf("GiB", StringComparison.OrdinalIgnoreCase) >= 0) return v * 1024 * 1024;
            if (line.IndexOf("KiB", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("kB", StringComparison.OrdinalIgnoreCase) >= 0) return v;
            return v / 1024;
        }
#endif

        private void Finish(bool success, string note)
        {
            _done = true;
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
