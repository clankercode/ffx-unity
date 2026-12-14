// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/AudioReplacementView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: AudioSources and a game-update volume ramp.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.Media
{
    [DefaultExecutionOrder(-850)]
    public sealed class AudioReplacementView : MonoBehaviour
    {
        public static AudioReplacementView? Instance { get; private set; }
        private readonly List<Channel> _channels = new();
        private readonly float[] _levels = { 1, 1, 1 };
        private readonly Cue?[] _current = new Cue?[2]; // latest music and voice, including when F8 is off
        private float _master = 1;
        private FfxGame? _game;
        private int _revision = -1;
        private long _update = -1;
        private bool _levelsSeeded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => new GameObject("AudioReplacementView").AddComponent<AudioReplacementView>();
        private void Awake()
        {
            Instance = this;
            AudioPause.MaskChanged += ApplyPauseMask;
        }
        private void OnDestroy()
        {
            AudioPause.MaskChanged -= ApplyPauseMask;
            if (Instance == this) Instance = null;
            if (_game != null && _game.IsRunning)
                for (int i = 0; i < 3; i++) _game.SetAudioReplaced(i, Array.Empty<int>());
        }

        /// <summary>Lane B356: maps a replacement clip channel to its native bus equivalent (looping SFX are ambience).</summary>
        internal static AudioBusMask ChannelBus(AudioKind kind, bool loop) => kind switch
        {
            AudioKind.Music => AudioBusMask.Music,
            AudioKind.Voice => AudioBusMask.Voice,
            AudioKind.Sfx => loop ? AudioBusMask.Ambience : AudioBusMask.Effects,
            _ => AudioBusMask.Effects,
        };

        /// <summary>Lane B356: whether a replacement clip should bypass <see cref="AudioListener.pause"/> under
        /// <paramref name="pausedMask"/> (true for music and looping ambience while only non-music buses are paused).</summary>
        internal static bool ShouldIgnoreListenerPause(AudioKind kind, bool loop, AudioBusMask pausedMask) =>
            pausedMask != AudioBusMask.None && (pausedMask & ChannelBus(kind, loop)) == AudioBusMask.None;

        private void ApplyPauseMask(AudioBusMask mask)
        {
            foreach (var c in _channels)
                if (c.Cue is Cue cue && c.Sound is { } sound)
                    c.Source.ignoreListenerPause = ShouldIgnoreListenerPause(cue.Kind, sound.Loop, mask);
        }

        public bool TryGetSfx(int id, out float volume)
        {
            foreach (var channel in _channels)
                if (channel.Cue is { Kind: AudioKind.Sfx } cue && cue.Id == id && channel.Source.isPlaying)
                { volume = cue.Volume; return true; }
            volume = 0;
            return false;
        }

        private void Update()
        {
            if (FfxuKeys.PressedFree(GameHost.Instance, FfxuAction.SoundReplacements)) AudioReplacements.Enabled = !AudioReplacements.Enabled;
            var game = GameHost.Instance?.Game;
            if (game == null || !game.IsRunning) return;
            if (game != _game)
            {
                foreach (var channel in _channels) channel.Stop();
                Array.Clear(_current, 0, _current.Length);
                _game = game;
                _revision = -1;
                _update = -1;
                _levelsSeeded = false;
            }

            if (_revision != AudioReplacements.Revision)
            {
                _revision = AudioReplacements.Revision;
                for (int i = 0; i < 3; i++) game.SetAudioReplaced(i, AudioReplacements.Ids((AudioKind)i));
                foreach (var c in _channels)
                    if (c.Cue is Cue old && !ReferenceEquals(c.Sound, AudioReplacements.Find(old.Kind, old.Id))) c.Stop();
                // Only the music can usefully be restarted mid-cue; one-shot voice and SFX
                // would restart out of sync with the scene.
                if (_current[0] is Cue music && !HasChannel(music)) Play(music);
            }

            long tick = game.SnapshotUpdate;
            if (tick == _update) return;
            _update = tick;
            var events = game.AudioEvents();
            for (int i = 0; i + 7 < events.Length; i += 8)
                Event(events[i], events[i + 1], events[i + 2], events[i + 3], events[i + 4], events[i + 5], events[i + 7] != 0, tick);
            bool anyActive = false;
            for (int i = 0; i < _channels.Count; i++)
                if (_channels[i].Cue != null) { anyActive = true; break; }
            if (!anyActive)
            {
                if (!_levelsSeeded) { _levelsSeeded = true; RefreshLevels(game); }
                return;
            }
            _levelsSeeded = true;
            RefreshLevels(game);
            foreach (var c in _channels)
            {
                if (c.Cue is not Cue cue) continue;
                cue.Advance(tick);
                if (!cue.Paused && !c.Source.isPlaying || cue.StopAfterFade && cue.Duration == 0) { c.Stop(); continue; }
                c.Source.volume = Mathf.Clamp01(cue.Volume * _master * _levels[(int)cue.Kind] * c.Sound!.Gain);
            }
        }

        private void RefreshLevels(FfxGame game)
        {
            var levels = game.AudioHolds();
            _master = (float)levels.master;
            if (!levels.music_held) _levels[0] = (float)levels.music;
            _levels[1] = (float)levels.sfx;
            if (!levels.voice_held) _levels[2] = (float)levels.voice;
        }

        private bool HasChannel(Cue cue)
        {
            foreach (var c in _channels) if (ReferenceEquals(c.Cue, cue)) return true;
            return false;
        }

        private void Event(int kind, int action, int command, int id, int a, int b, bool replaced, long tick)
        {
            if (kind == 3)
            {
                switch (command)
                {
                    case 0x43: _levels[0] = Mathf.Clamp01(a / 100f); break;
                    case 0x44: _levels[2] = Mathf.Clamp01(a / 100f); break;
                    case 0x45: _levels[1] = Mathf.Clamp01(a / 100f); break;
                }
                return;
            }
            if (kind < 0 || kind > 2) return;
            var type = (AudioKind)kind;
            int slot = type == AudioKind.Music ? 0 : 1;
            if (action == 1)
            {
                if (type != AudioKind.Sfx)
                    foreach (var c in _channels) if (c.Cue?.Kind == type) c.Stop();
                var next = new Cue(type, id, type == AudioKind.Sfx ? Level(a) : command == 0x17 ? 0 : 1);
                if (type != AudioKind.Sfx) _current[slot] = next;
                if (replaced) Play(next);
                return;
            }
            if (type != AudioKind.Sfx && _current[slot] is Cue saved && (saved.Id == id || action == 6))
            {
                if (action == 2 || action == 6 || action == 4) _current[slot] = null;
                if (!HasChannel(saved)) Change(saved, action, a, b, tick);
            }
            foreach (var c in _channels)
            {
                if (c.Cue is not Cue cue || cue.Kind != type || (action != 6 && cue.Id != id)) continue;
                if (action == 2 || (action == 6 && (command != 0x39 || !c.Source.loop))) { c.Stop(); continue; }
                Change(cue, action, a, b, tick);
                if (action == 5) { if (cue.Paused) c.Source.Pause(); else c.Source.UnPause(); }
            }
        }

        private static void Change(Cue cue, int action, int a, int b, long tick)
        {
            if (action == 3) cue.Ramp(Level(a), b, tick, false);
            if (action == 4) cue.Ramp(0, a, tick, true);
            if (action == 5) cue.Paused = a != 0;
        }

        private void Play(Cue cue)
        {
            var sound = AudioReplacements.Find(cue.Kind, cue.Id);
            if (sound == null || sound.Clip == null) return;
            Channel? c = null;
            foreach (var channel in _channels)
                if (channel.Cue == null) { c = channel; break; }
            if (c == null)
            {
                if (_channels.Count >= 48) return;
                var source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0;
                source.mute = AudioPolicy.Muted; // plays on (its cue's state and timing kept), heard by nobody
                c = new Channel(source);
                _channels.Add(c);
            }
            c.Cue = cue;
            c.Sound = sound;
            c.Source.clip = sound.Clip;
            c.Source.loop = sound.Loop;
            c.Source.ignoreListenerPause = ShouldIgnoreListenerPause(cue.Kind, sound.Loop, AudioPause.Mask);
            if (_game != null) RefreshLevels(_game);
            c.Source.volume = Mathf.Clamp01(cue.Volume * _master * _levels[(int)cue.Kind] * sound.Gain);
            c.Source.Play();
            if (cue.Paused) c.Source.Pause();
            Debug.Log($"ffx: audio: {cue.Kind.ToString().ToLowerInvariant()} {cue.Id:x} replaced by {sound.Clip.name} (the game's silenced)");
        }

        private static float Level(int x) => Mathf.Clamp01(x / 127f);

        private sealed class Channel
        {
            public readonly AudioSource Source;
            public Cue? Cue;
            public AudioReplacements.Sound? Sound;
            public Channel(AudioSource source) => Source = source;
            public void Stop() { Source.Stop(); Source.clip = null; Source.ignoreListenerPause = false; Cue = null; Sound = null; }
        }

        private sealed class Cue
        {
            public readonly AudioKind Kind;
            public readonly int Id;
            public float Volume, From, To;
            public int Duration;
            public long Start;
            public bool Paused, StopAfterFade;
            public Cue(AudioKind kind, int id, float volume) => (Kind, Id, Volume) = (kind, id, volume);
            public void Advance(long tick)
            {
                if (Duration <= 0) return;
                float t = Mathf.Clamp01((float)(tick - Start) / Duration);
                Volume = Mathf.Lerp(From, To, t);
                if (t >= 1) Duration = 0;
            }
            public void Ramp(float to, int frames, long tick, bool stop)
            {
                Advance(tick);
                (From, To, Duration, Start, StopAfterFade) = (Volume, to, frames, tick, stop);
                if (frames <= 0) Volume = to;
            }
        }
    }
}
