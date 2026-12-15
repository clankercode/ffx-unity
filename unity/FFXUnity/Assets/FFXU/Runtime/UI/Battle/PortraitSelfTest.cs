#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Api;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28's avatar check: <c>--selftest-portraits --devsave=7 --battle=F,G,N --portrait-shots=DIR</c> starts that
    /// battle, waits for the command window and for every avatar, then saves each battler's avatar as the bar shows it
    /// (its slot, cut to the disc, at the large size) as <c>DIR/F-G-N-INDEX-NAME.png</c> (a relative DIR is under the data folder), the whole avatar texture, and
    /// a picture of the screen. It logs each avatar's framing (<see cref="BattlePortraits.Describe"/>) and how much of
    /// its disc the model fills. No command is given: the battle is left as it starts. Fails within 5 s once the battle
    /// stops progressing towards its first command window, and when any shown battler has no picture.
    /// <c>--portrait-large</c> draws every slot at the large size (the bar shows them so).
    /// <c>--battle=here</c> takes the battle the save starts in (a <c>--loadpack</c> save made just before one).
    /// <c>--portrait-summon[=N]</c> (with <c>--party=HEX</c> putting Yuna in the battle) first has her summon her first
    /// aeon (or the list's Nth, from 0), as the pose check does, and saves the pictures once the aeon's command window is open.
    /// <c>--portrait-clip=DIR</c> keeps every drawn frame (capped at 60 fps) from the battle's start to 2 s after the
    /// pictures as JPEGs, with each frame's update and real time in <c>DIR/frames.csv</c> (encode with
    /// <c>ffmpeg -framerate 60</c>; flip the rows when its first line says they are read bottom first).
    /// </summary>
    internal sealed class PortraitSelfTest : MonoBehaviour
    {
        private int _phase, _frame;
        private int _jumpMap = -1, _jumpEntrance;
        private bool _jumpRequested, _captureTarget;
        private double _started, _entered, _readySince = -1, _aeonSeenAt = -1, _aeonMenuSince = -1, _progressAt;
        private uint _lastUpdate;
        private string _dir = "", _label = "";
        private bool _finish, _summon;
        private int _aeon;
        private const int Confirm = 0x1c, Up = 0xc8, Down = 0xd0;
        private string _menuSeen = "";
        private double _nextTap;
        private uint _tapAt;
        private const int ClipFrames = 1500;
        private string? _clipDir;
        private System.IO.StreamWriter? _csv;
        private int _clipFrame, _clipPending, _clipTail = -1;
        private int _seqFrames;
        private string _seqActor = "lulu";
        /// <summary>Lane B402 (<c>--portrait-until=NAME</c>): the pictures wait for a battler of this name in the turn
        /// bar (one who joins later, the Mimic), the party attacking meanwhile.</summary>
        private string? _until;
        private double _costSeconds;
        private float _uiScale;
        private bool _uiScaleApplied;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-portraits")) return;
            new GameObject("Portrait check").AddComponent<PortraitSelfTest>();
        }

        private void Awake()
        {
            // a relative folder is under the data folder (where a box run's files are fetched from)
            string dir = GameSettings.Arg("portrait-shots") ?? "portraits";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _label = (GameSettings.Arg("battle") ?? "3,0,0").Replace(',', '-');
            _summon = GameSettings.Flag("portrait-summon") || GameSettings.Arg("portrait-summon") != null;
            _aeon = int.TryParse(GameSettings.Arg("portrait-summon"), out int aeon) ? Math.Max(0, aeon) : 0;
            _captureTarget = GameSettings.Flag("portrait-target");
            if (GameSettings.Arg("portrait-map-jump") is { Length: > 0 } jumpArg)
            {
                var jp = jumpArg.Split(',');
                if (jp.Length == 2 && int.TryParse(jp[0], out int jm) && int.TryParse(jp[1], out int je))
                { _jumpMap = jm; _jumpEntrance = je; }
            }
            _started = Time.realtimeSinceStartupAsDouble;
            BattlePortraits.ToneLog = Debug.Log;
            BattlePortraits.CropLog = Debug.Log;
            BattlePortraits.AllLarge = GameSettings.Flag("portrait-large");
            _seqFrames = GameSettings.Int("portrait-frames", 0);
            if (_seqFrames > 0) BattlePortraits.KeepDiagnostics = true;
            if (GameSettings.Arg("portrait-actor") is { Length: > 0 } actor) _seqActor = actor;
            if (GameSettings.Arg("portrait-until") is { Length: > 0 } until) _until = until;
            if (double.TryParse(GameSettings.Arg("portrait-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out double costS) && costS > 0)
                _costSeconds = costS;
            if (float.TryParse(GameSettings.Arg("portrait-ui-scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out float uiScale) && uiScale > 0)
                _uiScale = FFXU.Runtime.UI.InterfaceScale.Clamp(uiScale); // lane B280: 5%-162%
            if (GameSettings.Arg("portrait-clip") is { } clip)
            {
                _clipDir = Path.IsPathRooted(clip) ? clip : Path.Combine(Paths.Data, clip);
                Directory.CreateDirectory(_clipDir);
                _csv = new StreamWriter(Path.Combine(_clipDir, "frames.csv")) { AutoFlush = true };
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("frame,update,real_time_s");
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                StartCoroutine(Clip());
            }
        }

        /// <summary>
        /// <c>--portrait-clip</c>: from the battle's request on, every drawn frame read back without waiting for the GPU
        /// and written on a worker thread, so the capture does not slow what it captures.
        /// </summary>
        private IEnumerator Clip()
        {
            var end = new WaitForEndOfFrame();
            while (_clipFrame < ClipFrames && _clipTail != 0)
            {
                yield return end;
                // the settings may set their own frame cap once the game is up: the clip's pace wins
                if (Application.targetFrameRate != 60) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
                if (_phase < 1 || GameHost.Instance?.View.Current is not { } s) continue;
                if (_clipTail > 0) _clipTail--;
                if (_clipPending > 24) { _csv!.WriteLine($"skipped,{s.Update},{Time.realtimeSinceStartupAsDouble:F4}"); continue; }
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_clipDir!, $"{_clipFrame:0000}.jpg");
                _csv!.WriteLine($"{_clipFrame},{s.Update},{Time.realtimeSinceStartupAsDouble:F4}");
                _clipFrame++;
                System.Threading.Interlocked.Increment(ref _clipPending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _clipPending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _clipPending); }
                    });
                });
            }
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (_uiScale > 0 && !_uiScaleApplied) { _uiScaleApplied = true; ui.SetScale(_uiScale); }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 150)) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            // the game must move on while the check waits for it (a stuck battle fails in 5 s, not at the timeout)
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (_progressAt > 0 && now - _progressAt > 5) { Finish(false, $"the game stopped at update {s.Update} in phase {_phase}"); return; }
            var data = BattleData.Shared;
            switch (_phase)
            {
                // a save that starts in a battle (the owner's save before Klikk): that battle, as it is
                case 0 when s.World.Battle && GameSettings.Arg("battle") == "here" && _frame > 30:
                    _phase = 1; _entered = now; break;
                case 0 when FieldReady(s, now) && _frame > 30 && GameSettings.Arg("battle") != "here":
                    if (_jumpMap >= 0 && s.World.Map != _jumpMap)
                    {
                        if (!_jumpRequested)
                        {
                            _jumpRequested = true;
                            if (!host.Game.RequestMapJump(_jumpMap, _jumpEntrance))
                            { Finish(false, $"cannot jump to map {_jumpMap}: {host.Game.LastError}"); break; }
                        }
                        break;
                    }
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (!host.Game.SetBattleParty(bytes)) { Finish(false, "--party not written"); break; }
                    }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    _phase = 1; _entered = now; break;
                // the first command window, the bar settled, every avatar drawn (or 20 s for the slow ones)
                case 1 when s.World.Battle && WorldReady(s) && ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                    && now - _entered > 2.5 && (hud.Portraits.Pending == 0 && hud.Portraits.Toning == 0 || now - _entered > 20)
                    && (!_summon || AeonSettled(s, data, hud, now)) && (_until == null || Joined(s, data, hud)):
                    _phase = 2; _entered = now;
                    StartCoroutine(Save(s, hud, data));
                    break;
                // --portrait-until: until the battler joins, each turn attacks its first target (Confirm, Confirm)
                case 1 when _until != null && s.World.Battle && s.Messages.Count == 0 && now >= _nextTap
                    && unchecked(s.Update - _tapAt) >= 10 && (s.Menus.BattleTarget.Open || s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0)
                    && data.View.ActingActor == BattleView.NoActor && !Joined(s, data, hud):
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                    break;
                // dismiss intro battle dialogue (e.g., Evrae on hiku15) before the first command menu opens
                case 1 when s.World.Battle && s.Messages.Count > 0 && now >= _nextTap && unchecked(s.Update - _tapAt) >= 10:
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.4;
                    break;
                // --portrait-summon: the Summon row, then the first aeon; one press at a time, a row confirmed once
                // the cursor has been seen on it twice (as the pose check)
                case 1 when _summon && s.World.Battle && Aeon(s, data) < 0 && now >= _nextTap && unchecked(s.Update - _tapAt) >= 10:
                    var m = s.Menus;
                    int press = 0;
                    if (m.BattleTarget.Open) press = Confirm;
                    else if (m.BattleWindow != 0 && m.BattleIds.Length >= 2 && data.View.ActingActor == BattleView.NoActor)
                    {
                        int row = m.BattleDepth == 0 ? Math.Max(0, Row(m, data, "Summon")) : Math.Min(_aeon, m.BattleIds.Length / 2 - 1);
                        press = m.BattleCursor == row ? Confirm : m.BattleCursor < row ? Down : Up;
                    }
                    if (press == 0) break;
                    string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
                    bool settled = seen == _menuSeen;
                    _menuSeen = seen;
                    _nextTap = now + 0.7;
                    if (press == Confirm && !settled) break;
                    host.TapUpdates(press, 1);
                    _tapAt = s.Update;
                    break;
            }
        }

        /// <summary>Lane B402: whether a battler named like <see cref="_until"/> is in the turn bar with its picture ready.</summary>
        private bool Joined(Snapshot s, BattleData data, BattleHudView hud)
        {
            if (data.Text is not { } text) return false;
            var v = data.View;
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                if (!b.Monster || b.Dead || !Listed(hud.Bar.Model, b.Index)) continue;
                if (data.Name(s, text, b.Index).IndexOf(_until!, StringComparison.OrdinalIgnoreCase) < 0) continue;
                return hud.Portraits.Ready(hud.Portraits.CellOf(b.Index));
            }
            return false;
        }

        /// <summary>The aeon's battler index once it stands in the battle (shown), else -1.</summary>
        private static int Aeon(Snapshot s, BattleData data)
        {
            foreach (var a in s.Actors)
            {
                if (a.Kind != 3) continue;
                for (int i = 0; i < data.View.BattlerCount; i++)
                    if (data.View.Battlers[i].Slot == a.Slot && GameStateView.Drawn(a)) return data.View.Battlers[i].Index;
            }
            return -1;
        }

        /// <summary>
        /// Lane B353: true once the summoned aeon is drawn, its portrait is ready, and its own command window has opened
        /// (after the summon arrival finishes) with a short settle window for portrait camera easing.
        /// </summary>
        private bool AeonSettled(Snapshot s, BattleData data, BattleHudView hud, double now)
        {
            int aeon = Aeon(s, data);
            if (aeon < 0 || !hud.Portraits.Ready(hud.Portraits.CellOf(aeon))) return false;
            if (_aeonSeenAt < 0) _aeonSeenAt = now;
            bool menuOpen = s.Menus.BattleWindow != 0 && s.Menus.BattleCharacter >= 8 && s.Menus.BattleCharacter < BattleHudView.FirstMonster && data.View.ActingActor == BattleView.NoActor;
            if (menuOpen)
            {
                if (_aeonMenuSince < 0) _aeonMenuSince = now;
                return now - _aeonMenuSince >= 1.2;
            }
            _aeonMenuSince = -1;
            return now - _aeonSeenAt >= 25.0;
        }

        private static int Row(Menus m, BattleData data, string name)
        {
            if (data.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
                if (string.Equals(text.Kernel(m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Lane B191: whether the turn bar lists <paramref name="battler"/> (it asks a picture only of those).</summary>
        internal static bool Listed(CtbModel model, int battler)
        {
            for (int k = 0; k < model.Count; k++) if (model.Rows[k].Actor == battler) return true;
            return false;
        }

        /// <summary>
        /// Lane B191: whether the check counts a battler's picture: one it has is always saved; one it lacks is missing
        /// only while the turn bar lists it (a slot left from an earlier row does not count).
        /// </summary>
        internal static bool NeedsPicture(bool ready, bool listed) => ready || listed;

        private IEnumerator Save(Snapshot s, BattleHudView hud, BattleData data)
        {
            // a picture is read at the end of a frame, once the avatars of that frame are drawn
            yield return new WaitForEndOfFrame();
            var portraits = hud.Portraits;
            if (portraits.Texture == null) { Finish(false, "no avatar texture"); yield break; }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, _label + "-screen.png"));
            portraits.Save(Path.Combine(_dir, _label + "-texture.png"));
            Debug.Log($"ffx portraits: {portraits.Describe()}");
            var v = data.View;
            var text = data.Text;
            int saved = 0, missing = 0;
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                if (b.Dead || (!b.Shown && !b.InOrder && portraits.CellOf(b.Index) < 0)) continue;
                string name = text != null ? data.Name(s, text, b.Index) : b.Index.ToString();
                int cell = portraits.CellOf(b.Index);
                // lane B191: a part that never takes a turn (Sinspawn Gui's arms) has no row in the turn bar: no picture
                // is asked of it. Its slot may still be there, unready, from a row it had earlier (the slots are kept
                // until another battler needs one), so the bar's rows now decide, not the slot.
                if (!NeedsPicture(portraits.Ready(cell), Listed(hud.Bar.Model, b.Index))) { line.Append($"; {name} ({b.Index}): not in the turn bar"); continue; }
                if (cell < 0 || !portraits.Ready(cell)) { missing++; line.Append($"; {name} ({b.Index}): no picture (slot {cell}, in the turn bar)"); continue; }
                var slug = new System.Text.StringBuilder();
                foreach (char c in name) if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
                var fill = SaveCell(portraits, cell, Path.Combine(_dir, $"{_label}-{b.Index:00}-{slug}.png"));
                saved++;
                line.Append($"; {name} ({b.Index}, {(b.Monster ? "fiend" : "party")}): {portraits.Size(cell)} px, model fills {fill.Share:P0} of the disc ({fill}); {BattlePortraits.Where(s, b)}");
                LogMaterials(name, b);
            }
            Debug.Log($"ffx portraits: battle {_label}: {saved} saved{line}");
            if (saved == 0) { Finish(false, "no avatar was saved"); yield break; }
            if (_seqFrames > 0)
            {
                yield return CaptureSequence(s, hud, data);
                if (_finish) yield break;
            }
            if (_costSeconds > 0)
            {
                yield return MeasureCost(hud, _costSeconds);
                if (_finish) yield break;
            }
            if (_captureTarget && GameHost.Instance is { } host)
            {
                host.TapUpdates(Confirm, 2);
                double until = Time.realtimeSinceStartupAsDouble + 1.5;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"{_label}-target.png"));
                yield return null;
            }
            Finish(missing == 0, $"battle {_label}: {saved} avatar(s) saved, {missing} without a picture, in {_dir}");
        }

        private static void LogMaterials(string name, BattlerInfo b)
        {
            if (b.Slot < 0 || StateView3D.Instance?.ActorModel((ushort)b.Slot) is not { } model) return;
            var sb = new System.Text.StringBuilder();
            var mats = new List<Material>();
            int total = 0;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || !part.Renderer.enabled) continue;
                part.Renderer.GetSharedMaterials(mats);
                foreach (var m in mats)
                {
                    if (m == null) continue;
                    total++;
                    string sh = m.shader != null ? m.shader.name : "?";
                    float zw = m.HasProperty("_ZWrite") ? m.GetFloat("_ZWrite") : -1;
                    float sbld = m.HasProperty("_SrcBlend") ? m.GetFloat("_SrcBlend") : -1;
                    float dbld = m.HasProperty("_DstBlend") ? m.GetFloat("_DstBlend") : -1;
                    float cut = m.HasProperty("_AlphaThreshold") ? m.GetFloat("_AlphaThreshold") : -1;
                    bool glass = m.IsKeywordEnabled("FFX_CHAR_GLASS");
                    sb.Append($" [{sh} zw={zw:0} b={sbld:0}/{dbld:0} cut={cut:F2}{(glass ? " GLASS" : "")}]");
                }
            }
            Debug.Log($"ffx portraits: materials {name} ({b.Index}, {total} draws):{sb}");
        }

        private IEnumerator CaptureSequence(Snapshot s, BattleHudView hud, BattleData data)
        {
            var portraits = hud.Portraits;
            var v = data.View;
            var text = data.Text;
            int battlerIndex = -1;
            string actorName = "";
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                if (b.Dead || (!b.Shown && !b.InOrder && portraits.CellOf(b.Index) < 0)) continue;
                string name = text != null ? data.Name(s, text, b.Index) : b.Index.ToString();
                if (name.IndexOf(_seqActor, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    battlerIndex = b.Index;
                    actorName = name;
                    break;
                }
            }
            if (battlerIndex < 0)
            {
                Finish(false, $"actor '{_seqActor}' not shown in battle {_label}");
                yield break;
            }
            int cell = portraits.CellOf(battlerIndex);
            if (cell < 0 || !portraits.Ready(cell))
            {
                Finish(false, $"actor '{actorName}' ({battlerIndex}) has no ready portrait slot");
                yield break;
            }
            var slugBuilder = new System.Text.StringBuilder();
            foreach (char c in actorName) if (char.IsLetterOrDigit(c)) slugBuilder.Append(char.ToLowerInvariant(c));
            string slug = slugBuilder.ToString();
            int size = portraits.Size(cell);
            int w = portraits.Width, h = portraits.Height;
            var uv = portraits.Uv(cell);
            int x0 = Mathf.RoundToInt(uv.x * w), y0 = Mathf.RoundToInt(uv.y * h);
            var back = portraits.Backdrop(cell);
            var outlineCol = BattlePortraits.OutlineColour.linear;
            outlineCol.a = BattlePortraits.OutlineColour.a;

            int prevRate = Application.targetFrameRate, prevSync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;

            var end = new WaitForEndOfFrame();
            var readTex = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            int cols = 15, rows = (_seqFrames + cols - 1) / cols;
            var postSheet = new Texture2D(cols * size, rows * size, TextureFormat.RGBA32, false);
            var preSheet = new Texture2D(cols * size, rows * size, TextureFormat.RGBA32, false);
            var clear = new Color32[cols * size * rows * size];
            postSheet.SetPixels32(clear);
            preSheet.SetPixels32(clear);

            string prefix = Path.Combine(_dir, $"{_label}-seq-{slug}");
            using var postBin = new BinaryWriter(File.Create(prefix + "-post.f32"));
            using var preBin = new BinaryWriter(File.Create(prefix + "-pre.f32"));
            using var maskBin = new BinaryWriter(File.Create(prefix + "-mask.f32"));
            using var meta = new StreamWriter(prefix + "-meta.txt");
            meta.WriteLine(FormattableString.Invariant($"actor={actorName}"));
            meta.WriteLine(FormattableString.Invariant($"battler={battlerIndex}"));
            meta.WriteLine(FormattableString.Invariant($"cell={cell}"));
            meta.WriteLine(FormattableString.Invariant($"size={size}"));
            meta.WriteLine(FormattableString.Invariant($"tex_width={w}"));
            meta.WriteLine(FormattableString.Invariant($"tex_height={h}"));
            meta.WriteLine(FormattableString.Invariant($"canvas_width={portraits.CanvasWidth}"));
            meta.WriteLine(FormattableString.Invariant($"canvas_height={portraits.CanvasHeight}"));
            meta.WriteLine(FormattableString.Invariant($"mask_mode=Alpha"));
            meta.WriteLine(FormattableString.Invariant($"canvas_format={portraits.ActiveCanvasFormat}"));
            meta.WriteLine(FormattableString.Invariant($"msaa={portraits.ActiveMsaa}"));
            meta.WriteLine(FormattableString.Invariant($"x0={x0}"));
            meta.WriteLine(FormattableString.Invariant($"y0={y0}"));
            meta.WriteLine(FormattableString.Invariant($"frames={_seqFrames}"));
            meta.WriteLine(FormattableString.Invariant($"backdrop={back.r:G9},{back.g:G9},{back.b:G9},{back.a:G9}"));
            meta.WriteLine(FormattableString.Invariant($"outline={outlineCol.r:G9},{outlineCol.g:G9},{outlineCol.b:G9},{outlineCol.a:G9}"));
            meta.WriteLine(FormattableString.Invariant($"outline_width={BattlePortraits.OutlineWidth:G9}"));
            meta.WriteLine(FormattableString.Invariant($"uv_starts_at_top={SystemInfo.graphicsUVStartsAtTop}"));
            meta.WriteLine(FormattableString.Invariant($"graphics_api={SystemInfo.graphicsDeviceType}"));
            meta.WriteLine(FormattableString.Invariant($"look={(Looks.LiveLook.Classic ? "classic" : "remastered")}"));
            meta.WriteLine(FormattableString.Invariant($"screen={Screen.width}x{Screen.height}"));
            meta.WriteLine("frame,update,real_time_s,redrawn,has_pre");

            double lastDrawn = portraits.DrawnAt(cell);
            int captured = 0, redrawnCount = 0;
            bool hadPre = false;
            var host = GameHost.Instance;
            for (int f = 0; f < _seqFrames; f++)
            {
                yield return end;
                if (_finish) break;
                if (Application.targetFrameRate != 60) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
                if (portraits.Texture == null) { Finish(false, "avatar texture lost during sequence"); break; }
                int curCell = portraits.CellOf(battlerIndex);
                if (curCell != cell || portraits.Size(curCell) != size)
                {
                    Debug.LogWarning($"ffx portraits: sequence slot changed at frame {f} (cell {cell}->{curCell}, size {size}->{portraits.Size(curCell)})");
                    break;
                }
                double drawnAt = portraits.DrawnAt(cell);
                bool redrawn = drawnAt != lastDrawn;
                if (redrawn) redrawnCount++;
                lastDrawn = drawnAt;

                var active = RenderTexture.active;
                RenderTexture.active = portraits.Texture;
                readTex.ReadPixels(new Rect(x0, y0, size, size), 0, 0, false);
                var postPixels = readTex.GetPixels();
                for (int k = 0; k < postPixels.Length; k++)
                {
                    var p = postPixels[k];
                    postBin.Write(p.r); postBin.Write(p.g); postBin.Write(p.b); postBin.Write(p.a);
                }

                var preTex = portraits.PreOutlineTexture;
                bool hasPre = preTex != null && preTex.width == w && preTex.height == h;
                Color[] prePixels;
                if (hasPre)
                {
                    hadPre = true;
                    RenderTexture.active = preTex;
                    readTex.ReadPixels(new Rect(x0, y0, size, size), 0, 0, false);
                    prePixels = readTex.GetPixels();
                }
                else
                {
                    prePixels = new Color[postPixels.Length];
                }
                RenderTexture.active = active;

                for (int k = 0; k < prePixels.Length; k++)
                {
                    var p = prePixels[k];
                    preBin.Write(p.r); preBin.Write(p.g); preBin.Write(p.b); preBin.Write(p.a);
                    maskBin.Write(p.a);
                }

                int col = f % cols, row = rows - 1 - f / cols;
                var postCell32 = new Color32[size * size];
                var preCell32 = new Color32[size * size];
                for (int k = 0; k < postPixels.Length; k++)
                {
                    var g = postPixels[k].gamma; g.a = 1;
                    postCell32[k] = g;
                    var gp = prePixels[k].gamma; gp.a = 1;
                    preCell32[k] = gp;
                }
                postSheet.SetPixels32(col * size, row * size, size, size, postCell32);
                preSheet.SetPixels32(col * size, row * size, size, size, preCell32);

                uint upd = host?.View.Current?.Update ?? 0;
                meta.WriteLine(FormattableString.Invariant($"{f},{upd},{Time.realtimeSinceStartupAsDouble:F4},{(redrawn ? 1 : 0)},{(hasPre ? 1 : 0)}"));
                captured++;
            }

            postSheet.Apply(false);
            preSheet.Apply(false);
            File.WriteAllBytes(prefix + "-post-sheet.png", postSheet.EncodeToPNG());
            if (hadPre) File.WriteAllBytes(prefix + "-pre-sheet.png", preSheet.EncodeToPNG());
            Destroy(readTex);
            Destroy(postSheet);
            Destroy(preSheet);
            Application.targetFrameRate = prevRate;
            QualitySettings.vSyncCount = prevSync;

            Debug.Log($"ffx portraits: sequence for {actorName} ({battlerIndex}, cell {cell}, {size}px): {captured}/{_seqFrames} frames captured ({redrawnCount} redrawn, hasPre={hadPre}) in {prefix}-*");
            if (captured < _seqFrames) Finish(false, $"sequence ended early at {captured}/{_seqFrames} frames");
        }

        private static ProfilerRecorder TryRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch (ArgumentException) { return default; }
        }

        private static string FormatStats(List<double> values, out double mean, out double p95, out double p99)
        {
            if (values.Count == 0) { mean = p95 = p99 = -1; return "n/a"; }
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            mean = sum / values.Count;
            var sorted = new List<double>(values);
            sorted.Sort();
            p95 = sorted[Mathf.Clamp((int)Math.Ceiling(sorted.Count * 0.95) - 1, 0, sorted.Count - 1)];
            p99 = sorted[Mathf.Clamp((int)Math.Ceiling(sorted.Count * 0.99) - 1, 0, sorted.Count - 1)];
            return FormattableString.Invariant($"mean {mean:F3}ms / p95 {p95:F3}ms / p99 {p99:F3}ms (n={sorted.Count})");
        }

        private IEnumerator MeasureCost(BattleHudView hud, double secondsPerSegment)
        {
            var portraits = hud.Portraits;
            int prevSync = QualitySettings.vSyncCount, prevRate = Application.targetFrameRate;
            bool prevSkip = BattlePortraits.SkipRender, prevNoOutline = BattlePortraits.NoOutline;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var mainRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var waitRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWaitRec = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var targetFpsRec = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var renderRec = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpuRec = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");

            var phases = new (string Name, bool Skip, bool NoOutline)[]
            {
                ("off-1", true, false),
                ("no-outline-1", false, true),
                ("on-1", false, false),
                ("off-2", true, false),
                ("no-outline-2", false, true),
                ("on-2", false, false),
            };
            var byMode = new Dictionary<string, (List<double> MainWork, List<double> Render, List<double> Gpu, List<double> Gap, double OwnMsSum, double ExecMsSum, double BytesSum, int Frames)>
            {
                ["off"] = (new List<double>(4096), new List<double>(4096), new List<double>(4096), new List<double>(4096), 0, 0, 0, 0),
                ["no-outline"] = (new List<double>(4096), new List<double>(4096), new List<double>(4096), new List<double>(4096), 0, 0, 0, 0),
                ["on"] = (new List<double>(4096), new List<double>(4096), new List<double>(4096), new List<double>(4096), 0, 0, 0, 0),
            };

            try
            {
                foreach (var p in phases)
                {
                    BattlePortraits.SkipRender = p.Skip;
                    BattlePortraits.NoOutline = p.NoOutline;
                    BattlePortraits.Measure = false;
                    // 1.5 s warmup
                    double warmEnd = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warmEnd && !_finish) yield return null;
                    if (_finish) yield break;

                    BattlePortraits.Ticks = BattlePortraits.ExecuteTicks = BattlePortraits.Bytes = 0;
                    BattlePortraits.Measure = !p.Skip;
                    long drawnStart = portraits.Drawn;

                    var mainWork = new List<double>(2048);
                    var render = new List<double>(2048);
                    var gpu = new List<double>(2048);
                    var gap = new List<double>(2048);

                    double end = Time.realtimeSinceStartupAsDouble + secondsPerSegment;
                    while (Time.realtimeSinceStartupAsDouble < end && !_finish)
                    {
                        yield return null;
                        if (_finish) yield break;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double wFps = targetFpsRec.Valid && targetFpsRec.Count > 0 && targetFpsRec.LastValue >= 0 ? targetFpsRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx) + wFps;
                        if (m > 0) mainWork.Add(Math.Max(0.0, m - w));
                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            render.Add(renderRec.LastValue * 1e-6);
                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g > 0) gpu.Add(g);
                    }

                    BattlePortraits.Measure = false;
                    int frames = Math.Max(1, gap.Count);
                    double ownMs = (double)BattlePortraits.Ticks / Stopwatch.Frequency * 1000.0;
                    double execMs = (double)BattlePortraits.ExecuteTicks / Stopwatch.Frequency * 1000.0;
                    double bytes = BattlePortraits.Bytes;
                    double avatarsPerFrame = (portraits.Drawn - drawnStart) / (double)frames;

                    string mode = p.Skip ? "off" : p.NoOutline ? "no-outline" : "on";
                    var agg = byMode[mode];
                    agg.MainWork.AddRange(mainWork);
                    agg.Render.AddRange(render);
                    agg.Gpu.AddRange(gpu);
                    agg.Gap.AddRange(gap);
                    agg.OwnMsSum += ownMs;
                    agg.ExecMsSum += execMs;
                    agg.BytesSum += bytes;
                    agg.Frames += frames;
                    byMode[mode] = agg;

                    Debug.Log(FormattableString.Invariant(
                        $"ffx portrait-cost segment {p.Name} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}, tex {portraits.Width}x{portraits.Height}, avatars/f {avatarsPerFrame:F2}): mainWork {FormatStats(mainWork, out _, out _, out _)} | render {FormatStats(render, out _, out _, out _)} | gpu {FormatStats(gpu, out _, out _, out _)} | gap {FormatStats(gap, out _, out _, out _)} | own {ownMs / frames:F4}ms (exec {execMs / frames:F4}ms, {bytes / frames:F1}B/f)"));
                }

                var off = byMode["off"];
                var noOut = byMode["no-outline"];
                var on = byMode["on"];
                string sOffM = FormatStats(off.MainWork, out double offMM, out double offMP95, out double offMP99);
                string sOffR = FormatStats(off.Render, out double offRM, out double offRP95, out double offRP99);
                string sOffG = FormatStats(off.Gpu, out double offGM, out double offGP95, out double offGP99);
                string sNoM = FormatStats(noOut.MainWork, out double noMM, out _, out _);
                string sNoR = FormatStats(noOut.Render, out double noRM, out double noRP95, out double noRP99);
                string sNoG = FormatStats(noOut.Gpu, out double noGM, out double noGP95, out double noGP99);
                string sOnM = FormatStats(on.MainWork, out double onMM, out double onMP95, out double onMP99);
                string sOnR = FormatStats(on.Render, out double onRM, out double onRP95, out double onRP99);
                string sOnG = FormatStats(on.Gpu, out double onGM, out double onGP95, out double onGP99);
                string summary = string.Join("\n",
                    FormattableString.Invariant($"ffx portrait-cost SUMMARY ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType}, tex {portraits.Width}x{portraits.Height}):"),
                    FormattableString.Invariant($"  off        : mainWork {sOffM} | render {sOffR} | gpu {sOffG}"),
                    FormattableString.Invariant($"  no-outline : mainWork {sNoM} | render {sNoR} | gpu {sNoG} | own {noOut.OwnMsSum / Math.Max(1, noOut.Frames):F4}ms ({noOut.BytesSum / Math.Max(1, noOut.Frames):F1}B/f)"),
                    FormattableString.Invariant($"  on         : mainWork {sOnM} | render {sOnR} | gpu {sOnG} | own {on.OwnMsSum / Math.Max(1, on.Frames):F4}ms ({on.BytesSum / Math.Max(1, on.Frames):F1}B/f)"),
                    FormattableString.Invariant($"  DELTA on-off        : mainWork {onMM - offMM:+0.000;-0.000}ms (p95 {onMP95 - offMP95:+0.000;-0.000} p99 {onMP99 - offMP99:+0.000;-0.000}) | render {onRM - offRM:+0.000;-0.000}ms (p95 {onRP95 - offRP95:+0.000;-0.000} p99 {onRP99 - offRP99:+0.000;-0.000}) | gpu {onGM - offGM:+0.000;-0.000}ms (p95 {onGP95 - offGP95:+0.000;-0.000} p99 {onGP99 - offGP99:+0.000;-0.000})"),
                    FormattableString.Invariant($"  DELTA on-no-outline : mainWork {onMM - noMM:+0.000;-0.000}ms | render {onRM - noRM:+0.000;-0.000}ms (p95 {onRP95 - noRP95:+0.000;-0.000} p99 {onRP99 - noRP99:+0.000;-0.000}) | gpu {onGM - noGM:+0.000;-0.000}ms (p95 {onGP95 - noGP95:+0.000;-0.000} p99 {onGP99 - noGP99:+0.000;-0.000})"));
                Debug.Log(summary);
            }
            finally
            {
                mainRec.Dispose(); waitRec.Dispose(); gfxWaitRec.Dispose(); targetFpsRec.Dispose(); renderRec.Dispose(); gpuRec.Dispose();
                BattlePortraits.SkipRender = prevSkip;
                BattlePortraits.NoOutline = prevNoOutline;
                BattlePortraits.Measure = false;
                QualitySettings.vSyncCount = prevSync;
                Application.targetFrameRate = prevRate;
            }
        }

        /// <summary>
        /// How a picture fills its disc: the share of the disc's pixels that differ from the backdrop, that share in each
        /// quarter (top left, top right, bottom left, bottom right, as seen), where the filled pixels' middle is (from the
        /// disc's centre, in radii, x right and y up) and how far they reach (the box they span, in diameters).
        /// </summary>
        internal struct Fill
        {
            public float Share, TopLeft, TopRight, BottomLeft, BottomRight, X, Y, Width, Height;
            public override string ToString() =>
                FormattableString.Invariant($"quarters TL {TopLeft:P0} TR {TopRight:P0} BL {BottomLeft:P0} BR {BottomRight:P0}, middle {X:+0.00;-0.00} {Y:+0.00;-0.00}, spans {Width:F2}x{Height:F2}");
        }

        /// <summary>
        /// The disc's fill from a slot's pixels (row 0 at the bottom, <paramref name="size"/> square): a pixel is the
        /// model where it differs from <paramref name="back"/> by more than a small step.
        /// </summary>
        internal static Fill Measure(Color[] pixels, int size, Color back)
        {
            var f = new Fill();
            int inside = 0, filled = 0, minX = size, maxX = -1, minY = size, maxY = -1;
            var quarter = new int[4];
            var quarterFilled = new int[4];
            double sx = 0, sy = 0;
            float r = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + .5f - r, dy = y + .5f - r;
                    if (dx * dx + dy * dy > r * r) continue;
                    // quarters as seen: row 0 is the bottom
                    int q = (dy >= 0 ? 0 : 2) + (dx >= 0 ? 1 : 0);
                    inside++; quarter[q]++;
                    var p = pixels[y * size + x];
                    if (Mathf.Abs(p.r - back.r) + Mathf.Abs(p.g - back.g) + Mathf.Abs(p.b - back.b) <= .04f) continue;
                    filled++; quarterFilled[q]++;
                    sx += dx; sy += dy;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            if (inside == 0) return f;
            f.Share = filled / (float)inside;
            f.TopLeft = quarterFilled[0] / (float)Math.Max(1, quarter[0]);
            f.TopRight = quarterFilled[1] / (float)Math.Max(1, quarter[1]);
            f.BottomLeft = quarterFilled[2] / (float)Math.Max(1, quarter[2]);
            f.BottomRight = quarterFilled[3] / (float)Math.Max(1, quarter[3]);
            if (filled > 0)
            {
                f.X = (float)(sx / filled / r); f.Y = (float)(sy / filled / r);
                f.Width = (maxX - minX + 1) / (float)size; f.Height = (maxY - minY + 1) / (float)size;
            }
            return f;
        }

        /// <summary>
        /// Saves one slot as the bar draws it: the picture inside the disc, the rest transparent. Returns how the model
        /// fills the disc (<see cref="Measure"/>).
        /// </summary>
        private static Fill SaveCell(BattlePortraits portraits, int cell, string path)
        {
            var uv = portraits.Uv(cell);
            int w = portraits.Width, h = portraits.Height, size = portraits.Size(cell);
            int x0 = Mathf.RoundToInt(uv.x * w), y0 = Mathf.RoundToInt(uv.y * h);
            var active = RenderTexture.active;
            RenderTexture.active = portraits.Texture;
            var copy = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(x0, y0, size, size), 0, 0);
            RenderTexture.active = active;
            var pixels = copy.GetPixels();
            var fill = Measure(pixels, size, portraits.Backdrop(cell));
            float r = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int k = y * size + x;
                    float dx = x + .5f - r, dy = y + .5f - r;
                    if (dx * dx + dy * dy > r * r) { pixels[k] = Color.clear; continue; }
                    pixels[k] = pixels[k].gamma; pixels[k].a = 1;
                }
            copy.SetPixels(pixels);
            File.WriteAllBytes(path, copy.EncodeToPNG());
            Destroy(copy);
            return fill;
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && WorldReady(s);
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private IEnumerator Exit(bool pass)
        {
            BattlePortraits.KeepDiagnostics = false;
            yield return new WaitForEndOfFrame();
            yield return null;
            if (_csv != null)
            {
                // the clip runs on 2 s past the pictures, then its last frames are written on worker threads
                _clipTail = 120;
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while ((_clipTail > 0 && _clipFrame < ClipFrames || _clipPending > 0) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Debug.Log($"ffx portraits: clip of {_clipFrame} frames in {_clipDir}");
                _csv.Dispose();
            }
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
