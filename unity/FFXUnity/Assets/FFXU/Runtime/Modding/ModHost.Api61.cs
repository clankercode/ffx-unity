// FFXU (lane B611, mp-battle-api): mod API 61 — `ffxu.battle_sync`, a battle this game shares with other players' games.
// A guest in one plays on the host's save, so it has a key of its own (`shared_battle = true` in mod.toml) on top of the
// network's two (`net = true`, and the player's Settings › Mods › "Allow network mods"). One mod at a time holds the
// battle, and however that mod goes the sharing ends with it.
using System;
using MoonSharp.Interpreter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>What API 61 asks of the runtime. A services object without it has no shared battles. Main thread only.</summary>
    public interface IModBattleSync
    {
        /// <summary>What of FFXU itself changes battles now (a booster, file mods, the enemy editor), or null.</summary>
        string BattleChanger();
        /// <summary>
        /// The sharing ends here, whatever state it is in: every actor is this player's or its own mind's again, a battle
        /// that waits begins, and a guest gets its own save back once the battle is over. Harmless without a battle.
        /// </summary>
        void EndSharedBattle();
    }

    public sealed partial class ModHost
    {
        public const string BattleNotAsked = "the mod's mod.toml does not say shared_battle = true";
        public const string BattleMissing = "shared battles are not available here";
        public const string BattleNotHeld = "this mod does not hold the shared battle";

        private Mod _battleOwner;

        /// <summary>The mod that holds the shared battle, or null.</summary>
        public string BattleOwner => _battleOwner?.Id;

        /// <summary>Why <paramref name="m"/> may not share battles now, or null.</summary>
        internal string BattleRefusal(Mod m)
        {
            if (!m.Running || m.Script == null) return NetStopped;
            if (!m.Manifest.SharedBattle) return BattleNotAsked;
            if (_services is not IModBattleSync || _services is not IModNet net) return BattleMissing;
            return net.NetworkModsAllowed ? null : NetOff;
        }

        /// <summary>The same for a call only the owner may make.</summary>
        private string BattleOwnerRefusal(Mod m) =>
            BattleRefusal(m) ?? (ReferenceEquals(_battleOwner, m) ? null : BattleNotHeld);

        /// <summary>
        /// What else changes battles here, named, or null. The other games of a shared battle would not have it, and
        /// the battles would come apart.
        /// </summary>
        internal string BattleConflict()
        {
            if (_autoBattleOwner != null) return $"the mod {NameOf(_autoBattleOwner)} plays the auto-battle";
            foreach (var m in _mods)
                if (m.FileOverrides.Count > 0) return $"the mod {m.Name} replaces game files";
            return (_services as IModBattleSync)?.BattleChanger();
        }

        private string NameOf(string id) => Find(id) is { Name: { Length: > 0 } name } ? name : id;

        /// <summary>
        /// The file mods or the enemy editor's files in use, from the native summary (<c>ffxu_file_mods_summary</c>), or
        /// null. Which of their files matter to a battle is not known there, so any counts. The live files of Lua mods are
        /// in its count too: ask <see cref="BattleConflict"/>, which names those first.
        /// </summary>
        internal static string FileModConflict(string summary)
        {
            if (string.IsNullOrEmpty(summary)) return null;
            try
            {
                var all = JObject.Parse(summary);
                if ((bool?)all["enabled"] == true && all["mods"] is JArray { Count: > 0 } mods)
                {
                    string first = (string)mods[0]["name"] ?? (string)mods[0]["id"] ?? "?";
                    return mods.Count == 1 ? $"the file mod {first} replaces game files" : $"the file mod {first} and {mods.Count - 1} more replace game files";
                }
                int live = (int?)all["live_overrides"] ?? 0;
                return live > 0 ? $"the enemy editor's changes are in use ({live} files)" : null;
            }
            catch (Exception e) when (e is JsonException || e is InvalidCastException || e is ArgumentException || e is FormatException || e is OverflowException)
            {
                return null;
            }
        }

        /// <summary>Adds API 61 (<c>ffxu.battle_sync</c>) to an API 61+ mod's <c>ffxu</c>.</summary>
        private void Api61(Mod m, Table ffxu)
        {
            var bs = new Table(m.Script);
            void Call(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                bs.Set(name, DynValue.NewCallback((c, a) => { m.Budget.Charge(cost); return run(a); }, name));
            Call("acquire", 8, a => Answer(BattleAcquire(m)));
            Call("release", 8, a => Answer(BattleRelease(m)));
            ffxu.Set("battle_sync", ReadOnly(m, bs, "ffxu.battle_sync"));
        }

        private string BattleAcquire(Mod m)
        {
            string refused = BattleRefusal(m);
            if (refused != null) return refused;
            if (_battleOwner != null && !ReferenceEquals(_battleOwner, m)) return "the shared battle is held by " + _battleOwner.Id;
            _battleOwner = m;
            return null;
        }

        private string BattleRelease(Mod m)
        {
            if (!ReferenceEquals(_battleOwner, m)) return BattleNotHeld;
            BattleLetGo();
            return null;
        }

        /// <summary>The owner is none any more, and nothing is shared.</summary>
        private void BattleLetGo()
        {
            _battleOwner = null;
            (_services as IModBattleSync)?.EndSharedBattle();
        }

        /// <summary>Every frame, the paused ones too: the owner loses the battle when the player switches network mods off.</summary>
        public void PollBattle()
        {
            if (_battleOwner != null && BattleRefusal(_battleOwner) != null) BattleLetGo();
        }

        /// <summary>The mod stops, for whatever reason: a battle it holds is let go of.</summary>
        private void StopApi61(Mod m)
        {
            if (ReferenceEquals(_battleOwner, m)) BattleLetGo();
        }
    }
}
