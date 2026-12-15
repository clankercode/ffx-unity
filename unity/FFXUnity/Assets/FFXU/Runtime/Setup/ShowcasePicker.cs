// FFXU (lane B414, loading-showcase-models): what the loading showcase turns, drawn at random from three
// resident pools - gear, staged aeons, held party members.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// Chooses the loading showcase's model among three pools of what is already resident (the rule: the showcase
    /// never adds load during a wait): the weapons and objects <see cref="ShowcaseMemory"/> saw the library hold
    /// (the only pool before B414), the aeons <see cref="DebugTools.AeonModelCache"/> has staged, and the party
    /// members <see cref="DebugTools.PartyModelCache"/> has staged (both borrow/return; a busy entry is skipped,
    /// never stolen). One of the pools that has a model is drawn at random, then one of its models, and the model
    /// shown last is not drawn again while anything else is resident, so consecutive screens differ. Party members and
    /// aeons the save has not joined yet are never drawn (review of lane B414).
    /// <para>
    /// <see cref="Peek"/> remembers what it drew until <see cref="Commit"/>, so <c>LoadingView.WantSpare</c> (asked
    /// every frame of play) and <c>Choose</c> (asked once a wait) see the same pick and the spare stages the model
    /// the screen actually adopts. A ready aeon is never a spare: it is borrowed from the cache, not instantiated;
    /// the spare path skips the aeon pool. Nothing here allocates: the pool lists are reused, and a draw touches
    /// only the memory's list, the library's table and the cache's dictionary.
    /// </para>
    /// </summary>
    internal sealed class ShowcasePicker
    {
        internal enum Pool { Gear, Aeons, Party }

        internal readonly struct Pick
        {
            internal readonly string Model, Label;
            internal readonly Pool Pool;
            internal Pick(string model, string label, Pool pool) { Model = model; Label = label; Pool = pool; }
        }

        private readonly Random _random;
        private readonly List<(string Model, string Label)> _gear = new(), _aeons = new(), _party = new();
        private readonly List<string> _aeonNames = new(), _partyNames = new();
        private Pick? _pending;
        private bool _pendingRepeats; // the pending pick is the model shown last: nothing else was resident
        private string _last = "";
        private uint _joined = AllJoined;

        /// <summary>Every party member and aeon counts as joined (tests; and before a save is read).</summary>
        internal const uint AllJoined = uint.MaxValue;

        /// <param name="seed">The random's seed: a test passes one to make a draw repeatable.</param>
        internal ShowcasePicker(int seed) => _random = new Random(seed);

        /// <summary>Time-seeded, for a live run.</summary>
        internal ShowcasePicker() => _random = new Random();

        /// <summary>The model the last <see cref="Commit"/> showed (the next draw never repeats it).</summary>
        internal string Last => _last;

        /// <summary>
        /// How many models each pool had at the last draw (asked by the loading check's per-screen log, so an
        /// empty pool — a weapon never resident, aeons before their preload — is evidence, not a guess).
        /// </summary>
        internal int LastGear { get; private set; }
        internal int LastAeons { get; private set; }
        internal int LastParty { get; private set; }

        /// <summary>
        /// The pick <c>Choose</c> would show now, remembered so repeated asks agree with it until it is committed
        /// (or a re-draw is forced by a pool change: a pick that stopped being resident is drawn anew). Null when no
        /// pool has a model to show.
        /// </summary>
        internal Pick? Peek(ClassicLibrary library, ShowcaseMemory memory) => Peek(library, memory, AllJoined);

        /// <summary>
        /// As <see cref="Peek(ClassicLibrary, ShowcaseMemory)"/>, drawing party members and aeons only from those
        /// <paramref name="joined"/> marks (bit <c>i</c> = the save's character <c>i</c>: 0-6 Tidus..Rikku, 8-17
        /// Valefor..Mindy; review of lane B414: the preload stages all of them, but the screen never shows one the
        /// player has not met).
        /// </summary>
        internal Pick? Peek(ClassicLibrary library, ShowcaseMemory memory, uint joined)
        {
            if (joined != _joined) { _joined = joined; _pending = null; }
            if (_pending is { } held && Valid(held, library)) return held;
            _pending = Draw(library, memory, avoidLast: true);
            _pendingRepeats = false;
            // Only the model shown last is resident (one held weapon, no aeon or party member yet): show it again
            // rather than nothing. Before review of lane B414 the second screen in such a room had no model.
            if (_pending == null && _last.Length > 0)
            {
                _pending = Draw(library, memory, avoidLast: false);
                _pendingRepeats = _pending != null;
            }
            return _pending;
        }

        /// <summary>The save's joined characters as <see cref="Peek(ClassicLibrary, ShowcaseMemory, uint)"/> takes
        /// them (no allocation); 0 when the save is not readable.</summary>
        internal static uint JoinedMask(Api.Save? save)
        {
            if (save == null || !save.Valid) return 0;
            uint mask = 0;
            int n = Math.Min(32, save.Members.Count);
            for (int i = 0; i < n; i++) if (save.Members[i].Joined) mask |= 1u << i;
            return mask;
        }

        /// <summary>The save's character index of a party model (c001..c007 → 0..6) or an aeon (s001.. → 8..17), or -1.</summary>
        internal static int CharacterOf(string model, Pool pool)
        {
            if (pool == Pool.Party)
            {
                var party = DebugTools.PartyModelCache.PartyModels;
                for (int i = 0; i < party.Length; i++) if (party[i] == model) return i;
            }
            else if (pool == Pool.Aeons)
            {
                var aeons = DebugTools.AeonModelCache.AllModels;
                for (int i = 0; i < aeons.Length; i++) if (aeons[i] == model) return 8 + i;
            }
            return -1;
        }

        private bool Joined(string model, Pool pool)
        {
            if (_joined == AllJoined) return true;
            int c = CharacterOf(model, pool);
            return c >= 0 && c < 32 && (_joined & (1u << c)) != 0;
        }

        /// <summary>Commits the pick the screen showed, so the next draw never repeats it.</summary>
        internal void Commit(in Pick pick)
        {
            _last = pick.Model;
            _pending = null;
            _pendingRepeats = false;
        }

        /// <summary>Drops a pick that could not be shown (an aeon that got busy), so the next ask draws anew.</summary>
        internal void Drop() => _pending = null;

        private bool Valid(in Pick pick, ClassicLibrary library)
        {
            if (pick.Model == _last && !_pendingRepeats) return false;
            return pick.Pool switch
            {
                Pool.Aeons => Joined(pick.Model, pick.Pool) && DebugTools.AeonModelCache.IsFree(pick.Model),
                Pool.Party => Joined(pick.Model, pick.Pool) && DebugTools.PartyModelCache.IsFree(pick.Model),
                _ => library.Held("chr", pick.Model) != null,
            };
        }

        private Pick? Draw(ClassicLibrary library, ShowcaseMemory memory, bool avoidLast)
        {
            _gear.Clear(); _aeons.Clear(); _party.Clear();
            string? except = avoidLast && _last.Length > 0 ? _last : null;
            var entries = memory.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Model != except && library.Held("chr", e.Model) != null) _gear.Add((e.Model, e.Name));
            }
            DebugTools.AeonModelCache.CollectFree(_aeonNames, except);
            for (int i = 0; i < _aeonNames.Count; i++)
                if (Joined(_aeonNames[i], Pool.Aeons)) _aeons.Add((_aeonNames[i], ""));
            DebugTools.PartyModelCache.CollectFree(_partyNames, except);
            for (int i = 0; i < _partyNames.Count; i++)
                if (Joined(_partyNames[i], Pool.Party)) _party.Add((_partyNames[i], ""));
            LastGear = _gear.Count; LastAeons = _aeons.Count; LastParty = _party.Count;
            // one of the pools that has a model, then one of its models
            int pools = (_gear.Count > 0 ? 1 : 0) + (_aeons.Count > 0 ? 1 : 0) + (_party.Count > 0 ? 1 : 0);
            if (pools == 0) return null;
            int roll = _random.Next(pools);
            if (_gear.Count > 0) { if (roll-- == 0) return ChooseIn(_gear, Pool.Gear); }
            if (_aeons.Count > 0) { if (roll-- == 0) return ChooseIn(_aeons, Pool.Aeons); }
            return ChooseIn(_party, Pool.Party);
        }

        private Pick ChooseIn(List<(string Model, string Label)> list, Pool pool)
        {
            var (model, label) = list[_random.Next(list.Count)];
            return new Pick(model, label, pool);
        }
    }
}
