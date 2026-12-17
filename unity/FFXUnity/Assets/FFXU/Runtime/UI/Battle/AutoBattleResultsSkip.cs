// FFXU (lane B411, auto-battle-results): with auto battle on, the battle results go on by themselves.
#nullable enable
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;
namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B411: Settings › Game › "Skip battle results in auto battle: Off / On" (default On). While auto battle is
    /// on (F4: the game's own flag, read as the booster panel reads it) and the row is On, the battle results go on by
    /// themselves: Confirm is tapped where the game's results controller (<c>TkBtlEndCtrl</c> on <c>g_BtlEnd_State</c>)
    /// reads it, through <see cref="EmptyResultsSkip"/>'s one step-and-tap seam (lane B402). Nothing in the game's
    /// memory is written, and nothing the player must answer is tapped.
    /// <para>
    /// Command line: <c>--auto-battle-results=on|off</c>. A run that ends itself or loads a developer save has it Off
    /// unless asked, as the tutorial skip does: those runs tap Confirm themselves.
    /// </para>
    /// </summary>
    internal static class AutoBattleResultsSkip
    {
        public const string ArgName = "auto-battle-results";
        /// <summary>The Settings › Game row's name.</summary>
        public const string RowName = "Skip battle results in auto battle";
        /// <summary>The row's description line (lane B406: at most 120 characters).</summary>
        public const string Description = "With auto battle on, the results' pages and counts go on by themselves; a choice still waits for you.";

        /// <summary>
        /// This run's value when the run fixes it: the command line's (<c>--auto-battle-results=on|off</c>), else Off for a
        /// run that ends itself or loads a developer save; null when the saved row decides.
        /// </summary>
        internal static readonly bool? Forced = ResolveOverride(GameSettings.Arg(ArgName))
            ?? (UserSettings.Automated ? false : (bool?)null);

        /// <summary>Parses <c>--auto-battle-results=on|off</c> (<c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>; null if unset or unknown).</summary>
        public static bool? Parse(string arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };

        /// <summary>The command line's <c>--auto-battle-results=...</c>; null when it is not given.</summary>
        public static bool? ResolveOverride(string arg) => Parse(arg);

        /// <summary>The row's value for a run: the command line's, else the saved one.</summary>
        public static bool IsEnabled(bool saved, string arg) => ResolveOverride(arg) ?? saved;

        /// <summary>Whether the row is on right now (read live, once per decoded snapshot).</summary>
        internal static bool Active => Forced ?? UserSettings.Current.SkipResultsInAutoBattle;

        /// <summary>Whether the results go on by themselves: auto battle is on and the row is On.</summary>
        internal static bool Wanted(bool autoBattle, bool setting) => autoBattle && setting;

        /// <summary><see cref="Wanted"/> with the row as it is now.</summary>
        internal static bool ActiveFor(bool autoBattle) => autoBattle && Active;

        /// <summary>The AP count's wait: Confirm finishes the count.</summary>
        internal const uint ApCountState = 0xc;
        /// <summary>The AP page's wait: Confirm leaves the page (a level-up's entries included).</summary>
        internal const uint ApPageState = 0xe;
        /// <summary>The gil panel's wait (the page shown when there is no AP page).</summary>
        internal const uint GilPanelState = 0x13;
        /// <summary>The gil count's wait: Confirm finishes the count.</summary>
        internal const uint GilCountState = 0x18;
        /// <summary>The closing wait: Confirm ends the results, or opens the equipment exchange when the gear is full.</summary>
        internal const uint SpoilsState = 0x1a;
        /// <summary>Lane B536: the first state of the equipment exchange, whose Select leaves without a swap.</summary>
        internal const uint ExchangeState = 0x1c;
        /// <summary>B536 review: the exchange's list state (0x1c-0x1f slide in; the list itself is 0x20). Select leaves it too.</summary>
        internal const uint ExchangeListState = 0x20;
        /// <summary>Lane B536: the scan <see cref="BattleEndView"/> sends for the game's Select (its exchange's Done).</summary>
        internal const int SelectScan = 0x31;

        /// <summary>
        /// Whether auto battle taps Confirm in results state <paramref name="state"/>: only where the game's controller
        /// reads it to go on, and never where it would answer for the player. The controller reads Confirm nowhere else
        /// before the close (0xb and 0x17 step on to 0xc and 0x18 in the same call, so a snapshot never shows them), and
        /// the equipment exchange is the player's. With the equipment full (<paramref name="gearFull"/>: the spoils do
        /// not fit) the closing wait's Confirm opens that exchange, so from the gil count on nothing is tapped — unless
        /// lane B536's one exception applies (<see cref="AllWonForSale"/>), read by the marks overload.
        /// </summary>
        internal static bool Taps(uint state, bool gearFull) => state switch
        {
            ApCountState or ApPageState or GilPanelState => true,
            GilCountState or SpoilsState => !gearFull,
            _ => false,
        };

        /// <summary>
        /// Lane B536 (owner, build 236): whether auto battle taps in results state <paramref name="state"/> when the won
        /// gear's marks are known. The ordinary waits are tapped as <see cref="Taps(uint,bool)"/> says. With the gear
        /// full, the gil count and the spoils page are tapped only when every won piece is marked for sale
        /// (<see cref="AllWonForSale"/>): the closing wait's Confirm then opens an exchange the skip immediately leaves
        /// by Select (<see cref="TapsExchange"/>), leaving the pieces behind as the game does. Any piece not for sale,
        /// or no mark data, and the results stop at the exchange as before. That is the only case the exchange is skipped.
        /// </summary>
        internal static bool Taps(uint state, bool gearFull, EquipmentMarksStore? marks, bool autoMark, byte[]? wonRecords, int wonCount, bool picked = false)
        {
            if (state >= ExchangeState && state <= 0x2b) return TapsExchange(state, gearFull, marks, autoMark, wonRecords, wonCount, picked);
            if (!gearFull) return Taps(state, gearFull);
            if (state is ApCountState or ApPageState or GilPanelState) return true;
            if (state is GilCountState or SpoilsState) return AllWonForSale(marks, autoMark, wonRecords, wonCount);
            return false;
        }

        /// <summary>
        /// Lane B536: whether auto battle sends the game's Select in an exchange state — only in the exchange's first
        /// state or its list state (0x20), with nothing picked, and only when every won piece is marked for sale. A piece
        /// already picked is the player's swap to finish; Select there would abandon their pick, so it is never sent.
        /// B536 review: the entry states (0x1c-0x1f) are a slide-in the game can run between two decoded snapshots —
        /// the live legs saw the exchange first at 0x20 — and Select is the list state's own Done there (trigger 0x100
        /// leaves it), so the skip answers there too rather than never.
        /// </summary>
        internal static bool TapsExchange(uint state, bool gearFull, EquipmentMarksStore? marks, bool autoMark, byte[]? wonRecords, int wonCount, bool picked = false)
            => (state == ExchangeState || state == ExchangeListState) && gearFull && !picked && AllWonForSale(marks, autoMark, wonRecords, wonCount);

        /// <summary>
        /// Lane B536: every won piece read from <paramref name="wonRecords"/> shows the sale mark the results screen
        /// itself shows (<see cref="BattleEndView.WonGearMark"/>: the piece's own mark, or for sale when auto-marking
        /// will mark it on arrival). No store, unreadable records (a claimed piece past the buffer never reads as
        /// for sale rather than past the array), no piece, or one piece without the mark, and this is false: the
        /// exchange stays the player's. B536 review: a piece carrying its own ForSale mark counts with auto-mark
        /// off — the brief is every won piece marked for sale, and the screen shows that mark either way.
        /// </summary>
        internal static bool AllWonForSale(EquipmentMarksStore? marks, bool autoMark, byte[]? wonRecords, int wonCount)
        {
            if (marks == null || wonRecords == null || wonCount <= 0) return false;
            if ((long)wonCount * WonGearCard.RecordBytes > wonRecords.Length) return false;
            for (int i = 0; i < wonCount; i++)
            {
                var r = WonGearCard.Read(wonRecords, i);
                if (BattleEndView.WonGearMark(marks, autoMark, wonRecords, wonCount, r.Id) != EquipmentMark.ForSale) return false;
            }
            return true;
        }

        /// <summary>
        /// True while a script page is up: a message window opening, open, or open with its text shown (state 1, 2 or
        /// 4; one that is closing, 3, is on its way out). The game's message windows read Confirm themselves (a page
        /// turned, a choice taken), so while one shows, over the results or under them, the results' seam sends no tap at
        /// all: neither this skip's nor B402's empty results' (lane B411 review). The results' own controller has no
        /// yes/no and no page of the story's; this is what keeps a Confirm meant for it from reaching one that is up for
        /// any other reason. Allocates nothing.
        /// </summary>
        internal static bool PageOpen(System.Collections.Generic.List<Message> messages)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                ushort state = messages[i].State;
                if (state == 1 || state == 2 || state == 4) return true;
            }
            return false;
        }
    }
}
