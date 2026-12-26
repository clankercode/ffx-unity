// FFXU (lane B432, smart-autobattle): mod API 31 — auto-battle inspection, takeover, single-turn action submission,
// cross-mod condition hooks (`ffxu.autobattle`), sandboxed mod data files (`ffxu.files`), draggable windows
// (`draggable`, `drag_x`, `drag_y`, `on_move`), `ffxu.state.auto_battle`, and enemy trait fields on battlers.
// Mod API numbers: 27 B399, 28 B421, 29 B415, 30 B431, 31 B432.
// Lane mp-autobattle-step-aside (API 70): the takeover steps aside by itself while shared battles are armed (API 61).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime.UI.Battle;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 31 (lane B432): native auto-battle bridge. Kept apart from <see cref="IModServices"/> so older test fakes
    /// compile unchanged. Main thread only.
    /// </summary>
    public interface IModAutoBattle
    {
        /// <summary>Live parsed <c>FXAB</c> state for the newest game update, or null when unavailable.</summary>
        AutoBattleState ReadAutoBattleState();
        /// <summary>Localized display name of battle command (<c>0x3000+</c>) or item (<c>0x2000+</c>); "" when unknown.</summary>
        string ResolveCommandName(int id);
        /// <summary>Enables or disables native battle-pad takeover while F4 auto-battle is on.</summary>
        bool SetAutoBattleOverride(bool on);
        /// <summary>Submits one decision for <paramref name="turnSeq"/> (mode: 0 fallback, 1 defend, 2 command, 3 swap).</summary>
        bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor);
        /// <summary>The takeover changed hands (taken, released, reloaded, stopped): a turn open now is announced again.</summary>
        void AutoBattleOwnerChanged();
        /// <summary>The owner holds the open turn itself (its Pause): suspends the native decision watchdog.</summary>
        bool SetAutoBattleHold(bool on);
    }

    public sealed partial class ModHost
    {
        public const int MaxConditionsPerMod = 16;
        public const int MaxFilesPerMod = 64;
        public const int MaxFileBytes = 256 * 1024;
        public const int MaxLogFileBytes = 2 * 1024 * 1024;
        public const int MaxAppendLineBytes = 16 * 1024;
        public const int MaxRelativePathLength = 128;

        private static readonly string[] AllowedDataExtensions = { ".txt", ".toml", ".json", ".jsonl" };

        private static readonly DynValue[] SmallInts = MakeSmallInts();
        private static DynValue[] MakeSmallInts()
        {
            var arr = new DynValue[256];
            for (int i = 0; i < arr.Length; i++) arr[i] = DynValue.NewNumber(i);
            return arr;
        }
        private static DynValue Num(int v) => (uint)v < (uint)SmallInts.Length ? SmallInts[v] : DynValue.NewNumber(v);

        private sealed class CustomCondition
        {
            public string ModId;
            public DynValue Fn;
        }

        private string _autoBattleOwner;
        private bool _autoBattleHold;
        /// <summary>The mod whose takeover stepped aside when the shared battles were armed: it has it back once they are not,
        /// unless it let go of it or stopped meanwhile.</summary>
        private string _suspendedAutoBattleOwner;
        /// <summary>The auto-battle is kept from the mods (<see cref="BattleArmed"/>, as far as it was acted on), and whether the
        /// mods are still to be told of a change.</summary>
        private bool _autoBattleAside, _autoBattleAsideNews;
        private readonly Dictionary<string, CustomCondition> _customConditions =
            new Dictionary<string, CustomCondition>(StringComparer.Ordinal);

        /// <summary>Where sandboxed API 31 mod data files (<c>ffxu.files</c>) live (<c>&lt;data&gt;/mod-data</c>; temp in tests).</summary>
        public string DataFolder;

        /// <summary>The mod ID currently holding auto-battle takeover, or null (also while it has stepped aside).</summary>
        public string AutoBattleOwner => _autoBattleOwner;
        /// <summary>The mod whose takeover comes back when the shared battles end, or null.</summary>
        internal string SuspendedAutoBattleOwner => _suspendedAutoBattleOwner;

        public sealed partial class Mod
        {
            internal readonly List<string> RegisteredConditions = new List<string>();
            internal long AbCacheStamp = long.MinValue;
            internal DynValue AbCacheValue;
        }

        private void Api31(Mod m, Table ffxu)
        {
            var script = m.Script;
            var ab = new Table(script);
            ab.Set("take_over", DynValue.NewCallback((c, a) => AutoBattleTakeOver(m, a), "take_over"));
            ab.Set("owner", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(4);
                return _autoBattleOwner == null ? DynValue.Nil : DynValue.NewString(_autoBattleOwner);
            }, "owner"));
            ab.Set("state", DynValue.NewCallback((c, a) => AutoBattleReadState(m), "state"));
            ab.Set("choose", DynValue.NewCallback((c, a) => AutoBattleChoose(m, a), "choose"));
            ab.Set("hold", DynValue.NewCallback((c, a) => AutoBattleHold(m, a), "hold"));
            ab.Set("held", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(2);
                return _autoBattleHold ? DynValue.True : DynValue.False;
            }, "held"));
            ab.Set("suspended", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(2);
                return BattleArmed ? DynValue.True : DynValue.False;
            }, "suspended"));
            ab.Set("register_condition", DynValue.NewCallback((c, a) => RegisterCondition(m, a), "register_condition"));
            ab.Set("unregister_condition", DynValue.NewCallback((c, a) => UnregisterCondition(m, a), "unregister_condition"));
            ab.Set("conditions", DynValue.NewCallback((c, a) => ListConditions(m), "conditions"));
            ab.Set("eval_condition", DynValue.NewCallback((c, a) => EvalCondition(m, a), "eval_condition"));
            ffxu.Set("autobattle", ReadOnly(m, ab, "ffxu.autobattle"));

            var files = new Table(script);
            files.Set("list", DynValue.NewCallback((c, a) => FilesList(m, a), "list"));
            files.Set("read", DynValue.NewCallback((c, a) => FilesRead(m, a), "read"));
            files.Set("write", DynValue.NewCallback((c, a) => FilesWrite(m, a), "write"));
            files.Set("append", DynValue.NewCallback((c, a) => FilesAppend(m, a), "append"));
            files.Set("delete", DynValue.NewCallback((c, a) => FilesDelete(m, a), "delete"));
            files.Set("read_bundled", DynValue.NewCallback((c, a) => FilesReadBundled(m, a), "read_bundled"));
            ffxu.Set("files", ReadOnly(m, files, "ffxu.files"));
        }

        private void StopApi31(Mod m)
        {
            if (string.Equals(_autoBattleOwner, m.Id, StringComparison.Ordinal)) LetGoOfAutoBattle();
            ForgetSuspendedAutoBattle(m);
            if (m.RegisteredConditions.Count > 0)
            {
                for (int i = 0; i < m.RegisteredConditions.Count; i++)
                {
                    string name = m.RegisteredConditions[i];
                    if (_customConditions.TryGetValue(name, out var cc) && string.Equals(cc.ModId, m.Id, StringComparison.Ordinal))
                        _customConditions.Remove(name);
                }
                m.RegisteredConditions.Clear();
            }
            m.AbCacheStamp = long.MinValue;
            m.AbCacheValue = null;
        }

        private void PushState31(Mod m, bool all)
        {
            Flag(m, all, ref m.Pushed.AutoBattle, _state.AutoBattle, "auto_battle");
        }

        private static void Battler31(Table t, in ModBattler b, in ModBattler was, bool all)
        {
            if (all || b.Flying != was.Flying) t.Set("flying", b.Flying ? DynValue.True : DynValue.False);
            if (all || b.Armored != was.Armored) t.Set("armored", b.Armored ? DynValue.True : DynValue.False);
            if (all || b.Stealable != was.Stealable) t.Set("stealable", b.Stealable ? DynValue.True : DynValue.False);
            if (all || b.Chest != was.Chest) t.Set("chest", b.Chest ? DynValue.True : DynValue.False);
            if (all || b.Evasion != was.Evasion) t.Set("evasion", Num(b.Evasion));
            if (all || b.StealCount != was.StealCount) t.Set("steal_count", Num(b.StealCount));
            if (all || b.StealChance != was.StealChance) t.Set("steal_chance", Num(b.StealChance));
            if (all || b.ElemWeak != was.ElemWeak) t.Set("weak", Num(b.ElemWeak));
            if (all || b.ElemAbsorb != was.ElemAbsorb) t.Set("absorb", Num(b.ElemAbsorb));
            if (all || b.ElemImmune != was.ElemImmune) t.Set("immune", Num(b.ElemImmune));
            if (all || b.ElemHalf != was.ElemHalf) t.Set("half", Num(b.ElemHalf));
        }

        /// <summary>API 31: fires <c>autobattle_changed(on)</c> to API 31+ mods when F4 auto-battle toggles.</summary>
        public void FireAutoBattleChanged(bool on)
        {
            Fire(ModEvent.AutoBattleChanged, on ? DynValue.True : DynValue.False, DynValue.Nil, DynValue.Nil, 1);
        }

        /// <summary>API 31: fires <c>autobattle_turn(turn_seq, actor)</c> to API 31+ mods when a party turn is ready.</summary>
        public void FireAutoBattleTurn(uint turnSeq, int actor)
        {
            Fire(ModEvent.AutoBattleTurn, DynValue.NewNumber(turnSeq), Num(actor), DynValue.Nil, 2);
        }

        // ---- ffxu.autobattle ----------------------------------------------------------------------------------------

        private DynValue AutoBattleTakeOver(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(16);
            bool on = a.AsType(0, "take_over", DataType.Boolean).Boolean;
            if (_services is not IModAutoBattle svc)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("auto-battle API is not available"));
            if (on)
            {
                if (BattleArmed) return Answer(BattleSharing); // lane B611: the other games would not have it
                if (_autoBattleOwner != null && !string.Equals(_autoBattleOwner, m.Id, StringComparison.Ordinal))
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("auto-battle is already controlled by " + _autoBattleOwner));
                if (!GiveAutoBattle(m, svc))
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("failed to enable native auto-battle override"));
                return DynValue.True;
            }
            if (string.Equals(_autoBattleOwner, m.Id, StringComparison.Ordinal)) LetGoOfAutoBattle();
            ForgetSuspendedAutoBattle(m); // it does not want it back either
            return DynValue.True;
        }

        /// <summary><paramref name="m"/> has the takeover from here on. False when the game does not take it: nothing changed.</summary>
        private bool GiveAutoBattle(Mod m, IModAutoBattle svc)
        {
            if (!svc.SetAutoBattleOverride(true)) return false;
            _autoBattleOwner = m.Id;
            svc.AutoBattleOwnerChanged();
            m.AbCacheStamp = long.MinValue;
            return true;
        }

        /// <summary>Nobody has the takeover any more, nor a hold on the open turn: the game's own auto-battle plays.</summary>
        private void LetGoOfAutoBattle()
        {
            if (Find(_autoBattleOwner) is { } owner) owner.AbCacheStamp = long.MinValue;
            _autoBattleOwner = null;
            _autoBattleHold = false;
            if (_services is not IModAutoBattle svc) return;
            svc.SetAutoBattleHold(false);
            svc.SetAutoBattleOverride(false);
            svc.AutoBattleOwnerChanged();
        }

        private void ForgetSuspendedAutoBattle(Mod m)
        {
            if (string.Equals(_suspendedAutoBattleOwner, m.Id, StringComparison.Ordinal)) _suspendedAutoBattleOwner = null;
        }

        // ---- API 70 (lane mp-autobattle-step-aside): no mod plays the auto-battle while battles are shared --------------

        /// <summary>
        /// Brings the takeover in line with <see cref="BattleArmed"/>: armed, its owner steps aside; armed no more, it has it
        /// back. Called after whatever may have changed that, and each frame (<see cref="PollBattle"/>) for the ends that the
        /// battle comes to by itself. Arming again with another role changes nothing here.
        /// </summary>
        private void SyncAutoBattleAside()
        {
            if (_autoBattleAside == BattleArmed) return;
            _autoBattleAside = BattleArmed;
            _autoBattleAsideNews = true;
            if (_autoBattleAside)
            {
                if (_autoBattleOwner == null) return;
                _suspendedAutoBattleOwner = _autoBattleOwner;
                LetGoOfAutoBattle();
                return;
            }
            var back = _suspendedAutoBattleOwner == null ? null : Find(_suspendedAutoBattleOwner);
            _suspendedAutoBattleOwner = null;
            // a game that does not take it now (it stopped) leaves it with nobody: the mod may ask again
            if (back is { Running: true } && _services is IModAutoBattle svc) GiveAutoBattle(back, svc);
        }

        /// <summary>
        /// Says <c>autobattle_suspended(suspended)</c> after a change. Only from <see cref="PollBattle"/>, never from the call
        /// that armed: that is inside another mod's budget. What came and went since the last frame is told as well, with how
        /// it stands now: the owner has its takeover back then, but not its hold on the open turn.
        /// </summary>
        private void TellAutoBattleAside()
        {
            if (!_autoBattleAsideNews) return;
            _autoBattleAsideNews = false;
            Fire(ModEvent.AutoBattleSuspended, _autoBattleAside);
        }

        /// <summary>API 31: <c>ffxu.autobattle.hold(on)</c>. Only the owner: it holds the open turn itself (its
        /// Pause), which suspends native's decision watchdog. Released with the takeover.</summary>
        private DynValue AutoBattleHold(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            if (!string.Equals(_autoBattleOwner, m.Id, StringComparison.Ordinal))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("this mod does not hold ffxu.autobattle.take_over(true)"));
            if (_services is not IModAutoBattle svc)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("auto-battle API is not available"));
            bool on = a.AsType(0, "hold", DataType.Boolean).Boolean;
            _autoBattleHold = on && svc.SetAutoBattleHold(true);
            if (!on) svc.SetAutoBattleHold(false);
            return DynValue.NewTuple(
                _autoBattleHold == on ? DynValue.True : DynValue.False,
                DynValue.NewString(_autoBattleHold == on ? "" : "native hold refused"));
        }

        private DynValue AutoBattleReadState(Mod m)
        {
            m.Budget.Charge(16);
            if (_services is not IModAutoBattle svc) return DynValue.Nil;
            var ab = svc.ReadAutoBattleState();
            if (ab == null || !ab.InBattle) return DynValue.Nil;

            long stamp = ((long)ab.Update << 32)
                ^ ((long)ab.TurnSeq << 12)
                ^ (ab.TurnReady ? 1L : 0L)
                ^ (ab.InFlight ? 2L : 0L)
                ^ (ab.AutoBattle ? 4L : 0L)
                ^ (ab.OverrideActive ? 8L : 0L)
                ^ ((long)(ab.Actor & 0xff) << 4)
                ^ ((long)(ab.CommandCount & 0xfff) << 16)
                ^ ((long)(ab.EnemyCount & 0xf) << 28)
                ^ ((long)(ab.PartyThief & 3) << 36);
            if (m.AbCacheStamp == stamp && m.AbCacheValue != null) return m.AbCacheValue;

            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                var script = m.Script;
                var t = new Table(script);
                t.Set("update", DynValue.NewNumber(ab.Update));
                t.Set("turn_seq", DynValue.NewNumber(ab.TurnSeq));
                t.Set("in_battle", DynValue.True);
                t.Set("auto_battle", ab.AutoBattle ? DynValue.True : DynValue.False);
                t.Set("override_active", ab.OverrideActive ? DynValue.True : DynValue.False);
                t.Set("turn_ready", ab.TurnReady ? DynValue.True : DynValue.False);
                t.Set("command_missed", ab.CommandMissed ? DynValue.True : DynValue.False);
                t.Set("in_flight", ab.InFlight ? DynValue.True : DynValue.False);
                t.Set("swap_allowed", ab.SwapAllowed ? DynValue.True : DynValue.False);
                t.Set("actor", ab.Actor == AutoBattleState.NoActor ? DynValue.Nil : Num(ab.Actor));
                t.Set("actor_str", Num(ab.ActorStr));
                t.Set("actor_mag", Num(ab.ActorMag));
                // Bit 0: an active member who can act now has Steal or Mug; bit 1: any active member has one.
                t.Set("party_thief", ab.PartyThiefCanAct ? DynValue.True : DynValue.False);
                t.Set("party_thief_knows", ab.PartyThiefKnows ? DynValue.True : DynValue.False);
                t.Set("depth", DynValue.NewNumber(ab.Depth));
                t.Set("window_kind", Num(ab.WindowKind));

                var ctb = new Table(script);
                for (int i = 0; i < ab.CtbCount; i++)
                {
                    var row = new Table(script);
                    row.Set("actor", Num(ab.Ctb[i].Actor));
                    row.Set("ticks", DynValue.NewNumber(ab.Ctb[i].Ticks));
                    ctb.Set(i + 1, ReadOnly(m, row, "ctb[" + (i + 1) + "]"));
                }
                t.Set("ctb", ReadOnly(m, ctb, "autobattle.ctb"));

                var enemies = new Table(script);
                for (int i = 0; i < ab.EnemyCount; i++)
                {
                    var e = ab.Enemies[i];
                    var row = new Table(script);
                    row.Set("index", Num(e.Index));
                    row.Set("monster_id", DynValue.NewNumber(e.MonsterId));
                    row.Set("flying", e.Flying ? DynValue.True : DynValue.False);
                    row.Set("armored", e.Armored ? DynValue.True : DynValue.False);
                    row.Set("stealable", e.Stealable ? DynValue.True : DynValue.False);
                    row.Set("chest", e.Chest ? DynValue.True : DynValue.False);
                    row.Set("evasion", Num(e.Evasion));
                    row.Set("steal_count", Num(e.StealCount));
                    row.Set("steal_chance", Num(e.StealChance));
                    row.Set("steal_common", DynValue.NewNumber(e.StealCommon));
                    row.Set("weak", Num(e.ElemWeak));
                    row.Set("absorb", Num(e.ElemAbsorb));
                    row.Set("immune", Num(e.ElemImmune));
                    row.Set("half", Num(e.ElemHalf));
                    enemies.Set(i + 1, ReadOnly(m, row, "enemies[" + (i + 1) + "]"));
                }
                t.Set("enemies", ReadOnly(m, enemies, "autobattle.enemies"));

                var cmds = new Table(script);
                for (int i = 0; i < ab.CommandCount; i++)
                {
                    var cmd = ab.Commands[i];
                    var row = new Table(script);
                    row.Set("id", DynValue.NewNumber(cmd.Id));
                    row.Set("parent_id", DynValue.NewNumber(cmd.ParentId));
                    row.Set("window_kind", Num(cmd.WindowKind));
                    string cname = cmd.IsDefend ? "Defend" : (svc.ResolveCommandName(cmd.Id) ?? "");
                    row.Set("name", DynValue.NewString(Clip(cname, 64)));
                    row.Set("usable", cmd.Usable ? DynValue.True : DynValue.False);
                    row.Set("is_item", cmd.IsItem ? DynValue.True : DynValue.False);
                    row.Set("is_overdrive", cmd.IsOverdrive ? DynValue.True : DynValue.False);
                    row.Set("is_defend", cmd.IsDefend ? DynValue.True : DynValue.False);
                    row.Set("is_steal", cmd.IsSteal ? DynValue.True : DynValue.False);
                    row.Set("is_multi", cmd.IsMulti ? DynValue.True : DynValue.False);
                    row.Set("is_damaging", cmd.IsDamaging ? DynValue.True : DynValue.False);
                    row.Set("is_heal", cmd.IsHeal ? DynValue.True : DynValue.False);
                    row.Set("mp", DynValue.NewNumber(cmd.MpCost));
                    row.Set("count", DynValue.NewNumber(cmd.ItemCount));
                    row.Set("power", Num(cmd.Power));
                    row.Set("formula", Num(cmd.Formula));
                    cmds.Set(i + 1, ReadOnly(m, row, "commands[" + (i + 1) + "]"));
                }
                t.Set("commands", ReadOnly(m, cmds, "autobattle.commands"));

                var reserve = new Table(script);
                for (int i = 0; i < ab.ReserveCount; i++)
                {
                    var r = ab.Reserve[i];
                    var row = new Table(script);
                    row.Set("index", Num(r.Index));
                    row.Set("dead", r.Dead ? DynValue.True : DynValue.False);
                    row.Set("stone", r.Stone ? DynValue.True : DynValue.False);
                    row.Set("can_act", r.CanAct ? DynValue.True : DynValue.False);
                    row.Set("can_steal", r.CanSteal ? DynValue.True : DynValue.False);
                    row.Set("can_mug", r.CanMug ? DynValue.True : DynValue.False);
                    row.Set("hp_pct", Num(r.HpPct));
                    reserve.Set(i + 1, ReadOnly(m, row, "reserve[" + (i + 1) + "]"));
                }
                t.Set("reserve", ReadOnly(m, reserve, "autobattle.reserve"));

                m.AbCacheStamp = stamp;
                m.AbCacheValue = ReadOnly(m, t, "ffxu.autobattle.state");
                return m.AbCacheValue;
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        private DynValue AutoBattleChoose(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            if (!string.Equals(_autoBattleOwner, m.Id, StringComparison.Ordinal))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("this mod does not hold ffxu.autobattle.take_over(true)"));
            if (_services is not IModAutoBattle svc)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("auto-battle API is not available"));
            double seqNum = a.AsType(0, "choose", DataType.Number).Number;
            if (double.IsNaN(seqNum) || seqNum < 1 || seqNum > uint.MaxValue || seqNum != Math.Floor(seqNum))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("turn_seq must be a positive integer"));
            uint turnSeq = (uint)seqNum;
            var spec = a.AsType(1, "choose", DataType.Table).Table;

            var ab = svc.ReadAutoBattleState();
            if (ab == null || !ab.InBattle)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("not in battle"));
            if (!ab.AutoBattle)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("F4 auto-battle is off"));
            if (!ab.TurnReady || ab.TurnSeq != turnSeq)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("turn is not ready or turn_seq is stale"));

            string modeStr = Text(spec, "mode", "command");
            int mode;
            int parentId = 0;
            int cmdId = 0;
            int targetActor = AutoBattleState.DefaultTarget;

            var targetVal = spec.Get("target");
            if (!targetVal.IsNil())
            {
                if (targetVal.Type != DataType.Number || double.IsNaN(targetVal.Number))
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("target must be a battler index or nil"));
                int tIdx = (int)targetVal.Number;
                if (tIdx < 0 || tIdx > 27)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("target index out of range (0..27)"));
                targetActor = tIdx;
            }

            if (string.Equals(modeStr, "fallback", StringComparison.Ordinal))
            {
                mode = AutoBattleState.ModeFallback;
                targetActor = AutoBattleState.DefaultTarget;
            }
            else if (string.Equals(modeStr, "defend", StringComparison.Ordinal))
            {
                mode = AutoBattleState.ModeDefend;
                targetActor = AutoBattleState.DefaultTarget;
            }
            else if (string.Equals(modeStr, "swap", StringComparison.Ordinal))
            {
                if (!ab.SwapAllowed)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("party swap is not allowed right now"));
                var memVal = spec.Get("member");
                if (memVal.Type != DataType.Number || double.IsNaN(memVal.Number))
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("member must be a reserve character index (0..7)"));
                int rIdx = (int)memVal.Number;
                if (rIdx < 0 || rIdx > 7)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("member index out of range (0..7)"));
                bool validReserve = false;
                for (int i = 0; i < ab.ReserveCount; i++)
                {
                    if (ab.Reserve[i].Index != rIdx) continue;
                    if (!ab.Reserve[i].CanAct)
                        return DynValue.NewTuple(DynValue.False, DynValue.NewString("reserve member is KO'd or cannot act"));
                    validReserve = true;
                    break;
                }
                if (!validReserve)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("member is not in reserve"));
                mode = AutoBattleState.ModeSwap;
                targetActor = rIdx;
            }
            else if (string.Equals(modeStr, "command", StringComparison.Ordinal))
            {
                mode = AutoBattleState.ModeCommand;
                var cmdVal = spec.Get("command");
                var parentVal = spec.Get("parent");
                bool hasExplicitParent = parentVal.Type == DataType.Number && !double.IsNaN(parentVal.Number);
                if (hasExplicitParent) parentId = (int)parentVal.Number;

                bool resolved = false;
                if (cmdVal.Type == DataType.Number && !double.IsNaN(cmdVal.Number))
                {
                    cmdId = (int)cmdVal.Number;
                    for (int i = 0; i < ab.CommandCount; i++)
                    {
                        if (ab.Commands[i].Id != cmdId) continue;
                        if (!ab.Commands[i].Usable)
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString("command is not usable"));
                        if (ab.Commands[i].IsDefend) { mode = AutoBattleState.ModeDefend; targetActor = AutoBattleState.DefaultTarget; }
                        else if (!hasExplicitParent) parentId = ab.Commands[i].ParentId;
                        resolved = true;
                        break;
                    }
                    if (!resolved && ab.CommandCount == 0) resolved = true; // synthetic / direct command id
                }
                else if (cmdVal.Type == DataType.String && !string.IsNullOrWhiteSpace(cmdVal.String))
                {
                    string want = cmdVal.String.Trim();
                    if (string.Equals(want, "defend", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = AutoBattleState.ModeDefend;
                        targetActor = AutoBattleState.DefaultTarget;
                        resolved = true;
                    }
                    else
                    {
                        for (int i = 0; i < ab.CommandCount; i++)
                        {
                            string name = ab.Commands[i].IsDefend ? "Defend" : (svc.ResolveCommandName(ab.Commands[i].Id) ?? "");
                            if (!string.Equals(name, want, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!ab.Commands[i].Usable)
                                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"command '{want}' is not usable"));
                            if (ab.Commands[i].IsDefend) { mode = AutoBattleState.ModeDefend; targetActor = AutoBattleState.DefaultTarget; }
                            else
                            {
                                cmdId = ab.Commands[i].Id;
                                if (!hasExplicitParent) parentId = ab.Commands[i].ParentId;
                            }
                            resolved = true;
                            break;
                        }
                    }
                }
                else
                {
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("command must be a command ID or name"));
                }

                if (!resolved)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("command not found in actor's menu"));
            }
            else
            {
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("mode must be 'command', 'defend', 'swap', or 'fallback'"));
            }

            bool ok = svc.SubmitAutoBattle(turnSeq, ab.Actor, mode, parentId, cmdId, targetActor);
            if (!ok) return DynValue.NewTuple(DynValue.False, DynValue.NewString("turn decision rejected by game"));
            m.AbCacheStamp = long.MinValue;
            return DynValue.True;
        }

        // ---- Cross-mod condition hooks ------------------------------------------------------------------------------

        private DynValue RegisterCondition(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(16);
            string name = a.AsType(0, "register_condition", DataType.String).String;
            if (name.Length == 0 || name.Length > 48 || !ModManifest.ValidId(name))
                throw new ScriptRuntimeException("ffxu.autobattle.register_condition: name must be 1..48 lowercase letters, digits, - or _");
            var fn = a[1];
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.autobattle.register_condition: second argument must be a function");
            if (_customConditions.TryGetValue(name, out var existing) && !string.Equals(existing.ModId, m.Id, StringComparison.Ordinal))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("condition already registered by " + existing.ModId));
            if (existing == null && m.RegisteredConditions.Count >= MaxConditionsPerMod)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"a mod may register {MaxConditionsPerMod} conditions at most"));
            _customConditions[name] = new CustomCondition { ModId = m.Id, Fn = fn };
            if (!m.RegisteredConditions.Contains(name)) m.RegisteredConditions.Add(name);
            return DynValue.True;
        }

        private DynValue UnregisterCondition(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            string name = a.AsType(0, "unregister_condition", DataType.String).String;
            if (_customConditions.TryGetValue(name, out var existing) && string.Equals(existing.ModId, m.Id, StringComparison.Ordinal))
            {
                _customConditions.Remove(name);
                m.RegisteredConditions.Remove(name);
                return DynValue.True;
            }
            return DynValue.False;
        }

        private DynValue ListConditions(Mod m)
        {
            m.Budget.Charge(16);
            var list = new List<string>(_customConditions.Keys);
            list.Sort(StringComparer.Ordinal);
            var t = new Table(m.Script);
            for (int i = 0; i < list.Count; i++) t.Set(i + 1, DynValue.NewString(list[i]));
            return ReadOnly(m, t, "autobattle.conditions");
        }

        private DynValue EvalCondition(Mod caller, CallbackArguments a)
        {
            caller.Budget.Charge(32);
            string name = a.AsType(0, "eval_condition", DataType.String).String;
            if (!_customConditions.TryGetValue(name, out var cc))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("unknown condition: " + name));
            var owner = Find(cc.ModId);
            if (owner == null || !owner.Running || owner.Script == null)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("condition owner is not running"));

            // Marshal plain context data across sandboxes so mods never share Lua objects.
            DynValue ctxArg = DynValue.Nil;
            var rawCtx = a[1];
            if (rawCtx.Type == DataType.Table)
            {
                int entries = 0, bytes = 0;
                string err = null;
                var tree = ToTree(rawCtx.Table, 0, ref entries, ref bytes, ref err);
                if (err != null) return DynValue.NewTuple(DynValue.False, DynValue.NewString("ctx: " + err));
                var dst = new Table(owner.Script);
                FillStore(dst, tree, owner.Script);
                ctxArg = ReadOnly(owner, dst, "condition.ctx");
            }

            if (ReferenceEquals(owner, caller))
            {
                owner.Runs++; // review B485: the owner's own code ran
                var res = owner.Script.Call(cc.Fn, ctxArg);
                return ExtractConditionReturn(res);
            }

            if (caller.Budget.Active) caller.Budget.BeginHost();
            try
            {
                PushState(owner);
                owner.Budget.Begin(EventBudgetMs);
                try
                {
                    owner.Runs++; // review B485: the owner's own code ran
                    var res = owner.Script.Call(cc.Fn, ctxArg);
                    if (owner.Budget.Tripped)
                    {
                        Fail(owner, Describe(owner, null, "condition:" + name));
                        return DynValue.NewTuple(DynValue.False, DynValue.NewString("condition exceeded budget"));
                    }
                    return ExtractConditionReturn(res);
                }
                catch (InterpreterException e)
                {
                    Fail(owner, Describe(owner, e, "condition:" + name));
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("condition error"));
                }
                catch (Exception e)
                {
                    Fail(owner, $"condition:{name}: {e.GetType().Name}: {e.Message}");
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("condition error"));
                }
                finally
                {
                    owner.Budget.End();
                }
            }
            finally
            {
                if (caller.Budget.Active) caller.Budget.EndHost();
            }
        }

        private static DynValue ExtractConditionReturn(DynValue res)
        {
            if (res.Type == DataType.Tuple)
            {
                bool matched = res.Tuple.Length > 0 && res.Tuple[0].CastToBool();
                var target = res.Tuple.Length > 1 && res.Tuple[1].Type == DataType.Number
                    ? DynValue.NewNumber(res.Tuple[1].Number)
                    : DynValue.Nil;
                return DynValue.NewTuple(matched ? DynValue.True : DynValue.False, target);
            }
            return DynValue.NewTuple(res.CastToBool() ? DynValue.True : DynValue.False, DynValue.Nil);
        }

        // ---- ffxu.files (sandboxed mod data folder) -----------------------------------------------------------------

        private string ModDataRoot(Mod m)
        {
            if (string.IsNullOrEmpty(DataFolder)) return null;
            return Path.Combine(DataFolder, m.Id);
        }

        private static bool ValidateRelativeDataPath(string raw, bool allowSubdirOnly, out string normalized, out string error)
        {
            normalized = null;
            error = null;
            if (string.IsNullOrEmpty(raw))
            {
                if (allowSubdirOnly) { normalized = ""; return true; }
                error = "path is empty";
                return false;
            }
            if (raw.Length > MaxRelativePathLength) { error = "path too long"; return false; }
            if (raw.IndexOf('\\') >= 0 || raw[0] == '/' || raw.IndexOf('\0') >= 0)
            { error = "path must be a relative forward-slash path"; return false; }
            string[] parts = raw.Split('/');
            if (parts.Length > 3) { error = "path is nested too deeply (max 2 folders)"; return false; }
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length == 0 || p == "." || p == "..") { error = "invalid path segment"; return false; }
                if (IsWindowsDeviceName(p)) { error = "path segment is a reserved device name"; return false; }
                for (int k = 0; k < p.Length; k++)
                {
                    char c = p[k];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                        || c == '.' || c == '_' || c == '-';
                    if (!ok) { error = "path contains disallowed characters"; return false; }
                }
            }
            if (!allowSubdirOnly)
            {
                string ext = Path.GetExtension(parts[parts.Length - 1]);
                bool extOk = false;
                for (int i = 0; i < AllowedDataExtensions.Length; i++)
                    if (string.Equals(ext, AllowedDataExtensions[i], StringComparison.OrdinalIgnoreCase)) { extOk = true; break; }
                if (!extOk) { error = "allowed extensions: .txt, .toml, .json, .jsonl"; return false; }
            }
            normalized = raw;
            return true;
        }

        /// <summary>Names Windows resolves to devices whatever the extension (<c>NUL.txt</c>, <c>CON.json</c>).</summary>
        public static bool IsWindowsDeviceName(string segment)
        {
            string stem = segment.Split('.')[0].ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL") return true;
            return stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] >= '0' && stem[3] <= '9';
        }

        private static bool TryResolveDataPath(string root, string rel, bool ensureParents, out string fullPath, out string error)
        {
            fullPath = null;
            error = null;
            if (string.IsNullOrEmpty(root)) { error = "mod data folder is not configured"; return false; }
            try
            {
                if (ensureParents) Directory.CreateDirectory(root);
                if (!Directory.Exists(root)) { error = "mod data folder does not exist"; return false; }
                string combined = string.IsNullOrEmpty(rel)
                    ? root
                    : Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (ensureParents)
                {
                    string dir = Path.GetDirectoryName(combined);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                }
                string checkDir = Path.GetDirectoryName(combined);
                if (!string.IsNullOrEmpty(checkDir) && Directory.Exists(checkDir) && !IsInsideOrEqualFolder(root, checkDir))
                { error = "path escapes mod data folder"; return false; }
                if (File.Exists(combined) && !IsInsideFolder(root, combined))
                { error = "file escapes mod data folder"; return false; }
                fullPath = combined;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                return false;
            }
        }

        private static bool IsInsideOrEqualFolder(string folder, string candidate)
        {
            string a = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string b = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            return IsInsideFolder(folder, candidate);
        }

        private static int CountFilesUnder(string root)
        {
            if (!Directory.Exists(root)) return 0;
            try { return Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return MaxFilesPerMod; }
        }

        private DynValue FilesList(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            string sub = a.Count > 0 && !a[0].IsNil() ? a.AsType(0, "list", DataType.String).String : "";
            if (!ValidateRelativeDataPath(sub, allowSubdirOnly: true, out string norm, out string err))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(err));
            string root = ModDataRoot(m);
            var t = new Table(m.Script);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return ReadOnly(m, t, "ffxu.files.list");
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                string dir = string.IsNullOrEmpty(norm) ? root : Path.Combine(root, norm.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(dir) || !IsInsideOrEqualFolder(root, dir)) return ReadOnly(m, t, "ffxu.files.list");
                var found = new List<string>();
                string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (!IsInsideFolder(root, file)) continue;
                    string full = Path.GetFullPath(file);
                    if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                    string rel = full.Substring(fullRoot.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                    found.Add(rel);
                    if (found.Count >= MaxFilesPerMod) break;
                }
                found.Sort(StringComparer.Ordinal);
                for (int i = 0; i < found.Count; i++) t.Set(i + 1, DynValue.NewString(found[i]));
                return ReadOnly(m, t, "ffxu.files.list");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        private DynValue FilesRead(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            string raw = a.AsType(0, "read", DataType.String).String;
            if (!ValidateRelativeDataPath(raw, allowSubdirOnly: false, out string norm, out string err))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(err));
            string root = ModDataRoot(m);
            if (!TryResolveDataPath(root, norm, ensureParents: false, out string full, out err))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(err));
            if (!File.Exists(full))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("file not found"));
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                long cap = norm.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? MaxLogFileBytes : MaxFileBytes;
                long len = new FileInfo(full).Length;
                if (len > cap) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("file exceeds size limit"));
                // Bounded read: at most one byte past what the length check allowed, whatever the file does
                // meanwhile (no check-then-read race past the cap).
                byte[] data = new byte[(int)Math.Min(len, cap) + 1];
                int read;
                using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                    read = fs.Read(data, 0, data.Length);
                if (read > cap) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("file exceeds size limit"));
                return DynValue.NewString(DecodeText(data, read));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        /// <summary>UTF-8 text without its byte-order mark; a UTF-16 mark selects that encoding (as
        /// <see cref="File.ReadAllText(string, Encoding)"/> would).</summary>
        public static string DecodeText(byte[] data, int count)
        {
            if (count >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, count - 2);
            if (count >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(data, 2, count - 2);
            int start = count >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(data, start, count - start);
        }

        private DynValue FilesReadBundled(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            string raw = a.AsType(0, "read_bundled", DataType.String).String;
            if (!ValidateRelativeDataPath(raw, allowSubdirOnly: false, out string norm, out string err))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(err));
            if (string.IsNullOrEmpty(m.Folder))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("mod folder is unavailable"));
            string full = Path.Combine(m.Folder, norm.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("bundled file not found"));
            if (!IsInsideFolder(m.Folder, full))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("path escapes mod folder"));
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                if (new FileInfo(full).Length > MaxFileBytes)
                    return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("file exceeds size limit"));
                return DynValue.NewString(File.ReadAllText(full, Encoding.UTF8));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        private DynValue FilesWrite(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(64);
            string raw = a.AsType(0, "write", DataType.String).String;
            string content = a.AsType(1, "write", DataType.String).String;
            if (!ValidateRelativeDataPath(raw, allowSubdirOnly: false, out string norm, out string err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            if (bytes.Length > MaxFileBytes)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("content exceeds 256 KiB limit"));
            string root = ModDataRoot(m);
            if (!TryResolveDataPath(root, norm, ensureParents: true, out string full, out err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            if (!File.Exists(full) && CountFilesUnder(root) >= MaxFilesPerMod)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"at most {MaxFilesPerMod} files per mod"));
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                // Atomic: a unique temporary beside the target, renamed over it in one step. Never a moment
                // without the file or with half of it, and two writers cannot share a temporary.
                string tmp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(tmp, bytes);
                    if (File.Exists(full)) File.Replace(tmp, full, null);
                    else File.Move(tmp, full);
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                }
                return DynValue.True;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        private DynValue FilesAppend(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(48);
            string raw = a.AsType(0, "append", DataType.String).String;
            string line = a.AsType(1, "append", DataType.String).String;
            if (!ValidateRelativeDataPath(raw, allowSubdirOnly: false, out string norm, out string err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            if (!line.EndsWith("\n", StringComparison.Ordinal)) line += "\n";
            byte[] bytes = Encoding.UTF8.GetBytes(line);
            if (bytes.Length > MaxAppendLineBytes)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("line exceeds 16 KiB limit"));
            string root = ModDataRoot(m);
            if (!TryResolveDataPath(root, norm, ensureParents: true, out string full, out err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            bool exists = File.Exists(full);
            if (!exists && CountFilesUnder(root) >= MaxFilesPerMod)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"at most {MaxFilesPerMod} files per mod"));
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                long existingLen = exists ? new FileInfo(full).Length : 0;
                if (existingLen + bytes.Length > MaxLogFileBytes)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("file exceeds 2 MiB log limit"));
                using (var fs = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.Read))
                    fs.Write(bytes, 0, bytes.Length);
                return DynValue.True;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }

        private DynValue FilesDelete(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            string raw = a.AsType(0, "delete", DataType.String).String;
            if (!ValidateRelativeDataPath(raw, allowSubdirOnly: false, out string norm, out string err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            string root = ModDataRoot(m);
            if (!TryResolveDataPath(root, norm, ensureParents: false, out string full, out err))
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(err));
            if (!File.Exists(full)) return DynValue.False;
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                File.Delete(full);
                return DynValue.True;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(e.Message));
            }
            finally
            {
                if (m.Budget.Active) m.Budget.EndHost();
            }
        }
    }
}
