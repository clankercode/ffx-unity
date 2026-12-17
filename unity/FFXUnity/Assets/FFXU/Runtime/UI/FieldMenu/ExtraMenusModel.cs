// FFXU (lane B211, aeon-pages): what the styled Aeons and Customize pages draw, built from one "FXXM" record.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>The text the Aeons and Customize models need (a test gives fixed strings).</summary>
    public interface IExtraMenusText
    {
        string Kernel(int id);
        string GearName(long record);
        string Member(int index);
        string Raw(byte[] bytes);
    }

    /// <summary>One drawn row of a styled list (game index, text, state).</summary>
    public struct ExtraRow
    {
        /// <summary>The game's index of the row (what the driver walks the cursor to), -1 none.</summary>
        public int GameIndex;
        public string Name;
        /// <summary>Right-hand text: a cost, a value, ability dots.</summary>
        public string Detail;
        /// <summary>Shortened sell price on gear rows (e.g. "123k G"), empty otherwise.</summary>
        public string Price;
        /// <summary>A short tag: "Learnt", "Short", or the gear's character (owner).</summary>
        public string Badge;
        /// <summary>True when a gear row is currently worn by a party member.</summary>
        public bool Equipped;
        /// <summary>B391 sell/favourite mark on a gear row.</summary>
        public EquipmentMark Mark;
        /// <summary>
        /// A click acts on the row (the driver walks the game's cursor there and confirms). Off for a row the game
        /// would only buzz: it stays as it is.
        /// </summary>
        public bool Enabled;
        /// <summary>
        /// Drawn greyed. Gear the game won't customise is greyed and still takes its click: the game answers with its
        /// own notice.
        /// </summary>
        public bool Greyed;
        public bool Cursor;
        public bool Hovered;
        /// <summary>The row can't be afforded (drawn red).</summary>
        public bool Short;
    }

    /// <summary>
    /// Triangle › Aeons as the styled page draws it (lane B211): the roster, the aeon shown, its tab bar, its stats,
    /// commands and Overdrive, and the open list (Abilities or Attributes) with the highlighted row's cost.
    /// Pure: <see cref="Build"/> reads the record and the snapshot only.
    /// </summary>
    public sealed class AeonsModel
    {
        public const int Tabs = 3;
        internal static readonly string[] TabFallback = { "Status", "Abilities", "Attributes" };
        internal static readonly string[] StatFallback =
            { "HP", "MP", "Strength", "Defense", "Magic", "Magic Def.", "Agility", "Luck", "Evasion", "Accuracy" };

        public bool Visible;
        public string AeonName = "";
        public ushort AeonModel;
        public byte Aeon = 0xff;
        /// <summary>The tab bar: its labels (the game's own), the game's cursor on it and whether it has the input.</summary>
        public readonly string[] TabLabels = new string[Tabs];
        public readonly byte[] TabKinds = new byte[Tabs];
        /// <summary>A tab the game refuses for the aeon shown (drawn greyed; a click does nothing).</summary>
        public readonly bool[] TabRefused = new bool[Tabs];
        public int TabCount;
        public int TabCursor = -1;
        public bool TabFocused;
        /// <summary>The aeons listed (the game's order): name, HP/MP, the one shown.</summary>
        public readonly List<ExtraRow> Roster = new();
        /// <summary>The ten stats as the stat window draws them (value, the most it can be).</summary>
        public readonly string[] StatNames = new string[ExtraMenusState.Stats];
        public readonly string[] StatValues = new string[ExtraMenusState.Stats];
        public readonly List<string> Commands = new();
        public readonly List<string> Overdrives = new();
        public string CommandsTitle = "", OverdrivesTitle = "";
        public string OverdriveGauge = "";
        /// <summary>The open list (Abilities or Attributes) and its game window.</summary>
        public string ListTitle = "";
        public string EmptyMessage = "";
        public bool RefusedAbilitiesView;
        public readonly List<ExtraRow> Rows = new();
        public int ListCursor = -1;
        public int ListFirst, ListCount;
        /// <summary>The highlighted row's cost: sphere, how many it takes, how many there are, what it gives.</summary>
        public string CostTitle = "", CostLine = "", CostHave = "";
        public bool CostShort;
        public string Help = "", Hint = "";
        public int Focus;

        public void Build(ExtraMenusState st, Snapshot s, IExtraMenusText t, int hover, string help, bool tutorial, bool refusedAbilitiesView = false)
        {
            Clear();
            Visible = st.Open && st.Slot == ExtraMenusState.SlotAeons;
            Help = WithTutorial(help, tutorial);
            if (!Visible) return;
            Focus = st.Focus;
            Aeon = st.Aeon;
            AeonModel = st.AeonModel;
            AeonName = st.Aeon == 0xff ? "" : t.Member(st.Aeon);
            RefusedAbilitiesView = refusedAbilitiesView && !tutorial
                && ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, st.Aeon)
                && st.Focus is not (ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats);
            BuildTabs(st, t, tutorial, RefusedAbilitiesView);
            BuildRoster(st, s, t, hover);
            BuildStats(st, s, t);
            BuildCommands(st, t);
            if (st.Aeon < s.Save.Members.Count)
            {
                var m = s.Save.Members[st.Aeon];
                OverdriveGauge = m.LimitChargeMax > 0 ? $"{m.LimitCharge}/{m.LimitChargeMax}" : "";
            }
            if (RefusedAbilitiesView)
            {
                ListTitle = TabLabelOfKind(ExtraMenusState.CommandGrowth);
                EmptyMessage = AeonName.Length > 0 ? $"{AeonName} can't learn abilities." : "This aeon can't learn abilities.";
                Help = WithTutorial(EmptyMessage, tutorial);
            }
            else if (st.Focus == ExtraMenusState.FocusAeonGrowth) BuildGrowth(st, t, hover);
            else if (st.Focus == ExtraMenusState.FocusAeonStats) BuildAttributes(st, t, hover);
            // lane B509: a hint is a template (Ui.Hint names each token for the player's device and bindings)
            const string aeonKeys = "[L1]/[R1]";
            if (RefusedAbilitiesView)
            {
                Hint = "[◀] [▶] tab · " + aeonKeys + " aeon · Back to roster";
            }
            else
            {
                Hint = st.Focus switch
                {
                    ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats =>
                        "[▲] [▼] or click row · Confirm · [◀] [▶] tab · " + aeonKeys + " aeon · Back",
                    _ => TabCount > 1
                        ? "[▲] [▼] or " + aeonKeys + " aeon · [◀] [▶] tab · Back leaves"
                        : "[▲] [▼] or " + aeonKeys + " aeon · Back leaves",
                };
            }
        }

        public void Clear()
        {
            Visible = false; AeonName = ""; AeonModel = 0; Aeon = 0xff;
            TabCount = 0; TabCursor = -1; TabFocused = false; RefusedAbilitiesView = false;
            Roster.Clear(); Commands.Clear(); Overdrives.Clear(); Rows.Clear();
            for (int i = 0; i < ExtraMenusState.Stats; i++) { StatNames[i] = ""; StatValues[i] = ""; }
            CommandsTitle = OverdrivesTitle = OverdriveGauge = ListTitle = EmptyMessage = "";
            ListCursor = -1; ListFirst = ListCount = 0;
            CostTitle = CostLine = CostHave = ""; CostShort = false;
            Help = Hint = ""; Focus = 0;
        }

        internal static string WithTutorial(string help, bool tutorial) =>
            !tutorial ? help : Text.HintLine.Joined(help, TutorialPage.Hint);

        internal static string LabelOf(ExtraMenusState st, IExtraMenusText t, int i, string fallback)
        {
            if ((uint)i >= ExtraMenusState.Labels || st.LabelLength[i] == 0) return fallback;
            var b = new byte[st.LabelLength[i]];
            Buffer.BlockCopy(st.Label[i], 0, b, 0, b.Length);
            string s = t.Raw(b);
            return s.Length > 0 ? s : fallback;
        }

        private void BuildTabs(ExtraMenusState st, IExtraMenusText t, bool tutorial, bool refusedAbilitiesView)
        {
            TabCount = Math.Min((int)st.CommandCount, Tabs);
            for (int k = 0; k < Tabs; k++)
            {
                byte kind = k < TabCount ? st.CommandKinds[k] : (byte)0xff;
                TabKinds[k] = kind;
                TabRefused[k] = ExtraMenusState.CommandRefused(kind, st.Aeon);
                TabLabels[k] = kind < Tabs ? LabelOf(st, t, ExtraMenusState.LabelCommands + kind, TabFallback[kind]) : "";
            }
            if (TabCount == 0)
            {
                // one row: the game shows Status alone, with no tab bar
                TabCount = 1; TabKinds[0] = ExtraMenusState.CommandStatus; TabRefused[0] = false;
                TabLabels[0] = LabelOf(st, t, ExtraMenusState.LabelCommands, TabFallback[0]);
            }
            if (tutorial)
            {
                TabCursor = st.Window[0].Present ? st.Window[0].Cursor : 0;
                TabFocused = st.Focus == ExtraMenusState.FocusAeonCommands;
                return;
            }
            // Match the active tab strictly to the view drawn on screen (never a stale game cursor on the roster).
            byte activeKind = refusedAbilitiesView || st.Focus == ExtraMenusState.FocusAeonGrowth
                ? ExtraMenusState.CommandGrowth
                : st.Focus == ExtraMenusState.FocusAeonStats
                    ? ExtraMenusState.CommandStats
                    : ExtraMenusState.CommandStatus;
            TabCursor = TabIndexOfKind(activeKind);
            TabFocused = false;
        }

        internal int TabIndexOfKind(byte kind)
        {
            for (int k = 0; k < TabCount; k++) if (TabKinds[k] == kind) return k;
            return 0;
        }

        private void BuildRoster(ExtraMenusState st, Snapshot s, IExtraMenusText t, int hover)
        {
            int n = Math.Min((int)st.AeonCount, st.Roster.Length);
            for (int i = 0; i < n; i++)
            {
                int id = st.Roster[i];
                if (id == 0xff) continue;
                string detail = "";
                if (id < s.Save.Members.Count)
                {
                    var m = s.Save.Members[id];
                    detail = $"HP {m.Hp}/{m.MaxHp}  MP {m.Mp}/{m.MaxMp}";
                }
                Roster.Add(new ExtraRow
                {
                    GameIndex = i, Name = t.Member(id), Detail = detail, Price = "", Badge = "", Enabled = true,
                    Cursor = i == st.AeonPos, Hovered = i == hover,
                });
            }
        }

        private void BuildStats(ExtraMenusState st, Snapshot s, IExtraMenusText t)
        {
            PartyMember? m = st.Aeon < s.Save.Members.Count ? s.Save.Members[st.Aeon] : null;
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                StatNames[k] = LabelOf(st, t, ExtraMenusState.LabelStats + k, StatFallback[k]);
                var info = st.StatInfo[k];
                if (info.Limit != 0) StatValues[k] = info.Value.ToString();
                else if (m != null)
                    StatValues[k] = k == 0 ? m.MaxHp.ToString() : k == 1 ? m.MaxMp.ToString()
                        : k - 2 < m.Stats.Length ? m.Stats[k - 2].ToString() : "";
            }
            if (m != null)
            {
                // the stat card shows HP and MP as the status plate does: now / most
                StatValues[0] = $"{m.Hp}/{m.MaxHp}";
                StatValues[1] = $"{m.Mp}/{m.MaxMp}";
            }
        }

        private void BuildCommands(ExtraMenusState st, IExtraMenusText t)
        {
            CommandsTitle = LabelOf(st, t, ExtraMenusState.LabelCommandList, "Commands");
            OverdrivesTitle = LabelOf(st, t, ExtraMenusState.LabelOverdriveList, "Overdrive");
            for (int i = 0; i < st.CommandIdCount; i++) Commands.Add(t.Kernel(st.CommandIds[i]));
            for (int i = 0; i < st.OverdriveIdCount; i++) Overdrives.Add(t.Kernel(st.OverdriveIds[i]));
        }

        private void BuildGrowth(ExtraMenusState st, IExtraMenusText t, int hover)
        {
            ListTitle = TabLabelOfKind(ExtraMenusState.CommandGrowth);
            var w = st.Window[2];
            ListCursor = w.Present ? w.Cursor : -1;
            ListFirst = w.First; ListCount = w.Rows;
            int inspect = -1;
            for (int i = 0; i < st.RowCount; i++)
            {
                var r = st.Rows[i];
                if (r.Id == 0 || r.Kind == 0) continue;
                int game = st.RowBase + i;
                int owned = st.RowExt[i].Owned;
                bool shortOf = r.HasItem && owned < r.Need;
                string badge = r.Kind switch
                {
                    ExtraMenusRow.GrowLearnt => "Learnt",
                    ExtraMenusRow.GrowLocked => "Can't learn",
                    ExtraMenusRow.GrowShort => "Short",
                    _ => "",
                };
                Rows.Add(new ExtraRow
                {
                    GameIndex = game, Name = t.Kernel(r.Id),
                    Detail = r.HasItem ? $"{t.Kernel(r.Item)} ×{r.Need}" : "", Price = "",
                    Badge = badge, Enabled = r.Kind == ExtraMenusRow.GrowLearnable,
                    Greyed = r.Kind != ExtraMenusRow.GrowLearnable, Cursor = game == ListCursor,
                    Hovered = game == hover, Short = shortOf,
                });
                if (game == (hover >= 0 ? hover : ListCursor)) inspect = i;
            }
            if (inspect >= 0)
            {
                var r = st.Rows[inspect];
                CostTitle = t.Kernel(r.Id);
                if (r.HasItem)
                {
                    int owned = st.RowExt[inspect].Owned;
                    CostLine = $"{t.Kernel(r.Item)} ×{r.Need}";
                    CostHave = $"Have {owned}";
                    CostShort = owned < r.Need;
                }
            }
        }

        private void BuildAttributes(ExtraMenusState st, IExtraMenusText t, int hover)
        {
            ListTitle = TabLabelOfKind(ExtraMenusState.CommandStats);
            var w = st.Window[3];
            ListCursor = w.Present ? w.Cursor : -1;
            ListFirst = w.First; ListCount = ExtraMenusState.Stats;
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                var info = st.StatInfo[k];
                bool grows = (st.GrowMask & (1u << k)) != 0;
                string value = info.Limit != 0 ? $"{info.Value}/{info.Limit}" : StatValues[k];
                string cost = info.Known && info.Grows ? $"{t.Kernel(info.Item)} ×{info.Need}" : info.Limit != 0 && !info.Grows ? "Max" : "";
                Rows.Add(new ExtraRow
                {
                    GameIndex = k, Name = StatNames[k], Detail = value + (cost.Length > 0 ? "    " + cost : ""), Price = "",
                    Badge = "", Enabled = grows, Greyed = !grows, Cursor = k == ListCursor, Hovered = k == hover,
                    Short = info.Known && info.Grows && info.Owned < info.Need,
                });
            }
            int inspectK = hover >= 0 ? hover : ListCursor;
            if ((uint)inspectK < ExtraMenusState.Stats)
            {
                var info = st.StatInfo[inspectK];
                CostTitle = StatNames[inspectK];
                if (info.Known && info.Grows)
                {
                    CostLine = $"{t.Kernel(info.Item)} ×{info.Need}   (+{info.Rise})";
                    CostHave = $"Have {info.Owned}";
                    CostShort = info.Owned < info.Need;
                }
                else if (info.Limit != 0)
                {
                    CostLine = "At its most";
                    CostHave = $"{info.Value}/{info.Limit}";
                }
            }
        }

        private string TabLabelOfKind(byte kind)
        {
            for (int k = 0; k < TabCount; k++) if (TabKinds[k] == kind) return TabLabels[k];
            return kind < Tabs ? TabFallback[kind] : "";
        }
    }

    /// <summary>
    /// Triangle › Customize as the styled page draws it (lane B211): the gear list with each piece's abilities and
    /// empty slots, then the abilities the chosen piece can take with the item and count each costs and whether the
    /// party has enough, and lane B80's comparison of the piece now and after.
    /// </summary>
    public sealed class CustomizeModel
    {
        public bool Visible;
        public int Focus;
        public readonly List<ExtraRow> Gear = new();
        public readonly List<ExtraRow> Abilities = new();
        public int GearCursor = -1, ListCursor = -1;
        public int GearFirst, GearCount, ListFirst, ListCount;
        /// <summary>
        /// The piece the slot card shows: the game's piece while its abilities are open; on the gear list the hovered
        /// row's piece (<see cref="PiecePreview"/>), else the game's cursor's. <see cref="PieceKind"/> is "WEAPON",
        /// "ARMOUR" or "PREVIEW"; a cell is an ability, "—" an empty slot or "" no slot.
        /// </summary>
        public string PieceName = "", PieceKind = "", PieceWearer = "", PiecePrice = "", PieceStatus = "";
        public readonly string[] PieceCells = new string[4];
        public int PieceFilled, PieceSlots;
        public bool PieceCelestial, PieceRefused, PiecePreview, PieceEquipped;
        public EquipmentMark PieceMark;
        /// <summary>The inspected ability: name, its cost line, what the party has.</summary>
        public string CostTitle = "", CostLine = "", CostHave = "";
        public bool CostShort;
        /// <summary>Lane B80's comparison: the piece now against the piece with the inspected ability.</summary>
        public readonly GearCompare Compare = new();
        public readonly GearCompareModel CompareModel = new();
        public bool CompareShown;
        /// <summary>The comparison as the equipment page's pane draws it: names and four cells a side.</summary>
        public string CompareWornName = "", CompareSelectedName = "";
        public readonly string[] CompareWorn = new string[GearCompareModel.Rows];
        public readonly string[] CompareSelected = new string[GearCompareModel.Rows];
        public string Help = "", Hint = "";

        public void Build(ExtraMenusState st, Snapshot s, IExtraMenusText t, int hover, string help, bool tutorial,
            EquipmentMarksStore? marks = null)
        {
            Clear();
            Visible = st.Open && st.Slot == ExtraMenusState.SlotCustomize;
            Help = AeonsModel.WithTutorial(help, tutorial);
            if (!Visible) return;
            Focus = st.Focus;
            var gw = st.Window[0];
            GearCursor = gw.Present ? gw.Cursor : -1;
            GearFirst = gw.First; GearCount = gw.Rows;
            var markStore = marks ?? EquipmentMarksStore.Current;
            if (st.Focus == ExtraMenusState.FocusCustomizeGear) BuildGear(st, s, t, hover, markStore);
            BuildPiece(st, t, st.Focus == ExtraMenusState.FocusCustomizeGear ? hover : -1, markStore);
            if (st.Focus == ExtraMenusState.FocusCustomizeList) BuildAbilities(st, t, hover);
            Hint = st.Focus == ExtraMenusState.FocusCustomizeList
                ? "Click an ability or [▲] [▼] then Confirm · wheel scrolls · Back to the gear"
                : "Click a piece or [▲] [▼] then Confirm · wheel scrolls · Back leaves";
        }

        public void Clear()
        {
            Visible = false; Focus = 0; Gear.Clear(); Abilities.Clear();
            GearCursor = ListCursor = -1; GearFirst = GearCount = ListFirst = ListCount = 0;
            PieceName = PieceKind = PieceWearer = PiecePrice = PieceStatus = ""; for (int i = 0; i < 4; i++) PieceCells[i] = "";
            PieceFilled = PieceSlots = 0; PieceCelestial = PieceRefused = PiecePreview = PieceEquipped = false;
            PieceMark = EquipmentMark.None;
            CostTitle = CostLine = CostHave = ""; CostShort = false;
            Compare.Clear(); CompareShown = false; Help = Hint = "";
            CompareWornName = CompareSelectedName = "";
            for (int i = 0; i < GearCompareModel.Rows; i++) { CompareWorn[i] = ""; CompareSelected[i] = ""; }
        }

        /// <summary>A piece's ability cells as the slot cards draw them, and its dots (● an ability, ○ an empty slot).</summary>
        internal static string Dots(in ExtraMenusRowExt e)
        {
            int filled = e.Filled, slots = Math.Max((int)e.Slots, filled);
            return EquipmentModel.SlotDots(slots, filled);
        }

        private const byte MemberCount = 18; // 0..7 party (+ Seymour), 8..17 aeons

        private static byte OwnerOf(in ExtraMenusRowExt e, byte recordCharacter, bool hasRecordCharacter)
        {
            if (e.OwnerChr < MemberCount) return e.OwnerChr;
            if (e.EquippedBy < MemberCount) return e.EquippedBy;
            return hasRecordCharacter && recordCharacter < MemberCount ? recordCharacter : (byte)0xff;
        }

        private void BuildGear(ExtraMenusState st, Snapshot s, IExtraMenusText t, int hover, EquipmentMarksStore markStore)
        {
            for (int i = 0; i < st.RowCount; i++)
            {
                var r = st.Rows[i];
                if (!r.IsGear) continue;
                int game = st.RowBase + i;
                var e = st.RowExt[i];
                byte owner = OwnerOf(in e, r.GearCharacter, hasRecordCharacter: true);
                var rowMark = markStore.GetMark(GearIdentity.FromExtraMenusGear(in r, in e));
                Gear.Add(new ExtraRow
                {
                    GameIndex = game, Name = t.GearName(r.GearRecord), Detail = Dots(e),
                    Price = SellValue.RowText(e.SellPrice, e.SellKnown),
                    // greyed, and its click still goes to the game, which answers with its own notice
                    Badge = owner < MemberCount ? t.Member(owner) : "",
                    Equipped = e.IsEquipped,
                    Mark = rowMark,
                    Enabled = true,
                    Greyed = e.CustomizeRefused,
                    Cursor = game == GearCursor, Hovered = game == hover,
                });
            }
        }

        private void BuildPiece(ExtraMenusState st, IExtraMenusText t, int hover, EquipmentMarksStore markStore)
        {
            if (!st.GearValid && hover < 0) return;
            ExtraMenusRowExt e = st.GearExt;
            string name = st.GearValid ? t.GearName(st.GearRecord) : "";
            PieceKind = st.GearValid ? (st.GearKind == 0 ? "WEAPON" : "ARMOUR") : "";
            ushort pieceId = st.GearId;
            ushort pieceNameId = st.GearName;
            byte pieceKind = st.GearKind;
            byte pieceChr = st.GearCharacter;
            bool hasPieceChr = st.GearValid;
            if (hover >= 0 && hover != GearCursor)
            {
                // the gear list: the hovered row's piece is previewed (hover never moves the game's cursor)
                for (int i = 0; i < st.RowCount; i++)
                {
                    if (st.RowBase + i != hover || !st.Rows[i].IsGear) continue;
                    var hr = st.Rows[i];
                    e = st.RowExt[i];
                    name = t.GearName(hr.GearRecord);
                    pieceId = hr.Id;
                    pieceNameId = hr.GearName;
                    pieceKind = hr.Kind;
                    pieceChr = hr.GearCharacter;
                    hasPieceChr = true;
                    PieceKind = "PREVIEW";
                    PiecePreview = true;
                    break;
                }
            }
            PieceName = name;
            byte owner = OwnerOf(in e, pieceChr, hasPieceChr);
            PieceWearer = owner < MemberCount ? t.Member(owner) : "";
            PieceEquipped = e.IsEquipped;
            PiecePrice = SellValue.CardText(e.SellPrice, e.SellKnown);
            PieceMark = markStore.GetMark(GearIdentity.FromExtraMenusPiece(pieceId, pieceNameId, pieceKind,
                owner != 0xff ? owner : pieceChr, in e));
            PieceFilled = e.Filled;
            PieceSlots = Math.Max((int)e.Slots, PieceFilled);
            for (int i = 0; i < 4; i++)
            {
                ushort a = e.Ability(i);
                PieceCells[i] = !GearPiece.Empty(a) ? t.Kernel(a) : i < PieceSlots ? "—" : "";
            }
            // MenuEquip_IsSelectable's refusals, in its order: a celestial weapon, a piece with no empty slot, the rest
            PieceCelestial = (e.GearFlags & 0x0c) != 0;
            PieceRefused = e.CustomizeRefused;
            PieceStatus = !PieceRefused ? $"{PieceSlots - PieceFilled} of {PieceSlots} slots empty"
                : PieceCelestial ? "A celestial weapon. The game won't customize it."
                : PieceSlots == 0 ? "No slot to fill. The game won't customize this piece."
                : PieceFilled >= PieceSlots ? "Every slot is taken. The game won't customize this piece."
                : "The game won't customize this piece.";
        }

        private void BuildAbilities(ExtraMenusState st, IExtraMenusText t, int hover)
        {
            var w = st.Window[2];
            ListCursor = w.Present ? w.Cursor : -1;
            ListFirst = w.First; ListCount = w.Rows;
            int inspect = -1;
            for (int i = 0; i < st.RowCount; i++)
            {
                var r = st.Rows[i];
                if (r.Id == 0 || r.Kind == 0 || r.Kind == 0x11) continue;
                int game = st.RowBase + i;
                int owned = st.RowExt[i].Owned;
                string badge = r.Kind switch
                {
                    ExtraMenusRow.KaizouSame => "Has it",
                    ExtraMenusRow.KaizouShort => "Short",
                    ExtraMenusRow.KaizouBlocked => "Can't add",
                    ExtraMenusRow.KaizouNoSlot => "No slot",
                    _ => "",
                };
                Abilities.Add(new ExtraRow
                {
                    GameIndex = game, Name = t.Kernel(r.Id),
                    Detail = r.HasItem ? $"{t.Kernel(r.Item)} ×{r.Need}  ({owned})" : "", Price = "",
                    Badge = badge, Enabled = r.Kind == ExtraMenusRow.KaizouUsable,
                    Greyed = r.Kind != ExtraMenusRow.KaizouUsable, Cursor = game == ListCursor,
                    Hovered = game == hover, Short = r.HasItem && owned < r.Need,
                });
                if (game == (hover >= 0 ? hover : ListCursor)) inspect = i;
            }
            if (inspect < 0) return;
            var row = st.Rows[inspect];
            CostTitle = t.Kernel(row.Id);
            if (row.HasItem)
            {
                int owned = st.RowExt[inspect].Owned;
                CostLine = $"{t.Kernel(row.Item)} ×{row.Need}";
                CostHave = owned >= row.Need ? $"Have {owned} · enough" : $"Have {owned} · not enough";
                CostShort = owned < row.Need;
            }
            if (!st.GearValid) return;
            // lane B80's pane: the piece now (worn side) and with this ability in its first empty slot (selected side)
            Compare.Open = true;
            Compare.Kind = st.GearKind == 0 ? GearPiece.Weapon : GearPiece.Armor;
            Compare.HasWorn = Compare.HasSelected = true;
            Fill(Compare.Worn, st, -1);
            Fill(Compare.Selected, st, row.Kind == ExtraMenusRow.KaizouUsable ? row.Id : -1);
            CompareModel.From(Compare);
            CompareShown = CompareModel.Shown;
            if (!CompareShown) return;
            CompareWornName = PieceName;
            CompareSelectedName = row.Kind == ExtraMenusRow.KaizouUsable ? PieceName + " + " + t.Kernel(row.Id) : PieceName;
            for (int i = 0; i < GearCompareModel.Rows; i++)
            {
                CompareWorn[i] = CompareCell(CompareModel.Worn[i], t);
                CompareSelected[i] = CompareCell(CompareModel.Selected[i], t);
            }
        }

        /// <summary>One comparison cell as lane B80's pane writes it (+ added, − dropped, · empty slot).</summary>
        internal static string CompareCell(GearCompareModel.Cell cell, IExtraMenusText t)
        {
            string name = GearPiece.Empty(cell.Ability) ? "" : t.Kernel(cell.Ability);
            return cell.Mark switch
            {
                GearCompareModel.Mark.Added => "+ " + name,
                GearCompareModel.Mark.Dropped => "− " + name,
                GearCompareModel.Mark.EmptySlot => "· empty slot",
                GearCompareModel.Mark.NoSlot => "",
                _ => name.Length > 0 ? "  " + name : "",
            };
        }

        private static void Fill(GearPiece p, ExtraMenusState st, int add)
        {
            var e = st.GearExt;
            p.Id = st.GearId; p.Kind = st.GearKind == 0 ? GearPiece.Weapon : GearPiece.Armor;
            p.Name = st.GearRecord; p.Slots = e.Slots; p.Formula = 0; p.Power = 0; p.Crit = 0;
            for (int i = 0; i < 4; i++) p.Abilities[i] = e.Ability(i);
            if (add < 0) return;
            for (int i = 0; i < 4; i++)
                if (GearPiece.Empty(p.Abilities[i])) { p.Abilities[i] = add; p.Slots = Math.Max(p.Slots, i + 1); return; }
        }
    }
}
