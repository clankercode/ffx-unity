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
    /// shown last is never drawn again, so consecutive screens differ.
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
        private string _last = "";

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
        internal Pick? Peek(ClassicLibrary library, ShowcaseMemory memory)
        {
            if (_pending is { } held && Valid(held, library)) return held;
            _pending = Draw(library, memory);
            return _pending;
        }

        /// <summary>Commits the pick the screen showed, so the next draw never repeats it.</summary>
        internal void Commit(in Pick pick)
        {
            _last = pick.Model;
            _pending = null;
        }

        /// <summary>Drops a pick that could not be shown (an aeon that got busy), so the next ask draws anew.</summary>
        internal void Drop() => _pending = null;

        private bool Valid(in Pick pick, ClassicLibrary library)
        {
            if (pick.Model == _last) return false;
            return pick.Pool switch
            {
                Pool.Aeons => DebugTools.AeonModelCache.HasReady(pick.Model) && DebugTools.AeonModelCache.IsFree(pick.Model),
                Pool.Party => DebugTools.PartyModelCache.HasReady(pick.Model) && DebugTools.PartyModelCache.IsFree(pick.Model),
                _ => library.Held("chr", pick.Model) != null,
            };
        }

        private Pick? Draw(ClassicLibrary library, ShowcaseMemory memory)
        {
            _gear.Clear(); _aeons.Clear(); _party.Clear();
            var entries = memory.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Model != _last && library.Held("chr", e.Model) != null) _gear.Add((e.Model, e.Name));
            }
            DebugTools.AeonModelCache.CollectFree(_aeonNames, _last.Length > 0 ? _last : null);
            for (int i = 0; i < _aeonNames.Count; i++) _aeons.Add((_aeonNames[i], ""));
            DebugTools.PartyModelCache.CollectFree(_partyNames, _last.Length > 0 ? _last : null);
            for (int i = 0; i < _partyNames.Count; i++) _party.Add((_partyNames[i], ""));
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
