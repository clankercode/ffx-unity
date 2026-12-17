#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;

namespace FFXU.Runtime.UI.Formation
{
    /// <summary>Why a Formation row is greyed and cannot be swapped.</summary>
    public enum FormationLockReason : byte
    {
        None = 0,
        /// <summary><c>ply_save + 0x2c</c> bit 2 (<c>MsGetSavePlyFix</c>): story-fixed in place.</summary>
        StoryFixed = 1,
        /// <summary><c>ply_save + 0x2c</c> bit 0 clear (<c>MsGetSavePlyJoin == 0</c>): temporarily separated from the party.</summary>
        Absent = 2,
    }

    /// <summary>Text resolver decoupled from UI Toolkit for EditMode testing.</summary>
    public interface IFormationTextResolver
    {
        string Member(int index);
        string Raw(byte[] bytes, int length);
    }

    /// <summary>One party row displayed on the Formation page.</summary>
    public struct FormationRow
    {
        public int RowIndex;
        public byte CharacterId;
        public bool IsActive;
        public bool IsCursor;
        public bool IsPicked;
        public FormationLockReason LockReason;
        public bool IsWeak;
        public string Name;
        public uint Hp;
        public uint MaxHp;
        public uint Mp;
        public uint MaxMp;
        public byte SphereLevels;
        public uint ApTowardNext;
        public uint NextSlvTotalAp;

        public bool IsLocked => LockReason != FormationLockReason.None;
    }

    /// <summary>
    /// Pure presentation model for the Triangle-menu Formation page (lane B117).
    /// Computes row order, active vs reserve grouping, lock/grey rules, and prompt strings with no UI Toolkit dependency.
    /// </summary>
    public sealed class FormationModel
    {
        public const ushort FormationOptionId = 6;
        private const string DefaultTitle = "Formation";
        private const string DefaultHelp = "Change the members who take part in battle.";

        public bool Visible;
        public string Title = DefaultTitle;
        public string CountSummary = "";
        public string Prompt = "";
        public string HelpLine = "";
        public string Hint = "";
        public string BackLabel = "Back";
        public int ActiveCount;
        public int ReserveCount;
        public int CursorRow = -1;
        public int PendingPickRow = -1;
        public readonly List<FormationRow> Rows = new List<FormationRow>(FormationState.MaxRows);

        /// <summary>Returns why a character with <paramref name="memberFlags"/> (<c>ply_save + 0x2c</c>) is greyed/locked.</summary>
        public static FormationLockReason LockReasonOf(byte memberFlags, bool inPartyLists = true)
        {
            if (!inPartyLists || (memberFlags & FormationState.PlyFlagJoin) == 0) return FormationLockReason.Absent;
            if ((memberFlags & FormationState.PlyFlagFix) != 0) return FormationLockReason.StoryFixed;
            return FormationLockReason.None;
        }

        /// <summary>True when a character's HP is in the game's low-HP ("weak") range (<c>ms_calc_weak_level</c>: 0 or strictly below 50%).</summary>
        public static bool IsWeakHp(uint hp, uint maxHp) => maxHp > 0 && (hp == 0 || hp * 2u < maxHp);

        /// <summary>True when two rows in <paramref name="state"/> are a valid, unlocked swap pair.</summary>
        public static bool CanSwapPair(FormationState state, int rowA, int rowB)
        {
            if (state == null || !state.Open) return false;
            int count = state.RowCount;
            if ((uint)rowA >= (uint)count || (uint)rowB >= (uint)count || rowA == rowB) return false;
            return !state.IsLocked(rowA) && !state.IsLocked(rowB);
        }

