// FFXU (lane R1, fx-remaster): the registry of recreated effects.
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>What a replacement gets each time it is called.</summary>
    public readonly struct EffectContext
    {
        /// <summary>Seconds since the last frame on the game's clock (<see cref="EffectClock"/>): 0 while the game is paused or held.</summary>
        public readonly float Dt;
        /// <summary>The game's clock, seconds.</summary>
        public readonly double Time;
        /// <summary>The snapshot the frame interpolates to.</summary>
        public readonly Snapshot State;
        /// <summary>The camera that draws the world.</summary>
        public readonly Camera Camera;
        /// <summary>The camera's target holds display (gamma) values, as the classic path's does; false in linear HDR.</summary>
        public readonly bool Gamma;
        /// <summary>The event's character this frame (interpolated as the characters are), or null.</summary>
        public readonly Transform Actor;
        /// <summary>The effect's place this frame: the event's position, or the centre of the classic effect's draws (interpolated).</summary>
        public readonly Matrix4x4 Anchor;
        public EffectContext(float dt, double time, Snapshot state, Camera camera, bool gamma, Transform actor, Matrix4x4 anchor)
        { Dt = dt; Time = time; State = state; Camera = camera; Gamma = gamma; Actor = actor; Anchor = anchor; }
        public EffectContext With(Transform actor, Matrix4x4 anchor) => new(Dt, Time, State, Camera, Gamma, actor, anchor);
    }

    /// <summary>
    /// A recreated effect: FFXU's own version of one of the game's effects, registered under the effect's key
    /// (<see cref="EffectReplacements"/>). One object serves every instance of its effect and pools what it shows.
    /// It must not allocate per frame in steady state.
    /// </summary>
    public abstract class EffectReplacement : IDisposable
    {
        /// <summary>
        /// Asked as soon as the game makes the event: whether this replacement takes it. When it does, the classic
        /// draws of the event's own effect are skipped. No side effects: <see cref="OnEvent"/> follows.
        /// </summary>
        public virtual bool Accepts(in FxEvent e) => true;
        /// <summary>The event it accepted, when the frames reach it (the views run one update behind the game).</summary>
        public virtual void OnEvent(in FxEvent e, in EffectContext c) { }
        /// <summary>The classic effect of id <paramref name="id"/> started being drawn (its draws are skipped from now).</summary>
        public virtual void OnStart(string id, in EffectContext c) { }
        /// <summary>The classic effect is no longer drawn: let what is showing end in its own time.</summary>
        public virtual void OnStop(string id, in EffectContext c) { }
        /// <summary>Every frame. For an effect id that is being drawn, <paramref name="id"/> and its anchor; else id is null.</summary>
        public virtual void Tick(string id, in EffectContext c) { }
        /// <summary>Everything off now (a map change, the setting switched off).</summary>
        public virtual void Kill() { }
        public virtual void Dispose() { }
        /// <summary>Instances started since the start, and those showing now (for the checks and the debug views).</summary>
        public virtual int Started => 0;
        public virtual int Showing => 0;
        /// <summary>One line on what it is showing.</summary>
        public virtual string Describe() => "";
    }

    /// <summary>
    /// Lane B197: a recreated effect that stands in for some of an effect's draws, not all of them (the field
    /// pyreflies: the wisp cards of a program that also draws orbs or models). It sees each capture the frames show
    /// before its draws are gone through (<see cref="Capture"/>), and is asked per draw (<see cref="SkipsDraw"/>).
    /// Registered with <see cref="EffectReplacements.RegisterDrawFilter"/>; ticked every frame with a null id.
    /// </summary>
    public abstract class EffectDrawFilter : EffectReplacement
    {
        /// <summary>
        /// The capture to show was chosen (a new one, or the same one again after a look switch): its draws, the
        /// stable effect id of each (null: none) and the room's level. Called only while the filter is switched on.
        /// </summary>
        public abstract void Capture(Effects.EffectDrawView.Frame frame, Func<int, string> idOf, string level);
        /// <summary>Whether the classic draw <paramref name="draw"/> of the last <see cref="Capture"/> is hidden.</summary>
        public abstract bool SkipsDraw(int draw);
        /// <summary>Lane B331: read-only check matching <see cref="SkipsDraw"/> without mutating counters.</summary>
        public virtual bool IsDrawSkipped(int draw) => SkipsDraw(draw);
        /// <summary>
        /// A map change to <paramref name="level"/>. The new room's capture may already be read (its cards hidden and
        /// stood in for); a filter that keyed itself to that level keeps it. Default: <see cref="EffectReplacement.Kill"/>.
        /// </summary>
        public virtual void KillForLevel(string level) => Kill();
    }

    /// <summary>
    /// The seam between the game's effects and FFXU's own. A replacement is registered under a key:
    /// <list type="bullet">
    /// <item>an effect's stable id as <c>EffectView</c> gives it: <c>bsil00-fp15</c> (a map's field program) or
    /// <c>magic-01e1</c> (a spell);</item>
    /// <item>a game event: <see cref="DeathKey"/>, or <see cref="FootstepKey"/> for a surface (<see cref="FootSurfaces"/>).</item>
    /// </list>
    /// While a replacement is registered and switched on, <c>EffectDrawView</c> skips the classic draws of that id or
    /// event; the game still runs the effect's logic, sound and timing. Each registration names a setting
    /// (<see cref="SetEnabled"/>); <see cref="Master"/> is the "Effects: Classic / Remastered" switch.
    /// </summary>
    public static class EffectReplacements
    {
        public const string DeathKey = "event-death", FootstepPrefix = "event-footstep-";
        public static string FootstepKey(string surface) => FootstepPrefix + surface;

        private sealed class Entry
        {
            public string Key, Setting;
            public EffectReplacement Handler;
            public bool Event, Drawn, Active;
            public Vector3 Sum, Centre, PreviousCentre;
            public int Points;
        }

        private static readonly Dictionary<string, Entry> Entries = new();
        private static readonly List<Entry> Ordered = new();
        // lane B197: the per-draw replacements, each with its switch
        private static readonly List<(EffectDrawFilter Filter, string Setting)> Filters = new();
        private static readonly Dictionary<string, bool> Settings = new();
        private static readonly Dictionary<string, string> FootstepKeys = new();
        // the events whose classic draws are skipped: owner keys, the newest RememberedEvents of them
        private const int RememberedEvents = 256;
        // both hold one more than is remembered for a moment (the new event goes in before the oldest goes out),
        // and are sized for that from the start: taking an event never grows them
        private static readonly HashSet<uint> Taken = new(RememberedEvents + 1);
        private static readonly Queue<uint> TakenOrder = new(RememberedEvents + 1);

        /// <summary>Lane B161: native owner-word top byte for battle Firestrike weapon fire (<c>fxevents::KIND_WEAPON_FIRE</c>).</summary>
        public const uint KindWeaponFire = 5;
        /// <summary>Lane B161: when true (Remastered weapon fire on), Classic <see cref="KindWeaponFire"/> draws are skipped.</summary>
        public static bool SkipWeaponFire { get; set; }
        /// <summary>Lane B161: true while in battle with weapon fire active so captures always wait for <c>FxOwners</c>.</summary>
        public static bool NeedsWeaponFireOwners { get; set; }
        /// <summary>
        /// Lane B178: the characters (bit per <c>g_ChrArray</c> slot, the owner word's low byte) whose weapon fire is
        /// drawn Remastered this frame. Only their classic draws are skipped; a weapon whose flame is not placed (not
        /// shown, or its kind left Classic) keeps the game's own sprites. Null: none (outside a battle with weapon fire).
        /// </summary>
        public static ulong[]? WeaponFireTaken { get; set; }

        internal static bool WeaponFireTakenFor(uint owner)
        {
            var mask = WeaponFireTaken;
            if (mask == null) return false;
            int chr = (int)(owner & 0xFFu);
            return chr < mask.Length * 64 && (mask[chr >> 6] & (1UL << (chr & 63))) != 0;
        }

        private static uint _lastTaken;
        /// <summary>
        /// The host's question: whether a capture of update <paramref name="update"/> may hold the classic draws of
        /// an event a replacement took (one was taken in the last 20 seconds of updates), or battle weapon fire.
        /// Its draws can then only be shown with their owners.
        /// </summary>
        public static bool NeedsOwners(uint update) =>
            Master && ((Taken.Count != 0 && update - _lastTaken < 600u) || (SkipWeaponFire && NeedsWeaponFireOwners));

        private static bool _master = true;
        /// <summary>"Effects: Classic / Remastered": false draws every effect the classic way.</summary>
        public static bool Master
        {
            get => _master;
            set
            {
                if (_master == value) return;
                _master = value;
                // lane B197: flipping Effects Classic <-> Remastered while paused changes which draws per-draw filters hide
                if (Filters.Count > 0) Effects.EffectsRuntime.Instance?.Draw?.RequestRebuild();
            }
        }
        /// <summary>Classic draws skipped since the start (for the checks).</summary>
        public static long SkippedDraws { get; private set; }

        /// <summary>
        /// Registers <paramref name="handler"/> for <paramref name="key"/>, replacing (and disposing) an earlier one.
        /// <paramref name="setting"/> names its own switch (on unless <see cref="SetEnabled"/> says otherwise).
        /// </summary>
        public static void Register(string key, EffectReplacement handler, string setting = null)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("an effect key is needed", nameof(key));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Unregister(key);
            var entry = new Entry { Key = key, Handler = handler, Setting = setting ?? key, Event = key.StartsWith("event-", StringComparison.Ordinal) };
            Entries.Add(key, entry); Ordered.Add(entry);
        }

        /// <summary>
        /// Lane B197: registers a per-draw replacement under <paramref name="setting"/> (its switch, as for
        /// <see cref="Register"/>). Registering the same filter again changes nothing.
        /// </summary>
        public static void RegisterDrawFilter(EffectDrawFilter filter, string setting)
        {
            if (filter == null) throw new ArgumentNullException(nameof(filter));
            if (string.IsNullOrEmpty(setting)) throw new ArgumentException("a setting is needed", nameof(setting));
            foreach (var f in Filters) if (ReferenceEquals(f.Filter, filter)) return;
            Filters.Add((filter, setting));
        }

        /// <summary>Lane B197: removes (and kills) a per-draw replacement; the caller disposes it.</summary>
        public static bool UnregisterDrawFilter(EffectDrawFilter filter)
        {
            for (int i = 0; i < Filters.Count; i++)
            {
                if (!ReferenceEquals(Filters[i].Filter, filter)) continue;
                Filters.RemoveAt(i);
                filter.Kill();
                return true;
            }
            return false;
        }

        /// <summary>Lane B197: whether <paramref name="filter"/> is registered.</summary>
        public static bool IsDrawFilterRegistered(EffectDrawFilter filter)
        {
            foreach (var f in Filters) if (ReferenceEquals(f.Filter, filter)) return true;
            return false;
        }

        private static bool FilterOn(string setting) => Master && IsEnabled(setting);

        /// <summary>
        /// Lane B197, the host's call (EffectDrawView): the capture to show was chosen; each per-draw replacement
        /// that is switched on sees it before its draws are gone through.
        /// </summary>
        public static void CaptureDraws(Effects.EffectDrawView.Frame frame, Func<int, string> idOf, string level)
        {
            if (Filters.Count == 0) return;
            for (int i = 0; i < Filters.Count; i++)
                if (FilterOn(Filters[i].Setting)) Filters[i].Filter.Capture(frame, idOf, level);
        }

        /// <summary>Lane B331: read-only check matching <see cref="SkipsDraw"/> without incrementing <see cref="SkippedDraws"/>.</summary>
        public static bool IsDrawSkipped(int draw)
        {
            for (int i = 0; i < Filters.Count; i++)
            {
                var f = Filters[i];
                if (FilterOn(f.Setting) && f.Filter.IsDrawSkipped(draw)) return true;
            }
            return false;
        }

        /// <summary>Lane B197, the host's call: whether a per-draw replacement hides the shown capture's draw <paramref name="draw"/>.</summary>
        public static bool SkipsDraw(int draw)
        {
            for (int i = 0; i < Filters.Count; i++)
            {
                var f = Filters[i];
                if (!FilterOn(f.Setting) || !f.Filter.SkipsDraw(draw)) continue;
                SkippedDraws++;
                return true;
            }
            return false;
        }

        public static bool Unregister(string key)
        {
            if (key == null || !Entries.TryGetValue(key, out var entry)) return false;
            Entries.Remove(key); Ordered.Remove(entry);
            entry.Handler.Kill();
            bool shared = false;
            foreach (var other in Ordered) shared |= ReferenceEquals(other.Handler, entry.Handler);
            if (!shared) entry.Handler.Dispose();
            return true;
        }

        /// <summary>Switches the replacements registered with <paramref name="setting"/> on or off.</summary>
        public static void SetEnabled(string setting, bool on)
        {
            bool was = IsEnabled(setting);
            Settings[setting] = on;
            // lane B197: a per-draw replacement switched either way changes which of the shown capture's draws are
            // hidden: build it again now (paused in the options, no new capture would come)
            if (was != on)
                foreach (var f in Filters)
                    if (f.Setting == setting) { Effects.EffectsRuntime.Instance?.Draw?.RequestRebuild(); break; }
            if (on) return;
            foreach (var entry in Ordered) if (entry.Setting == setting) { entry.Handler.Kill(); entry.Active = false; }
            foreach (var f in Filters) if (f.Setting == setting) f.Filter.Kill();
        }
        public static bool IsEnabled(string setting) => !Settings.TryGetValue(setting, out bool on) || on;
        public static bool IsRegistered(string key) => key != null && Entries.ContainsKey(key);
        /// <summary>The replacement registered under <paramref name="key"/>, or null.</summary>
        public static EffectReplacement Find(string key) => key != null && Entries.TryGetValue(key, out var entry) ? entry.Handler : null;
        private static bool On(Entry entry) => Master && IsEnabled(entry.Setting);
        /// <summary>
        /// Why nothing stands in for <paramref name="key"/>'s effect, for the checks: null when a replacement is
        /// registered and switched on (it may still refuse an event: <see cref="EffectReplacement.Accepts"/>).
        /// </summary>
        public static string WhyOff(string key)
        {
            if (key == null || !Entries.TryGetValue(key, out var entry)) return $"no replacement is registered under {key ?? "(no key)"}";
            if (!Master) return "the effects are switched to Classic";
            return IsEnabled(entry.Setting) ? null : $"the '{entry.Setting}' switch is off";
        }
        /// <summary>
        /// Some replacement is registered and switched on: it stands in for its classic effect whenever the game
        /// plays it. False is "Effects: Classic" in effect, whatever was asked for.
        /// </summary>
        public static bool AnyOn
        {
            get
            {
                if (!Master) return false;
                foreach (var entry in Ordered) if (IsEnabled(entry.Setting)) return true;
                foreach (var f in Filters) if (IsEnabled(f.Setting)) return true;
                return false;
            }
        }
        /// <summary>The keys that are on, for the log: "classic", or "remastered (key, key)".</summary>
        public static string Describe()
        {
            if (!AnyOn) return "classic";
            var text = new System.Text.StringBuilder("remastered (");
            bool first = true;
            foreach (var entry in Ordered)
            {
                if (!IsEnabled(entry.Setting)) continue;
                if (!first) text.Append(", ");
                text.Append(entry.Key); first = false;
            }
            foreach (var f in Filters)
            {
                if (!IsEnabled(f.Setting)) continue;
                if (!first) text.Append(", ");
                text.Append(f.Filter.GetType().Name); first = false;
            }
            return text.Append(')').ToString();
        }

        /// <summary>Removes everything (the game's end; the tests).</summary>
        public static void Reset()
        {
            foreach (var entry in Ordered) { entry.Handler.Kill(); entry.Handler.Dispose(); }
            foreach (var f in Filters) { f.Filter.Kill(); f.Filter.Dispose(); }
            Filters.Clear();
            Entries.Clear(); Ordered.Clear(); Settings.Clear(); Taken.Clear(); TakenOrder.Clear(); FootstepKeys.Clear();
            _lastTaken = 0;
            SkipWeaponFire = false;
            NeedsWeaponFireOwners = false;
            WeaponFireTaken = null;
            Array.Clear(NewestSerial, 0, 2); Array.Clear(AnyOffered, 0, 2);
            Master = true; SkippedDraws = 0;
        }

        /// <summary>The key a game event is registered under, or null (a footstep on a surface without a name).</summary>
        public static string KeyOf(in FxEvent e, string level)
        {
            if (e.Kind == FxEvent.Death) return DeathKey;
            if (e.Kind != FxEvent.Footstep || FootSurfaces.Of(e, level) is not string surface) return null;
            if (!FootstepKeys.TryGetValue(surface, out var key)) FootstepKeys.Add(surface, key = FootstepKey(surface));
            return key;
        }

        /// <summary>
        /// The game made <paramref name="e"/>: the replacement that takes it, or null (then the classic effect is
        /// drawn). A taken event's classic draws are skipped from now on.
        /// </summary>
        public static EffectReplacement Take(in FxEvent e, string level)
        {
            int kind = e.Kind == FxEvent.Footstep ? 0 : e.Kind == FxEvent.Death ? 1 : -1;
            if (kind >= 0) { NewestSerial[kind] = e.Serial; AnyOffered[kind] = true; }
            if (KeyOf(e, level) is not string key || !Entries.TryGetValue(key, out var entry) || !On(entry) || !entry.Handler.Accepts(e))
                return null;
            _lastTaken = e.Update;
            if (Taken.Add(e.OwnerKey))
            {
                if (TakenOrder.Count >= RememberedEvents) Taken.Remove(TakenOrder.Dequeue());
                TakenOrder.Enqueue(e.OwnerKey);
            }
            return entry.Handler;
        }

        /// <summary>Lane B331: read-only check matching <see cref="Skips"/> without incrementing <see cref="SkippedDraws"/>.</summary>
        public static bool IsSkipped(string id, uint owner)
        {
            if (owner != 0)
            {
                uint kind = owner >> 24;
                return kind == KindWeaponFire
                    ? (Master && SkipWeaponFire && WeaponFireTakenFor(owner))
                    : Taken.Contains(FxEvent.OwnerKeyOfWord(owner));
            }
            return id != null && Entries.TryGetValue(id, out var entry) && !entry.Event && On(entry);
        }

        /// <summary>
        /// Whether a classic draw is skipped: <paramref name="id"/> is its effect's stable id (null: none),
        /// <paramref name="owner"/> its recreated-effect owner word (0: none). <c>EffectDrawView</c> asks per draw.
        /// </summary>
        public static bool Skips(string id, uint owner)
        {
            bool skip = IsSkipped(id, owner);
            if (skip) SkippedDraws++;
            return skip;
        }

        // the newest serial offered to Take, per event kind (footstep, death)
        private static readonly uint[] NewestSerial = new uint[2];
        private static readonly bool[] AnyOffered = new bool[2];
        /// <summary>
        /// Whether the event a draw's owner word names was offered to <see cref="Take"/> already (taken or left to
        /// the classic effect). False: the draw is of an event the game made after the last poll, so nothing has
        /// decided about it yet. The checks count such draws; there must be none.
        /// </summary>
        public static bool Offered(uint ownerWord)
        {
            uint topKind = ownerWord >> 24;
            if (topKind == KindWeaponFire) return true;
            int kind = (int)topKind - 3;
            if (kind < 0 || kind > 1 || !AnyOffered[kind]) return false;
            return (ushort)((ownerWord >> 8) - NewestSerial[kind]) is 0 or >= 0x8000;
        }

        /// <summary>The host's call (EffectDrawView): a new capture's draws are about to be gone through.</summary>
        public static void BeginCapture()
        {
            foreach (var entry in Ordered)
            {
                if (entry.Event) continue;
                entry.PreviousCentre = entry.Centre;
                entry.Drawn = false; entry.Sum = Vector3.zero; entry.Points = 0;
            }
        }

        /// <summary>The host's call: a skipped draw of effect <paramref name="id"/>; its vertices place the replacement.</summary>
        public static void NoteSkipped(string id, Vector3[] positions, int first, int count)
        {
            if (id == null || !Entries.TryGetValue(id, out var entry)) return;
            entry.Drawn = true;
            for (int i = first; i < first + count; i++) entry.Sum += positions[i];
            entry.Points += count;
            if (entry.Points > 0) entry.Centre = entry.Sum / entry.Points;
        }

        /// <summary>
        /// The host's call, once a frame after the classic draws were gone through: starts and stops the id-keyed
        /// replacements and ticks every replacement. <paramref name="alpha"/> is the frame's place between the last
        /// two captures.
        /// </summary>
        public static void Tick(in EffectContext c, float alpha)
        {
            EffectReplacement last = null;
            foreach (var entry in Ordered)
            {
                bool on = On(entry);
                if (!entry.Event)
                {
                    bool drawn = entry.Drawn && on;
                    var at = entry.Active ? Vector3.Lerp(entry.PreviousCentre, entry.Centre, alpha) : entry.Centre;
                    var here = c.With(null, Matrix4x4.Translate(at));
                    if (drawn && !entry.Active) { entry.Active = true; entry.PreviousCentre = entry.Centre; entry.Handler.OnStart(entry.Key, here); }
                    else if (!drawn && entry.Active) { entry.Active = false; entry.Handler.OnStop(entry.Key, here); }
                    if (entry.Active) { entry.Handler.Tick(entry.Key, here); continue; }
                }
                // a handler registered under several keys ticks once
                if (ReferenceEquals(entry.Handler, last)) continue;
                bool earlier = false;
                foreach (var other in Ordered)
                {
                    if (ReferenceEquals(other, entry)) break;
                    earlier |= ReferenceEquals(other.Handler, entry.Handler);
                }
                if (!earlier) entry.Handler.Tick(null, c);
                last = entry.Handler;
            }
            // lane B197: the per-draw replacements, once a frame while on
            for (int i = 0; i < Filters.Count; i++)
                if (FilterOn(Filters[i].Setting)) Filters[i].Filter.Tick(null, c);
        }

        /// <summary>
        /// Lane B67: forgets the events taken so far, so their classic draws are drawn again (the Classic look was
        /// switched on with a replacement in the air: the game's own effect takes over where it is).
        /// </summary>
        public static void ForgetTaken()
        {
            Taken.Clear(); TakenOrder.Clear();
            _lastTaken = 0;
        }

        /// <summary>Everything showing off now (a map change to <paramref name="level"/>, or the master switch: null).</summary>
        public static void KillAll(string level = null)
        {
            foreach (var entry in Ordered) { entry.Handler.Kill(); entry.Active = false; }
            foreach (var f in Filters)
                if (level != null) f.Filter.KillForLevel(level);
                else f.Filter.Kill();
        }
    }
}
