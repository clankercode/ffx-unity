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
        private readonly List<FxEvent> _pendingShatters = new(8);
        private readonly StoneCrumble _stoneCrumble = new();
        // lane B447: the table's cutscene deaths (Seymour Flux on Gagazet), which send no effect event
        private readonly CutsceneDeaths.Watcher _cutsceneDeaths = new();
        /// <summary>Lane B447: bursts the cutscene-death table played since the start (for the checks).</summary>
        internal int CutsceneDeathBursts => _cutsceneDeaths.Played;
        private EffectClock _clock;
        private string _level;
        private bool _master = true, _pyreflies = true, _footsteps = true, _applied;
        private readonly FxSelfTest _test;
        /// <summary>Events the game made, and those a replacement took, since the start (for the checks).</summary>
        public int Seen { get; private set; }
        public int Taken { get; private set; }
        public double Now => _clock.Now;
        /// <summary>Lane B193: total petrify shatter events observed in any look (for self-tests).</summary>
        internal int ObservedShatters { get; private set; }
        /// <summary>Lane B193: Remastered stone shatter debris (runs alongside the game's shatter VFX).</summary>
        public StoneCrumble StoneCrumble => _stoneCrumble;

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
            if (EffectReplacements.Master && !_master) { _pending.Clear(); _pendingShatters.Clear(); _stoneCrumble.Kill(); EffectReplacements.KillAll(); EffectReplacements.ForgetTaken(); }
            if (!_master || classic) { _pendingShatters.Clear(); _stoneCrumble.Kill(); }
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
                // Lane B193: petrify shatter keeps the game's own shatter VFX (not taken) and adds Remastered stone crumble.
                if (StoneCrumble.IsShatterEvent(e))
                {
                    ObservedShatters++;
                    if (_master && !Looks.LiveLook.Classic && !ActorStoneLook.Disabled && _pendingShatters.Count < 16)
                        _pendingShatters.Add(e);
                }
                if (EffectReplacements.Take(e, s.World.Level) is not EffectReplacement handler) { _test?.Left(e, s); continue; }
                Taken++;
                _test?.Took(e);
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
                if (_level != null) { EffectReplacements.KillAll(s.World.Level); _pending.Clear(); _pendingShatters.Clear(); _stoneCrumble.Kill(); }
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
                bool fallback = IsFallbackDeath(p.Event);
                // lane B581: a fallback death goes off once the game stopped drawing the body, so its body is kept
                // while it is still drawn (before and during the hold); the burst then leaves from it, sized by it
                if (fallback && p.Handler is PyreSmoke keeper) keeper.KeepBody((ushort)p.Event.Slot, s.Update);
                double due = p.Event.Update + 0.5;
                if (_clock.Shown < due && due - _clock.Shown < 90) { _pending[kept++] = p; continue; }
                var release = FallbackRelease.Fire;
                bool bodyDrawn = false, gameDissolves = false;
                if (fallback)
                {
                    // Review (B181): the native side sends a death without a game effect part a few updates after the
                    // KO, often while the killing spell still plays. The game's own end of the body comes later: an
                    // enemy aeon's departure dissolve (magic 161, drawn by the game's VFX pass) or a boss popped out
                    // of the draw. The pyreflies wait for it, so they start with the game's death, never before.
                    ushort slot = (ushort)p.Event.Slot;
                    bodyDrawn = BodyDrawn(s, slot);
                    gameDissolves = world.GameDissolves(slot);
                    release = Release(bodyDrawn, gameDissolves, s.Update, p.Event.Update, Revived(s, (int)p.Event.BattleActor));
                    // dev check (--fx-plant-hold-cap=N): the old wait cap back, so the self-test's rule is seen to fail
                    if (release == FallbackRelease.Hold && PlantHoldCap > 0 && s.Update - p.Event.Update >= PlantHoldCap)
                        release = FallbackRelease.FireAndFade;
                    if (release == FallbackRelease.Hold) { _pending[kept++] = p; continue; }
                    if (release == FallbackRelease.Drop || release == FallbackRelease.Undone)
                    {
                        (p.Handler as PyreSmoke)?.ForgetKeptBody(p.Event.Slot);
                        _test?.Released(p.Event, release, bodyDrawn, gameDissolves);
                        continue;
                    }
                }
                else if (_clock.Shown - due > 90) continue;
                var actor = p.Event.Slot >= 0 ? world.ActorRoot((ushort)p.Event.Slot) : null;
                p.Handler.OnEvent(p.Event, context.With(actor, Matrix4x4.Translate(p.Event.Position)));
                // A boss death without a native op_et_eff part (D == 0) gets no actor alpha from the game;
                // fade its body in Remastered only (Classic stays the game's own look). Only one the pyreflies take
                // (lane B160: a boss the game keeps for a cutscene is never reported by the native side). Review
                // (B181): never over a body the game dissolves itself; its own alpha is the fade.
                if (fallback && release == FallbackRelease.FireAndFade)
                    world.FadeActor((ushort)p.Event.Slot, s.Update + 1, 16);
                if (fallback) _test?.Released(p.Event, release, bodyDrawn, gameDissolves);
                _test?.Fired(p.Event);
            }
            _pending.RemoveRange(kept, _pending.Count - kept);
            if (_pendingShatters.Count > 0)
            {
                int keptShatters = 0;
                for (int i = 0; i < _pendingShatters.Count; i++)
                {
                    var se = _pendingShatters[i];
                    double due = se.Update + 0.5;
                    if (_clock.Shown < due && due - _clock.Shown < 90) { _pendingShatters[keptShatters++] = se; continue; }
                    if (Math.Abs(_clock.Shown - due) >= 90) continue;
                    if (_master && !Looks.LiveLook.Classic)
                        _stoneCrumble.Spawn(se, world);
                }
                _pendingShatters.RemoveRange(keptShatters, _pendingShatters.Count - keptShatters);
            }
            if (_master && !Looks.LiveLook.Classic) _stoneCrumble.Tick(dt, camera);
            else _stoneCrumble.Kill();
            // lane B447: Classic and the pyreflies switch off leave the game's own fade alone
            if (_master && _pyreflies && !Looks.LiveLook.Classic)
                _cutsceneDeaths.Tick(s, dt, camera, EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke);
            else _cutsceneDeaths.Kill();
            EffectReplacements.Tick(context, view.Alpha);
            _test?.Tick(host, world, s, dt);
        }

        /// <summary>
        /// A death the native side made up because the game started no effect part for it (D == 0: a boss's own end,
        /// an enemy aeon), one the pyreflies take. Its body's end is the game's, so its moment is held (<see cref="Release"/>).
        /// </summary>
        public static bool IsFallbackDeath(in FxEvent e) => e.Kind == FxEvent.Death && e.D == 0 && e.Slot >= 0 && PyreSmoke.IsFiendDeath(e);

        /// <summary>What a held fallback death does this frame.</summary>
        public enum FallbackRelease
        {
            /// <summary>The game still draws the body as before the death (the killing spell plays): wait.</summary>
            Hold,
            /// <summary>The game dissolves the body in its VFX pass (an aeon's departure): pyreflies now, the game's alpha fades it.</summary>
            Fire,
            /// <summary>The game dropped the body from its draw: pyreflies now and our fade of the body.</summary>
            FireAndFade,
            /// <summary>A death from before a load (the updates went back): forgotten.</summary>
            Drop,
            /// <summary>
            /// Review (B428): the game took the KO back (a revive, MsRelife clears <c>+0xdcc</c>) while the death was
            /// held: forgotten, no pyreflies and no fade. A later KO sends its own death.
            /// </summary>
            Undone,
        }

        /// <summary>
        /// Kept for callers and tests that name it: once 150 updates (5 s at 30 a second) bounded the wait. Lane B428:
        /// a body the game still draws is never timed out (a dead Magus Sister stays drawn until the last one falls),
        /// so no wait cap applies; the hold ends with the game's own end of the body or with the level.
        /// </summary>
        public const uint FallbackHoldCap = 150;

        /// <summary>Dev check only (<c>--fx-plant-hold-cap=N</c>, 0 = off): a planted fault, the old wait cap.</summary>
        private static readonly uint PlantHoldCap = (uint)Math.Max(GameSettings.Int("fx-plant-hold-cap", 0), 0);

        /// <summary>
        /// Review (B181): when a fallback death (<see cref="IsFallbackDeath"/>) made at <paramref name="eventUpdate"/> goes
        /// off, at update <paramref name="update"/>: when the game starts its own end of the body: it hands it to its VFX
        /// pass (<paramref name="gameDissolves"/>: pyreflies, the game's alpha fades it) or stops drawing it
        /// (<paramref name="bodyDrawn"/> false: pyreflies and our fade). Updates going back (a load) drop it.
        /// Lane B428: no time limit while the game still draws the body as before. A group's members (the Magus
        /// Sisters) stay drawn in their death pose until the group's last death, then the game dissolves them all; a
        /// cap faded them early and the game showed them again for its own dissolve. The hold ends with the level
        /// (<see cref="Tick"/> clears it on a level change, so a battle's end takes what is left).
        /// </summary>
        public static FallbackRelease Release(bool bodyDrawn, bool gameDissolves, uint update, uint eventUpdate, bool revived = false)
        {
            if (update < eventUpdate) return FallbackRelease.Drop;
            // Review (B428): with no cap a held death outlives a revive; it must not fire with the next KO's own death
            if (revived) return FallbackRelease.Undone;
            if (gameDissolves) return FallbackRelease.Fire;
            if (!bodyDrawn) return FallbackRelease.FireAndFade;
            return FallbackRelease.Hold;
        }

        /// <summary>
        /// Review (B428): whether the monster of a held death lives again: still in the battle (listed) and no longer
        /// KO'd (<c>+0xdcc</c> 0, which only MsRelife does once it is set). One that left the battle is not revived.
        /// </summary>
        internal static bool Revived(Snapshot s, int battler)
        {
            var battlers = s.Battlers;
            for (int i = 0; i < battlers.Count; i++)
                if (battlers[i].Index == battler) return !battlers[i].Dead;
            return false;
        }

        /// <summary>
        /// Whether the game still has the body in <paramref name="slot"/> as before the death: drawn the normal way, or
        /// only out of the battle camera's shot (a cut during the killing spell is not the game's end of it).
        /// </summary>
        private static bool BodyDrawn(Snapshot s, ushort slot)
        {
            var actors = s.Actors;
            int magic = s.Effects.Magic;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Slot != slot) continue;
                return GameStateView.Drawn(a) || GameStateView.HiddenByBattleCamera(a, magic) || GameStateView.CulledByGameCamera(a, magic);
            }
            return false;
        }

        public void Dispose()
        {
            Looks.LiveLook.Changed -= OnLook;
            _stoneCrumble.Dispose();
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