        /// <summary>
        /// Builds the ordered list of rows from <paramref name="state"/> (exact game row order: active frontline first,
        /// then reserve and any temporarily separated joined members) and populates stats from <paramref name="snapshot"/>.
        /// </summary>
        public void Build(FormationState state, Snapshot? snapshot, IFormationTextResolver text, PartyApEntry[]? apEntries = null)
        {
            Rows.Clear();
            if (state == null || !state.Open || state.RowCount <= 0)
            {
                Visible = false;
                ActiveCount = 0;
                ReserveCount = 0;
                CursorRow = -1;
                PendingPickRow = -1;
                return;
            }

            Visible = true;
            Title = ResolveTitle(snapshot, text);
            int count = state.RowCount;
            ActiveCount = state.ActiveCount;
            ReserveCount = state.ReserveCount;
            CursorRow = state.ActiveCursor >= 0 && state.ActiveCursor < count ? state.ActiveCursor : -1;
            PendingPickRow = state.PendingPick >= 0 && state.PendingPick < count ? state.PendingPick : -1;

            var members = snapshot != null ? snapshot.Save.Members : null;
            string pickedName = "";

            for (int i = 0; i < count; i++)
            {
                byte chr = state.Players[i];
                var lockReason = LockReasonOf(state.MemberFlags[i], i < state.ListMax);
                uint hp = 0, maxHp = 0, mp = 0, maxMp = 0, apToward = 0, nextAp = 0;
                byte slv = 0;
                if (members != null && chr < members.Count)
                {
                    var m = members[chr];
                    hp = m.Hp;
                    maxHp = m.MaxHp;
                    mp = m.Mp;
                    maxMp = m.MaxMp;
                    slv = m.SphereLevels;
                    apToward = m.Ap;
                }
                if (apEntries != null && chr < apEntries.Length)
                {
                    apToward = apEntries[chr].ApTowardNext;
                    nextAp = apEntries[chr].NextSlvTotalAp;
                }
                string name = chr != 0xff ? text.Member(chr) : "";
                if (string.IsNullOrEmpty(name)) name = $"#{chr}";
                bool isPicked = i == PendingPickRow;
                if (isPicked) pickedName = name;

                Rows.Add(new FormationRow
                {
                    RowIndex = i,
                    CharacterId = chr,
                    IsActive = i < ActiveCount,
                    IsCursor = i == CursorRow,
                    IsPicked = isPicked,
                    LockReason = lockReason,
                    IsWeak = lockReason == FormationLockReason.None && IsWeakHp(hp, maxHp),
                    Name = name,
                    Hp = hp,
                    MaxHp = maxHp,
                    Mp = mp,
                    MaxMp = maxMp,
                    SphereLevels = slv,
                    ApTowardNext = apToward,
                    NextSlvTotalAp = nextAp,
                });
            }

            CountSummary = ReserveCount > 0
                ? $"Active {ActiveCount}  ·  Reserve {ReserveCount}"
                : $"Active {ActiveCount}";

            if (PendingPickRow >= 0)
            {
                Prompt = $"Swap {pickedName} with…";
                Hint = "Click another member to swap  ·  [↑][↓] Move  ·  [Enter] Swap  ·  [Esc] Cancel";
                BackLabel = "Cancel Pick";
            }
            else if (count <= 1)
            {
                Prompt = "Only one party member";
                Hint = "[Esc] Back";
                BackLabel = "Back";
            }
            else
            {
                Prompt = "Select a member to swap";
                Hint = "Click a member to pick  ·  [↑][↓] Move  ·  [Enter] Confirm  ·  [Esc] Back";
                BackLabel = "Back";
            }

            string rawHelp = state.HelpLength > 0 ? text.Raw(state.Help, state.HelpLength) : "";
            HelpLine = rawHelp.Length > 0 ? rawHelp : DefaultHelp;
        }

        /// <summary>Computes a fast hash over all fields rendered by the Formation view so idle frames skip DOM work.</summary>
        public static ulong ChangeKey(FormationState state, Snapshot? snapshot, bool classic, PartyApEntry[]? apEntries = null)
        {
            ulong h = 14695981039346656037ul;
            Mix(ref h, state.Flags);
            Mix(ref h, state.ListMax);
            Mix(ref h, state.ListMax2);
            Mix(ref h, state.PartyMask);
            Mix(ref h, state.CtrlState);
            Mix(ref h, (uint)state.SwapFrom);
            Mix(ref h, (uint)state.SwapTo);
            Mix(ref h, classic ? 1u : 0u);
            var members = snapshot != null ? snapshot.Save.Members : null;
            for (int i = 0; i < state.RowCount; i++)
            {
                byte chr = state.Players[i];
                Mix(ref h, chr);
                Mix(ref h, state.MemberFlags[i]);
                if (members != null && chr < members.Count)
                {
                    var m = members[chr];
                    Mix(ref h, m.Hp);
                    Mix(ref h, m.MaxHp);
                    Mix(ref h, m.Mp);
                    Mix(ref h, m.MaxMp);
                    Mix(ref h, m.SphereLevels);
                    Mix(ref h, m.Ap);
                }
                if (apEntries != null && chr < apEntries.Length)
                {
                    Mix(ref h, apEntries[chr].ApTowardNext);
                    Mix(ref h, apEntries[chr].NextSlvTotalAp);
                }
            }
            Mix(ref h, state.HelpLength);
            for (int i = 0; i < state.HelpLength; i++) Mix(ref h, state.Help[i]);
            return h;
        }

        /// <summary>Formats a concise diagnostic summary for logs and self-tests.</summary>
        public static string Describe(FormationState state)
        {
            if (state == null || !state.Open) return "closed";
            var sb = new System.Text.StringBuilder(96);
            sb.Append("ctrl=0x").Append(state.CtrlState.ToString("x"))
              .Append(" active=").Append(state.ActiveCount)
              .Append(" total=").Append(state.RowCount)
              .Append(" from=").Append(state.SwapFrom)
              .Append(" to=").Append(state.SwapTo)
              .Append(" order=[");
            for (int i = 0; i < state.RowCount; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(state.Players[i]);
                if (state.IsLocked(i)) sb.Append('*');
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string ResolveTitle(Snapshot? snapshot, IFormationTextResolver text)
        {
            if (snapshot != null)
            {
                var options = snapshot.Menus.MainOptionList;
                for (int i = 0; i < options.Count; i++)
                {
                    var o = options[i];
                    if (o.Id == FormationOptionId && o.Name.Length > 0)
                    {
                        string decoded = text.Raw(o.Name, o.Name.Length);
                        if (decoded.Length > 0) return decoded;
                    }
                }
            }
            return DefaultTitle;
        }

        private static void Mix(ref ulong h, uint v)
        {
            h ^= v;
            h *= 1099511628211ul;
        }
    }
}
