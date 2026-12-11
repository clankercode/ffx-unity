#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Video;

namespace FFXU.Runtime.Media
{
    /// <summary>
    /// Lane B163: the game's texture videos, the soundless 640 x 480 <c>*_480.webm</c> movies it plays on room geometry
    /// (the Luca cafe and dock screens, the stadium halls, the S.S. Winno's sphere screen). The game opens them on a
    /// second movie player (<c>PhyreScene_textureVideoLoad</c>) and draws them as a VFX segment that samples the
    /// effect texture named <see cref="EffectTextureName"/>. <see cref="MovieView"/> hands their open and close events
    /// here; <see cref="Effects.EffectDrawView"/> samples <see cref="Picture"/> for those draws. Before this the
    /// effect pass drew them as an untextured quad: white.
    /// </summary>
    public sealed class TextureVideo : MonoBehaviour
    {
        /// <summary>The effect texture name the game's texture-video draws carry (flags 0x40000).</summary>
        public const string EffectTextureName = Effects.EffectDrawView.VideoTextureName;

        internal static TextureVideo? Instance { get; private set; }

        /// <summary>A movie the game plays as a texture video, not full screen (its files are all <c>*_480*</c>).</summary>
        public static bool IsTextureVideo(string name) => name.IndexOf("_480", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The decoded picture of the open texture video, or null before its first frame (or with none open).</summary>
        public static Texture? Picture => Instance != null ? Instance.PictureNow : null;

        /// <summary>A texture video is open and its picture is still coming (the decoder preparing): draws wait for it.</summary>
        public static bool Waiting => Instance != null && Instance._name != null && !Instance._failed && Instance.PictureNow == null;

        /// <summary>Whether the picture's texture is sRGB (sampled as linear values; the effect shader converts back).</summary>
        public static bool PictureIsSrgb(Texture t) => GraphicsFormatUtility.IsSRGBFormat(t.graphicsFormat);

        /// <summary>The open video's name ("" with none), for the logs and the checks.</summary>
        internal string Name => _name ?? "";

        private VideoPlayer _video = null!;
        private string? _name;
        private uint _player;
        private bool _looping, _failed;
        private Task<string>? _import;
        private FfxGame? _game;

        private Texture? PictureNow => _video != null && _video.isPrepared && _video.frame >= 0 ? _video.texture : null;

        internal static TextureVideo Create(Transform parent)
        {
            var go = new GameObject("TextureVideo");
            go.transform.SetParent(parent, false);
            return go.AddComponent<TextureVideo>();
        }

        private void Awake()
        {
            Instance = this;
            _video = gameObject.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.waitForFirstFrame = true;
            _video.skipOnDrop = true;
            _video.renderMode = VideoRenderMode.APIOnly;
            _video.audioOutputMode = VideoAudioOutputMode.None;
            _video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            _video.errorReceived += OnError;
            _video.prepareCompleted += OnPrepared;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _video.errorReceived -= OnError;
            _video.prepareCompleted -= OnPrepared;
        }

        /// <summary>The game opened a texture video (<see cref="IsTextureVideo"/>): its stock file from the local cache.</summary>
        internal void Open(FfxGame game, MovieEvent e)
        {
            Close("another opened");
            _game = game;
            _name = e.name;
            _player = e.player;
            _looping = e.looping;
            _failed = false;
            _import = game.ImportMovie(Path.GetFileName(e.name));
            Debug.Log($"ffx: texture video: opened {e.name} (player {e.player:x}, open {e.seq}, looping {e.looping})");
        }

        /// <summary>The game closed a movie player: ours when it is the texture video's.</summary>
        internal void Closed(uint player)
        {
            if (_name != null && player == _player) Close("closed by the game");
        }

        internal void Close(string why)
        {
            if (_name == null) return;
            Debug.Log($"ffx: texture video: {_name} {why}");
            _video.Stop();
            _video.url = null;
            _name = null;
            _import = null;
            _failed = false;
        }

        /// <summary>Lane B229: the player is quitting without the movie view's own way (<see cref="MovieView.OnApplicationQuit"/>):
        /// this decoder is stopped before the player's teardown too.</summary>
        internal void StopForQuit()
        {
            if (_name != null) _video.Stop();
        }

        private void LateUpdate()
        {
            var game = GameHost.Instance?.Game;
            if (_name == null) return;
            if (game == null || game != _game || !game.IsRunning) { Close("game stopped"); return; }
            if (_import != null && _import.IsCompleted)
            {
                string? path = _import.IsCompletedSuccessfully ? _import.Result : null;
                string why = _import.Exception?.GetBaseException().Message ?? "the cache has no file";
                _import = null;
                if (path == null || !File.Exists(path))
                {
                    Debug.LogWarning($"ffx: texture video: {_name} is unavailable in the local cache ({why})");
                    _failed = true;
                    return;
                }
                _video.source = VideoSource.Url;
                _video.url = new Uri(path).AbsoluteUri;
                _video.isLooping = _looping;
                _video.Prepare();
            }
            if (!_video.isPrepared) return;
            // The game steps its texture video with its own updates: held while the game is paused, faster above 1x.
            var host = GameHost.Instance;
            bool paused = game.IsPaused || host?.View.Current?.World.Paused == true;
            if (paused) { if (_video.isPlaying) _video.Pause(); return; }
            float speed = Mathf.Clamp((float)Effects.RunningSpeedNow.Of(game), .1f, 8f);
            if (_video.canSetPlaybackSpeed && Mathf.Abs(_video.playbackSpeed - speed) > .01f) _video.playbackSpeed = speed;
            if (!_video.isPlaying) _video.Play();
        }

        private void OnPrepared(VideoPlayer player)
        {
            if (_name != null) Debug.Log($"ffx: texture video: {_name} ready ({player.width}x{player.height}, {player.length:F1} s)");
        }

        private void OnError(VideoPlayer player, string error)
        {
            Debug.LogWarning($"ffx: texture video: could not decode {_name}: {error}");
            _failed = true;
        }
    }
}
