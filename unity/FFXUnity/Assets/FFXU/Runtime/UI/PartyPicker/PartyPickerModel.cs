#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>One member card of the picker or the strip (lane B150).</summary>
    public struct PickerRow
    {
        /// <summary>The game's row (its index in <c>g_TkMenuPlayers</c>): what its cursor counts in.</summary>
        public int Row;
        public byte Character;
        /// <summary>The model file (<c>c001</c>), "" when the game names none (the card shows no model).</summary>
        public string Model;
        public string Name;
        public uint Hp, MaxHp, Mp, MaxMp;
        public byte Level;
        /// <summary>The game's cursor is on it.</summary>
        public bool IsCursor;
        /// <summary>The game refuses it: greyed, as the game draws it.</summary>
        public bool Greyed;
        /// <summary>One of the active three (the battle party).</summary>
        public bool Active;
    }

    /// <summary>The text the model needs (names), so it builds in a test without the game.</summary>
    public interface IPickerText
    {
        string Member(Snapshot s, int character);
    }

    /// <summary>
    /// The picker's rows from the game's state (lane B150), pure: the game's row order, its cursor, who it greys and
    /// each member's name and numbers from the save. Rebuilt only when the state's update changes.
    /// </summary>
    public sealed class PartyPickerModel
    {
        public readonly List<PickerRow> Rows = new(PartyPickerState.MaxRows);
        public PickerMode Mode;
        public int Cursor = -1;
        /// <summary>The main menu option being opened (its menu id: Abilities 1, Equipment 2, ...), 0 when not the member select.</summary>
        public ushort Option;
        public string Title = "";

        public void Build(PartyPickerState state, Snapshot? s, IPickerText text)
        {
            Rows.Clear();
            Mode = state.Open ? state.Mode : PickerMode.None;
            Cursor = state.Cursor;
            Option = state.Mode == PickerMode.Select ? state.Option : (ushort)0;
            Title = TitleOf(Mode, Option);
            if (!state.Open || state.Aeons) return;
            for (int i = 0; i < state.Rows; i++)
            {
                byte chr = state.Players[i];
                if (chr == 0xff) continue;
                var row = new PickerRow
                {
                    Row = i,
                    Character = chr,
                    Model = PartyPickerState.ModelName(state.Models[i]),
                    Name = s != null ? text.Member(s, chr) : $"#{chr}",
                    IsCursor = i == state.Cursor,
                    Greyed = !state.CanChoose(i),
                    Active = i < state.PartyMask,
                };
                if (s != null && chr < s.Save.Members.Count)
                {
                    var m = s.Save.Members[chr];
                    row.Hp = m.Hp; row.MaxHp = m.MaxHp; row.Mp = m.Mp; row.MaxMp = m.MaxMp; row.Level = m.SphereLevels;
                }
                Rows.Add(row);
            }
        }

        /// <summary>The model's index of the game's row <paramref name="row"/>, -1 none.</summary>
        public int IndexOfRow(int row)
        {
            for (int i = 0; i < Rows.Count; i++) if (Rows[i].Row == row) return i;
            return -1;
        }

        /// <summary>A heading for what the game asks: the page the member is picked for.</summary>
        public static string TitleOf(PickerMode mode, ushort option) => mode switch
        {
            // the option's menu id (TkMenuMainOpenOption: 0 Items, 1 Abilities, 2 Equipment, 3 Sphere Grid (state 0x1b
            // opens slot 0x13), 4 Status, 15 Overdrive)
            PickerMode.Select => option switch
            {
                0 => "Items",
                1 => "Abilities",
                2 => "Equipment",
                3 => "Sphere Grid",
                4 => "Status",
                15 => "Overdrive",
                _ => "Choose a member",
            },
            PickerMode.Target => "Use on whom?",
            _ => "",
        };
    }

    /// <summary>
    /// Lays the cards out side by side (lane B150): 2 to 7 members, any width from 4:3 to 21:9, cards never narrower
    /// than a readable minimum (two rows when they would be), tall enough for a standing model.
    /// </summary>
    public static class PickerLayout
    {
        public const float MinCardWidth = 120f;
        public const float MaxCardWidth = 230f;
        public const float Gap = 10f;

        /// <summary>
        /// Cards a row and each card's width for <paramref name="count"/> cards in <paramref name="width"/> px.
        /// </summary>
        public static (int PerRow, float CardWidth) Fit(int count, float width)
        {
            if (count <= 0 || !(width > 0)) return (0, 0);
            int perRow = count;
            float w = (width - Gap * (perRow - 1)) / perRow;
            if (w < MinCardWidth && count > 1)
            {
                perRow = (count + 1) / 2;
                w = (width - Gap * (perRow - 1)) / perRow;
            }
            return (perRow, Math.Clamp(w, 1f, MaxCardWidth));
        }
    }
}
