#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The game's full-screen passes FFXU draws from its state (lane B23): the battle-entry transition
    /// (<see cref="BattleShatter"/>, <see cref="ShatterPass"/>), the story battles' entry swirl (lane B512:
    /// <see cref="BattleEntry"/>, <see cref="EntryPass"/>) and the flashback ("dream") filter. Each update it
    /// reads what the game drew (<see cref="DreamFilter"/>) and, while the game draws the filter, adds a pass on the
    /// world camera: under the Classic look the game's own quads with its own <c>Noise.dds</c>,
    /// <c>Vignette.dds</c> and dirt textures read from the player's install; under the Remastered look FFXU's sepia
    /// grade, soft film grain and vignette, driven by the same phase and fade. Both cover the whole window at any
    /// aspect, and hold while the game is paused (the game redraws its saved records then).
    /// </summary>
    [DefaultExecutionOrder(160)]
    public sealed class ScreenPassesRuntime : MonoBehaviour
    {
        public static ScreenPassesRuntime? Instance { get; private set; }

        public readonly DreamFilter Dream = new DreamFilter();
        /// <summary>The battle-entry transition the game drew in the update drawn.</summary>
        public readonly BattleShatter Shatter = new BattleShatter();
        /// <summary>The story battles' entry effect (the swirl) the game drew in the update drawn (lane B512).</summary>
        public readonly BattleEntry Entry = new BattleEntry();
        /// <summary>Frames the entry pass was enqueued in, and updates the game drew the swirl in (for the checks).</summary>
        public int EntryFramesDrawn { get; internal set; }
        public int EntryUpdatesDrawn { get; private set; }
        /// <summary>
        /// The entry's start is the field's last copy: one made within <see cref="FreshUpdates"/> updates before the
        /// effect's first (<see cref="EntryPass"/>); else it starts on the battle's picture.
        /// </summary>
        internal bool EntryGlassFresh { get; private set; }
        internal RTHandle? EntryGlass => _shatterPass?.Glass;
        /// <summary>The game's updates a rendered frame, as an average (the entry's trail takes its pace from it).</summary>
        internal float EntryRate { get; private set; }
        /// <summary>The entry pass's last frame, with the self-test's probe on (<c>--entry-probe</c>).</summary>
        internal string EntryLast => _entryPass?.Last ?? "";
        /// <summary>The entry pass's last composite (with the probe on), for the self-test's own pictures.</summary>
        internal RTHandle? EntryShot => _entryPass?.Shot;
        /// <summary>The entry pass itself (for the self-test's probe).</summary>
        internal EntryPass? EntryRenderer => _entryPass;
        /// <summary>Frames the transition pass was enqueued in (for the checks).</summary>
        public int ShatterFramesDrawn { get; internal set; }
        /// <summary>When the glass is copied (<c>--shatter-copy</c>), and whether this frame copies it.</summary>
        internal readonly ShatterCopy Copy = new ShatterCopy { Current = ShatterCopy.Parse(GameSettings.Arg("shatter-copy")) };
        internal bool CopyThisFrame { get; private set; }
        /// <summary>The update the glass was last copied in, copies made, and transitions whose glass was not copied in
        /// the two updates before their first piece (the field frame FFXU drew last is then not the game's).</summary>
        internal uint CopiedUpdate;
        /// <summary>
        /// The current transition's glass is a copy of the field it started from: copied within
        /// <see cref="FreshUpdates"/> updates before its first piece. A copy left from an earlier field (a battle that
        /// starts from a cutscene, another game loaded) is not drawn: the battle shows instead of an old picture.
        /// </summary>
        internal bool GlassFresh { get; private set; }
        internal const uint FreshUpdates = 30;
        /// <summary>The current transition's resting UV slope (<see cref="BattleShatter.UvSlope"/>), read on its first update.</summary>
        internal Vector2 GlassUvSlope { get; private set; } = new Vector2(0.5f, 0.5f);
        /// <summary>The camera picture's colour format (what the glass copies), once the pass has seen it.</summary>
        internal UnityEngine.Experimental.Rendering.GraphicsFormat FrameFormat;
        public int CopiesMade { get; internal set; }
        public int MissedSetUps { get; private set; }
        private uint _lastShatterUpdate;
        private bool _wasDrawn;
        /// <summary>Classic (the game's quads) or Remastered (FFXU's grade); <c>--dream-look=classic|remastered</c> wins.</summary>
        public bool Classic { get; internal set; }
        /// <summary>The checks' switches: draw nothing (a before picture, a cost baseline), or force a look.</summary>
        internal bool Suppressed;
        internal bool? ForcedClassic;
        /// <summary>The cost run's switch: a stand-in dream drawn instead of the game's.</summary>
        internal byte[]? DreamOverride;
        /// <summary>Frames the pass was enqueued in, and updates the game drew the filter in (for the checks).</summary>
        public int FramesDrawn { get; internal set; }
        public int UpdatesDrawn { get; private set; }
        /// <summary>The game's textures, by <see cref="DreamFilter.Texture"/> (null until read).</summary>
        internal readonly Texture2D?[] Textures = new Texture2D?[6];
        internal bool TexturesReady => Textures[(int)DreamFilter.Texture.Noise] != null && Textures[(int)DreamFilter.Texture.Vignette] != null;

        private readonly Task<TextureResult?>?[] _loads = new Task<TextureResult?>?[6];
        private readonly int[] _attempts = new int[6];
        private byte[] _bytes = new byte[256], _shatterBytes = new byte[4096], _entryBytes = new byte[4096];
        private uint _lastEntryUpdate, _rateUpdate;
        private int _rateFrames;
        private bool _entryWasOn;
        private EntryPass? _entryPass;
        private bool _entryAdded;
        private long _decoded = -1;
        private uint _lastDrawnUpdate;
        private DreamPass? _pass;
        private ShatterPass? _shatterPass;
        private bool _added, _shatterAdded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance != null && Instance == null)
                GameHost.Instance.gameObject.AddComponent<ScreenPassesRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            _pass = DreamPass.Create();
            _shatterPass = ShatterPass.Create();
            _entryPass = EntryPass.Create();
            EntrySelfTest.Install(this);
            DreamSelfTest.Install(this);
            ShatterSelfTest.Install(this);
            ScreenBench.Install(this);
        }

        /// <summary>The look as it takes effect: the run's override, else Classic under --look=classic, else Remastered.</summary>
        internal static bool ClassicLook(string? overrideArg, bool forceClassic) => overrideArg switch
        {
            "classic" => true,
            "remastered" => false,
            _ => forceClassic,
        };

        // read once: the command line doesn't change (no string scan per frame)
        private static readonly string? _lookArg = GameSettings.Arg("screen-look") ?? GameSettings.Arg("dream-look");

        private void LateUpdate()
        {
            Classic = ForcedClassic ?? ClassicLook(_lookArg, LiveLook.Classic);
            var host = GameHost.Instance;
            var view = host?.View;
            if (host?.Game == null || view?.Current is not { } s) { Show(false); ShowShatter(false); return; }
            if (_decoded != view.Decoded)
            {
                _decoded = view.Decoded;
                int n = host.Game.DreamFilterInto(s.Update, ref _bytes);
                if (n <= 0 || !Dream.Decode(_bytes.AsSpan(0, n))) Dream.Clear();
                if (Dream.Drawn && Dream.Update != _lastDrawnUpdate) { _lastDrawnUpdate = Dream.Update; UpdatesDrawn++; }
                int m = host.Game.BattleShatterInto(s.Update, ref _shatterBytes);
                if (m <= 0 || !Shatter.Decode(_shatterBytes.AsSpan(0, m))) Shatter.Clear();
                int q = host.Game.BattleEntryInto(s.Update, ref _entryBytes);
                if (q <= 0 || !Entry.Decode(_entryBytes.AsSpan(0, q))) Entry.Clear();
            }
            // the game's updates a frame, as an average over the frames of each update (the entry's trail takes its
            // pace from it); a hitch leaves it as it was
            if (s.Update == _rateUpdate) _rateFrames++;
            else
            {
                EntryRate = BattleEntry.Rate(EntryRate, unchecked(s.Update - _rateUpdate), _rateFrames, out _rateFrames);
                _rateUpdate = s.Update;
            }
            if (Entry.Update != _lastEntryUpdate)
            {
                _lastEntryUpdate = Entry.Update;
                bool on = Entry.Drawn || Entry.BlurActive;
                if (on)
                {
                    EntryUpdatesDrawn++;
                    if (!_entryWasOn)
                    {
                        // the effect's first update: its start is the field's last copy, as the shatter's glass is
                        uint age = unchecked(Entry.Update - CopiedUpdate);
                        EntryGlassFresh = CopiedUpdate != 0 && age <= FreshUpdates;
                    }
                }
                _entryWasOn = on;
            }
            if (DreamOverride != null && !Dream.Decode(DreamOverride)) Dream.Clear();
            // on the field (no battle, no map change) the pass keeps a copy of the picture for the glass; it draws while
            // the game draws the pieces
            bool fieldShown = !s.World.Battle && !s.World.MapChange && Shatter.BattleStatus == 0;
            CopyThisFrame = Copy.Frame(fieldShown);
            if (Shatter.Update != _lastShatterUpdate)
            {
                _lastShatterUpdate = Shatter.Update;
                if (Shatter.Drawn && !_wasDrawn)
                {
                    // a transition's first piece: its glass is the game's when copied in this update or the two before
                    uint age = unchecked(Shatter.Update - CopiedUpdate);
                    GlassFresh = CopiedUpdate != 0 && age <= FreshUpdates;
                    GlassUvSlope = BattleShatter.UvSlope(Shatter);
                    if (CopiedUpdate == 0 || age > 2)
                    {
                        MissedSetUps++;
                        Debug.LogWarning($"ffxu shatter: the glass was not copied before update {Shatter.Update} (last copy at update {CopiedUpdate}, copy {Copy.Current}{(GlassFresh ? "" : "; not drawn")})");
                    }
                }
                _wasDrawn = Shatter.Drawn;
            }
            ShowShatter(_shatterPass != null && (Shatter.Drawn || CopyThisFrame) && !GameSettings.Flag("no-battle-shatter"));
            bool show = Dream.Drawn && Dream.Strength > 0 && _pass != null;
            if (show && Classic) Load(StateView3D.Instance?.TextureRequests);
            Show(show && (!Classic || TexturesReady));
            ShowEntry(_entryPass != null && (Entry.Drawn || Entry.BlurActive) && !GameSettings.Flag("no-battle-entry"));
        }

        private void Show(bool on)
        {
            if (_pass == null || on == _added) return;
            if (on) LookPasses.Add(_pass); else LookPasses.Remove(_pass);
            _added = on;
        }

        private void ShowShatter(bool on)
        {
            if (_shatterPass == null || on == _shatterAdded) return;
            if (on) LookPasses.Add(_shatterPass); else LookPasses.Remove(_shatterPass);
            _shatterAdded = on;
        }

        private void ShowEntry(bool on)
        {
            if (_entryPass == null || on == _entryAdded) return;
            if (on) LookPasses.Add(_entryPass); else LookPasses.Remove(_entryPass);
            _entryAdded = on;
        }

        /// <summary>Reads the game's dream textures from the player's install (once; never copied into the project).</summary>
        private void Load(TextureFetcher? fetch)
        {
            for (int t = 1; t < Textures.Length; t++)
            {
                if (Textures[t] != null) continue;
                var load = _loads[t];
                if (load == null)
                {
                    if (fetch == null || _attempts[t] >= 3 || DreamFilter.ArchivePath((DreamFilter.Texture)t) is not { } path) continue;
                    _attempts[t]++;
                    _loads[t] = fetch.Request("runtime", path, 0);
                    continue;
                }
                if (!load.IsCompleted) continue;
                _loads[t] = null;
                var r = load.IsCompletedSuccessfully ? load.Result : null;
                if (r == null || r.width <= 0 || r.height <= 0 || r.Pixels.LongLength != 4L * r.width * r.height)
                {
                    Debug.LogWarning($"ffxu dream: the game's {(DreamFilter.Texture)t} texture did not read (attempt {_attempts[t]})");
                    continue;
                }
                // the import gives rows top first: sampled at (u, 1 - v) in the shader, as the effects' are
                var texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, false)
                {
                    name = "dream " + (DreamFilter.Texture)t,
                    wrapMode = t == (int)DreamFilter.Texture.Noise ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                texture.SetPixelData(r.Pixels, 0);
                texture.Apply(true, true);
                Textures[t] = texture;
            }
        }

        private void OnDestroy()
        {
            Show(false);
            ShowShatter(false);
            ShowEntry(false);
            _pass?.Dispose();
            _shatterPass?.Dispose();
            _entryPass?.Dispose();
            foreach (var t in Textures) if (t != null) Destroy(t);
            if (Instance == this) Instance = null;
        }
    }
}
