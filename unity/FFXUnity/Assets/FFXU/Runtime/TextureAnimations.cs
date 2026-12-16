// FFXU (lane B19, room-animations): a map model's texture animations, shown as the game has them.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The texture animations of one map model (its 2D layers or its 3D model): a material named by an animation
    /// (the game's <c>PMaterial.m_texAnimID</c>) draws the texture of the frame the game shows.
    /// <list type="bullet">
    /// <item>What animates comes from the import's side file, <c>&lt;map&gt;.texanim.json</c> beside the model
    /// (<c>native/ffx-import/src/texanim.rs</c>): each animation's name, its frames' textures and its materials.</item>
    /// <item>Which frame shows is the game's own (<c>FfxGame.TextureAnimationsInto</c>, asked once per game update
    /// for the update that is drawn): the field code sets every layer's frame, the others step on the game's timer.
    /// So they pause, slow down and stop with the game.</item>
    /// <item>The frames' textures are read in the background after the room is shown; until a frame's texture is
    /// there the last one stays.</item>
    /// </list>
    /// A room without animations has no instance of this, and nothing is read for it.
    /// </summary>
    internal sealed class TextureAnimations : IDisposable
    {
        internal sealed class Animation
        {
            public string Name = "";
            /// <summary>The name's bytes, as the game's state has them.</summary>
            public byte[] Key = Array.Empty<byte>();
            /// <summary>Each frame's texture in the archive.</summary>
            public string[] Frames = Array.Empty<string>();
            /// <summary>The glTF materials it drives.</summary>
            public int[] MaterialIndices = Array.Empty<int>();
            public readonly List<(Material Material, Texture? Own)> Materials = new();
            public Texture2D?[] Textures = Array.Empty<Texture2D?>();
            /// <summary>The frame the game shows, and the frame whose texture the materials have (-1: their own).</summary>
            public int Wanted = -1, Shown = -1;
            /// <summary>Lane B59: whether the game's texture animation timer is running for this animation.</summary>
            public bool Playing;
            /// <summary>Lane B59: smoothed unwrapped playhead above 1x so skipped frames blend instead of popping.</summary>
            internal bool HasPosition;
            internal double Position, Target;
            internal int DisplayFrame = -1, BlendNext = -1;
            internal float BlendWeight;
            internal double Rate = 6.0, Clock, LastTargetAt = -1.0;
            internal bool BlendedShown;
            internal RenderTexture? BlendTarget;
            internal int LastBlendA = -1, LastBlendB = -1;
            internal float LastBlendWeight = -1f;
            internal int Pass;
            /// <summary>Lane B451: this animation was seen wrapping (frame 0 after the last) while stepping,
            /// so it is a cyclic loop (the NavMap radar's sweep); the driver — the game's timer or the field
            /// code that sets the 2D layers' frames — does not matter, the fresh wrap is the evidence.</summary>
            internal bool Cyclic;
            /// <summary>Lane B451: this animation is currently on the smooth real-time loop (B451), so held or
            /// paused draws freeze the playhead in place instead of snapping back to the game's exact frame.</summary>
            internal bool InLoop;
            /// <summary>Lane B451: frames the row's driver steps per game update (an EMA toward what was
            /// measured), the loop's x1 real-time rate.</summary>
            internal double FramesPerUpdate = 1.0;
            internal long LastTargetUpdate = -1;
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int TexBId = Shader.PropertyToID("_TexB");
        private static readonly int BlendId = Shader.PropertyToID("_Blend");
        // at most this many textures asked for at once, and this many bytes of pixels made into textures a frame
        private const int Asked = 8, BytesAFrame = 3 << 20;
        /// <summary>Lane B59: cap per-draw catch-up strictly below one whole frame above 1x so no frame jump pops in a single draw.</summary>
        internal const double MaxStepPerDraw = 0.75;
        /// <summary>Lane B451: the game updates 30 times a second at x1 (B43's always-1x).</summary>
        internal const double GameUpdatesPerSecond = 30.0;
        /// <summary>Lane B451 review: the smooth loop keeps drawing only while the row's driver is still
        /// stepping it — the game's update cursor within this many updates of the row's last change (the
        /// same window the wrap latch uses). A latched row whose driver goes quiet — a one-off script
        /// transition that happened to wrap within the latch window, or a cyclic loop the game itself
        /// freezes — falls back to the game's exact frame instead of spinning on its own.</summary>
        internal const int LoopFreshUpdates = 8;
        /// <summary>Lane B451: a cyclic loop draws smoothly at its x1 real-time rate whatever the game
        /// speed (the airship NavMap radar's sweep). <c>Cyclic</c> latches only from a fresh observed wrap
        /// (frame 0 after the last, while the row was stepping), whichever driver steps it — the game's own
        /// timer, or the field code that sets every 2D layer's frame each update (<c>rcbgSceneProcLayer</c>,
        /// which is why the live radar row reports <c>playing</c> 0). A row never seen wrapping, and a stale
        /// one-off wrap, stay on the game's exact frames (B19, B59, the sweep's bit-exact Classic).</summary>
        internal static bool IsSmoothLoop(bool playing, bool cyclic) => cyclic;
        /// <summary>Lane B451: the x1 real-time rate of a timer-driven loop: the frames its game timer steps
        /// per update × the game's x1 update rate, whatever speed the game runs at now (B380's globe rule).</summary>
        internal static double LoopRatePerSecond(double framesPerUpdate) =>
            Math.Clamp(framesPerUpdate, 0.0, 8.0) * GameUpdatesPerSecond;
        /// <summary>Lane B451: the frames a cyclic loop's playhead draws: its floor frame, the next one
        /// cyclically, and the blend fraction between them (the wrap blends the last frame into the first).</summary>
        internal static (int Display, int Next, float Weight) LoopDisplay(double position, int frames)
        {
            double floor = Math.Floor(position);
            int idx = ((int)floor % frames + frames) % frames;
            return (idx, (idx + 1) % frames, (float)(position - floor));
        }
        /// <summary>Lane B451: the frames-per-update estimate moves toward what the game measured (an EMA as
        /// B59's rate), so one quiet stretch does not lose the loop's speed; a nonsense measurement is clamped.</summary>
        internal static double NextFramesPerUpdate(double current, double forward, double updates) =>
            current * 0.7 + Math.Clamp(forward / Math.Max(updates, 1e-6), 0.25, 4.0) * 0.3;
        /// <summary>Lane B451: <c>--no-ui-loop-smooth</c> keeps the game's exact frames (comparisons, a fallback).</summary>
        internal static bool SmoothOff => GameSettings.Flag("no-ui-loop-smooth");
        /// <summary>Checks only: the same switch, forced (a test cannot see the run's command line).</summary>
        internal static bool SmoothOffForTest;
        /// <summary>Lane B451: the loop's rate is the row's per-update cadence, and above x1 the game's field
        /// code steps the row every update (its accumulator crosses on the speed-scaled dt — the live radar
        /// measures 0.5 frames per update at x1 but ~1.2 at x3), so a cadence observed above x1 reads the
        /// game's sped cap, not the animation's x1 pace. Tick leaves this on only at x1 and below; Apply
        /// feeds the EMA only while it is on. The wrap latch and its retirement stay live at any speed.</summary>
        internal bool MeasureCadence = true;
        /// <summary>Lane B451: this surface opts in to drawing its timer-driven cyclic loops at their x1
        /// real-time rate (the 2D prerender UI rooms, the NavMap radar among them — the class the brief's
        /// census found). The B59 intro-fire overlay keeps its game-frame snap at x1, so only surfaces
        /// that opt in smooth; every other animation stays on the game's exact frames.</summary>
        internal bool SmoothLoops;
        private readonly List<Animation> _animations;
        private readonly List<(Task<TextureResult?> Work, Animation Animation, int Frame)> _loads = new();
        private readonly string _level;
        private int _nextAnimation, _nextFrame, _pass, _failed;
        private long _decoded = -1;
        private bool _loading = true;
        private bool _smoothActive;
        // lane B451: the drawn update and when its number last moved (whether the game is still updating)
        private long _lastUpdate = -1;
        private double _lastUpdateAt;
        private Material? _blendMaterial;
        private static byte[] _row = Array.Empty<byte>();

        // the game's state, read once per game update for every instance
        private static byte[] _state = new byte[2048];
        private static int _stateLength;
        private static long _stateDecoded = -1;
        private static FfxGame? _stateGame;

        internal IReadOnlyList<Animation> Animations => _animations;
        /// <summary>Lane B451 probe: the animation so named (the airship NavMap radar's is <c>0_7_98_144</c>).</summary>
        internal Animation? FindForTest(string name)
        {
            foreach (var a in _animations) if (a.Name == name) return a;
            return null;
        }
        /// <summary>For the checks: the frames' textures made so far, all of them, and whether some are still being read.</summary>
        internal int Loaded { get; private set; }
        internal int Total { get; }
        internal bool Loading => _loading;

        internal TextureAnimations(List<Animation> animations, string level)
        {
            _animations = animations; _level = level;
            foreach (var a in animations)
            {
                a.Textures = new Texture2D?[a.Frames.Length];
                Total += a.Frames.Length;
            }
        }

        /// <summary>The side file's animations (no materials yet); throws when it is not one.</summary>
        internal static List<Animation> Parse(string json)
        {
            var root = JObject.Parse(json);
            if (GltfExtras.Integer(root["format"], 0) != 1) throw new InvalidDataException("not a texture animation file of format 1");
            var rows = new List<Animation>();
            foreach (var x in GltfExtras.Items(root["animations"]))
            {
                var a = new Animation { Name = GltfExtras.Str(GltfExtras.Get(x, "name")) ?? "" };
                var frames = new List<string>();
                foreach (var f in GltfExtras.Items(GltfExtras.Get(x, "frames")))
                    if (GltfExtras.Str(f) is { Length: > 0 } path) frames.Add(path);
                var materials = new List<int>();
                foreach (var m in GltfExtras.Items(GltfExtras.Get(x, "materials"))) materials.Add(GltfExtras.Integer(m, -1));
                if (a.Name.Length == 0 || a.Name.Length > 255 || frames.Count < 2) continue;
                a.Key = Encoding.UTF8.GetBytes(a.Name); a.Frames = frames.ToArray(); a.MaterialIndices = materials.ToArray();
                rows.Add(a);
            }
            return rows;
        }

        /// <summary>
        /// The animations of the loaded model <paramref name="kind"/> <paramref name="level"/> whose materials are
        /// made (call it once the model is instantiated); null when it has none.
        /// </summary>
        internal static TextureAnimations? Load(ClassicLibrary library, string kind, string level)
        {
            if (library.Held(kind, level) is not { } asset || library.Path(kind, level, quiet: true) is not { } model) return null;
            string side = Path.ChangeExtension(model, "texanim.json");
            if (!File.Exists(side)) return null;
            List<Animation> rows;
            try { rows = Parse(File.ReadAllText(side)); }
            catch (Exception e) { Debug.LogWarning($"ffx: texture animations of {level}: {e.Message}"); return null; }
            var made = new List<Material>();
            foreach (var a in rows)
            {
                made.Clear();
                foreach (int i in a.MaterialIndices) asset.MaterialsOf(i, made);
                foreach (var m in made) a.Materials.Add((m, m.GetTexture(TexId)));
            }
            rows.RemoveAll(a => a.Materials.Count == 0);
            if (rows.Count == 0) return null;
            var result = new TextureAnimations(rows, level);
            // lane B451: only the 2D prerender UI rooms (kind map2d) smooth their looping UI animations;
            // the 3D-map and character surfaces keep the game's exact frames and the B59 catch-up
            result.SmoothLoops = kind == "map2d";
            Debug.Log($"ffx: {kind} {level} has {rows.Count} texture animation(s) of {result.Total} frame(s)");
            return result;
        }

        /// <summary>
        /// One rendered frame. <paramref name="decoded"/> is the view's decode count and <paramref name="update"/>
        /// the game update it draws: the frames asked for are that update's, not the newest the game has reached.
        /// While <paramref name="held"/> (under the menu, where the frontend holds the materials' time too) no frame
        /// is taken; textures still arrive and are shown.
        /// </summary>
        internal void Tick(FfxGame game, long decoded, long update, bool held, TextureFetcher? fetch)
        {
            if (_loading && fetch != null) Pump(fetch);
            // lane B27: the update drawn (not only a new decode) picks the frame: above 1× the frontend steps through
            // the updates one a drawn frame (UpdateCursor), so one decode can be drawn as two updates in turn
            long key = decoded * 1_000_003L + update;
            if (key != _decoded && !held)
            {
                _decoded = key;
                // once per game update for every instance (a room's layers and its 3D map)
                if (key != _stateDecoded || !ReferenceEquals(game, _stateGame))
                {
                    _stateLength = game.TextureAnimationsInto(update, ref _state);
                    _stateDecoded = key; _stateGame = game;
                }
                Apply(_state, _stateLength);
            }
            // lane B451: the loop follows real time only while the game is still updating (a paused or x0 game
            // stops updating, so its loop freezes with it)
            if (update != _lastUpdate) { _lastUpdate = update; _lastUpdateAt = Time.unscaledTimeAsDouble; }
            Step(Time.unscaledDeltaTime, Effects.RunningSpeedNow.Of(game), held,
                Time.unscaledTimeAsDouble - _lastUpdateAt < 0.25, update);
            Show();
        }

        /// <summary>Takes each animation's frame from the game's state (<c>FfxGame.TextureAnimationsInto</c>); a state without it keeps the frame.</summary>
        internal void Apply(byte[] state, int length)
        {
            if (length < 12 || length > state.Length || state[0] != 'T' || state[1] != 'X' || state[2] != 'A' || state[3] != 'N') return;
            long count = U32(state, 8);
            long upd = U32(state, 4);
            int at = 12;
            _pass++;
            for (long i = 0; i < count; i++)
            {
                if (at + 10 > length) return;
                long frame = U32(state, at);
                bool playing = state[at + 8] != 0;
                int n = state[at + 9], name = at + 10;
                if (name + n > length) return;
                at = name + n;
                // The game finds an animation by its name and takes the first so named
                // (TextureAnimation_FindByName): every animation of that name here takes the state's first, and a
                // later one of the same name is never seen.
                foreach (var a in _animations)
                {
                    if (a.Pass == _pass || a.Key.Length != n || !Same(a.Key, state, name)) continue;
                    a.Pass = _pass;
                    a.Playing = playing;
                    int next = frame < a.Frames.Length ? (int)frame : -1;
                    int prev = a.Wanted;
                    a.Wanted = next;
                    if (next < 0) continue;
                    int frames = a.Frames.Length;
                    if (!a.HasPosition || prev < 0)
                    {
                        a.HasPosition = true;
                        a.Position = a.Target = next;
                        a.DisplayFrame = next;
                        a.BlendNext = (next + 1) % frames;
                        a.BlendWeight = 0f;
                    }
                    else if (next != prev)
                    {
                        int forward = (next - prev + frames) % frames;
                        // Playing animations (and small forward bursts above 1x) unwrap continuously;
                        // a large backward script jump on a stopped animation snaps cleanly.
                        if (playing || forward <= Math.Min(4, frames - 1))
                        {
                            // lane B451: a timer-driven wrap makes the animation a cyclic loop, and the frames
                            // its timer steps per update (usually one) set its x1 real-time rate
                            if (playing)
                            {
                                if (next < prev) a.Cyclic = true;
                                long upds = a.LastTargetUpdate >= 0 ? upd - a.LastTargetUpdate : 1;
                                if (upds >= 1 && upds <= 8 && MeasureCadence)
                                    a.FramesPerUpdate = NextFramesPerUpdate(a.FramesPerUpdate, forward, upds);
                                a.LastTargetUpdate = upd;
                            }
                            else
                            {
                                // lane B451: the field code sets every 2D layer's frame each update
                                // (rcbgSceneProcLayer), so a steady script-stepped loop reports playing=0
                                // (the NavMap radar). It joins the class the same way: a wrap while the row
                                // has been stepping (a change within the last 8 updates) marks it cyclic and
                                // feeds the same measured rate; a stale one-off wrap (not stepped for over 8
                                // updates) is a script jump and never loops. The rate EMA is fed only while
                                // MeasureCadence (at x1 and below): above x1 the field code steps every update
                                // (its accumulator crosses on the speed-scaled dt), so there the per-update
                                // cadence is the game's sped cap, not the animation's x1 pace.
                                long upds = a.LastTargetUpdate >= 0 ? upd - a.LastTargetUpdate : -1;
                                a.LastTargetUpdate = upd;
                                if (upds >= 1 && upds <= 8)
                                {
                                    if (next < prev) a.Cyclic = true;
                                    if (MeasureCadence)
                                        a.FramesPerUpdate = NextFramesPerUpdate(a.FramesPerUpdate, forward, upds);
                                }
                                else if (upds > 8) a.Cyclic = false; // the script stepped it after a long quiet: not a steady loop
                            }
                            a.Target += forward;
                            if (a.LastTargetAt >= 0.0)
                            {
                                double elapsed = a.Clock - a.LastTargetAt;
                                if (elapsed > 1e-4 && elapsed < 2.0)
                                {
                                    double measured = Math.Clamp(forward / elapsed, 1.0, 60.0);
                                    a.Rate = a.Rate * 0.7 + measured * 0.3;
                                }
                            }
                            a.LastTargetAt = a.Clock;
                        }
                        else
                        {
                            a.Position = a.Target = next;
                            a.DisplayFrame = next;
                            a.BlendNext = (next + 1) % frames;
                            a.BlendWeight = 0f;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Lane B59: advances the smoothed animation playhead once per drawn frame. At 1x (and below), every
        /// animation snaps strictly to the game's exact frame so Classic sweeps remain bit-exact; above 1x, frame
        /// jumps from burst updates glide smoothly across intermediate frames (capped below one whole frame per draw)
        /// and cross-fade between consecutive textures. Lane B451: a cyclic loop (the NavMap radar — the game's
        /// timer or the field code steps it; the fresh wrap is the evidence) draws at the display rate at its x1
        /// real-time rate whatever the game speed — real-time seconds advance
        /// its playhead, and it freezes when the game stops updating or the frontend holds the frame.
        /// </summary>
        /// <param name="update">The drawn update cursor (Tick's); -1 when unknown (tests). Lane B451 review:
        /// a latched loop keeps drawing only while its driver still steps it — see <see cref="LoopFreshUpdates"/>.</param>
        internal void Step(float dt, double speed, bool held, bool gameRunning = true, long update = -1)
        {
            bool smooth = Effects.UpdateCursor.Steps(speed);
            MeasureCadence = !smooth; // lane B451: feed the cadence EMA only at x1 and below (see the field)
            bool loopOff = SmoothOff || SmoothOffForTest;
            float clampedDt = dt > 0f ? Math.Min(dt, 0.1f) : 0f;
            bool anyLoop = false;
            for (int i = 0; i < _animations.Count; i++)
            {
                var a = _animations[i];
                if (a.Wanted < 0 || a.Frames.Length < 2) continue;
                int frames = a.Frames.Length;
                // lane B451 review: the loop keeps drawing only while the row's driver is still stepping it
                // (the game's cursor within LoopFreshUpdates of the row's last change — see the const). A
                // latched row whose driver goes quiet — a one-off script transition that happened to wrap
                // within the latch window, or a loop the game itself froze — falls back to the game's exact
                // frame instead of spinning on its own. Held or a paused game keeps the freeze (it draws the
                // playhead where it stopped); only the advance needs the driver to be alive.
                bool driverAlive = update < 0 || a.LastTargetUpdate < 0 || update - a.LastTargetUpdate <= LoopFreshUpdates;
                if (!loopOff && SmoothLoops && IsSmoothLoop(a.Playing, a.Cyclic)
                    && (a.InLoop || (gameRunning && !held))
                    && (driverAlive || held || !gameRunning))
                {
                    a.HasPosition = true;
                    if (gameRunning && !held)
                    {
                        // FramesPerUpdate is the row's per-update cadence measured at x1 (fed only while
                        // MeasureCadence — above x1 the field code steps every update, the game's sped cap),
                        // so the loop advances real-time seconds at the animation's x1 pace whatever the
                        // speed (lane B451).
                        a.Position += LoopRatePerSecond(a.FramesPerUpdate) * clampedDt;
                        // stay within one revolution of the game's frame, so a stop (or a not-yet-cyclic stretch)
                        // hands back to the snap path without a far jump; the re-pin is a whole number of frames,
                        // which leaves the drawn (floor % frames) frame unchanged, so it is seamless
                        double behind = a.Target - a.Position;
                        if (Math.Abs(behind) > frames) a.Position += Math.Round(behind / frames) * frames;
                        a.InLoop = true;
                    }
                    // held (under the menu) or a paused game: freeze the playhead where it is
                    (a.DisplayFrame, a.BlendNext, a.BlendWeight) = LoopDisplay(a.Position, frames);
                    anyLoop = true;
                    continue;
                }
                if (!smooth)
                {
                    a.HasPosition = true;
                    a.InLoop = false;
                    a.Position = a.Target = a.Wanted;
                    a.DisplayFrame = a.Wanted;
                    a.BlendNext = -1;
                    a.BlendWeight = 0f;
                    continue;
                }
                if (!held) a.Clock += clampedDt;
                if (!a.HasPosition)
                {
                    a.HasPosition = true;
                    a.Position = a.Target = a.Wanted;
                }
                if (!held)
                {
                    double behind = a.Target - a.Position;
                    if (behind > Math.Max(frames, 8))
                    {
                        // Drop redundant full cycles after a long stall, keeping the remaining fractional loop smooth.
                        double loops = Math.Floor((behind - frames) / frames) * frames;
                        a.Position += loops;
                        behind = a.Target - a.Position;
                    }
                    if (behind > 1e-4)
                    {
                        double catchup = behind * Math.Clamp(clampedDt * 18.0, 0.25, 0.65);
                        double step = Math.Max(catchup, a.Rate * clampedDt);
                        double limit = Math.Min(behind, MaxStepPerDraw);
                        a.Position += Math.Min(step, limit);
                    }
                }
                (a.DisplayFrame, a.BlendNext, a.BlendWeight) = LoopDisplay(a.Position, frames);
            }
            _smoothActive = smooth || anyLoop;
        }

        /// <summary>Gives every material the texture of its animation's frame (or blended frame above 1x), once loaded.</summary>
        internal void Show()
        {
            for (int idx = 0; idx < _animations.Count; idx++)
            {
                var a = _animations[idx];
                int frameA = _smoothActive && a.HasPosition && a.DisplayFrame >= 0 ? a.DisplayFrame : a.Wanted;
                if (frameA < 0 || frameA >= a.Textures.Length || a.Textures[frameA] is not { } texA) continue;

                int frameB = _smoothActive && a.BlendNext >= 0 && a.BlendNext < a.Textures.Length ? a.BlendNext : -1;
                float weight = _smoothActive ? a.BlendWeight : 0f;
                Texture2D? texB = frameB >= 0 && frameB != frameA ? a.Textures[frameB] : null;
                bool useBlend = texB != null && weight > 0.01f && weight < 0.99f
                    && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null
                    && EnsureBlendMaterial();

                if (useBlend && texB != null)
                {
                    var rt = EnsureBlendTarget(a, texA);
                    if (rt != null)
                    {
                        bool dirty = !a.BlendedShown || a.LastBlendA != frameA || a.LastBlendB != frameB
                            || Math.Abs(a.LastBlendWeight - weight) >= 0.005f;
                        if (dirty)
                        {
                            _blendMaterial!.SetTexture(TexBId, texB);
                            _blendMaterial.SetFloat(BlendId, weight);
                            Graphics.Blit(texA, rt, _blendMaterial);
                            a.LastBlendA = frameA;
                            a.LastBlendB = frameB;
                            a.LastBlendWeight = weight;
                        }
                        if (!a.BlendedShown || a.Shown != frameA)
                        {
                            Bind(a, rt);
                            a.Shown = frameA;
                            a.BlendedShown = true;
                        }
                        continue;
                    }
                }

                // Exact frame texture (always used at 1x, at integer frames, or when GraphicsDeviceType is Null in EditMode).
                if (frameA == a.Shown && !a.BlendedShown) continue;
                Bind(a, texA);
                a.Shown = frameA;
                a.BlendedShown = false;
            }
        }

        private static void Bind(Animation a, Texture texture)
        {
            for (int i = 0; i < a.Materials.Count; i++)
            {
                var (material, own) = a.Materials[i];
                if (!material) continue;
                // its own texture as it is now, to give back: one bound after the model was made (a water
                // material's, TextureFetcher.BindWater) came later than Load
                if (a.Shown < 0 && material.GetTexture(TexId) is { } now && now != own) a.Materials[i] = (material, now);
                material.SetTexture(TexId, texture);
            }
        }

        private bool EnsureBlendMaterial()
        {
            if (_blendMaterial != null) return true;
            var shader = Resources.Load<Shader>("FfxuTexAnimBlend");
            if (shader == null) return false;
            _blendMaterial = new Material(shader) { name = "FFXU texanim blend", hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        private static RenderTexture? EnsureBlendTarget(Animation a, Texture2D sample)
        {
            if (a.BlendTarget != null && (a.BlendTarget.width != sample.width || a.BlendTarget.height != sample.height))
            {
                UnityEngine.Rendering.CoreUtils.Destroy(a.BlendTarget);
                a.BlendTarget = null;
            }
            if (a.BlendTarget == null)
            {
                a.BlendTarget = new RenderTexture(sample.width, sample.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = a.Name + " blend",
                    wrapModeU = sample.wrapModeU,
                    wrapModeV = sample.wrapModeV,
                    filterMode = sample.filterMode,
                    anisoLevel = sample.anisoLevel,
                    useMipMap = true,
                    autoGenerateMips = true,
                    hideFlags = HideFlags.HideAndDontSave
                };
                a.BlendTarget.Create();
            }
            return a.BlendTarget;
        }

        /// <summary>A frame's texture, made by the caller (the loads' end; the tests).</summary>
        internal void Set(Animation a, int frame, Texture2D texture)
        {
            if (a.Textures[frame] == null) Loaded++;
            a.Textures[frame] = texture;
        }

        private void Pump(TextureFetcher fetch)
        {
            while (_loads.Count < Asked && _nextAnimation < _animations.Count)
            {
                var a = _animations[_nextAnimation];
                if (_nextFrame >= a.Frames.Length) { _nextAnimation++; _nextFrame = 0; continue; }
                _loads.Add((fetch.Request("runtime", a.Frames[_nextFrame], 0), a, _nextFrame));
                _nextFrame++;
            }
            int budget = BytesAFrame;
            for (int i = 0; i < _loads.Count && budget > 0; i++)
            {
                var (work, a, frame) = _loads[i];
                if (!work.IsCompleted) continue;
                _loads.RemoveAt(i--);
                var r = work.IsCompletedSuccessfully ? work.Result : null;
                if (r == null || r.width <= 0 || r.height <= 0 || r.Pixels.LongLength != 4L * r.width * r.height)
                {
                    if (_failed++ == 0) Debug.LogWarning($"ffx: texture animation {a.Name} of {_level}: frame {frame} ({a.Frames[frame]}) did not read");
                    continue;
                }
                // the import gives rows top first; the model's own textures are stored bottom first
                FlipRows(r.Pixels, r.width, r.height);
                var own = a.Materials.Count > 0 ? a.Materials[0].Own : null;
                var texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true) { name = a.Name + " frame " + frame };
                if (own != null) { texture.wrapModeU = own.wrapModeU; texture.wrapModeV = own.wrapModeV; texture.filterMode = own.filterMode; texture.anisoLevel = own.anisoLevel; }
                texture.SetPixelData(r.Pixels, 0);
                texture.Apply(true, true);
                Set(a, frame, texture);
                budget -= r.Pixels.Length;
            }
            if (_loads.Count == 0 && _nextAnimation >= _animations.Count)
            {
                _loading = false;
                Debug.Log($"ffx: texture animations of {_level}: {Loaded} of {Total} frame texture(s) read{(_failed > 0 ? $", {_failed} failed" : "")}");
            }
        }

        internal static void FlipRows(byte[] pixels, int width, int height)
        {
            int stride = width * 4;
            if (_row.Length < stride) _row = new byte[stride];
            for (int y = 0; y < height / 2; y++)
            {
                int a = y * stride, b = (height - 1 - y) * stride;
                Buffer.BlockCopy(pixels, a, _row, 0, stride);
                Buffer.BlockCopy(pixels, b, pixels, a, stride);
                Buffer.BlockCopy(_row, 0, pixels, b, stride);
            }
        }

        private static long U32(byte[] b, int at) => b[at] | (long)b[at + 1] << 8 | (long)b[at + 2] << 16 | (long)b[at + 3] << 24;

        private static bool Same(byte[] key, byte[] state, int at)
        {
            for (int i = 0; i < key.Length; i++) if (key[i] != state[at + i]) return false;
            return true;
        }

        /// <summary>Gives the materials their own textures back and drops the frames' (the model may be shown again).</summary>
        public void Dispose()
        {
            foreach (var a in _animations)
            {
                foreach (var (material, own) in a.Materials)
                    if (material && a.Shown >= 0) material.SetTexture(TexId, own);
                a.Shown = a.Wanted = a.DisplayFrame = a.BlendNext = -1;
                a.HasPosition = a.BlendedShown = a.Cyclic = a.InLoop = false;
                a.BlendWeight = 0f;
                a.FramesPerUpdate = 1.0;
                a.LastTargetUpdate = -1;
                if (a.BlendTarget != null) { UnityEngine.Rendering.CoreUtils.Destroy(a.BlendTarget); a.BlendTarget = null; }
                for (int i = 0; i < a.Textures.Length; i++)
                {
                    // CoreUtils: Destroy in a player, DestroyImmediate in the editor's tests
                    if (a.Textures[i] is { } t) UnityEngine.Rendering.CoreUtils.Destroy(t);
                    a.Textures[i] = null;
                }
            }
            if (_blendMaterial != null) { UnityEngine.Rendering.CoreUtils.Destroy(_blendMaterial); _blendMaterial = null; }
            _loads.Clear();
            _loading = false; Loaded = 0;
        }
    }
}
