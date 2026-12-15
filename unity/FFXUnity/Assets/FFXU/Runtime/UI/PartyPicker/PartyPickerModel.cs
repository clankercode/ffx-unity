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
        /// <summary>The equipped weapon model file (<c>w001</c>), "" when none.</summary>
        public string WeaponModel;
        /// <summary>The equipped armour model file (<c>w009</c>), "" when none.</summary>
        public string ArmourModel;
        public string Name;
        public uint Hp, MaxHp, Mp, MaxMp;
        public byte Level;
        /// <summary>KO'd (wins over HP ratio thresholds in B94 classification).</summary>
        public bool Ko;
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
                    WeaponModel = PartyPickerState.ModelName(state.WeaponModels[i]),
                    ArmourModel = PartyPickerState.ModelName(state.ArmourModels[i]),
                    Name = s != null ? text.Member(s, chr) : $"#{chr}",
                    IsCursor = i == state.Cursor,
                    Greyed = !state.CanChoose(i),
                    Active = i < state.PartyMask,
                };
                if (s != null && chr < s.Save.Members.Count)
                {
                    var m = s.Save.Members[chr];
                    row.Hp = m.Hp; row.MaxHp = m.MaxHp; row.Mp = m.Mp; row.MaxMp = m.MaxMp; row.Level = m.SphereLevels;
                    row.Ko = m.MaxHp > 0u && m.Hp == 0u;
                }
                Rows.Add(row);
            }
        }

        /// <summary>
        /// Zero-allocation hash of everything that affects the rendered cards/strip for <paramref name="state"/> and
        /// <paramref name="s"/>, so steady frames while open skip rebuilding rows, string decoding and UI binding.
        /// </summary>
        public static ulong ChangeKey(PartyPickerState state, Snapshot? s, PickerMode mode, int look, string? language)
        {
            ulong h = 14695981039346656037UL;
            static ulong Mix(ulong cur, ulong v) => (cur ^ v) * 1099511628211UL;
            h = Mix(h, (ulong)mode);
            h = Mix(h, state.Flags);
            h = Mix(h, state.Rows);
            h = Mix(h, state.Selectable);
            h = Mix(h, state.PartyMask);
            h = Mix(h, unchecked((ulong)(long)state.Cursor));
            h = Mix(h, state.Option);
            h = Mix(h, state.TargetMask);
            h = Mix(h, unchecked((ulong)(long)look));
            if (language != null)
                for (int i = 0; i < language.Length; i++) h = Mix(h, language[i]);
            for (int i = 0; i < state.Rows; i++)
            {
                byte chr = state.Players[i];
                h = Mix(h, chr);
                h = Mix(h, state.Models[i]);
                h = Mix(h, state.WeaponModels[i]);
                h = Mix(h, state.ArmourModels[i]);
                if (s != null && chr < s.Save.Members.Count)
                {
                    var m = s.Save.Members[chr];
                    h = Mix(h, m.Hp);
                    h = Mix(h, m.MaxHp);
                    h = Mix(h, m.Mp);
                    h = Mix(h, m.MaxMp);
                    h = Mix(h, m.SphereLevels);
                    var name = m.Name;
                    if (name != null)
                    {
                        h = Mix(h, (ulong)name.Length);
                        for (int k = 0; k < name.Length; k++) h = Mix(h, name[k]);
                    }
                }
            }
            return h;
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
    /// than a readable minimum (two rows when they would be), each model as tall as its cell, and the whole within the
    /// panel's height (the cards shrink rather than overflow).
    /// </summary>
    public static class PickerLayout
    {
        public const float MinCardWidth = 120f;
        public const float MaxCardWidth = 270f;
        public const float Gap = 10f;
        /// <summary>A pixel spare a row, so rounding never wraps an exact fit.</summary>
        public const float Slack = 1f;

        /// <summary>
        /// Cards a row and each card's width for <paramref name="count"/> cards in <paramref name="width"/> px, with no
        /// height limit.
        /// </summary>
        public static (int PerRow, float CardWidth) Fit(int count, float width)
        {
            var (perRow, card, _) = Fit(count, width, float.PositiveInfinity, 0f, 0f, 1f);
            return (perRow, card);
        }

        /// <summary>
        /// Cards a row, card width and model height for <paramref name="count"/> cards in a <paramref name="width"/> by
        /// <paramref name="height"/> px area. A card is <paramref name="inset"/> px wider than its model and
        /// <paramref name="chrome"/> px taller (text, padding, margins); the model is <paramref name="aspect"/> wide to
        /// tall. Picks one row or two, whichever gives the bigger cards; a row that would make cards narrower than
        /// <see cref="MinCardWidth"/> is only used when two rows are smaller still.
        /// </summary>
        public static (int PerRow, float CardWidth, float ModelHeight) Fit(int count, float width, float height,
            float inset, float chrome, float aspect)
        {
            if (count <= 0 || !(width > 0) || !(aspect > 0)) return (0, 0, 0);
            var one = Try(count, 1, width, height, inset, chrome, aspect);
            if (count == 1) return one;
            var two = Try(count, 2, width, height, inset, chrome, aspect);
            bool oneReadable = one.CardWidth >= MinCardWidth;
            if (oneReadable && one.CardWidth >= two.CardWidth - .5f) return one;
            if (!oneReadable && two.CardWidth > one.CardWidth) return two;
            return oneReadable ? one : two;
        }

        private static (int PerRow, float CardWidth, float ModelHeight) Try(int count, int rows, float width, float height,
            float inset, float chrome, float aspect)
        {
            int perRow = (count + rows - 1) / rows;
            float w = Math.Min(MaxCardWidth, (width - Gap * (perRow - 1) - Slack) / perRow);
            float model = Math.Max(1f, (w - inset) / aspect);
            if (float.IsFinite(height) && height > 0)
            {
                float most = height / rows - chrome;
                if (model > most)
                {
                    model = Math.Max(1f, most);
                    w = model * aspect + inset;
                }
            }
            return (perRow, Math.Max(1f, (float)Math.Floor(w)), (float)Math.Floor(model));
        }

        /// <summary>
        /// The single-row lineup's model height: up to 78% of <paramref name="height"/> less the card chrome, but no
        /// taller than <paramref name="gearFitHeight"/> (review B426: the height the members' measured body+gear spans
        /// allow, so a long weapon at a screen edge shortens the lineup only as much as it needs, and a lineup without
        /// one stands at full height whatever the card's aspect); never shorter than <paramref name="modelHeight"/> from
        /// <see cref="Fit(int, float, float, float, float, float)"/>.
        /// </summary>
        public static float HeroicModelHeight(float modelHeight, float cardWidth, float height, float chrome,
            float gearFitHeight)
        {
            if (!float.IsFinite(height) || !(height > chrome + 40f)) return modelHeight;
            float heroic = Math.Min(height - chrome, Math.Max(modelHeight, height * 0.78f - chrome));
            if (gearFitHeight > 0f && !float.IsNaN(gearFitHeight)) heroic = Math.Min(heroic, gearFitHeight);
            heroic = (float)Math.Floor(heroic);
            return heroic > modelHeight ? heroic : modelHeight;
        }
    }
}
