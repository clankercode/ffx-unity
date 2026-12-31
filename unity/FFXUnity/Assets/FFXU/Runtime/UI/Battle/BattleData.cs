#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// What the battle views share beyond the snapshot: the native battle view of the newest update (the turn order,
    /// who acts on whom), the battlers' names in the player's language with the letters of same-named fiends, and
    /// the results screen's model. Refreshed once per decoded snapshot, before the views render.
    /// </summary>
    internal sealed class BattleData
    {
        internal static BattleData Shared { get; } = new();

        /// <summary>
        /// Lane B432: set by the mod runtime for a frame whose auto-battle record someone reads (the game's auto
        /// battle is on, or a mod holds the takeover). Other frames neither call native nor touch the record
        /// after clearing it once; a mod that asks for the state with F4 off fetches it itself
        /// (<see cref="RefreshAutoBattleState"/>).
        /// </summary>
        internal static bool AutoBattleWanted;

        /// <summary>Lane B432: one fetch and parse of the native auto-battle record ("FXAB").</summary>
        internal void RefreshAutoBattleState(FfxGame game)
        {
            int abLen = game == null ? 0 : game.BattleAutoBattleState(ref _autoBattleBytes);
            if (abLen <= 0 || !AutoBattle.Parse(_autoBattleBytes, abLen)) AutoBattle.Clear();
        }

        internal readonly BattleView View = new();
        internal readonly SensorState Sensor = new();
        internal readonly AutoBattleState AutoBattle = new();
        internal readonly ResultsModel Results = new();
        /// <summary>Lane B402: skips fully empty results; watches the inventory and gil while a battle runs.</summary>
        internal readonly EmptyResultsSkip EmptySkip = new();
        internal readonly FiendLetters Letters = new();
        /// <summary>Lane B189: the open Summon list's aeons for the preview card (empty outside one).</summary>
        internal readonly AeonPreviewModel Aeons = new();
        /// <summary>
        /// Lane B374: the game's battle gil entry (Pay, Bribe, Spare Change) while one is open (<see cref="GilOpen"/>),
        /// from its own call: its digits, cursor, amount, most and gil left.
        /// </summary>
        internal GilEntry Gil;
        internal bool GilOpen { get; private set; }
        /// <summary>Counts up when any shown name changed (a view's cue to set its labels again).</summary>
        internal int NamesVersion { get; private set; }
        /// <summary>The native library answered with a view (false: an older library; the views fall back).</summary>
        internal bool Available { get; private set; }
        /// <summary>The text source of the last refresh (for the checks).</summary>
        internal UiText? Text { get; private set; }
        /// <summary>Set by the target window: clicks a battler (index, confirm) from the turn order bar (lane B85: click aims, second click confirms).</summary>
        internal Action<int, bool>? PickTarget;
        /// <summary>Set by the target window (lane B85): highlights a battler hovered in the turn order bar (-1 clears); sends nothing to the game.</summary>
        internal Action<int>? HoverTarget;

        private byte[] _bytes = new byte[4096];
        private byte[] _sensorBytes = new byte[1024];
        private byte[] _autoBattleBytes = new byte[1024];
        private byte[] _aeonBytes = new byte[1024];
        private readonly int[] _gilWords = new int[FfxGame.GilInputLength];
        private readonly ushort[] _reserveGear = new ushort[FfxGame.ReserveGearLength];
        private readonly byte[] _stolenBytes = new byte[FfxGame.StolenRecord * BattleView.MaxStolen];
        private readonly byte[]?[] _raw = new byte[]?[BattleView.MaxBattlers];
        private readonly string?[] _plain = new string?[BattleView.MaxBattlers];
        private readonly string?[] _shown = new string?[BattleView.MaxBattlers];
        private string? _language;
        private bool _wasBattle;

        internal void Refresh(FfxGame? game, Snapshot s, UiText text)
        {
            Text = text;
            BattleSides.Refresh(game, s);
            int length = game == null ? 0 : game.BattleView(ref _bytes);
            Available = length > 0 && View.Parse(_bytes, length);
            if (!Available) View.Clear();
            // lane B107: the pending spoil models come from their own call, never from the view's bytes
            View.SpoilModelCount = Available && View.InBattle && game != null
                ? Math.Min(game.BattleSpoilModels(View.SpoilModels), BattleView.MaxSpoilModels) : 0;
            // lane B284: the reserve members' worn gear, from its own call (the game loads no gear actors for them)
            if (Available && View.InBattle && View.ReserveCount > 0 && game != null)
                ApplyReserveGear(View, game.BattleReserveGear(_reserveGear) > 0 ? _reserveGear : null);
            // lane B430: the battle's steals come from their own call too (the game pays them into the bag at once)
            int stolen = Available && game != null ? game.BattleStolen(_stolenBytes) : 0;
            View.StolenCount = StolenCount(Available, stolen, _stolenBytes, View);
            // lane B189: the aeons only while a list of battlers (a summon list) is open, from their own call
            int aeonLen = Available && View.InBattle && game != null && SummonListOpen(View.List) ? game.BattleAeons(ref _aeonBytes) : 0;
            if (aeonLen <= 0 || !Aeons.Parse(_aeonBytes, aeonLen)) Aeons.Clear();
            // lane B374: the gil entry only while the game's list is one of its gil windows
            GilOpen = Available && View.InBattle && game != null && View.List.Open && GilEntry.IsGilWindow(View.List.Window)
                && game.BattleGilInput(_gilWords) && GilEntry.TryRead(_gilWords, out Gil);
            if (!GilOpen) Gil = default;
            int sensorLen = game == null ? 0 : game.BattleSensor(ref _sensorBytes);
            if (sensorLen <= 0 || !Sensor.Parse(_sensorBytes, sensorLen)) Sensor.Clear();
            if (AutoBattleWanted) RefreshAutoBattleState(game);
            else if (AutoBattle.Fetched) AutoBattle.Clear();
            if (!ReferenceEquals(_language, text.Language)) { _language = text.Language; Forget(); }
            if (View.InBattle)
            {
                _wasBattle = true;
                bool relabel = false;
                for (int i = 0; i < View.BattlerCount; i++)
                {
                    var b = View.Battlers[i];
                    if (b.Index >= BattleView.MaxBattlers || Same(b)) continue;
                    var raw = new byte[b.NameLength];
                    Array.Copy(b.Name, raw, b.NameLength);
                    _raw[b.Index] = raw;
                    _plain[b.Index] = raw.Length == 0 ? "" : text.Raw(raw);
                    _shown[b.Index] = null;
                    NamesVersion++;
                    if (b.Monster) relabel |= Letters.See(b.Index, _plain[b.Index]!, b.IconType << 8 | b.IconNumber);
                }
                if (relabel)
                {
                    Array.Clear(_shown, 0, _shown.Length);
                    NamesVersion++;
                }
            }
            else if (_wasBattle && !s.World.Battle && !s.Menus.BattleEnd.Open)
            {
                // the names stay through the results; the next battle starts clean
                _wasBattle = false;
                Forget();
            }
            Results.Battle(View);
            Results.Update(s.Menus.BattleEnd, View);
            EmptySkip.Observe(s);
        }

        /// <summary>
        /// Lane B284: copies each reserve member's weapon/armour model ids out of <paramref name="gear"/>
        /// (<c>[2c]</c>, <c>[2c + 1]</c> for character <c>c</c>); null clears them (an older library, none in reserve).
        /// </summary>
        internal static void ApplyReserveGear(BattleView view, ushort[]? gear)
        {
            for (int i = 0; i < view.ReserveCount; i++)
            {
                var rm = view.Reserve[i];
                int c = rm.Index;
                bool has = gear != null && c >= 0 && 2 * c + 1 < gear.Length;
                rm.WeaponModel = has ? gear![2 * c] : (ushort)0;
                rm.ArmourModel = has ? gear![2 * c + 1] : (ushort)0;
            }
        }

        /// <summary>
        /// Lane B430: the steals the view lists: the native side's records whenever the view is available. It keeps
        /// a battle's steals from the steal to the next battle, and the game is out of its battle state for some
        /// updates before it shows the results of a fled or won battle, so they are not tied to being in a battle or
        /// to the results being open (tied to the names' rule, the results listed none, live). Back on the field
        /// nothing draws them; the next battle starts clean there.
        /// </summary>
        internal static int StolenCount(bool available, int records, byte[] bytes, BattleView view)
        {
            return available && records > 0 ? ReadStolen(records, bytes, view) : 0;
        }

        /// <summary>
        /// Lane B430: copies <paramref name="records"/> steal records (u8 thief, u8 count, u16 item, u32 gil;
        /// little-endian, at most <see cref="BattleView.MaxStolen"/>) from <paramref name="bytes"/> into
        /// <paramref name="view"/>. Returns how many were copied.
        /// </summary>
        internal static int ReadStolen(int records, byte[] bytes, BattleView view)
        {
            int n = Math.Max(0, Math.Min(records, BattleView.MaxStolen));
            for (int i = 0; i < n; i++)
            {
                int at = i * FfxGame.StolenRecord;
                view.Stolen[i] = new BattleView.StolenInfo
                {
                    Actor = bytes[at],
                    Count = bytes[at + 1],
                    Item = bytes[at + 2] | bytes[at + 3] << 8,
                    Gil = bytes[at + 4] | bytes[at + 5] << 8 | bytes[at + 6] << 16 | bytes[at + 7] << 24,
                };
            }
            return n;
        }

        private bool Same(BattlerInfo b)
        {
            var raw = _raw[b.Index];
            if (raw == null || raw.Length != b.NameLength) return false;
            for (int k = 0; k < raw.Length; k++) if (raw[k] != b.Name[k]) return false;
            return true;
        }

        private void Forget()
        {
            Array.Clear(_raw, 0, _raw.Length);
            Array.Clear(_plain, 0, _plain.Length);
            Array.Clear(_shown, 0, _shown.Length);
            Letters.Reset();
            NamesVersion++;
        }

        /// <summary>
        /// Lane B189: every shown cell of the open list is an aeon's battler index (8..17) or the Magus Sisters'
        /// combined entry (0x30ff) — Summon and Grand Summon, the same test the native reader makes before it reads
        /// the aeons.
        /// </summary>
        internal static bool SummonListOpen(CommandList list)
        {
            if (!list.Open) return false;
            bool any = false;
            for (int i = 0; i < list.Count; i++)
            {
                int id = list.Cells[i].Id;
                if (id == ListCell.Empty) continue;
                if ((id < AeonPreviewPane.FirstAeon || id > AeonPreviewPane.LastAeon) && id != AeonPreviewPane.MagusSisters) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Battler <paramref name="index"/>'s name as shown: the battle actor's own name (a fiend's from the kernel's
        /// monster texts, as <c>MsBtlReadMonster</c> copied it in; a party member's from the save), with A, B, C
        /// for fiends that share one. No allocation once made.
        /// </summary>
        internal string Name(Snapshot s, UiText text, int index)
        {
            if ((uint)index < BattleView.MaxBattlers)
            {
                if (_shown[index] is { } shown) return shown;
                if (_plain[index] is { Length: > 0 } plain)
                    return _shown[index] = plain + FiendLetters.Suffix(Letters.Of(index));
            }
            // before the first view (or with an older native library): the save's name, or the model's
            if (index < BattlerInfo.FirstMonster && index < s.Save.Members.Count) return text.Member(s, index);
            return BattleHudView.ActorOf(s, index) is { Model: { Length: > 0 } } a ? a.Model : "?";
        }

        /// <summary>The letter alone ("A"), or "" for a battler without one.</summary>
        internal string Letter(int index)
        {
            int letter = Letters.Of(index);
            return letter < 0 || letter >= LetterNames.Length ? "" : LetterNames[letter];
        }

        private static readonly string[] LetterNames = MakeLetters();
        private static string[] MakeLetters()
        {
            var names = new string[26];
            for (int i = 0; i < names.Length; i++) names[i] = ((char)('A' + i)).ToString();
            return names;
        }
    }
}
