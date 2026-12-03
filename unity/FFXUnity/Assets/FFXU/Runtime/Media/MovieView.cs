// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/MovieView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: also presents the stock picture using VideoPlayer.
#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace FFXU.Runtime.Media
{
    [DefaultExecutionOrder(100)]
    public sealed class MovieView : MonoBehaviour
    {
        public static MovieView? Instance { get; private set; }
        public MoviePlayback Playback { get; private set; } = new();
        public bool PictureVisible => _visible;
        public string MovieName => _active?.name ?? "";
        /// <summary>The volume (0..1) of a replacement movie's own soundtrack (its VideoPlayer's AudioSource), on top
        /// of the game's master volume. The stock movie's sound is the game's mix and follows the native levels.</summary>
        public float Volume { get => _volume; set => _volume = float.IsNaN(value) ? 1 : Mathf.Clamp01(value); }
        private float _volume = 1;
        private FfxGame? _game;
        private MovieEvent? _active;
        private VideoPlayer _video = null!;
        private AudioSource _sound = null!;
        private PanelSettings _settings = null!;
        private VisualElement _back = null!, _fade = null!;
        private Image _image = null!;
        private Task<string?>? _stock;
        private AudioReplacements.Movie? _replacement;
        private bool _visible, _failed, _skipQueued, _requested, _muted;
        private int _revision = -1;
        private double _nextSeek;
        private double _skipDeadline;
        private double _prepareDeadline;
        private double _traceAt;
        private float _master = 1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => new GameObject("MovieView").AddComponent<MovieView>();

        private void Awake()
        {
            Instance = this;
            _video = gameObject.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.waitForFirstFrame = true;
            _video.skipOnDrop = true;
            _video.renderMode = VideoRenderMode.APIOnly;
            _video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            _video.errorReceived += OnError;
            _sound = gameObject.AddComponent<AudioSource>();
            _sound.playOnAwake = false;
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = 5; // above world, below the game's messages and UI
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            _back = Cover(root);
            _back.style.backgroundColor = Color.black;
            _back.style.alignItems = Align.Center;
            _back.style.justifyContent = Justify.Center;
            _image = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            _back.Add(_image);
            _fade = Cover(_back);
            _back.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.width, e.newRect.height));
        }

        private static VisualElement Cover(VisualElement parent)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            v.style.position = Position.Absolute;
            v.style.left = v.style.top = v.style.right = v.style.bottom = 0;
            parent.Add(v);
            return v;
        }

        private void Resize(float width, float height)
        {
            float w = Mathf.Min(width, height * (16f / 9));
            _image.style.width = Mathf.Max(0, w);
            _image.style.height = Mathf.Max(0, w * (9f / 16));
        }

        public bool Skip()
        {
            if (_game == null || _skipQueued || _active == null || _active.player != Playback.player || !Playback.playing || Playback.ended) return false;
            if (!_game.RequestMovieSkip(Playback.player)) return false;
            _skipQueued = true;
            _skipDeadline = Time.realtimeSinceStartupAsDouble + 1;
            ClearPicture();
            return true;
        }

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var game = host?.Game;
            if (game != _game)
            {
                Close();
                _game = game;
            }
            if (game == null || !game.IsRunning) { if (_active != null) Close(); return; }
            foreach (var e in game.MovieEvents())
            {
                if (e.opened && !e.name.Contains("_480", StringComparison.OrdinalIgnoreCase))
                {
                    Close();
                    _active = e;
                    _revision = -1;
                    Debug.Log($"ffx: movies: opened {e.name}");
                }
                else if (!e.opened && e.player == _active?.player) Close();
            }
            if (_active == null) return;
            Playback = game.MovieState();
            var state = Playback;
            if (GameSettings.Flag("selftest-movie") && Time.realtimeSinceStartupAsDouble > _traceAt)
            {
                _traceAt = Time.realtimeSinceStartupAsDouble + 2;
                Debug.Log($"ffx: movie trace: native player={state.player:x}/{_active.player:x} frame={state.frame} playing={state.playing} paused={state.paused} ended={state.ended} unity prepared={_video.isPrepared} frame={_video.frame} playing={_video.isPlaying} visible={_visible}");
            }
            if (state.player != _active.player) return;
            if (state.ended || (!state.playing && _visible)) { Close(); return; }
            if (state.playing && !_skipQueued && (Keyboard.current?.endKey.wasPressedThisFrame == true
                || (UI.OptionsPanel.SkipIntro && state.id == 0 && host?.View.Current?.World.Map == 132))) Skip();
            if (_skipQueued)
            {
                if (Time.realtimeSinceStartupAsDouble < _skipDeadline) return;
                // The native thread can reject a stale request after it was queued.
                _skipQueued = false;
                _revision = -1;
                _requested = false;
            }
            if (_failed)
            {
                if (state.playing && !_skipQueued && _skipDeadline == 0) Skip();
                return;
            }

            if (_revision != AudioReplacements.Revision)
            {
                _revision = AudioReplacements.Revision;
                var replacement = AudioReplacements.FindMovie(_active.name);
                if (!ReferenceEquals(replacement, _replacement) || !_requested)
                {
                    ClearPicture();
                    _replacement = replacement;
                    _failed = false;
                    _requested = true;
                    if (replacement != null) Prepare(replacement.Clip, replacement.LocalPath, replacement.ReplaceSound);
                    else ImportStock();
                }
            }
            if (_stock != null && _stock.IsCompleted)
            {
                string? path = _stock.IsCompletedSuccessfully ? _stock.Result : null;
                _stock = null;
                if (_replacement == null)
                {
                    if (path != null && File.Exists(path)) Prepare(null, path, false);
                    else
                    {
                        Debug.LogWarning($"ffx: movies: {MovieName} is unavailable in the local cache; ending the movie");
                        _failed = true;
                    }
                }
            }
            if (!_video.isPrepared && _prepareDeadline > 0 && Time.realtimeSinceStartupAsDouble >= _prepareDeadline)
                OnError(_video, "decoder did not prepare within 10 seconds");
            if (_failed || !_video.isPrepared || !state.playing) return;
            bool paused = state.paused || host?.View.Current?.World.Paused == true;
            double time = Math.Max(0, state.frame) * 1001.0 / 30000;
            if (_active.looping && _video.length > 0) time %= _video.length;
            else if (_video.length > 0) time = Math.Min(time, Math.Max(0, _video.length - 1 / Math.Max(1, _video.frameRate)));
            // Start decoding before seeking. On Linux, setting time before the first frame
            // can leave the player prepared/playing indefinitely with frame == -1.
            double now = Time.realtimeSinceStartupAsDouble;
            if (_video.frame >= 0 && _video.canSetTime && now >= _nextSeek && Math.Abs(_video.time - time) > (paused ? .045 : .25))
            {
                _video.time = time;
                _nextSeek = now + .5;
            }
            if (paused) { if (_video.isPlaying) _video.Pause(); }
            else if (!_video.isPlaying) _video.Play();
            if (_replacement?.ReplaceSound == true && _video.audioTrackCount > 0)
            {
                _master = (float)game.AudioHolds().master;
                _sound.volume = Mathf.Clamp01(_master) * _volume;
                Mute(true);
            }
            if (_video.texture != null && _video.frame >= 0)
            {
                _image.image = _video.texture;
                _back.style.display = DisplayStyle.Flex;
                _visible = true;
                if (Effects.EffectsRuntime.Instance?.Fade is { } fade)
                    _fade.style.backgroundColor = fade.Colour;
            }
        }

        private void ImportStock()
        {
            if (_stock != null || _game == null || _active == null) return;
            _stock = _game.ImportMovie(_active.name);
        }

        private void Prepare(VideoClip? clip, string? path, bool sound)
        {
            if (clip == null && (path == null || !File.Exists(path))) return;
            _video.source = clip != null ? VideoSource.VideoClip : VideoSource.Url;
            if (clip != null) _video.clip = clip;
            else _video.url = new Uri(path!).AbsoluteUri;
            _video.audioOutputMode = sound ? VideoAudioOutputMode.AudioSource : VideoAudioOutputMode.None;
            _video.controlledAudioTrackCount = (ushort)(sound ? 1 : 0);
            if (sound) _video.SetTargetAudioSource(0, _sound);
            _video.isLooping = _active?.looping == true;
            _prepareDeadline = Time.realtimeSinceStartupAsDouble + 10;
            _video.Prepare();
        }

        private void OnError(VideoPlayer player, string error)
        {
            Debug.LogWarning($"ffx: movies: could not decode {MovieName}: {error}");
            ClearPicture();
            if (_replacement != null) { _replacement = null; ImportStock(); }
            else _failed = true;
        }

        private void Mute(bool value)
        {
            if (_muted == value) return;
            _muted = value;
            if (_game?.IsRunning == true) _game.SetMovieMuted(value);
        }

        private void ClearPicture()
        {
            _video.Stop();
            _prepareDeadline = 0;
            _image.image = null;
            _back.style.display = DisplayStyle.None;
            _fade.style.backgroundColor = Color.clear;
            _visible = false;
            _nextSeek = 0;
            Mute(false);
        }

        private void Close()
        {
            ClearPicture();
            _active = null;
            _stock = null;
            _replacement = null;
            _failed = _requested = _skipQueued = false;
            _skipDeadline = 0;
            Playback = new MoviePlayback();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _video.errorReceived -= OnError;
            Mute(false);
            Destroy(_settings);
        }
    }
}
