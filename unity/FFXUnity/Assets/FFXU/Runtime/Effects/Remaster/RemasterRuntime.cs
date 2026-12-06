// FFXU (lane R1, fx-remaster): feeds the game's events and clock to the recreated effects.
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// EffectsRuntime's part for recreated effects: each frame it takes the game's new events (before the classic
    /// draws are built, so a taken event's draws are skipped from their first frame), hands each to its replacement
    /// when the frames reach it, and ticks the replacements on the game's clock.
    /// </summary>
    public sealed class RemasterRuntime : IDisposable
    {
        public const string PyrefliesSetting = "pyreflies", FootstepsSetting = "footsteps";

        private struct Pending { public FxEvent Event; public EffectReplacement Handler; }
        private byte[] _bytes = new byte[FxEvent.Size * 64];
        private readonly List<FxEvent> _decoded = new(64);
        private readonly List<Pending> _pending = new(64);
        private EffectClock _clock;
        private string _level;
        private bool _master = true, _pyreflies = true, _footsteps = true, _applied;
        private readonly FxSelfTest _test;
        private readonly ActorDeathWatch _actorDeaths = new();
        private uint _syntheticSerial;
        /// <summary>Events the game made, and those a replacement took, since the start (for the checks).</summary>
        public int Seen { get; private set; }
        public int Taken { get; private set; }
        public double Now => _clock.Now;

        public RemasterRuntime(Transform parent)
        {
            RemasterDefaults.Install(parent);
            _test = FxSelfTest.Create(this);
            // lane B67: F7 hands the replacements back (or takes them) at the press, not at the next new capture
            Looks.LiveLook.Changed += OnLook;
        }
        private static readonly int OnLookSlot = Looks.LiveLookProfile.Register("FFXU.LiveLook.Remaster");
        private void OnLook(bool classic) { using (Looks.LiveLookProfile.Enter(OnLookSlot)) ApplySettings(); }

        private void ApplySettings()
        {
            var u = UserSettings.Current;
            // the Classic look wins over the settings: Classic stays the yardstick (design 7.1); lane B67: read every
            // frame, so F7 hands every recreated effect back to the game's own on the frame of the press
            bool classic = Looks.LiveLook.Classic;
            bool master = Effective(u.RemasteredEffects, classic), pyreflies = Effective(u.RemasteredPyreflies && PyreflyLook.Smoke(u), classic),
                footsteps = Effective(u.RemasteredFootsteps, classic);
            if (_applied && master == _master && pyreflies == _pyreflies && footsteps == _footsteps) return;
            _applied = true; _master = master; _pyreflies = pyreflies; _footsteps = footsteps;
            // the events taken before are the game's again: their classic draws come back (lane B67)
            if (EffectReplacements.Master && !_master) { _pending.Clear(); EffectReplacements.KillAll(); EffectReplacements.ForgetTaken(); }
            EffectReplacements.Master = _master;
            EffectReplacements.SetEnabled(PyrefliesSetting, _pyreflies);
            EffectReplacements.SetEnabled(FootstepsSetting, _footsteps);
            Debug.Log($"ffxu effects: {EffectReplacements.Describe()}");
        }

        /// <summary>A switch as it takes effect: the user's setting, unless the Classic look is forced.</summary>
        public static bool Effective(bool setting, bool forceClassic) => setting && !forceClassic;

        /// <summary>Before the classic draws are built: the game's new events, each offered to its replacement.</summary>
        public void Poll(FfxGame game, Snapshot s)
        {
            ApplySettings();
            int length = game.FxEventsInto(ref _bytes);
            if (length == 0) return;
            _decoded.Clear();
            if (!FxEvent.Decode(_bytes.AsSpan(0, length), _decoded)) return;
            foreach (var e in _decoded)
            {
                Seen++;
                _test?.Saw(e, s);
                _actorDeaths.NoteNative(e);
                if (EffectReplacements.Take(e, s.World.Level) is not EffectReplacement handler) { _test?.Left(e, s); continue; }
                Taken++;
                if (_pending.Count < 256) _pending.Add(new Pending { Event = e, Handler = handler });
            }
        }

        /// <summary>After the classic draws were built: events whose moment the frames reached, then every replacement.</summary>
        public void Tick(GameHost host, StateView3D world, Snapshot s)
        {
            var view = host.View;
            if (_level != s.World.Level)
            {
                // another map: nothing of the last one stays in the air
                if (_level != null) { EffectReplacements.KillAll(); _pending.Clear(); }
                _level = s.World.Level;
            }
            bool frozen = s.World.Paused || s.Menus.EscMenu || GameStateView.Frozen;
            float dt = _clock.Advance(s.Update, view.Alpha, frozen);
            var camera = StateView3D.ClassicCamera;
            var context = new EffectContext(dt, _clock.Now, s, camera, camera != null && !camera.allowHDR, null, Matrix4x4.identity);
            // An event of update U shows in snapshot U + 1: it is due halfway into the frames' move to that
            // snapshot. One the frames are far from (a loaded save) is dropped.
            int kept = 0;
            for (int i = 0; i < _pending.Count; i++)
            {
                var p = _pending[i];
                double due = p.Event.Update + 0.5;
                if (_clock.Shown < due && due - _clock.Shown < 90) { _pending[kept++] = p; continue; }
                if (_clock.Shown - due > 90) continue;
                var actor = p.Event.Slot >= 0 ? world.ActorRoot((ushort)p.Event.Slot) : null;
                p.Handler.OnEvent(p.Event, context.With(actor, Matrix4x4.Translate(p.Event.Position)));
                _test?.Fired(p.Event);
            }
            _pending.RemoveRange(kept, _pending.Count - kept);
            // Some bosses (Geneaux) leave the battle without the game calling its death effect at all. The watcher
            // has seen the battler alive and now gone; give that one death the same replacement route.
            _actorDeaths.Tick(s, d => FallbackDeath(d, world, context));
            EffectReplacements.Tick(context, view.Alpha);
            _test?.Tick(host, world, s, dt);
        }

        private void FallbackDeath(ActorDeathWatch.Death d, StateView3D world, in EffectContext context)
        {
            uint serial = 0x8000_0000u | (++_syntheticSerial & 0xffffu);
            var actor = d.Slot >= 0 ? world.ActorRoot((ushort)d.Slot) : null;
            var position = actor != null ? actor.position : d.Position;
            var e = new FxEvent(FxEvent.Death, d.Update, d.Slot, (uint)d.ActorId, (uint)d.Battler, 3, 0, 0x2a, position, serial);
            _test?.Saw(e, context.State);
            if (EffectReplacements.Take(e, context.State.World.Level) is not EffectReplacement handler)
            {
                _test?.Left(e, context.State);
            }
            else
            {
                Taken++;
                handler.OnEvent(e, context.With(actor, Matrix4x4.Translate(position)));
                _test?.Fired(e);
            }
            // The game does not drive this actor's alpha: give the body the ordinary death fade in either look.
            world.FadeActor((ushort)d.Slot, d.Update, 16);
        }

        public void Dispose()
        {
            Looks.LiveLook.Changed -= OnLook;
            EffectReplacements.Reset();
        }
    }

    /// <summary>
    /// Lane R1b: "Pyreflies: Smoke / Classic" (<see cref="UserSettings.ClassicPyreflies"/>, default Smoke) as it takes
    /// effect. <c>--pyreflies=smoke|classic</c> sets it for the run; under <c>--look=classic</c> it is Classic unless
    /// the run asks otherwise (and the Classic look, pinned or live, switches every recreated effect off anyway).
    /// </summary>
    public static class PyreflyLook
    {
        /// <summary>This run's override, or null (read once: nothing is parsed per frame).</summary>
        public static readonly bool? Forced = Override(GameSettings.Arg("pyreflies"), Looks.LiveLook.ClassicOnly);

        public static bool? Override(string arg, bool forceClassic) => arg switch
        {
            "smoke" or "on" => true,
            "classic" or "off" => false,
            _ => forceClassic ? false : (bool?)null,
        };

        /// <summary>Whether a fiend's death draws the Smoke pyreflies, by <paramref name="settings"/> and the run's override.</summary>
        public static bool Smoke(UserSettings settings) => Smoke(settings, Forced);
        public static bool Smoke(UserSettings settings, bool? forced) => forced ?? !settings.ClassicPyreflies;
        /// <summary>The setting's name for the menu.</summary>
        public static string Label(UserSettings settings) => Label(settings, Forced, Looks.LiveLook.Classic);
        /// <summary>The label for a given override and look: under <c>--look=classic</c> the game's own are drawn whatever the rest says.</summary>
        public static string Label(UserSettings settings, bool? forced, bool forceClassic) =>
            forceClassic ? "Classic (Classic look)"
            : forced is bool f ? (f ? "Smoke" : "Classic") + " (this run)"
            : settings.ClassicPyreflies ? "Classic" : "Smoke";
    }
}
