// FFXU (lane B290, mod-actions): mod API 12, actions on the Esc menu's Mods page (ffxu.menu) and vetted
// game-changing actions (ffxu.cheats), the first of them grant_ap.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>One party member as <c>ffxu.cheats.members()</c> lists it (lane B290, API 12).</summary>
    public struct ModMember
    {
        /// <summary>The save's member index (0 Tidus .. 6 Rikku).</summary>
        public int Index;
        public string Name;
        public bool Joined;
        public int SphereLevel;
        public long Ap, TotalAp;
    }

    /// <summary>
    /// Lane B290 (API 12): what <c>ffxu.cheats</c> asks of FFXU. Kept apart from <see cref="IModServices"/> so a host
    /// without it (the older tests' fakes) simply has no cheats. Main thread only.
    /// </summary>
    public interface IModCheats
    {
        /// <summary>Settings › Mods › "Allow cheat mods" (or <c>--allow-cheat-mods</c> for one run).</summary>
        bool CheatsAllowed { get; }
        /// <summary>Queues AP for the members in <paramref name="mask"/> (bit 0 Tidus .. bit 6 Rikku; amount 0 = enough
        /// for each one's next sphere level). A ticket (&gt; 0), or 0 with <paramref name="error"/>.</summary>
        long GrantAp(uint mask, uint amount, out string error);
        /// <summary>The ticket's answer: 0 pending, 1 done (<paramref name="json"/> is the native result), -1 unknown.</summary>
        int GrantApResult(long ticket, out string json);
        /// <summary>The seven party members as the save holds them now (empty with no game).</summary>
        IReadOnlyList<ModMember> Members();
    }

    /// <summary>One action (or API 16 button row) a mod added to the Esc menu's Mods page.</summary>
    public sealed class ModMenuAction
    {
        public string Id = "", Label = "", Description = "", SectionId = "";
        internal DynValue Fn;
        /// <summary>API 16: inline buttons on a button row (empty for a plain single-action row).</summary>
        public readonly List<ModMenuButton> Buttons = new List<ModMenuButton>();
        /// <summary>API 35 (lane B422): a checkbox row (<c>ffxu.menu.toggle</c>). Confirm runs it and flips <see cref="Checked"/>.</summary>
        public bool Toggle;
        /// <summary>The checkbox's state: <c>checked</c> as it was registered, the handler's answer after each run.</summary>
        public bool Checked;
    }

    public sealed partial class ModHost
    {
        /// <summary>The most actions one mod may add, and the most grants it may have waiting.</summary>
        public const int MaxActions = 40, MaxPendingGrants = 8; // 40 since lanes B499 (save-editor-3) and B518 (save-editor-5, blitzball section); was 32
        public const int ActionIdLength = 64, ActionLabelLength = 64, ActionDescriptionLength = 160;
        /// <summary>The most AP one grant may give a member (FfxGame.GrantApMax; the native side checks it again).</summary>
        public const uint GrantApMax = 99_999_999;
        private const uint AllMembers = 0x7f;
        public const string CheatsNotAsked = "this mod's mod.toml does not ask for cheats (cheats = true)";
        public const string CheatsOff = "cheat mods are off (Settings › Mods › Allow cheat mods)";
        public const string CheatsMissing = "cheats are not available in this FFXU";
        private static readonly DynValue CheatsNotAskedAnswer = Answer(CheatsNotAsked);
        private static readonly DynValue CheatsOffAnswer = Answer(CheatsOff);
        private static readonly DynValue CheatsMissingAnswer = Answer(CheatsMissing);
        private static readonly DynValue CheatsSharingAnswer = Answer(BattleSharing); // lane B611

        public sealed partial class Mod
        {
            /// <summary>API 12: its Mods-page actions (and API 16 button rows), in the order added.</summary>
            internal readonly List<ModMenuAction> MenuActions = new List<ModMenuAction>();
            public IReadOnlyList<ModMenuAction> Actions => MenuActions;
            /// <summary>API 16: collapsible sections for its Mods-page actions, in the order added.</summary>
            internal readonly List<ModMenuSection> MenuSections = new List<ModMenuSection>();
            public IReadOnlyList<ModMenuSection> Sections => MenuSections;
            /// <summary>
            /// The whole reason of the last cheat refused while one of the mod's Mods-page actions ran (B370's review),
            /// or null: <see cref="RefusedCheat"/>.
            /// </summary>
            internal string LastRefusal;
        }

        private sealed class PendingGrant
        {
            internal Mod Mod;
            internal long Ticket;
            internal DynValue Done;
            internal bool IsItems;
            internal bool IsAirship;
            internal bool IsPrimers;
            internal bool IsSaveEditor;
            internal bool IsBlitzGoals;
            internal bool IsAbilityCurator; // API 30 (lane B431)
            internal bool AbilityLearn;
        }

        private readonly List<PendingGrant> _grants = new List<PendingGrant>();
        /// <summary>Goes up whenever any mod's actions change (the Mods page republishes).</summary>
        public int ActionsVersion { get; private set; }
        /// <summary>Grants waiting for the game thread (for the tests).</summary>
        public int PendingGrants => _grants.Count;

        private void Api12(Mod m, Table ffxu)
        {
            var script = m.Script;
            var menu = new Table(script);
            menu.Set("action", DynValue.NewCallback((c, a) => MenuAction(m, a), "action"));
            menu.Set("remove", DynValue.NewCallback((c, a) => MenuRemove(m, a), "remove"));
            if (m.Manifest.Api >= 16) Api16Menu(m, menu);
            if (m.Manifest.Api >= 35) Api35Menu(m, menu); // lane B422
            ffxu.Set("menu", ReadOnly(m, menu, "ffxu.menu"));

            var cheats = new Table(script);
            cheats.Set("allowed", DynValue.NewCallback((c, a) => CheatAllowedAnswer(m), "allowed"));
            cheats.Set("grant_ap", DynValue.NewCallback((c, a) => GrantAp(m, a), "grant_ap"));
            cheats.Set("members", DynValue.NewCallback((c, a) => Members(m), "members"));
            if (m.Manifest.Api >= 16) Api16Cheats(m, cheats);
            if (m.Manifest.Api >= 17) Api17Cheats(m, cheats);
            if (m.Manifest.Api >= 18) Api18Cheats(m, cheats);
            if (m.Manifest.Api >= 25) Api25Cheats(m, cheats);
            if (m.Manifest.Api >= 26) Api26Cheats(m, cheats);
            if (m.Manifest.Api >= 30) Api30Cheats(m, cheats); // lane B431
            if (m.Manifest.Api >= 34) Api34Cheats(m, cheats); // lane B445 (room-flags)
            if (m.Manifest.Api >= 54) Api54Cheats(m, cheats); // lane B580 (endgame-battle-ui)
            ffxu.Set("cheats", ReadOnly(m, cheats, "ffxu.cheats"));
        }

        private void StopApi12(Mod m)
        {
            if (m.MenuActions.Count > 0 || m.MenuSections.Count > 0)
            {
                m.MenuActions.Clear();
                m.MenuSections.Clear();
                ActionsVersion++;
            }
            for (int i = _grants.Count - 1; i >= 0; i--)
                if (_grants[i].Mod == m) _grants[i].Done = null; // the answer still logs; no call into a stopped script
        }

        // ---- ffxu.menu ----------------------------------------------------------------------------------------------

        private DynValue MenuAction(Mod m, CallbackArguments a)
        {
            string id = a.AsType(0, "action", DataType.String).String;
            string label = a.AsType(1, "action", DataType.String).String;
            var fn = a[2];
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.menu.action: the handler must be a function");
            string description = "";
            string sectionId = "";
            if (a.Count > 3 && !a[3].IsNil())
            {
                if (m.Manifest.Api >= 16 && a[3].Type == DataType.Table)
                    ReadMenuEntryOpts(a[3].Table, "ffxu.menu.action", out description, out sectionId);
                else
                    description = a.AsType(3, "action", DataType.String).String;
            }
            if (id.Length == 0 || id.Length > ActionIdLength) throw new ScriptRuntimeException($"ffxu.menu.action: the id must be 1 to {ActionIdLength} characters");
            if (label.Trim().Length == 0) throw new ScriptRuntimeException("ffxu.menu.action: the label is empty");
            label = Clip(OneLine(label), ActionLabelLength);
            description = Clip(OneLine(description), ActionDescriptionLength);
            foreach (var old in m.MenuActions)
                if (old.Id == id)
                {
                    old.Label = label; old.Description = description; old.SectionId = sectionId; old.Fn = fn;
                    old.Buttons.Clear();
                    ActionsVersion++;
                    return DynValue.True;
                }
            if (m.MenuActions.Count >= MaxActions) throw new ScriptRuntimeException($"ffxu.menu.action: a mod may add {MaxActions} actions at most");
            m.MenuActions.Add(new ModMenuAction { Id = id, Label = label, Description = description, SectionId = sectionId, Fn = fn });
            ActionsVersion++;
            return DynValue.True;
        }

        private DynValue MenuRemove(Mod m, CallbackArguments a)
        {
            string id = a.AsType(0, "remove", DataType.String).String;
            bool removed = false;
            for (int i = m.MenuActions.Count - 1; i >= 0; i--)
                if (m.MenuActions[i].Id == id) { m.MenuActions.RemoveAt(i); removed = true; }
            if (m.Manifest.Api >= 16)
                for (int i = m.MenuSections.Count - 1; i >= 0; i--)
                    if (m.MenuSections[i].Id == id) { m.MenuSections.RemoveAt(i); removed = true; }
            if (removed) ActionsVersion++;
            return removed ? DynValue.True : DynValue.False;
        }

        private static string OneLine(string s) => s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0 ? s : s.Replace('\r', ' ').Replace('\n', ' ');

        /// <summary>
        /// Runs mod <paramref name="modId"/>'s action <paramref name="actionId"/> now (the Mods page's confirm), under the
        /// event budget. Null when it ran, else why not (a mod that fails in it stops, as in any handler).
        /// </summary>
        public string RunAction(string modId, string actionId)
        {
            var m = Find(modId);
            if (m == null || !m.Running) return "the mod is not running";
            ModMenuAction action = null;
            foreach (var x in m.MenuActions) if (x.Id == actionId) { action = x; break; }
            if (action == null || action.Fn == null) return "the mod no longer has that action";
            m.LastRefusal = null;
            PlayerActs(m);
            if (action.Toggle) return RunToggle(m, action, actionId); // lane B422
            PushState(m);
            Invoke(m, action.Fn, m.Args0, EventBudgetMs, "menu action '" + actionId + "'");
            return m.Running ? null : m.Error;
        }

        /// <summary>
        /// The whole reason of the cheat that mod <paramref name="modId"/>'s last Mods-page action asked for and was
        /// refused (B370's review), or null when none was. The page's note under its list wraps and has room for it;
        /// the toast says the reason short (<see cref="CheatRefusalToast"/>).
        /// </summary>
        public string RefusedCheat(string modId)
        {
            var m = Find(modId);
            return m != null && m.Running && !string.IsNullOrEmpty(m.LastRefusal) ? m.LastRefusal : null;
        }

        // ---- ffxu.cheats --------------------------------------------------------------------------------------------

        /// <summary>Why <paramref name="m"/> may not use a cheat now, or null: its mod.toml must ask (<c>cheats = true</c>)
        /// and the player must allow cheat mods.</summary>
        internal string CheatGate(Mod m)
        {
            if (!m.Manifest.Cheats) return CheatsNotAsked;
            if (_services is not IModCheats cheats) return CheatsMissing;
            if (_battle.Shared) return BattleSharing; // lane B611: it would change this game's battle only
            return cheats.CheatsAllowed ? null : CheatsOff;
        }

        private DynValue CheatAllowedAnswer(Mod m)
        {
            if (!m.Manifest.Cheats) return CheatsNotAskedAnswer;
            if (_services is not IModCheats cheats) return CheatsMissingAnswer;
            if (_battle.Shared) return CheatsSharingAnswer; // lane B611: as the gate has it
            return cheats.CheatsAllowed ? DynValue.True : CheatsOffAnswer;
        }

        /// <summary>What the toast says after the mod's name while Allow cheat mods is off: short enough to show whole.</summary>
        public const string CheatsOffToast = "cheats are off";

        /// <summary>Why a queued cheat is refused: the game thread no longer knows its ticket.</summary>
        public const string DroppedRequest = "the game dropped the request";


        /// <summary>
        /// The attribute rules' refusals that lead with the same words whatever they name (native
        /// <c>save_editor/stats.rs</c>): how a toast says each, short enough for one row (lane B484).
        /// </summary>
        private static readonly (string Words, string ShortForm)[] SaveRuleToasts =
        {
            ("max HP cannot go above", "max HP at its limit"),
            ("max MP cannot go above", "max MP at its limit"),
            ("HP cannot go above the maximum", "HP at its maximum"),
            ("MP cannot go above the maximum", "MP at its maximum"),
            ("AP cannot go above", "AP at its limit"),
            ("S.Lv cannot go above", "S.Lv at its limit"),
            ("kills cannot go above", "kills at their limit"),
            ("HP 0 would knock", "HP 0 is a knockout"),
            ("the game did not take ", "old value is back"),
            ("the game did not teach ", "old value is back"),
            ("the game did not forget ", "old value is back"),
            ("the game did not switch ", "old value is back"),
            ("the game worked out another ", "old value is back"),
        };

        /// <summary>
        /// The reasons with fixed words that do not fit a toast line after a mod's name, each with what the toast
        /// says instead: the host's own, and the game thread's, which answers a cheat with them as they come
        /// (<c>cheats.rs</c>: its gates, then its jobs). A row of the pickup feed shows 380 px as
        /// <see cref="ToastWidth"/> measures it and the longest bundled cheat mod's name takes 182 of them, so a
        /// short form is kept to about 170 px. A reason short enough as it is (<c>not in battle</c>,
        /// <c>not in the party</c>, <c>the game refused</c>) needs no entry and is said as it is.
        /// </summary>
        private static readonly Dictionary<string, string> ShortReasons =
            new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CheatsOff] = CheatsOffToast,
            [CheatsNotAsked] = "not a cheat mod",
            [CheatsMissing] = "no cheat support",
            [BattleSharing] = "battle is shared", // lane B611
            ["primer cheats are not available in this FFXU"] = "no cheat support",
            ["blitz cheats are not available in this FFXU"] = "no cheat support",
            ["blitzball league is not unlocked yet"] = "blitzball locked",
            [NoScanReason] = "no saves scanned yet",
            [NoPrimersReason] = "no primers in saves",
            [NothingNewReason] = "nothing new in saves",
            [DroppedRequest] = "game dropped it",
            [CuratorMissing] = "no cheat support",
            ["too many grants are waiting for the game"] = "too many grants waiting",
            ["no game is loaded"] = "no game loaded",
            // the game's gates
            ["the game is not running"] = "game not running",
            ["not during a blitzball game"] = "blitzball running",
            ["not while a game menu is open"] = "a menu is open",
            ["not while the sphere grid is open"] = "sphere grid open",
            ["not while the save screen is open or a save is written or loaded"] = "save in progress",
            ["not while a save is written or loaded"] = "save in progress",
            ["not during a room change"] = "room is changing",
            ["not during a cutscene or while the menu is locked"] = "cutscene / menu locked",
            ["not while the Abilities list is not waiting"] = "abilities list busy", // lane B431
            // the ability curator's rules (lane B431)
            ["only the party's abilities can be curated"] = "not a party ability",
            ["the game's starting abilities could not be read"] = "no starting data",
            // the save editor's attribute rules (lane B484)
            [SaveNoOverdriveData] = "no Overdrive data",
            ["the last Overdrive mode stays"] = "last Overdrive mode",
            ["slot 7 is Seymour's guest record"] = "Seymour's guest record",
            ["the sphere grid teaches it: it would come back after a load"] = "the grid teaches it",
            ["the last learned ability in its tab"] = "last in its tab",
            ["Kimahri's starting Ronso Rages stay"] = "starting Rage stays",
            ["abilities a character starts with stay"] = "starting ability stays",
            ["only an ability the curator unlearned can be learned again"] = "not unlearned here",
            ["the game did not keep the change"] = "change not kept",
            // the game's jobs
            ["the front line must keep at least one member"] = "front line needs 1+",
            ["the game refused the party swap"] = "party swap refused",
            ["the game refused moving to reserve"] = "reserve move refused",
            ["no free reserve slot"] = "reserve full",
            ["starting Ronso Rages cannot be locked"] = "starting Rage stays on",
            ["no party member could take AP"] = "no AP was given",
            ["no item could be added"] = "no item added",
            ["inventory is full"] = "inventory full",
            ["the inventory is full"] = "inventory full",
            ["a key item the game checks for: press again to confirm"] = "press again to confirm",
            ["no next sphere level in the kernel table"] = "no next S.Lv",
            ["the game learned letters that were not asked for"] = "extra letters",
        };

        /// <summary>
        /// What a refusal's toast may be wide, as <see cref="ToastWidth"/> measures it. A row of the pickup feed shows
        /// 380 px (<c>PickupFeed.TextMaxWidth</c>); the measure runs a little over what the row draws.
        /// </summary>
        private const float ToastRoom = 376f;

        /// <summary>The least of a toast a mod's name keeps, so the mod can still be told apart: a reason may take the rest.</summary>
        private const float NameLeast = 110f;

        /// <summary>
        /// A refused cheat's toast (lane B370): the mod's name, then the reason first. The pickup feed shows a toast
        /// on one line, so a toast that named what was asked first cut the reason off ("Primer Helper: learn 25
        /// primers from …"). The reason is said short (<see cref="ToastReason"/>). What is too wide for the line is
        /// cut with an ellipsis (<see cref="CutTo"/>). The reason matters more than the name (B370's review): a name
        /// too wide beside its reason is cut and the reason shows whole; only a reason too wide to leave the name
        /// <see cref="NameLeast"/> is cut itself. The log line and the answer to the mod keep the whole of both.
        /// </summary>
        public static string CheatRefusalToast(string modName, string refused) => FitToast(modName, ToastReason(refused), bold: true);

        /// <summary>
        /// A toast built as "who: what" for one row of the pickup feed: a refused cheat (<see cref="CheatRefusalToast"/>),
        /// a refused animation registration, what a mod's button did (<see cref="AnswerToast"/>), and a mod's own toast
        /// that leads with its name (lane B379, <see cref="ModToast"/>). What matters more than who: what is too wide to
        /// leave who <see cref="NameLeast"/> is cut with an ellipsis (<see cref="CutTo"/>), then who is cut to what is
        /// left; what fits is said whole. A who shorter than <see cref="NameLeast"/> takes only what it is (lane B379):
        /// the rest of the row goes to what, where B370's rule left it empty beside a short name. An error's row is drawn
        /// bold (<paramref name="bold"/>), the others regular (<see cref="ToastCharWidth"/>).
        /// </summary>
        public static string FitToast(string who, string what, bool bold)
        {
            float room = ToastRoom - ToastWidth(": ", bold);
            float least = Math.Min(NameLeast, ToastWidth(who, bold));
            if (ToastWidth(what, bold) > room - least) what = CutTo(what, room - least, bold);
            if (ToastWidth(who, bold) + ToastWidth(what, bold) > room) who = CutTo(who, room - ToastWidth(what, bold), bold);
            return $"{who}: {what}";
        }

        /// <summary>
        /// A toast a mod raises itself (<c>ffxu.ui.toast</c>), as one row of the pickup feed shows it (lane B379). The
        /// host used to pass the text on as it was said, and the row's own clip cut a long one mid-word. A text that
        /// leads with the mod's name (<c>"Grant AP & Spheres: not in battle"</c>) gets B370's rule (<see cref="FitToast"/>);
        /// any other is cut where the row ends. What fits (<see cref="ToastRoom"/> by the regular measure) is said as it
        /// is. The words stay the mod's: only an ellipsis is added. A row draws its first line only, so line breaks at
        /// the start are dropped (B379's review): they drew an empty row, and hid all the words.
        /// </summary>
        public static string ModToast(string modName, string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            text = text.TrimStart(LineBreaks);
            if (!string.IsNullOrEmpty(modName) && text.Length > modName.Length + 1 && text.StartsWith(modName, StringComparison.Ordinal)
                && text[modName.Length] == ':' && text[modName.Length + 1] == ' ')
                return FitToast(modName, text.Substring(modName.Length + 2), bold: false);
            return ToastWidth(text, false) <= ToastRoom ? text : CutTo(text, ToastRoom, false);
        }

        /// <summary>
        /// How much of what fits a cut keeps at least to end at a word's end (<see cref="CutTo"/>): "A Mod…" is
        /// better than "A Mod Wh…", but not at the price of "A…".
        /// </summary>
        private const float WordKeep = 0.6f;

        /// <summary>
        /// <paramref name="s"/> with an ellipsis where it stops fitting in <paramref name="px"/> (<see cref="ToastWidth"/>).
        /// It ends at a word's end when the words that fit still show most of what fits (<see cref="WordKeep"/>); only
        /// a first word too wide by itself, or that, is cut inside a word. Never inside a character. A line break is
        /// where it ends when one comes before: the pickup feed's row is one line, so what follows is not on it.
        /// </summary>
        private static string CutTo(string s, float px, bool bold = true)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            int at = 0;
            float width = ToastWidth("…", bold);
            while (at < s.Length && width + ToastCharWidth(s[at], bold) <= px) width += ToastCharWidth(s[at++], bold);
            if (at >= s.Length) return s;
            if (at == 0) at = 1;
            if (s[at] != ' ' && Array.IndexOf(LineBreaks, s[at]) < 0)
            {
                int space = s.LastIndexOf(' ', at - 1);
                int line = s.LastIndexOfAny(LineBreaks, at - 1);
                if (line > 0 && line > space) at = line;
                else if (space > 0 && ToastWidth(s.Substring(0, space), bold) >= (width - ToastWidth("…", bold)) * WordKeep) at = space;
            }
            if (at > 0 && char.IsLowSurrogate(s[at])) at--;
            return s.Substring(0, at).TrimEnd() + "…";
        }

        /// <summary>The line breaks a text can hold. A pickup feed row is one line: what follows one is not on the row.</summary>
        private static readonly char[] LineBreaks = { '\n', '\r' };

        /// <summary>
        /// How wide <paramref name="s"/> is as a row of the pickup feed draws it: the sum of its characters'
        /// (<see cref="ToastCharWidth"/>), drawn bold (an error: the default) or regular (a mod's own toast, a grant that
        /// went through). An estimate, a little over the truth: ModdingCheatToastTests and ModdingToastFitTests hold
        /// both to the feed's own font, never under what the row measures, so what fits by this measure fits on the row.
        /// </summary>
        public static float ToastWidth(string s, bool bold = true)
        {
            float px = 0;
            if (s == null) return 0;
            foreach (char c in s) px += ToastCharWidth(c, bold);
            return px;
        }

        /// <summary>
        /// A character's width in a toast as the pickup feed draws it. Bold is an error's row (Lato, bold, 19 px) and
        /// regular a mod's own (<see cref="BoldToastWidth"/>, <see cref="RegularToastWidth"/>): each ASCII character's own
        /// advance, rounded up to a quarter pixel and measured against the feed's own font. In both, a character outside ASCII (an accented
        /// letter, a CJK sign, an emoji) counts as a wide capital's, and so does the ellipsis; a tab is a little wider
        /// than a capital, and any other control character counts as a space.
        /// </summary>
        private static float ToastCharWidth(char c, bool bold)
        {
            if (c == '\t') return 29.5f;
            if (c < ' ') c = ' ';
            if (c > '~') return 21.25f;
            float[] table = bold ? BoldToastWidth : RegularToastWidth;
            return table[c - ' '];
        }

        /// <summary>
        /// Each ASCII character's advance in a regular toast row (Lato, 19 px), rounded up to a quarter pixel, from the
        /// space to the tilde (lane B379): measured by ModdingToastFitTests against the feed's own font. A regular row
        /// draws each letter 1.25 px narrower than a bold one, so the bold table overcounts a regular toast by about a
        /// tenth: by it, "Primer Helper: a scan is already running" (331 px) would be cut for nothing.
        /// </summary>
        private static readonly float[] RegularToastWidth =
        {
            5f, 5.25f, 7.25f, 11.25f, 11.25f, 15.25f, 13.75f, 4f, 5.25f, 5.25f, 8.25f, 11.25f, // ' !"#$%&'()*+'
            4.5f, 7.25f, 4.5f, 8.75f, 11.25f, 11.25f, 11.25f, 11.25f, 11.25f, 11.25f, 11.25f, 11.25f, // ',-./01234567'
            11.25f, 11.25f, 5f, 5f, 11.25f, 11.25f, 11.25f, 8.75f, 16f, 13f, 12.5f, 12.75f, // '89:;<=>?@ABC'
            14.5f, 11f, 10.75f, 14f, 14.75f, 5.5f, 8.25f, 12.75f, 10f, 17.75f, 14.75f, 15.25f, // 'DEFGHIJKLMNO'
            11.5f, 15.25f, 12f, 10.5f, 11.25f, 14f, 13f, 19.75f, 12.5f, 12f, 11.5f, 6f, // 'PQRSTUVWXYZ['
            8.75f, 6f, 11.25f, 8.75f, 7.75f, 9.5f, 10.75f, 9.25f, 10.75f, 10.25f, 6.75f, 10f, // '\]^_`abcdefg'
            10.75f, 4.75f, 4.75f, 9.75f, 4.5f, 15.75f, 10.75f, 11f, 10.75f, 10.75f, 7f, 8.25f, // 'hijklmnopqrs'
            7f, 10.75f, 10f, 15f, 9.5f, 10f, 8.75f, 5.75f, 5f, 5.75f, 11.25f, // 'tuvwxyz{|}~'
        };

        /// <summary>
        /// Each ASCII character's advance in a bold toast row (Lato, bold, 19 px), rounded up to a quarter pixel, from
        /// the space to the tilde: measured by ModdingToastFitTests against the feed's own font, as the regular table
        /// is. Lane B370 rounded each character up to the widest of its class instead; that ran a tenth over on
        /// letters ("Grant AP & Spheres: the game refused" counted 373 px and drew 331, so the name was cut for
        /// nothing) and under on two: a backslash counted 7.25 and drew 9.9, and a space 5.5 and 6.22, so a bold
        /// toast of many backslashes that fit by the count was cut again by the row (B379's review).
        /// </summary>
        private static readonly float[] BoldToastWidth =
        {
            6.25f, 6.5f, 8.5f, 12.5f, 12.5f, 16.5f, 15f, 5.25f, 6.5f, 6.5f, 9.5f, 12.5f, // ' !"#$%&'()*+'
            5.75f, 8.5f, 5.75f, 10f, 12.5f, 12.5f, 12.5f, 12.5f, 12.5f, 12.5f, 12.5f, 12.5f, // ',-./01234567'
            12.5f, 12.5f, 6.25f, 6.25f, 12.5f, 12.5f, 12.5f, 10f, 17.25f, 14.25f, 13.75f, 14f, // '89:;<=>?@ABC'
            15.75f, 12.25f, 12.25f, 15.25f, 16f, 6.75f, 9.5f, 14f, 11.25f, 19f, 16f, 16.5f, // 'DEFGHIJKLMNO'
            12.75f, 16.5f, 13.25f, 11.75f, 12.5f, 15.25f, 14.25f, 21f, 13.75f, 13.25f, 12.75f, 7.25f, // 'PQRSTUVWXYZ['
            10f, 7.25f, 12.5f, 10f, 9f, 10.75f, 12f, 10.5f, 12f, 11.5f, 8f, 11.25f, // '\\]^_`abcdefg'
            12f, 6f, 6f, 11f, 5.75f, 17f, 12f, 12.25f, 12f, 12f, 8.25f, 9.5f, // 'hijklmnopqrs'
            8.25f, 12f, 11.25f, 16.25f, 10.75f, 11.25f, 10f, 7f, 6.25f, 7f, 12.5f, // 'tuvwxyz{|}~'
        };

        /// <summary>
        /// What a reason says in a toast (B370's review): no reason falls through long or empty. One with fixed words
        /// is said by <see cref="ShortReasons"/>; one the host builds with a detail in it (the count of waiting
        /// grants, why a save scan failed) by its first words; and one with none at all still gets some, as a toast
        /// is never a bare name. The game's own words with a detail in them are said as they are.
        /// </summary>
        private static string ToastReason(string refused)
        {
            if (string.IsNullOrEmpty(refused)) return "refused";
            if (ShortReasons.TryGetValue(refused, out string shortForm)) return shortForm;
            if (refused == $"{MaxPendingGrants} grants are already waiting for the game")
                return $"{MaxPendingGrants} grants waiting";
            if (refused.StartsWith("the scan failed: ", StringComparison.Ordinal)) return "the scan failed";
            if (refused.EndsWith(" is fixed in the party", StringComparison.Ordinal))
                return refused.Substring(0, refused.Length - " is fixed in the party".Length) + " is fixed";
            if (refused.EndsWith(" is fixed in that slot", StringComparison.Ordinal))
                return refused.Substring(0, refused.Length - " is fixed in that slot".Length) + " is fixed";
            if (refused.EndsWith(" cannot leave during this event", StringComparison.Ordinal))
                return refused.Substring(0, refused.Length - " cannot leave during this event".Length) + " locked by event";
            if (refused.EndsWith(" is not available to join the party", StringComparison.Ordinal))
                return refused.Substring(0, refused.Length - " is not available to join the party".Length) + " not joined";
            // lane B484 (save-editor-2): the attribute rules say who and which. A toast is narrow, so the rule stays
            // and the numbers go.
            int cut = refused.IndexOf(" has not joined the party yet", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " not joined";
            cut = refused.IndexOf(" has not been obtained yet", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " not obtained";
            cut = refused.IndexOf(" is an aeon: ", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " is an aeon";
            cut = refused.IndexOf(" is using Overdrive mode ", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + ": Overdrive in use";
            cut = refused.IndexOf(" never learns Overdrive mode ", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " never learns it";
            cut = refused.IndexOf(" starts with Overdrive mode ", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " starts with it";
            if (refused.Contains(" would reach the next S.Lv")) return "set the S.Lv instead";
            if (refused.Contains(" already pays for S.Lv")) return "lower the AP first";
            if (refused.EndsWith(": the sphere grid gives it", StringComparison.Ordinal)) return "the grid gives more";
            if (refused.EndsWith(": Yuna's stats give it", StringComparison.Ordinal)) return "Yuna's stats give more";
            // lane B518 (save-editor-5): the blitzball rules say which tech or slot
            cut = refused.IndexOf(" is not learned", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " not learned";
            cut = refused.IndexOf(" is past the slot count in use", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " past the slot count";
            cut = refused.IndexOf(" is already equipped in slot ", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " already equipped";
            cut = refused.IndexOf(" cannot go above 255", StringComparison.Ordinal);
            if (cut > 0) return refused.Substring(0, cut) + " at 255";
            cut = refused.IndexOf(" cannot forget 0x", StringComparison.Ordinal);
            int why = cut > 0 ? refused.IndexOf(": ", cut, StringComparison.Ordinal) : -1;
            if (why > 0) return ToastReason(refused.Substring(why + 2));
            if (refused.Contains(" is not a weapon auto-ability")) return "not a weapon ability"; // lane B499
            if (refused.Contains(" is not an armor auto-ability")) return "not an armor ability";
            if (refused.Contains(" is beyond the gear's ")) return "no such ability slot";
            if (refused.Contains(" is already in ability slot ")) return "already on the piece"; // review B499
            if (refused.Contains(" holds an auto-ability; its slot count")) return "ability past that count";
            if (refused.Contains(" its slot count cannot be fewer")) return "too many abilities";
            foreach (var (words, ruleToast) in SaveRuleToasts)
                if (refused.StartsWith(words, StringComparison.Ordinal)) return ruleToast;
            return refused;
        }

        /// <summary>
        /// One refused cheat: one log line with what was asked and the whole reason, a toast that leads with the reason
        /// said short, and the whole reason for the Mods page's note (<see cref="RefusedCheat"/>).
        /// </summary>
        private void RefuseCheat(Mod m, string what, string refused)
        {
            _services.Log(m.Id, $"cheat {what}: refused: {refused}", true);
            Toast(m, CheatRefusalToast(m.Name, refused), true);
            m.LastRefusal = refused;
        }

        /// <summary>
        /// The toast for a cheat the game thread has answered (lanes B290/B370): what was done, under the mod's name and
        /// cut to the pickup feed's row (<see cref="FitToast"/>), or the refusal (<see cref="CheatRefusalToast"/>).
        /// </summary>
        private void AnswerToast(Mod m, bool ok, string said, string error)
        {
            if (ok) Toast(m, FitToast(m.Name, said, bold: false), false, $"{m.Name}: {said}");
            else Toast(m, CheatRefusalToast(m.Name, error), true);
        }

        private DynValue GrantAp(Mod m, CallbackArguments a)
        {
            uint mask = WhoMask(a[0]);
            uint amount = Amount(a[1]);
            var done = a.Count > 2 ? a[2] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.grant_ap: the third argument must be a function (called with the result)");
            string what = GrantText(mask, amount);
            string refused = CheatGate(m);
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModCheats)_services).GrantAp(mask, amount, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done });
            return DynValue.True;
        }

        private static uint WhoMask(DynValue who)
        {
            if (who.Type == DataType.String && who.String == "all") return AllMembers;
            if (who.Type == DataType.Number)
            {
                double n = who.Number;
                if (n >= 0 && n <= 6 && Math.Floor(n) == n) return 1u << (int)n;
            }
            throw new ScriptRuntimeException("ffxu.cheats.grant_ap: who must be a member index 0 to 6 or \"all\"");
        }

        private static uint Amount(DynValue amount)
        {
            if (amount.Type == DataType.String && amount.String == "next") return 0;
            if (amount.Type == DataType.Number)
            {
                double n = amount.Number;
                if (n >= 1 && n <= GrantApMax && Math.Floor(n) == n) return (uint)n;
            }
            throw new ScriptRuntimeException($"ffxu.cheats.grant_ap: the amount must be a whole number 1 to {GrantApMax:N0} or \"next\"");
        }

        private string GrantText(uint mask, uint amount)
        {
            string ap = amount == 0 ? "AP for the next S.Lv" : amount.ToString("N0", CultureInfo.InvariantCulture) + " AP";
            string to = mask == AllMembers ? "the party" : MemberName(MaskIndex(mask));
            return $"grant {ap} to {to}";
        }

        private static int MaskIndex(uint mask)
        {
            for (int i = 0; i < 7; i++) if (mask == 1u << i) return i;
            return -1;
        }

        private string MemberName(int index)
        {
            if (_services is IModCheats cheats)
                foreach (var member in cheats.Members())
                    if (member.Index == index && !string.IsNullOrEmpty(member.Name)) return member.Name;
            return "member " + index;
        }

        private DynValue Members(Mod m)
        {
            var list = new Table(m.Script);
            if (_services is IModCheats cheats)
            {
                int n = 0;
                foreach (var member in cheats.Members())
                {
                    var t = new Table(m.Script);
                    t.Set("index", DynValue.NewNumber(member.Index));
                    t.Set("name", DynValue.NewString(member.Name ?? ""));
                    t.Set("joined", DynValue.NewBoolean(member.Joined));
                    t.Set("s_lv", DynValue.NewNumber(member.SphereLevel));
                    t.Set("ap", DynValue.NewNumber(member.Ap));
                    t.Set("total_ap", DynValue.NewNumber(member.TotalAp));
                    list.Set(++n, DynValue.NewTable(t));
                }
            }
            return DynValue.NewTable(list);
        }

        /// <summary>
        /// Picks up the grants the game thread has answered: one log line and one toast each, and the mod's callback
        /// with the result. Nothing to do (one count check) while no grant waits.
        /// </summary>
        public void PollCheats()
        {
            SyncKeep(); // lane B431 review: the game keeps nothing unlearned while cheats are off or the curator mod stops
            if (_grants.Count == 0 || _services is not IModCheats cheats) return;
            var itemCheats = _services as IModItemCheats;
            var airshipCheats = _services as IModAirshipCheats;
            var primerCheats = _services as IModPrimerCheats;
            var saveEditor = _services as IModSaveEditor;
            var blitzCheats = _services as IModBlitzScorersCheats;
            var curator = _services as IModAbilityCurator;
            for (int i = 0; i < _grants.Count; i++)
            {
                var g = _grants[i];
                if (g.IsAbilityCurator)
                {
                    if (curator == null) { _grants.RemoveAt(i--); AnsweredAbilityCurator(g, null); continue; }
                    int state = curator.AbilityCuratorResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredAbilityCurator(g, state > 0 ? json : null);
                }
                else if (g.IsSaveEditor)
                {
                    if (saveEditor == null) { _grants.RemoveAt(i--); AnsweredSaveEditor(g, null); continue; }
                    int state = saveEditor.SaveEditorResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredSaveEditor(g, state > 0 ? json : null);
                }
                else if (g.IsBlitzGoals)
                {
                    if (blitzCheats == null) { _grants.RemoveAt(i--); AnsweredBlitzGoals(g, null); continue; }
                    int state = blitzCheats.SetBlitzGoalsResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredBlitzGoals(g, state > 0 ? json : null);
                }
                else if (g.IsPrimers)
                {
                    if (primerCheats == null) { _grants.RemoveAt(i--); AnsweredPrimers(g, null); continue; }
                    int state = primerCheats.LearnPrimersResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredPrimers(g, state > 0 ? json : null);
                }
                else if (g.IsAirship)
                {
                    if (airshipCheats == null) { _grants.RemoveAt(i--); AnsweredAirship(g, null); continue; }
                    int state = airshipCheats.UnlockAirshipDestinationsResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredAirship(g, state > 0 ? json : null);
                }
                else if (g.IsItems)
                {
                    if (itemCheats == null) { _grants.RemoveAt(i--); AnsweredItems(g, null); continue; }
                    int state = itemCheats.GrantItemsResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    AnsweredItems(g, state > 0 ? json : null);
                }
                else
                {
                    int state = cheats.GrantApResult(g.Ticket, out string json);
                    if (state == 0) continue;
                    _grants.RemoveAt(i--);
                    Answered(g, state > 0 ? json : null);
                }
            }
        }

        private void Answered(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";
            string summary = ok ? Summary(result) : "refused: " + error;
            _services.Log(m.Id, "cheat grant AP: " + summary, !ok);
            AnswerToast(m, ok, "grant AP " + summary, error);
            if (g.Done == null || !m.Running) return;
            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            var members = new Table(m.Script);
            if (result?["members"] is JArray rows)
            {
                int n = 0;
                foreach (var row in rows)
                {
                    var r = new Table(m.Script);
                    r.Set("index", DynValue.NewNumber((int?)row["chr"] ?? -1));
                    if (row["error"] != null) r.Set("error", DynValue.NewString((string)row["error"]));
                    foreach (var key in ResultKeys)
                        if (row[key] != null) r.Set(key, DynValue.NewNumber((double)row[key]));
                    members.Set(++n, DynValue.NewTable(r));
                }
            }
            t.Set("members", DynValue.NewTable(members));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "grant_ap callback");
        }

        private static readonly string[] ResultKeys = { "added", "dropped", "level_before", "level_after", "ap_before", "ap_after" };

        /// <summary>"Tidus S.Lv 3 → 5 (+1,000 AP); Yuna: not in the party".</summary>
        private string Summary(JObject result)
        {
            var b = new StringBuilder();
            if (result["members"] is JArray rows)
                foreach (var row in rows)
                {
                    if (b.Length > 0) b.Append("; ");
                    b.Append(MemberName((int?)row["chr"] ?? -1));
                    if (row["error"] != null) { b.Append(": ").Append((string)row["error"]); continue; }
                    long added = (long?)row["added"] ?? 0, dropped = (long?)row["dropped"] ?? 0;
                    b.Append(" S.Lv ").Append((int?)row["level_before"] ?? 0).Append(" → ").Append((int?)row["level_after"] ?? 0)
                        .Append(" (+").Append(added.ToString("N0", CultureInfo.InvariantCulture)).Append(" AP");
                    if (dropped > 0) b.Append(", ").Append(dropped.ToString("N0", CultureInfo.InvariantCulture)).Append(" past S.Lv 99 dropped");
                    b.Append(')');
                }
            return b.ToString();
        }

        /// <summary>The running mods that have actions, for the Mods page (in load order).</summary>
        public void ActionMods(List<Mod> into)
        {
            into.Clear();
            foreach (var m in _mods) if (m.Running && m.MenuActions.Count > 0) into.Add(m);
        }
    }
}
