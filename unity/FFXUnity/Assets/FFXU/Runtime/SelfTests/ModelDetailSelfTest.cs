// FFXU (lanes B90, B116): deterministic close-up capture, live-switch check, and 20-room-change memory probe
// for Smooth hands and High-detail field models.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using FFXU.Runtime.UI.Battle;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B116 verification self-test (<c>--selftest-model-detail</c>).
    /// <list type="bullet">
    /// <item><c>--md-shots=DIR</c>: output directory for PNG stills.</item>
    /// <item><c>--md-prefix=TAG</c>: filename prefix.</item>
    /// <item><c>--md-actors=c001,c002,...</c>: game model ids to capture (default: all party members present).</item>
    /// <item><c>--md-views=full,body,face,hand-l,hand-r,feet</c>: views per actor.</item>
    /// <item><c>--battle=F,G,N</c> and <c>--party=HEX</c>: optional battle entry.</item>
    /// <item><c>--md-verify-live</c>: verifies live Smooth hands toggle, High-detail toggle, and F7 look switch.</item>
    /// <item><c>--md-run-stop=N</c> (with <c>--md-clip</c>): the leader runs N game updates, stands N, runs back, and so on.</item>
    /// <item><c>--md-clip-view=feet|body|face</c> (with <c>--md-clip</c>): the clip follows the first <c>--md-actors</c>
    /// actor with that close-up instead of the game camera.</item>
    /// <item><c>--md-room-leak=N</c>: performs N room changes via <c>RequestMapJump</c> and verifies flat Mesh/RAM counts.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(210)]
    internal sealed class ModelDetailSelfTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("ModelDetail");

        private readonly struct RigAnchors
        {
            public readonly int Head, Chest, Pelvis;
            public readonly int[] RightHand, LeftHand;
            public RigAnchors(int head, int chest, int pelvis, int[] rightHand, int[] leftHand)
            {
                Head = head; Chest = chest; Pelvis = pelvis; RightHand = rightHand; LeftHand = leftHand;
            }
        }

        // Verified low-model (c00x) bone indices from FFX_Data.vbf bind-pose inspection (same snapshot elements
        // regardless of whether c00x or swapped c10x is rendered, guaranteeing pixel-identical cameras).
        private static readonly Dictionary<string, RigAnchors> Anchors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c001"] = new RigAnchors(61, 7, 3, new[] { 17, 18, 19, 20, 21, 22 }, new[] { 43, 44, 45, 46, 47, 48 }),
            ["c002"] = new RigAnchors(60, 7, 3, new[] { 42, 43, 44, 45, 46, 47 }, new[] { 17, 18, 19, 20, 21, 22 }),
            ["c003"] = new RigAnchors(44, 41, 39, new[] { 81, 82, 83, 84, 85, 86 }, new[] { 56, 57, 58, 59, 60, 61 }),
            ["c004"] = new RigAnchors(10, 7, 3, new[] { 55, 56, 57, 58, 59, 60, 61 }, new[] { 28, 29, 30, 31, 32, 33, 34 }),
            ["c005"] = new RigAnchors(38, 35, 31, new[] { 77, 78, 79, 80, 81, 82 }, new[] { 50, 51, 52, 53, 54, 55 }),
            ["c006"] = new RigAnchors(134, 79, 75, new[] { 89, 90, 91, 92, 93, 94 }, new[] { 114, 115, 116, 117, 118, 119 }),
            ["c007"] = new RigAnchors(72, 7, 3, new[] { 17, 18, 19, 20, 21, 22 }, new[] { 43, 44, 45, 46, 47, 48 }),
            ["c008"] = new RigAnchors(64, 7, 3, new[] { 17, 18, 19, 20, 21, 22 }, new[] { 43, 44, 45, 46, 47, 48 }),
        };

        private string _shotDir = "";
        private string _clipDir = "";
        private string _clipView = "";
        private int _clipFrames = 150;
        private string _prefix = "md";
        private string? _battle, _party;
        private string[] _actorFilter = Array.Empty<string>();
        private string[] _views = { "full", "body", "face", "hand-l", "hand-r" };
        private bool _verifyLive;
        private bool _walkBeforeCapture;
        private int _runStopUpdates;
        private bool _checkSettings;
        private bool _leakSwapX2;
        private bool _lowHpBattle;
        private bool _extraPoses;
        private bool _victoryBattle;
        private float _costSeconds;
        private int _roomLeakCount;
        private int _jumpMap = -1, _jumpEnt, _jumpTargetMap = -1;
        private bool _jumped;
        private readonly WarpWait.ControlOrGrace _warpGate = new WarpWait.ControlOrGrace();
        private float _handDist = 5.4f;
        private float _faceDist = 8.6f;
        private float _bodyDist = 33.0f;
        private float _yawOffsetDeg;

        private int _phase;
        private bool _running, _finished;
        private double _started, _readySince = -1;
        private readonly List<Behaviour> _hiddenUi = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-model-detail"))
                new GameObject("Model detail check").AddComponent<ModelDetailSelfTest>();
        }

        private static string ResolveOutPath(string? raw) =>
            string.IsNullOrEmpty(raw) ? "" : Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);

        private void Awake()
        {
            _shotDir = ResolveOutPath(GameSettings.Arg("md-shots"));
            _clipDir = ResolveOutPath(GameSettings.Arg("md-clip"));
            _clipFrames = Math.Max(30, GameSettings.Int("md-clip-frames", 150));
            _clipView = GameSettings.Arg("md-clip-view") ?? "";
            _prefix = GameSettings.Arg("md-prefix") ?? "md";
            _battle = GameSettings.Arg("battle");
            _party = GameSettings.Arg("party");
            _verifyLive = GameSettings.Flag("md-verify-live");
            _walkBeforeCapture = GameSettings.Flag("md-walk");
            _runStopUpdates = Math.Max(0, GameSettings.Int("md-run-stop", 0));
            _checkSettings = GameSettings.Flag("md-check-settings");
            _leakSwapX2 = GameSettings.Flag("md-leak-swap-x2");
            _lowHpBattle = GameSettings.Flag("md-low-hp");
            _extraPoses = GameSettings.Flag("md-extra-poses");
            _victoryBattle = GameSettings.Flag("md-victory");
            if (float.TryParse(GameSettings.Arg("md-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out float cs) && cs > 0f)
                _costSeconds = cs;
            _roomLeakCount = Math.Max(0, GameSettings.Int("md-room-leak", 0));
            if (GameSettings.Arg("md-jump") is { Length: > 0 } jmp)
            {
                var jp = jmp.Split(',');
                if (jp.Length >= 1 && int.TryParse(jp[0], out int jm))
                {
                    _jumpMap = jm;
                    _jumpEnt = jp.Length >= 2 && int.TryParse(jp[1], out int je) ? je : 0;
                }
            }
            if (float.TryParse(GameSettings.Arg("md-hand-dist"), NumberStyles.Float, CultureInfo.InvariantCulture, out float hd) && hd > 1f)
                _handDist = hd;
            if (float.TryParse(GameSettings.Arg("md-face-dist"), NumberStyles.Float, CultureInfo.InvariantCulture, out float fd) && fd > 1f)
                _faceDist = fd;
            if (float.TryParse(GameSettings.Arg("md-yaw"), NumberStyles.Float, CultureInfo.InvariantCulture, out float yaw))
                _yawOffsetDeg = yaw;
            if (GameSettings.Arg("md-actors") is { Length: > 0 } acts)
                _actorFilter = acts.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (GameSettings.Arg("md-views") is { Length: > 0 } vs)
                _views = vs.Split(',', StringSplitOptions.RemoveEmptyEntries);
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_finished || _running || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                Finish(false, $"timed out in phase {_phase} (level {host.View.Current?.World.Level})");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s || StateView3D.Instance is not { } world) return;

            // A game update is motion. A room load is its own step with the boot limit (a frame count would move
            // whether or not the load did, so a load that never ends would run to the overall timeout).
            bool loading = world.MapLevel.Length == 0 || world.ModelsPending > 0;
            if (loading
                ? _stall.Check(now, $"{_phase} room load", 0, SelfTestProgress.BootStallSeconds, "the room and its models to load")
                : _stall.Check(now, _phase, s.Update, "the model-detail step to advance (game update)"))
            { Finish(false, _stall.Message); return; }

            if (_phase == 0)
            {
                bool ready = _jumped && _battle == null
                    ? WarpRoomReady(host, world, s, _jumpTargetMap, now)
                    : FieldReady(world, s, now);
                if (!ready) return;
                if (_jumpMap >= 0)
                {
                    if (!host.Game.RequestMapJump(_jumpMap, _jumpEnt))
                    {
                        Finish(false, $"RequestMapJump({_jumpMap},{_jumpEnt}) failed");
                        return;
                    }
                    _jumpTargetMap = _jumpMap;
                    _warpGate.Reset();
                    _jumpMap = -1;
                    _phase = 2;
                    _readySince = -1;
                    return;
                }
                if (_roomLeakCount > 0)
                {
                    _running = true;
                    StartCoroutine(RoomLeakSequence(host, world, _roomLeakCount));
                    return;
                }
                if (_checkSettings)
                {
                    _running = true;
                    StartCoroutine(CheckSettingsSequence(host));
                    return;
                }
                if (_verifyLive)
                {
                    _running = true;
                    StartCoroutine(VerifyLiveSequence(host, world));
                    return;
                }
                if (_battle == null)
                {
                    _running = true;
                    StartCoroutine(CaptureSequence(host, world, false));
                    return;
                }
                string[] parts = _battle.Split(',');
                if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                {
                    Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                    return;
                }
                if (_party is { Length: 16 })
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(_party.Substring(2 * i, 2), 16);
                    Debug.Log(host.Game.SetBattleParty(bytes) ? $"ffx model-detail: battle party {_party}" : "ffx model-detail: --party not written");
                }
                if (!host.Game.RequestBattle(field, group, formation))
                {
                    Finish(false, "cannot queue battle");
                    return;
                }
                _phase = 1;
                _readySince = -1;
            }
            else if (_phase == 1)
            {
                var m = s.Menus;
                if (!s.World.Battle || !Ready(world, s) || m.BattleWindow == 0 || m.BattleDepth != 0 || m.BattleIds.Length < 2)
                {
                    _readySince = -1;
                    return;
                }
                if (_readySince < 0) _readySince = now;
                if (now - _readySince < 2.0) return;
                _running = true;
                StartCoroutine(_lowHpBattle ? LowHpBattleSequence(host, world)
                    : _victoryBattle ? VictoryBattleSequence(host, world)
                    : CaptureSequence(host, world, true));
            }
            else if (_phase == 2)
            {
                if (!WarpRoomReady(host, world, s, _jumpTargetMap, now)) return;
                _jumped = true;
                _phase = 0;
            }
        }

        private bool WarpRoomReady(GameHost host, StateView3D world, Snapshot s, int targetMap, double now)
        {
            // B309 review: control as before (FieldReady asked for it) where the room gives it, else the grace
            if (s.World.Battle || !_warpGate.Step(host, targetMap, now) || !Ready(world, s)) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.5;
        }

        private bool FieldReady(StateView3D world, Snapshot s, double now)
        {
            if (s.World.Battle || !s.World.PlayerControl || !Ready(world, s)) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.5;
        }

        private static bool Ready(StateView3D world, Snapshot s) =>
            world.MapLevel == s.World.Level && world.Posed.Models > 0 && world.ModelsPending == 0;

        private IEnumerator CheckSettingsSequence(GameHost host)
        {
            if (_shotDir.Length > 0) Directory.CreateDirectory(_shotDir);
            var ui = UI.Ui.Instance;
            if (ui?.Pause == null || host.Game == null) { Finish(false, "no UI Pause/Options instance"); yield break; }
            ui.Pause.Open(host, host.Game, settings: true);
            for (int f = 0; f < 6; f++) yield return null;
            ui.Pause.Options.SetCategory(UI.OptionsPanel.GraphicsPage);
            for (int f = 0; f < 6; f++) yield return null;
            ui.Pause.Options.FocusAndStepRowForTest(UI.OptionsPanel.GraphicsPage, "Rikku", 0);
            for (int f = 0; f < 6; f++) yield return null;

            bool hasYuna = ui.Pause.Options.TryRowTextForTest(UI.OptionsPanel.GraphicsPage, "Yuna", out string yunaTxt);
            bool hasRikku = ui.Pause.Options.TryRowTextForTest(UI.OptionsPanel.GraphicsPage, "Rikku", out string rikkuTxt);
            ui.Pause.Options.TryRowEnabledForTest(UI.OptionsPanel.GraphicsPage, "Yuna", out bool yunaEn, out bool yunaGrey);
            ui.Pause.Options.TryRowEnabledForTest(UI.OptionsPanel.GraphicsPage, "Rikku", out bool rikkuEn, out bool rikkuGrey);
            bool avail = ModelDetailSettings.X2ArchiveAvailable;
            // lane B439: the Yuna row is FFX / FFX-2 / Wedding dress; only FFX-2 needs the archive.
            ui.Pause.Options.TryChoiceAvailableForTest(UI.OptionsPanel.GraphicsPage, "Yuna", 0, out bool yunaFfxOk);
            ui.Pause.Options.TryChoiceAvailableForTest(UI.OptionsPanel.GraphicsPage, "Yuna", 1, out bool yunaX2Ok);
            ui.Pause.Options.TryChoiceAvailableForTest(UI.OptionsPanel.GraphicsPage, "Yuna", 2, out bool yunaWedOk);

            if (_shotDir.Length > 0)
            {
                yield return new WaitForEndOfFrame();
                yield return SavePng(Path.Combine(Path.GetFullPath(_shotDir), $"{_prefix}-settings-graphics.png"));
            }

            bool ok = hasYuna && hasRikku && yunaEn && !yunaGrey && yunaFfxOk && yunaWedOk && yunaX2Ok == avail;
            if (avail)
            {
                ok &= rikkuEn && !yunaTxt.Contains("not found")
                    && (rikkuTxt.Contains("FFX") && !rikkuTxt.Contains("not found"));
            }
            else
            {
                // Without the archive the wedding dress stays pickable; only the FFX-2 button (and Rikku's row) grey out.
                ok &= !rikkuEn && rikkuGrey && rikkuTxt.Contains(ModelDetailSettings.MissingX2DataLabel);
            }
            Finish(ok, $"x2Avail={avail} yuna=\"{yunaTxt}\"(en={yunaEn},grey={yunaGrey},buttons ffx={yunaFfxOk}"
                + $" x2={yunaX2Ok} wedding={yunaWedOk}) rikku=\"{rikkuTxt}\"(en={rikkuEn},grey={rikkuGrey})");
        }

        private IEnumerator VerifyLiveSequence(GameHost host, StateView3D world)
        {
            var snap = host.View.Current;
            var tidus = snap != null ? FindActor(snap, "c001") : null;
            if (tidus == null) { Finish(false, "no c001 actor for live switch verification"); yield break; }

            int ActiveVerts(ushort slot)
            {
                var inst = world.ActorModel(slot);
                if (inst == null) return 0;
                int v = 0;
                foreach (var p in inst.Parts)
                {
                    if (p.Renderer is SkinnedMeshRenderer s && s.sharedMesh != null) v += s.sharedMesh.vertexCount;
                    else if (p.Renderer != null && p.Renderer.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null) v += mf.sharedMesh.vertexCount;
                }
                return v;
            }

            // 1. Default Remastered SmoothHands = On -> smoothed vertex count > base vertex count.
            int smoothVerts = ActiveVerts(tidus.Slot);
            string visDefault = world.VisualModelName(tidus.Slot) ?? "";

            // 2. Toggle SmoothHands Off live (no restart).
            UserSettings.Current.SmoothHands = false;
            ModelDetailSettings.NotifyChanged();
            yield return null; yield return null;
            int rawVerts = ActiveVerts(tidus.Slot);

            // 3. Toggle SmoothHands back On live.
            UserSettings.Current.SmoothHands = true;
            ModelDetailSettings.NotifyChanged();
            yield return null; yield return null;
            int smoothAgainVerts = ActiveVerts(tidus.Slot);

            // 4. Toggle F7 to Classic -> must show original mesh (rawVerts) and c001.
            LiveLook.Set(true, "selftest");
            yield return null; yield return null;
            int classicVerts = ActiveVerts(tidus.Slot);

            // 5. Toggle F7 back to Remastered -> smooth hands restored.
            LiveLook.Set(false, "selftest");
            yield return null; yield return null;
            int remasteredAgainVerts = ActiveVerts(tidus.Slot);

            // 6. Toggle High-detail field models On live -> c001 swaps to c101 in field!
            UserSettings.Current.HighDetailFieldModels = true;
            ModelDetailSettings.NotifyChanged();
            double waitEnd = Time.realtimeSinceStartupAsDouble + 15.0;
            while (Time.realtimeSinceStartupAsDouble < waitEnd
                && (world.VisualModelName(tidus.Slot) != "c101" || world.ActorModel(tidus.Slot) == null))
                yield return null;
            yield return null; yield return null;
            string visHigh = world.VisualModelName(tidus.Slot) ?? "";
            int highVerts = ActiveVerts(tidus.Slot);

            // 7. Toggle F7 to Classic while High-detail is On -> must drop back to c001 raw!
            LiveLook.Set(true, "selftest");
            yield return null; yield return null;
            string visHighClassic = world.VisualModelName(tidus.Slot) ?? "";
            int highClassicVerts = ActiveVerts(tidus.Slot);

            // Restore defaults so settings file is untouched.
            LiveLook.Set(false, "selftest");
            UserSettings.Current.HighDetailFieldModels = false;
            UserSettings.Current.SmoothHands = true;
            ModelDetailSettings.NotifyChanged();

            Debug.Log($"ffx hands-smooth live: default={visDefault}({smoothVerts}v) off={rawVerts}v onAgain={smoothAgainVerts}v " +
                $"classic={classicVerts}v remastered={remasteredAgainVerts}v high={visHigh}({highVerts}v) highClassic={visHighClassic}({highClassicVerts}v)");

            bool ok = smoothVerts > rawVerts
                && smoothAgainVerts == smoothVerts
                && classicVerts == rawVerts
                && remasteredAgainVerts == smoothVerts
                && visHigh == "c101"
                && visHighClassic == "c001"
                && highClassicVerts == rawVerts;

            Finish(ok, ok
                ? $"live toggles OK (c001 {rawVerts}->{smoothVerts}v, high={visHigh} {highVerts}v, F7 classic={visHighClassic} {highClassicVerts}v)"
                : $"live toggle mismatch (smooth={smoothVerts} raw={rawVerts} classic={classicVerts} high={visHigh} highClassic={visHighClassic})");
        }

        private IEnumerator RoomLeakSequence(GameHost host, StateView3D world, int changes)
        {
            // Alternate between two known-valid Besaid field rooms: map 67 (0x43 bsil06, ent 3) and map 70 (0x46 bsil00, ent 2).
            int[] maps = { 67, 70 };
            int[] entrances = { 3, 2 };
            int baseMeshes = -1;
            long baseManagedKb = -1;
            int maxMeshes = 0;
            long maxManagedKb = 0;
            int finalMeshes = 0;
            long finalManagedKb = 0;

            for (int step = 0; step < changes; step++)
            {
                int targetMap = maps[step % maps.Length];
                int targetEnt = entrances[step % entrances.Length];
                string prevLevel = world.MapLevel;

                // Exercise live F7 switching every 5th room change too.
                if (step > 0 && step % 5 == 0 && !LiveLook.Pinned)
                {
                    LiveLook.Set(true, "leak-check");
                    yield return null;
                    LiveLook.Set(false, "leak-check");
                    yield return null;
                }
                // Lane B302: exercise live Yuna/Rikku FFX <-> FFX-2 swaps alongside room changes and F7.
                if (_leakSwapX2 && step > 0 && step % 4 == 0)
                {
                    UserSettings.Current.YunaModel = ModelDetailSettings.ToggleYunaOutfit(UserSettings.Current.YunaModel);
                    UserSettings.Current.RikkuModel = ModelDetailSettings.ToggleRikkuOutfit(UserSettings.Current.RikkuModel);
                    ModelDetailSettings.NotifyChanged();
                    yield return null;
                    yield return null;
                }

                bool jumped = false;
                double jumpDeadline = Time.realtimeSinceStartupAsDouble + 5.0;
                while (Time.realtimeSinceStartupAsDouble < jumpDeadline)
                {
                    if (host.Game != null && host.Game.RequestMapJump(targetMap, targetEnt))
                    { jumped = true; break; }
                    yield return new WaitForSecondsRealtime(0.2f);
                }
                if (!jumped)
                {
                    string? why = host.Game?.MapJumpRefusal(targetMap, targetEnt);
                    Finish(false, $"RequestMapJump({targetMap},{targetEnt}) failed on step {step} ({why ?? "unknown"})");
                    yield break;
                }

                double deadline = Time.realtimeSinceStartupAsDouble + 25.0;
                var leakGate = new WarpWait.ControlOrGrace(); // B309 review: control as before, else the grace
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    if (host.View.Current is { } cur && leakGate.Step(host, targetMap, Time.realtimeSinceStartupAsDouble) && Ready(world, cur))
                        break;
                    yield return null;
                }
                if (host.View.Current is not { } after || after.World.Level == prevLevel)
                {
                    Finish(false, $"room change {step + 1}/{changes} to map {targetMap} timed out (stuck in {prevLevel})");
                    yield break;
                }
                for (int f = 0; f < 6; f++) yield return null;

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
                long managedKb = GC.GetTotalMemory(false) / 1024;
                // Take baseline after step 3 once both rooms + party models are warm in cache.
                if (step == 3) { baseMeshes = meshes; baseManagedKb = managedKb; }
                if (step >= 3)
                {
                    if (meshes > maxMeshes) maxMeshes = meshes;
                    if (managedKb > maxManagedKb) maxManagedKb = managedKb;
                }
                finalMeshes = meshes;
                finalManagedKb = managedKb;
                Debug.Log($"ffx hands-smooth leak: step {step + 1}/{changes} level={after.World.Level} meshes={meshes} managedKB={managedKb} highDetail={ModelDetailSettings.HighDetailFieldEnabled} smooth={ModelDetailSettings.SmoothHandsEnabled}");
            }

            int meshDrift = baseMeshes >= 0 ? finalMeshes - baseMeshes : 0;
            long kbDrift = baseManagedKb >= 0 ? finalManagedKb - baseManagedKb : 0;
            bool ok = meshDrift <= 20 && kbDrift <= 32768;
            Finish(ok, $"changes={changes} meshes base={baseMeshes} final={finalMeshes} max={maxMeshes} (drift={meshDrift}), managedKB base={baseManagedKb} final={finalManagedKb} max={maxManagedKb} (drift={kbDrift}KB)");
        }

        private IEnumerator CaptureSequence(GameHost host, StateView3D world, bool inBattle)
        {
            if (_shotDir.Length > 0) Directory.CreateDirectory(_shotDir);
            Looks.AmbientOcclusion.SsaoSelfTest.ApplySourceArg(
                Looks.AmbientOcclusion.AmbientOcclusionRuntime.FindFeature(), m => Debug.Log("ffx model-detail: " + m));

            if (_clipDir.Length > 0)
            {
                var clip = new UI.Battle.Overdrive.FrameClip(Path.GetFullPath(_clipDir), _clipFrames);
                int idleCut = _walkBeforeCapture && !inBattle ? _clipFrames / 3 : _clipFrames;
                uint runStopFrom = host.View.Current?.Update ?? 0u;
                for (int fi = 0; fi < _clipFrames; fi++)
                {
                    if (_runStopUpdates > 0 && !inBattle)
                    {
                        // Lane B469 (--md-run-stop=N): N game updates running, N standing, the way back on the next
                        // run, so a clip at any speed shows the same starts and stops in game time.
                        uint u = host.View.Current?.Update ?? runStopFrom;
                        uint phase = (u - runStopFrom) / (uint)_runStopUpdates;
                        GameInput.SyntheticStick = phase % 2 == 1 ? Vector2.zero
                            : phase % 4 == 0 ? new Vector2(0.35f, 1.0f) : new Vector2(-0.35f, -1.0f);
                    }
                    else if (_walkBeforeCapture && !inBattle && fi == idleCut)
                        GameInput.SyntheticStick = new Vector2(0.35f, 1.0f);
                    if (inBattle && (fi == 20 || fi == 35))
                        host.Tap(0x1c); // Confirm Attack -> Target on battle turn
                    if (_clipView.Length > 0 && host.View.Current is { } cvSnap
                        && FindActor(cvSnap, _actorFilter.Length > 0 ? _actorFilter[0] : "c001") is { } cvActor
                        && ComputeCamera(cvActor, world, _clipView, 0f, out var cvFrom, out var cvAt, out float cvFov))
                    {
                        // B469 review: a close-up that follows the actor, so the feet and hem are judged up close.
                        world.CloseUpFov = cvFov;
                        world.CloseUp = (cvFrom, cvAt);
                    }
                    yield return new WaitForEndOfFrame();
                    clip.Frame(host.View.Current?.Update ?? 0u);
                }
                if ((_walkBeforeCapture || _runStopUpdates > 0) && !inBattle) GameInput.SyntheticStick = Vector2.zero;
                if (_clipView.Length > 0) world.CloseUp = null;
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                clip.Close();
                Debug.Log($"ffx model-detail: clip saved {_clipDir} frames={clip.Frames} skipped={clip.Skipped}");
            }

            if (inBattle)
            {
                for (int i = 0; i < 30; i++) yield return null;
            }

            if (_walkBeforeCapture && !inBattle)
            {
                // Hold synthetic stick so the leader is captured mid-stride (B302 feasibility walk check).
                GameInput.SyntheticStick = new Vector2(0.35f, 1.0f);
                double walkUntil = Time.realtimeSinceStartupAsDouble + 0.55;
                while (Time.realtimeSinceStartupAsDouble < walkUntil) yield return null;
            }
            else
            {
                string syncModel = _actorFilter.Length > 0 ? _actorFilter[0] : "c001";
                double syncDeadline = Time.realtimeSinceStartupAsDouble + 4.5;
                while (Time.realtimeSinceStartupAsDouble < syncDeadline && host.View.Current is { } ss)
                {
                    var a = FindActor(ss, syncModel);
                    if (a != null && a.MotionFrame >= 0f && a.MotionFrame <= 2.5f) break;
                    yield return null;
                }
            }

            bool paused = host.Game != null && host.Game.SetPaused(true);
            if (_walkBeforeCapture) GameInput.SyntheticStick = Vector2.zero;
            for (int i = 0; i < 4; i++) yield return null;

            var snap = host.View.Current;
            if (snap == null)
            {
                if (paused) host.Game?.SetPaused(false);
                Finish(false, "no snapshot at capture time");
                yield break;
            }

            LogDiagnostics(world, snap, inBattle);

            // Battle rule assertion: in battle, no actor is swapped to a field-only c10x model. Outfit swaps (x2_*, the
            // wedding dress) are allowed, and so is the battle's own pick (review B481: B482 shows Yuna's and Rikku's
            // c102/c107 in Remastered battle, so the old "no c10x" rule refused c107 unless --x2-rikku=on).
            if (inBattle)
            {
                foreach (var a in snap.Actors)
                {
                    string? vis = world.VisualModelName(a.Slot);
                    if (GameStateView.Drawn(a) && world.IsModelSwapped(a.Slot) && !ModelDetailSettings.IsCanonicalSwapModel(vis)
                        && !string.Equals(vis, ModelDetailSettings.ResolveModel(a.Model, inBattle: true), StringComparison.OrdinalIgnoreCase))
                    {
                        if (paused) host.Game?.SetPaused(false);
                        Finish(false, $"battle rule violated: {a.Model}#{a.Slot} was swapped to {vis} in battle");
                        yield break;
                    }
                }
            }

            if (HasView("full") && _shotDir.Length > 0)
            {
                world.CloseUp = null;
                yield return null;
                yield return new WaitForEndOfFrame();
                yield return SavePng(Path.Combine(Path.GetFullPath(_shotDir), $"{_prefix}-full.png"));
            }

            HideUiForCloseups(true);
            yield return null;

            var targets = CollectTargets(snap, world);
            foreach (var a in targets)
            {
                foreach (var viewName in _views)
                {
                    if (viewName.Equals("full", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!ComputeCamera(a, world, viewName, 0f, out var from, out var at, out float fov))
                    {
                        Debug.LogWarning($"ffx model-detail: could not frame {a.Model} view {viewName}");
                        continue;
                    }
                    world.CloseUpFov = fov;
                    world.CloseUp = (from, at);
                    yield return null;
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    if (_shotDir.Length > 0)
                    {
                        string path = Path.Combine(Path.GetFullPath(_shotDir), $"{_prefix}-{a.Model}-{viewName}.png");
                        yield return SavePng(path);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx model-detail: shot {0} actor={1} visual={2} update={3} mot=0x{4:x}@{5:F2}",
                            Path.GetFileName(path), a.Model, world.VisualModelName(a.Slot) ?? a.Model,
                            snap.Update, a.Motion, a.MotionFrame));
                    }
                }
            }

            world.CloseUp = null;
            world.CloseUpFov = 30f;
            HideUiForCloseups(false);
            if (paused) host.Game?.SetPaused(false);

            Finish(true, $"captured {targets.Count} actor(s) in {snap.World.Level} (prefix {_prefix})");
        }

        /// <summary>
        /// Lane B316 (<c>--md-low-hp</c>): captures full-HP controls, damages Yuna (1) and Rikku (6) via party Attack
        /// to low HP (&lt; 50% HP, weak pose), logs hip-to-leg bone separation, optional frame-work cost (<c>--md-cost</c>),
        /// optional 60 fps clip (<c>--md-clip</c>), low-HP FFX-2 shots, and live-toggled low-HP FFX controls.
        /// </summary>
        private IEnumerator LowHpBattleSequence(GameHost host, StateView3D world)
        {
            if (_shotDir.Length > 0) Directory.CreateDirectory(_shotDir);

            // 1. Capture full-HP FFX-2 controls first.
            yield return CaptureActorBodies(host, world, $"{_prefix}-fullhp-x2", captureFull: false);
            LogHipLegGaps(world, host.View.Current, "fullhp-x2");

            // 2. Lower Yuna (battler 1) and Rikku (battler 6) to low HP (0 < hp * 2 < maxHp).
            var ui = UI.Ui.Instance;
            var data = BattleData.Shared;
            if (ui?.Battle == null || data == null)
            {
                Finish(false, "battle UI or BattleData unavailable for --md-low-hp");
                yield break;
            }
            double progressAt = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            double targetOpenAt = -1;
            double aimedAt = -10;
            string lastSig = "";
            int hits = 0;
            int victim = -1;
            bool capturedAttack = false;
            bool capturedTransition = false;
            bool prevYunaLow = false, prevRikkuLow = false;
            const int ConfirmKey = 0x1c;

            while (true)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.View.Current is not { } s || !s.World.Battle || s.Menus.BattleEnd.Open)
                {
                    Finish(false, "battle ended before low HP was reached");
                    yield break;
                }
                Battler? yuna = FindBattler(s, 1);
                Battler? rikku = FindBattler(s, 6);
                if (yuna == null || rikku == null)
                {
                    Finish(false, "Yuna (1) and Rikku (6) must be in the active party (--party=01060500020304ff)");
                    yield break;
                }
                if (yuna.Dead || rikku.Dead)
                {
                    Finish(false, $"target KO'd during low-HP setup: Yuna={yuna.Hp}/{yuna.MaxHp} Rikku={rikku.Hp}/{rikku.MaxHp}");
                    yield break;
                }
                bool yunaLow = yuna.Hp * 2 < yuna.MaxHp;
                bool rikkuLow = rikku.Hp * 2 < rikku.MaxHp;

                // Review B316 (--md-extra-poses): capture an attack mid-swing and the full-HP -> low-HP transition.
                if (_extraPoses && _shotDir.Length > 0)
                {
                    if (!capturedAttack && hits > 0 && (data.View.ActingActor == 1 || data.View.ActingActor == 6))
                    {
                        string atkModel = data.View.ActingActor == 1 ? "c002" : "c007";
                        var atkActor = FindActor(s, atkModel);
                        if (atkActor != null && atkActor.Motion != 0x21048u && atkActor.Motion != 0x71000u && atkActor.MotionFrame >= 4f)
                        {
                            capturedAttack = true;
                            LogHipLegGaps(world, s, $"attack-{atkModel}");
                            yield return CaptureSingleActor(host, world, s, atkActor, $"{_prefix}-attack-x2-{atkModel}-body.png", "attack");
                        }
                    }
                    if (!capturedTransition && ((yunaLow && !prevYunaLow) || (rikkuLow && !prevRikkuLow)))
                    {
                        capturedTransition = true;
                        string transModel = (yunaLow && !prevYunaLow) ? "c002" : "c007";
                        // Wait a few frames for the hit recoil / kneel blend to start, then capture.
                        for (int tf = 0; tf < 10; tf++) yield return null;
                        if (host.View.Current is { } ts && FindActor(ts, transModel) is { } transActor)
                        {
                            LogHipLegGaps(world, ts, $"transition-{transModel}");
                            yield return CaptureSingleActor(host, world, ts, transActor, $"{_prefix}-transition-x2-{transModel}-body.png", "transition");
                        }
                    }
                }
                prevYunaLow = yunaLow;
                prevRikkuLow = rikkuLow;

                string sig = $"Y{yuna.Hp}R{rikku.Hp}:{s.Menus.BattleWindow}:{s.Menus.BattleDepth}:{s.Menus.BattleTarget.Open}:{data.View.ActingActor}:{s.Messages.Count}";
                if (sig != lastSig) { lastSig = sig; progressAt = now; }
                if (now - progressAt > 15.0)
                {
                    Finish(false, $"low-HP setup stalled 15 s ({sig}, hits={hits})");
                    yield break;
                }
                if (s.Messages.Count > 0)
                {
                    if (now >= nextTap) { host.Tap(ConfirmKey); nextTap = now + 0.25; }
                    continue;
                }
                if (s.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                {
                    if (targetOpenAt < 0) { targetOpenAt = now; continue; }
                    if (victim >= 0 && now - targetOpenAt > 0.25 && now - aimedAt > 1.5)
                    {
                        aimedAt = now;
                        hits++;
                        Debug.Log($"ffx low-hp: hit #{hits} -> battler {victim} (Yuna {yuna.Hp}/{yuna.MaxHp}, Rikku {rikku.Hp}/{rikku.MaxHp})");
                        data.PickTarget?.Invoke(victim, true);
                    }
                    continue;
                }
                targetOpenAt = -1;
                aimedAt = -10;
                if (s.Menus.BattleWindow == 0 || s.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen)
                    continue;
                if (yunaLow && rikkuLow)
                {
                    Debug.Log($"ffx low-hp: reached low HP after {hits} hit(s): Yuna={yuna.Hp}/{yuna.MaxHp}, Rikku={rikku.Hp}/{rikku.MaxHp}");
                    break;
                }
                if (hits > 40)
                {
                    Finish(false, $"exceeded 40 hits reaching low HP (Yuna={yuna.Hp}/{yuna.MaxHp}, Rikku={rikku.Hp}/{rikku.MaxHp})");
                    yield break;
                }
                int actor = data.View.List.Actor;
                // Prefer hitting whichever of Yuna/Rikku still needs damage and is not the current actor.
                // FFX refuses self-targeting with Attack, so if only the current actor needs damage, hit a living foe to pass the turn.
                victim = -1;
                if (!yunaLow && actor != 1) victim = 1;
                else if (!rikkuLow && actor != 6) victim = 6;
                else
                {
                    foreach (var b in s.Battlers)
                    {
                        if (b.Exists && !b.Dead && b.Index >= 20) { victim = b.Index; break; }
                    }
                }
                if (now >= nextTap)
                {
                    if (ui.Battle.Commands.Cursor > 0) host.Tap(CommandList.Up);
                    else host.Tap(ConfirmKey);
                    nextTap = now + 0.25;
                }
            }

            // Let both settle into their low-HP weak idle pose.
            double settleEnd = Time.realtimeSinceStartupAsDouble + 1.2;
            while (Time.realtimeSinceStartupAsDouble < settleEnd) yield return null;

            LogHipLegGaps(world, host.View.Current, "lowhp-x2");

            // 3. Optional cost measurement (main-thread work minus waits + render thread, mean + p95) with swap on at low HP.
            if (_costSeconds > 0f)
            {
                yield return MeasureCostWindow(_costSeconds, $"{_prefix}-lowhp-x2");
            }

            // 4. Optional 60 fps clip showing both Yuna and Rikku animating in low-HP idle (split half Yuna, half Rikku, or wide pair).
            if (_clipDir.Length > 0 && host.View.Current is { } clipSnap)
            {
                Directory.CreateDirectory(_clipDir);
                HideUiForCloseups(true);
                yield return null;
                var yunaAct = FindActor(clipSnap, "c002");
                var rikkuAct = FindActor(clipSnap, "c007");
                int half = _clipFrames / 2;
                var clip = new UI.Battle.Overdrive.FrameClip(Path.GetFullPath(_clipDir), _clipFrames);
                uint lastClipUpd = 0;
                Vector3 lastPelvisPos = Vector3.zero;
                Quaternion lastPelvisRot = Quaternion.identity;
                int sameUpdateFrames = 0, sameUpdateBlended = 0;
                for (int fi = 0; fi < _clipFrames; fi++)
                {
                    var curSnap = host.View.Current ?? clipSnap;
                    var focus = fi < half ? FindActor(curSnap, "c002") ?? yunaAct : FindActor(curSnap, "c007") ?? rikkuAct;
                    if (focus != null && ComputeCamera(focus, world, "body", 0f, out var cFrom, out var cAt, out float cFov))
                    {
                        world.CloseUpFov = cFov;
                        world.CloseUp = (cFrom, cAt);
                    }
                    yield return new WaitForEndOfFrame();
                    uint curUpd = host.View.Current?.Update ?? 0u;
                    if (focus != null && world.RigView(focus.Slot)?.Bone(CanonicalRig.Pelvis) is { } pBone)
                    {
                        if (fi > 0 && fi != half && curUpd == lastClipUpd)
                        {
                            sameUpdateFrames++;
                            if (Vector3.Distance(pBone.position, lastPelvisPos) > 1e-5f
                                || Quaternion.Angle(pBone.rotation, lastPelvisRot) > 1e-3f)
                                sameUpdateBlended++;
                        }
                        lastClipUpd = curUpd;
                        lastPelvisPos = pBone.position;
                        lastPelvisRot = pBone.rotation;
                    }
                    clip.Frame(curUpd);
                }
                world.CloseUp = null;
                world.CloseUpFov = 30f;
                HideUiForCloseups(false);
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                clip.Close();
                Debug.Log($"ffx low-hp: clip saved {_clipDir} frames={clip.Frames} skipped={clip.Skipped} intraUpdateFrames={sameUpdateFrames} intraUpdateBlended={sameUpdateBlended}");
            }

            // 5. Capture low-HP FFX-2 shots (full + Yuna/Rikku body close-ups).
            yield return CaptureActorBodies(host, world, $"{_prefix}-lowhp-x2", captureFull: true);

            // 6. Live-toggle FFX-2 OFF and capture low-HP FFX controls at the same low-HP battle state.
            ModelDetailSettings.OverrideX2ForTest("", "", false);
            double swapWait = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < swapWait && host.View.Current is { } swSnap)
            {
                var yA = FindActor(swSnap, "c002");
                var rA = FindActor(swSnap, "c007");
                if (yA != null && rA != null
                    && string.Equals(world.VisualModelName(yA.Slot), "c002", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(world.VisualModelName(rA.Slot), "c007", StringComparison.OrdinalIgnoreCase)
                    && world.ModelsPending == 0)
                    break;
                yield return null;
            }
            for (int f = 0; f < 6; f++) yield return null;
            LogHipLegGaps(world, host.View.Current, "lowhp-ffx");
            yield return CaptureActorBodies(host, world, $"{_prefix}-lowhp-ffx", captureFull: false);
            ModelDetailSettings.OverrideX2ForTest(null, null, null);

            // 7. Review B316 (--md-extra-poses): re-enable FFX-2, KO Rikku (battler 6) for KO pose, then finish foes for Victory pose.
            if (_extraPoses)
            {
                double x2Back = Time.realtimeSinceStartupAsDouble + 10.0;
                while (Time.realtimeSinceStartupAsDouble < x2Back && host.View.Current is { } swBack)
                {
                    var yA = FindActor(swBack, "c002");
                    var rA = FindActor(swBack, "c007");
                    if (yA != null && rA != null
                        && string.Equals(world.VisualModelName(yA.Slot), "x2_c001", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(world.VisualModelName(rA.Slot), "x2_c026", StringComparison.OrdinalIgnoreCase)
                        && world.ModelsPending == 0)
                        break;
                    yield return null;
                }
                bool capturedKo = false;
                bool capturedVictory = false;
                double extraDeadline = Time.realtimeSinceStartupAsDouble + 75.0;
                double extraNextTap = 0;
                double extraTargetOpenAt = -1;
                double extraAimedAt = -10;
                int extraVictim = -1;
                while (Time.realtimeSinceStartupAsDouble < extraDeadline)
                {
                    yield return null;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (host.View.Current is not { } es) continue;
                    if (!es.World.Battle && !es.Menus.BattleEnd.Open) break;
                    if (es.Menus.BattleEnd.Open)
                    {
                        if (!capturedVictory)
                        {
                            capturedVictory = true;
                            for (int vf = 0; vf < 12; vf++) yield return null;
                            LogHipLegGaps(world, host.View.Current, "victory-x2");
                            if (_shotDir.Length > 0)
                            {
                                world.CloseUp = null;
                                yield return new WaitForEndOfFrame();
                                yield return SavePng(Path.Combine(Path.GetFullPath(_shotDir), $"{_prefix}-victory-x2-full.png"));
                                if (host.View.Current is { } vs && FindActor(vs, "c002") is { } vy)
                                    yield return CaptureSingleActor(host, world, vs, vy, $"{_prefix}-victory-x2-c002-body.png", "victory");
                            }
                        }
                        break;
                    }
                    Battler? rB = FindBattler(es, 6);
                    if (!capturedKo && rB != null && rB.Dead)
                    {
                        capturedKo = true;
                        double koSettle = now + 1.0;
                        while (Time.realtimeSinceStartupAsDouble < koSettle) yield return null;
                        if (host.View.Current is { } ks && FindActor(ks, "c007") is { } kr)
                        {
                            LogHipLegGaps(world, ks, "ko-x2");
                            yield return CaptureSingleActor(host, world, ks, kr, $"{_prefix}-ko-x2-c007-body.png", "ko");
                        }
                    }
                    if (es.Messages.Count > 0)
                    {
                        if (now >= extraNextTap) { host.Tap(ConfirmKey); extraNextTap = now + 0.25; }
                        continue;
                    }
                    if (es.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                    {
                        if (extraTargetOpenAt < 0) { extraTargetOpenAt = now; continue; }
                        if (extraVictim >= 0 && now - extraTargetOpenAt > 0.25 && now - extraAimedAt > 1.5)
                        {
                            extraAimedAt = now;
                            data.PickTarget?.Invoke(extraVictim, true);
                        }
                        continue;
                    }
                    extraTargetOpenAt = -1;
                    extraAimedAt = -10;
                    if (es.Menus.BattleWindow == 0 || es.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen)
                        continue;
                    int actor = data.View.List.Actor;
                    extraVictim = -1;
                    if (!capturedKo && rB != null && !rB.Dead && actor != 6)
                        extraVictim = 6;
                    else
                    {
                        foreach (var b in es.Battlers)
                            if (b.Exists && !b.Dead && b.Index >= 20) { extraVictim = b.Index; break; }
                    }
                    if (now >= extraNextTap)
                    {
                        if (ui.Battle.Commands.Cursor > 0) host.Tap(CommandList.Up);
                        else host.Tap(ConfirmKey);
                        extraNextTap = now + 0.25;
                    }
                }
                Debug.Log($"ffx low-hp extra poses: attack={capturedAttack} transition={capturedTransition} ko={capturedKo} victory={capturedVictory}");
            }

            Finish(true, $"low-HP battle verification complete (prefix {_prefix}, hits={hits})");
        }

        private IEnumerator VictoryBattleSequence(GameHost host, StateView3D world)
        {
            if (_shotDir.Length > 0) Directory.CreateDirectory(_shotDir);
            var ui = UI.Ui.Instance;
            var data = BattleData.Shared;
            if (ui?.Battle == null || data == null)
            {
                Finish(false, "battle UI or BattleData unavailable for --md-victory");
                yield break;
            }
            const int ConfirmKey = 0x1c;
            double deadline = Time.realtimeSinceStartupAsDouble + 60.0;
            double nextTap = 0, targetOpenAt = -1, aimedAt = -10;
            bool sawLivingEnemy = false;
            bool captured = false, idleShot = false;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.View.Current is not { } es) continue;
                if (!es.World.Battle && !es.Menus.BattleEnd.Open) break;
                int enemyTarget = -1;
                foreach (var b in es.Battlers)
                    if (b.Exists && !b.Dead && b.Index >= 20) { enemyTarget = b.Index; sawLivingEnemy = true; break; }
                if (sawLivingEnemy && enemyTarget < 0 && !captured)
                {
                    captured = true;
                    // Wait for the 3D victory pose to begin before BattleEnd fades in.
                    double settle = now + 2.2;
                    while (Time.realtimeSinceStartupAsDouble < settle)
                    {
                        yield return null;
                        if (host.View.Current is { } cs && cs.Menus.BattleEnd.Open) break;
                    }
                    LogHipLegGaps(world, host.View.Current, "victory-x2");
                    if (_shotDir.Length > 0 && host.View.Current is { } vs)
                    {
                        world.CloseUp = null;
                        yield return new WaitForEndOfFrame();
                        yield return SavePng(Path.Combine(Path.GetFullPath(_shotDir), $"{_prefix}-victory-x2-full.png"));
                        yield return CaptureViews(host, world, vs, "victory-x2", "victory");
                    }
                    break;
                }
                if (es.Messages.Count > 0)
                {
                    if (now >= nextTap) { host.Tap(ConfirmKey); nextTap = now + 0.25; }
                    continue;
                }
                if (es.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                {
                    if (targetOpenAt < 0) { targetOpenAt = now; continue; }
                    if (enemyTarget >= 0 && now - targetOpenAt > 0.2 && now - aimedAt > 1.2)
                    {
                        aimedAt = now;
                        data.PickTarget?.Invoke(enemyTarget, true);
                    }
                    continue;
                }
                targetOpenAt = -1;
                aimedAt = -10;
                if (es.Menus.BattleWindow == 0 || es.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen)
                    continue;
                if (!idleShot && _shotDir.Length > 0)
                {
                    // Lane B482: the battle stance with weapons in hand, before the first command.
                    idleShot = true;
                    yield return CaptureViews(host, world, es, "idle", "idle");
                    continue;
                }
                if (now >= nextTap)
                {
                    if (ui.Battle.Commands.Cursor > 0) host.Tap(CommandList.Up);
                    else host.Tap(ConfirmKey);
                    nextTap = now + 0.25;
                }
            }
            Finish(captured, captured ? $"victory pose captured (prefix {_prefix})" : "did not reach victory pose");
        }

        /// <summary>
        /// Lane B482: every requested close view (not "full") of each --md-actors actor found in battle, named
        /// <c>{prefix}-{tag}-{actor}-{view}.png</c>.
        /// </summary>
        private IEnumerator CaptureViews(GameHost host, StateView3D world, Snapshot snap, string tag, string label)
        {
            var models = _actorFilter.Length > 0 ? _actorFilter : new[] { "c002", "c007" };
            foreach (var model in models)
            {
                if (FindActor(snap, model) is not { } a) continue;
                foreach (var v in _views)
                {
                    if (v == "full") continue;
                    yield return CaptureSingleActor(host, world, snap, a, $"{_prefix}-{tag}-{model}-{v}.png", label, v);
                }
            }
        }

        private IEnumerator CaptureSingleActor(GameHost host, StateView3D world, Snapshot snap, Actor actor, string fileName, string label,
            string view = "body")
        {
            if (_shotDir.Length == 0) yield break;
            bool paused = host.Game != null && host.Game.SetPaused(true);
            for (int i = 0; i < 2; i++) yield return null;
            HideUiForCloseups(true);
            if (ComputeCamera(actor, world, view, 0f, out var from, out var at, out float fov))
            {
                world.CloseUpFov = fov;
                world.CloseUp = (from, at);
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                string path = Path.Combine(Path.GetFullPath(_shotDir), fileName);
                yield return SavePng(path);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx low-hp: shot {0} ({1}) actor={2} visual={3} update={4} mot=0x{5:x}@{6:F2}",
                    fileName, label, actor.Model, world.VisualModelName(actor.Slot) ?? actor.Model,
                    snap.Update, actor.Motion, actor.MotionFrame));
            }
            world.CloseUp = null;
            world.CloseUpFov = 30f;
            HideUiForCloseups(false);
            if (paused) host.Game?.SetPaused(false);
            yield return null;
        }

        private static Battler? FindBattler(Snapshot s, int index)
        {
            foreach (var b in s.Battlers)
                if (b.Index == index && b.Exists) return b;
            return null;
        }

        private IEnumerator CaptureActorBodies(GameHost host, StateView3D world, string tag, bool captureFull)
        {
            bool paused = host.Game != null && host.Game.SetPaused(true);
            for (int i = 0; i < 4; i++) yield return null;
            var snap = host.View.Current;
            if (snap == null)
            {
                if (paused) host.Game?.SetPaused(false);
                yield break;
            }
            if (captureFull && _shotDir.Length > 0)
            {
                world.CloseUp = null;
                yield return null;
                yield return new WaitForEndOfFrame();
                yield return SavePng(Path.Combine(Path.GetFullPath(_shotDir), $"{tag}-full.png"));
            }
            HideUiForCloseups(true);
            yield return null;
            foreach (var a in CollectTargets(snap, world))
            {
                if (!ComputeCamera(a, world, "body", 0f, out var from, out var at, out float fov)) continue;
                world.CloseUpFov = fov;
                world.CloseUp = (from, at);
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                if (_shotDir.Length > 0)
                {
                    string path = Path.Combine(Path.GetFullPath(_shotDir), $"{tag}-{a.Model}-body.png");
                    yield return SavePng(path);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx low-hp: shot {0} actor={1} visual={2} update={3} mot=0x{4:x}@{5:F2}",
                        Path.GetFileName(path), a.Model, world.VisualModelName(a.Slot) ?? a.Model,
                        snap.Update, a.Motion, a.MotionFrame));
                }
            }
            world.CloseUp = null;
            world.CloseUpFov = 30f;
            HideUiForCloseups(false);
            if (paused) host.Game?.SetPaused(false);
            yield return null;
        }

        private static void LogHipLegGaps(StateView3D world, Snapshot? snap, string tag)
        {
            if (snap == null) return;
            foreach (var model in new[] { "c002", "c007" })
            {
                var a = FindActor(snap, model);
                if (a == null) continue;
                var rv = world.RigView(a.Slot);
                var hips = rv?.Bone(CanonicalRig.Hips);
                var lLeg = rv?.Bone(CanonicalRig.LeftUpperLeg);
                var rLeg = rv?.Bone(CanonicalRig.RightUpperLeg);
                float dL = hips != null && lLeg != null ? Vector3.Distance(hips.position, lLeg.position) : -1f;
                float dR = hips != null && rLeg != null ? Vector3.Distance(hips.position, rLeg.position) : -1f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx low-hp: pose {0} actor={1} visual={2} mot=0x{3:x}@{4:F1} hipsToL={5:F3} hipsToR={6:F3}",
                    tag, a.Model, world.VisualModelName(a.Slot) ?? a.Model, a.Motion, a.MotionFrame, dL, dR));
            }
        }

        private static IEnumerator MeasureCostWindow(float seconds, string tag)
        {
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Render Thread", 1);
            using var recGfxWait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 1);
            using var recPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time", 1);
            using var recFpsWait = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS", 1);
            var mainWork = new BenchSeries(4096);
            var renderWork = new BenchSeries(4096);
            var frameGap = new BenchSeries(4096);
            // Warm up 15 frames
            for (int i = 0; i < 15; i++) yield return null;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                yield return null;
                double m = recMain.Valid && recMain.LastValue > 0 ? recMain.LastValue * 1e-6 : -1.0;
                double wg = recGfxWait.Valid && recGfxWait.LastValue > 0 ? recGfxWait.LastValue * 1e-6 : 0.0;
                double wp = recPresent.Valid && recPresent.LastValue > 0 ? recPresent.LastValue * 1e-6 : 0.0;
                double wf = recFpsWait.Valid && recFpsWait.LastValue > 0 ? recFpsWait.LastValue * 1e-6 : 0.0;
                if (m > 0) mainWork.Add(Math.Max(0.0, m - (Math.Max(wg, wp) + wf)));
                if (recRender.Valid && recRender.LastValue > 0) renderWork.Add(recRender.LastValue * 1e-6);
                frameGap.Add(Time.unscaledDeltaTime * 1000.0);
            }
            var mw = mainWork.Dist();
            var rw = renderWork.Dist();
            var fg = frameGap.Dist();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx low-hp cost: {0} frames={1} mainWork mean={2:F3}ms p95={3:F3}ms | render mean={4:F3}ms p95={5:F3}ms | gap mean={6:F3}ms ({7}x{8} {9})",
                tag, mw.samples, mw.mean, mw.p95, rw.mean, rw.p95, fg.mean, Screen.width, Screen.height, SystemInfo.graphicsDeviceType));
        }

        private IEnumerator SavePng(string path)
        {
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            int w = rt.width, h = rt.height;
            bool done = false;
            byte[]? pngBytes = null;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (!request.hasError)
                {
                    var raw = request.GetData<byte>();
                    var pixels = new byte[w * h * 4];
                    if (SystemInfo.graphicsUVStartsAtTop)
                    {
                        int stride = w * 4;
                        for (int y = 0; y < h; y++)
                            NativeArray<byte>.Copy(raw, (h - 1 - y) * stride, pixels, y * stride, stride);
                    }
                    else
                    {
                        raw.CopyTo(pixels);
                    }
                    using var nat = new NativeArray<byte>(pixels, Allocator.Temp);
                    using var png = ImageConversion.EncodeNativeArrayToPNG(nat, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h);
                    pngBytes = png.ToArray();
                }
                done = true;
            });
            for (int wait = 0; wait < 300 && !done; wait++) yield return null;
            if (pngBytes != null) File.WriteAllBytes(path, pngBytes);
            else ScreenCapture.CaptureScreenshot(path);
        }

        private bool ComputeCamera(Actor a, StateView3D world, string viewName, float orbitDeg, out Vector3 from, out Vector3 at, out float fov)
        {
            from = default; at = default; fov = 26f;
            var root = GameStateView.FieldTransform(a.World);
            Vector3 facing = -(root.Rotation * Vector3.forward);
            facing.y = 0f;
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.forward;
            facing.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, facing).normalized;

            bool hasAnchors = Anchors.TryGetValue(a.Model, out var rig);
            Vector3 BoneWorld(int elem) =>
                elem >= 0 && elem < a.Bones.Count ? GameStateView.BonePoint(a.World, a.Bones[elem].Matrix) : root.Origin + Vector3.up * 10f;

            Vector3 HandCenter(int[] elems)
            {
                Vector3 sum = Vector3.zero;
                int cnt = 0;
                for (int i = 0; i < elems.Length; i++)
                {
                    if (elems[i] >= 0 && elems[i] < a.Bones.Count)
                    {
                        sum += GameStateView.BonePoint(a.World, a.Bones[elems[i]].Matrix);
                        cnt++;
                    }
                }
                return cnt > 0 ? sum / cnt : root.Origin + Vector3.up * 9f;
            }

            Vector3 chestPos = hasAnchors ? BoneWorld(rig.Chest) : root.Origin + Vector3.up * 11f;
            Vector3 dir;
            float dist;
            switch (viewName.ToLowerInvariant())
            {
                case "hand-l":
                {
                    at = hasAnchors ? HandCenter(rig.LeftHand) : root.Origin + Vector3.up * 9f - right * 2.5f;
                    float side = Vector3.Dot(at - chestPos, right) >= 0f ? 1f : -1f;
                    dir = (facing * 0.80f + right * (side * 0.56f) + Vector3.up * 0.20f).normalized;
                    dist = _handDist;
                    fov = 22f;
                    break;
                }
                case "hand-r":
                {
                    at = hasAnchors ? HandCenter(rig.RightHand) : root.Origin + Vector3.up * 9f + right * 2.5f;
                    float side = Vector3.Dot(at - chestPos, right) >= 0f ? 1f : -1f;
                    dir = (facing * 0.80f + right * (side * 0.56f) + Vector3.up * 0.20f).normalized;
                    dist = _handDist;
                    fov = 22f;
                    break;
                }
                case "face":
                    at = hasAnchors ? BoneWorld(rig.Head) + Vector3.up * 0.85f : root.Origin + Vector3.up * 15.2f;
                    dir = (facing * 0.94f + right * 0.28f + Vector3.up * 0.08f).normalized;
                    dist = _faceDist;
                    fov = 25f;
                    break;
                case "feet":
                    // Lane B438: low and level at the actor's floor, so a sole above (or in) the ground shows
                    at = root.Origin + Vector3.up * 0.9f;
                    dir = (facing * 0.96f + right * 0.28f + Vector3.up * 0.015f).normalized;
                    dist = 14f;
                    fov = 24f;
                    break;
                case "body":
                    at = hasAnchors ? 0.5f * (BoneWorld(rig.Chest) + BoneWorld(rig.Pelvis)) + Vector3.up * 0.5f : root.Origin + Vector3.up * 9f;
                    dir = (facing * 0.95f + right * 0.25f + Vector3.up * 0.12f).normalized;
                    dist = _bodyDist;
                    fov = 32f;
                    break;
                default:
                    return false;
            }

            float totalOrbit = orbitDeg + _yawOffsetDeg;
            if (Mathf.Abs(totalOrbit) > 0.01f)
                dir = (Quaternion.AngleAxis(totalOrbit, Vector3.up) * dir).normalized;

            from = at + dir * dist;
            return true;
        }

        private void LogDiagnostics(StateView3D world, Snapshot s, bool inBattle)
        {
            var cloth = EffectsRuntime.Instance?.Cloth;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx model-detail: diag prefix={0} level={1} battle={2} update={3} highDetail={4} smooth={5} poseMs={6:F3}",
                _prefix, s.World.Level, inBattle, s.Update,
                ModelDetailSettings.HighDetailFieldEnabled, ModelDetailSettings.SmoothHandsEnabled, world.PoseMs));

            var sb = new StringBuilder();
            foreach (var a in s.Actors)
            {
                if (!GameStateView.Drawn(a) || a.Model.Length == 0) continue;
                var inst = world.ActorModel(a.Slot);
                if (inst == null) continue;
                int verts = 0, tris = 0;
                foreach (var p in inst.Parts)
                {
                    Mesh? active = p.Renderer is SkinnedMeshRenderer smr ? smr.sharedMesh : p.Mesh;
                    if (active != null)
                    {
                        verts += active.vertexCount;
                        for (int k = 0; k < active.subMeshCount; k++)
                            tris += (int)(active.GetIndexCount(k) / 3);
                    }
                }
                sb.Clear();
                sb.Append($"ffx model-detail: actor {a.Model}#{a.Slot} visual={world.VisualModelName(a.Slot) ?? a.Model} ");
                sb.Append($"verts={verts} tris={tris} ");
                if (world.MeasureSize(a) is { } sz)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "sizeRatio={0:F3}({1}b) ", sz.Ratio, sz.Bones));
                if (cloth != null)
                {
                    sb.Append("cloth=(");
                    cloth.Describe(a.Slot, inst, sb, false);
                    sb.Append(") ");
                }
                // Lane B438: the drawn mesh's lowest point against the character's node (its floor), so a swap whose
                // feet float or sink shows as a gap (the game's own model is the reference).
                string visual = world.VisualModelName(a.Slot) ?? a.Model;
                var rigMap = world.Library != null ? RigMaps.For(visual, world.Library.Path("chr", visual, quiet: true)) : null;
                if (inst.Root.transform.parent is { } nodeT && SoleGap(inst, nodeT, rigMap, out float gap, out int soleVerts))
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "soleGap={0:F3}({1}v) ", gap, soleVerts));
                Debug.Log(sb.ToString());
            }
        }

        /// <summary>Lane B438: how far the soles float (+) or sink (-) as drawn now: the lowest vertex hung mainly on a
        /// foot or toe bone (or one under them: a heel, a shoe) of the shown model's rig map, above the character's node
        /// (its floor) in node units. Cloth, a train or a tail reaching the floor is not a sole.</summary>
        private static bool SoleGap(ClassicLibrary.Instance inst, Transform node, RigMap? map, out float gap, out int count)
        {
            gap = float.MaxValue;
            count = 0;
            if (map == null) return false;
            var feet = new HashSet<int>();
            foreach (var b in map.Bones)
                if (b.Name is CanonicalRig.LeftFoot or CanonicalRig.RightFoot or CanonicalRig.LeftToes or CanonicalRig.RightToes)
                    feet.Add(b.Element);
            if (feet.Count == 0) return false;
            float unit = Mathf.Max(1e-6f, node.lossyScale.y);
            var baked = new Mesh();
            var verts = new List<Vector3>();
            try
            {
                foreach (var p in inst.Parts)
                {
                    if (p.Renderer is not SkinnedMeshRenderer smr || !smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                    var mesh = smr.sharedMesh;
                    if (mesh == null) continue;
                    var bones = smr.bones;
                    var onFoot = new bool[bones.Length];
                    for (int i = 0; i < bones.Length; i++)
                        for (var t = bones[i]; t != null && t != inst.Root.transform; t = t.parent)
                            if (StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int e) && feet.Contains(e)) { onFoot[i] = true; break; }
                    var weights = mesh.boneWeights;
                    if (weights.Length != mesh.vertexCount) continue;
                    smr.BakeMesh(baked, true);
                    baked.GetVertices(verts);
                    // a mesh baked with its scale is in the renderer's unscaled frame
                    var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    for (int v = 0; v < verts.Count && v < weights.Length; v++)
                    {
                        int bi = weights[v].boneIndex0;
                        if (weights[v].weight0 < 0.5f || bi < 0 || bi >= onFoot.Length || !onFoot[bi]) continue;
                        count++;
                        gap = Mathf.Min(gap, (m.MultiplyPoint3x4(verts[v]).y - node.position.y) / unit);
                    }
                }
            }
            finally { UnityEngine.Object.Destroy(baked); }
            return count > 0;
        }

        private List<Actor> CollectTargets(Snapshot s, StateView3D world)
        {
            var list = new List<Actor>();
            if (_actorFilter.Length > 0)
            {
                foreach (var model in _actorFilter)
                {
                    var a = FindActor(s, model);
                    if (a != null && world.ActorModel(a.Slot) != null) list.Add(a);
                }
            }
            else
            {
                foreach (var a in s.Actors)
                {
                    if (GameStateView.Drawn(a) && Anchors.ContainsKey(a.Model) && world.ActorModel(a.Slot) != null)
                        list.Add(a);
                }
            }
            return list;
        }

        private static Actor? FindActor(Snapshot s, string gameModel)
        {
            foreach (var a in s.Actors)
                if (GameStateView.Drawn(a) && string.Equals(a.Model, gameModel, StringComparison.OrdinalIgnoreCase))
                    return a;
            return null;
        }

        private bool HasView(string name)
        {
            foreach (var v in _views)
                if (v.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void HideUiForCloseups(bool hide)
        {
            if (hide)
            {
                _hiddenUi.Clear();
                void HideAll<T>() where T : Behaviour
                {
                    foreach (var b in FindObjectsByType<T>(FindObjectsSortMode.None))
                        if (b.enabled) { b.enabled = false; _hiddenUi.Add(b); }
                }
                HideAll<StateOverlay>();
                HideAll<FpsOverlay>();
                HideAll<UIDocument>();
                HideAll<Canvas>();
            }
            else
            {
                foreach (var b in _hiddenUi) if (b != null) b.enabled = true;
                _hiddenUi.Clear();
            }
        }

        private void Finish(bool pass, string why)
        {
            _finished = true;
            Debug.Log($"ffx selftest model-detail: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
