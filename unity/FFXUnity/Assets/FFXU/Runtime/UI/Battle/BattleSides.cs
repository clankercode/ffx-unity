// FFXU (lane mp-duel-battle-ui): who is on whose side in the battle on screen.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>How a duel ended, in the protocol's numbers (<c>FFXU_DUEL_*</c>).</summary>
    public enum DuelResult { None = 0, AWins = 1, BWins = 2, Draw = 3, AForfeits = 4, BForfeits = 5 }

    /// <summary>What the battle's screens need to know of a duel.</summary>
    public readonly struct DuelSideSnapshot
    {
        /// <summary>The party slots of each team, a bit each. Both 0: not said, they are read from the duel's save block.</summary>
        public readonly uint TeamA, TeamB;
        /// <summary>The team of the player at this game: 0 or 1, anything else for somebody who only watches.</summary>
        public readonly int LocalTeam;
        /// <summary>The players' names over the two gauge panels, or null.</summary>
        public readonly string? NameA, NameB;

        public DuelSideSnapshot(uint teamA, uint teamB, int localTeam = BattleSides.NoTeam, string? nameA = null, string? nameB = null)
        {
            TeamA = teamA; TeamB = teamB; LocalTeam = localTeam; NameA = nameA; NameB = nameB;
        }

        /// <summary>Two teams that can fight: somebody in each, nobody in both, party slots only.</summary>
        public bool HasTeams => TeamA != 0 && TeamB != 0 && (TeamA & TeamB) == 0 && (TeamA | TeamB) < 1u << BattlerInfo.FirstMonster;

        /// <summary>The bits of a team's characters; an empty place (0xff) has none.</summary>
        public static uint Mask(IReadOnlyList<byte> characters)
        {
            uint mask = 0;
            for (int i = 0; i < characters.Count; i++) if (characters[i] < BattlerInfo.FirstMonster) mask |= 1u << characters[i];
            return mask;
        }
    }

    /// <summary>
    /// The one answer to "is this battler a foe". In an ordinary battle the slot says it: 20 and up are monsters. In a duel
    /// everybody is in a party slot, and the teams say it.
    /// <para>The native library knows whether a duel is fought, but not to this reader who is in which team: whoever starts
    /// the duel says so (<see cref="Announce"/>). Without that the teams come from the duel's save block, where team A is the
    /// front line and team B everybody else in the battle, and the player is taken for a spectator, who sees it from team A's
    /// side.</para>
    /// <para>Main thread only. <see cref="Refresh"/> runs once per decoded snapshot, before the battle's views.</para>
    /// </summary>
    public static class BattleSides
    {
        public const int NoTeam = -1, TeamA = 0, TeamB = 1;
        /// <summary>The characters a duel is fought with: 0 to 6.</summary>
        private const uint Duelists = 0x7f;
        /// <summary>
        /// Game updates the player has control on the field, with no results up, after which none are awaited: the next
        /// screen of that kind is a chest's.
        /// </summary>
        internal const uint ResultsWithin = 150;
        /// <summary>
        /// Game updates a duel may be over in the native library while the snapshots still show its battle. They are an update
        /// or two behind; a battle that is still there after these is the next one.
        /// </summary>
        internal const uint OverWithin = 15;

        private static bool _on, _ended, _resultsSeen, _leftBattle;
        private static uint _a, _b, _controlSince, _overSince;
        private static bool _hasControl, _over;
        private static int _local = NoTeam;
        private static string? _nameA, _nameB;
        private static DuelResult _result;
        private static DuelSideSnapshot? _announced, _staged;
        private static bool _argRead;

        /// <summary>A duel is fought in the battle on screen, and its teams are known.</summary>
        public static bool IsDuel => _on;

        /// <summary>The local player's team, <see cref="NoTeam"/> for a spectator, outside a duel, or while nobody said.</summary>
        public static int LocalTeam => _on || _ended ? _local : NoTeam;

        /// <summary>The team the screen is drawn for: the local player's, team A's for a spectator.</summary>
        public static int ViewerTeam => LocalTeam == TeamB ? TeamB : TeamA;

        /// <summary>How the duel on screen ended, or the one that has just ended.</summary>
        public static DuelResult Result => _on || _ended ? _result : DuelResult.None;

        /// <summary>
        /// The results screen that is open, or opens next, is a duel's: there is nothing on it for anybody. Never for a duel
        /// that was cut off before it was decided (a load), which has no results.
        /// </summary>
        public static bool ResultsAreADuels => Result != DuelResult.None;

        /// <summary>Counts up whenever an answer here may have changed: a view's cue to style its battlers again.</summary>
        public static int Version { get; private set; }

        /// <summary>The team of <paramref name="slot"/>: 0 A, 1 B, <see cref="NoTeam"/> for neither and outside a duel.</summary>
        public static int TeamOf(int slot) =>
            !_on || (uint)slot >= 32 ? NoTeam : (_a >> slot & 1) != 0 ? TeamA : (_b >> slot & 1) != 0 ? TeamB : NoTeam;

        /// <summary>Whether <paramref name="slot"/> fights against the player this screen is drawn for.</summary>
        public static bool IsFoeOfViewer(int slot) => IsFoeOf(slot, ViewerTeam);

        /// <summary>
        /// Whether <paramref name="targetSlot"/> is on the side the game calls 1 when <paramref name="actingSlot"/> picks a
        /// target: the other team's in a duel, whoever acts; the monsters' in any other battle, also when a monster acts.
        /// An actor of neither team (-1: not known) sees it as the viewer does.
        /// </summary>
        public static bool IsFoeOfActor(int targetSlot, int actingSlot)
        {
            int team = TeamOf(actingSlot);
            return IsFoeOf(targetSlot, team == NoTeam ? ViewerTeam : team);
        }

        private static bool IsFoeOf(int slot, int team)
        {
            int its = TeamOf(slot);
            return its == NoTeam ? slot >= BattlerInfo.FirstMonster : its != team;
        }

        /// <summary>
        /// The player at this screen chooses a command or a target now: the game's command window is open, and in a duel it is
        /// one of their own team's. Ask this before <c>Menus.BattleTarget</c> or the open list is believed. The game leaves
        /// both as the last choice had them until the next window opens, and for a turn that another player commands none
        /// opens at all (<c>battle_sync/gate.rs</c>): the last pick then looked open for as long as that player thought.
        /// A duel's spectator is anybody whom nobody gave a team, so their windows count.
        /// </summary>
        public static bool PlayerChooses(Menus m)
        {
            if (m.BattleWindow == 0) return false;
            int team = TeamOf(m.BattleCharacter);
            return team == NoTeam || LocalTeam == NoTeam || team == LocalTeam;
        }

        /// <summary>What to write over <paramref name="team"/>'s gauges: its player's name, else what it is to the viewer.</summary>
        public static string TitleOf(int team)
        {
            string? name = team == TeamB ? _nameB : _nameA;
            if (!string.IsNullOrEmpty(name)) return name!;
            if (LocalTeam == NoTeam) return team == TeamB ? "Team B" : "Team A";
            return team == LocalTeam ? "Your team" : "Opponents";
        }

        /// <summary>
        /// How the duel went for the viewer, in the words of the mods' <c>battle_end</c>: "won", "lost", or "fled" when
        /// nobody won. Null outside a duel, and for one that was cut off before it was decided.
        /// </summary>
        public static string? Outcome => Result switch
        {
            DuelResult.AWins or DuelResult.BForfeits => ViewerTeam == TeamA ? "won" : "lost",
            DuelResult.BWins or DuelResult.AForfeits => ViewerTeam == TeamB ? "won" : "lost",
            DuelResult.Draw => "fled",
            _ => null,
        };

        // ---- what is told ----

        /// <summary>
        /// Says who fights whom in the next duel, or in the one on screen, and whose side the player is on. It starts
        /// nothing: the screens change once the native duel stands, and go back when it is over. Good for one duel.
        /// Teams left out (both 0) are read from the save block.
        /// </summary>
        public static void Announce(in DuelSideSnapshot duel)
        {
            _announced = duel;
            if (_on && _staged == null) Take(duel);
        }

        /// <summary>Forgets an announced duel that will not come. The one on screen goes on as it is.</summary>
        public static void Withdraw() => _announced = null;

        private static void Take(in DuelSideSnapshot duel)
        {
            if (duel.HasTeams) { _a = duel.TeamA; _b = duel.TeamB; }
            _local = duel.LocalTeam is TeamA or TeamB ? duel.LocalTeam : NoTeam;
            _nameA = duel.NameA; _nameB = duel.NameB;
            Version++;
        }

        // ---- what is read ----

        /// <summary>One decoded snapshot. Outside a battle the native library is asked only while a duel's end is awaited.</summary>
        internal static void Refresh(FfxGame? game, Snapshot s)
        {
            if (!_argRead) { _argRead = true; if (Parse(GameSettings.Arg(ArgName)) is { } staged) _staged = staged; }
            FfxGame.DuelStanding duel = default;
            bool known = game != null && (s.World.Battle || _on || _ended) && game.TryDuelStanding(out duel);
            Step(known ? duel : default, s);
        }

        /// <summary>
        /// The same with the native answer given. That is of now, and the snapshot may be an update older, so a duel that
        /// was on screen stays there until the snapshot has left the battle too.
        /// </summary>
        internal static void Step(in FfxGame.DuelStanding duel, Snapshot s)
        {
            bool battle = s.World.Battle;
            if (_on)
            {
                bool overThere = _staged == null && duel.Stage == FfxGame.DuelStanding.Over;
                if (overThere && !_over) _overSince = s.Update;
                _over = overThere;
                bool another = _over && battle && unchecked(s.Update - _overSince) >= OverWithin;
                bool over = _staged != null || overThere ? !battle || another : duel.Stage != FfxGame.DuelStanding.Fought;
                if (_staged == null && duel.Result != 0) _result = (DuelResult)duel.Result;
                _resultsSeen |= s.Menus.BattleEnd.Open;
                if (!over) return;
                // how it ended is still asked with this snapshot, which may be the one its results closed in
                End(battle, results: !another);
                return;
            }
            if (battle && (_staged != null || duel.Stage == FfxGame.DuelStanding.Fought)) Begin(duel, s);
            if (_ended) Await(s);
        }

        private static void Begin(in FfxGame.DuelStanding duel, Snapshot s)
        {
            bool said = true;
            // (not `default`: its team is 0, team A)
            var who = _staged ?? _announced ?? new DuelSideSnapshot(0, 0);
            if (!who.HasTeams)
            {
                said = false;
                if (!FromSave(s, out uint a, out uint b)) return; // asked again with the next snapshot
                who = new DuelSideSnapshot(a, b, who.LocalTeam, who.NameA, who.NameB);
            }
            _on = true;
            _ended = _resultsSeen = false;
            _result = (DuelResult)duel.Result;
            Take(who);
            Debug.Log($"ffx duel: on screen, slots 0x{_a:x} against 0x{_b:x} ({(said ? "as announced" : "from the save block")}), "
                + (_local == NoTeam ? "watched from team A's side" : $"the player is team {(_local == TeamA ? "A" : "B")}"));
        }

        /// <summary>
        /// The duel is off the screen. <paramref name="battle"/>: the snapshot still shows a battle;
        /// <paramref name="results"/>: the duel's own may still come.
        /// </summary>
        private static void End(bool battle, bool results)
        {
            _on = _over = false;
            _ended = results && _result != DuelResult.None;
            _leftBattle = !battle;
            _hasControl = false;
            _announced = null;
            Version++;
        }

        /// <summary>The duel is over: its results are still to come, are up, or have been closed.</summary>
        private static void Await(Snapshot s)
        {
            bool open = s.Menus.BattleEnd.Open;
            _resultsSeen |= open;
            _leftBattle |= !s.World.Battle;
            bool control = !open && s.World.PlayerControl && !s.World.Battle;
            if (control && !_hasControl) _controlSince = s.Update;
            _hasControl = control;
            bool closed = _resultsSeen && !open, another = s.World.Battle && _leftBattle && !open;
            if (!closed && !another && !(control && unchecked(s.Update - _controlSince) >= ResultsWithin)) return;
            _ended = false;
            Version++;
        }

        /// <summary>
        /// The teams as the duel's save block has them (<c>PvpApply.Field</c>): team A is the front line, team B whoever else
        /// is in the battle. False while they are not all there.
        /// </summary>
        internal static bool FromSave(Snapshot s, out uint teamA, out uint teamB)
        {
            uint there = 0;
            foreach (var b in s.Battlers) if (b.Index < 32) there |= 1u << b.Index;
            there &= Duelists;
            uint front = s.Save.Valid ? DuelSideSnapshot.Mask(s.Save.Frontline) & Duelists : 0;
            teamA = front;
            teamB = there & ~front;
            return front != 0 && (there & front) == front && teamB != 0;
        }

        // ---- for the checks ----

        /// <summary>
        /// Checks only: <c>--duel-sides=0,1,2:3,4,5[:a|b]</c> draws any battle as a duel between those characters, seen by a
        /// spectator or by that team. Only what is on screen changes: the game still plays an ordinary battle.
        /// </summary>
        internal const string ArgName = "duel-sides";

        internal static DuelSideSnapshot? Parse(string? arg)
        {
            var parts = arg?.Split(':');
            if (parts == null || parts.Length < 2 || parts.Length > 3) return null;
            var teams = new uint[2];
            for (int t = 0; t < 2; t++)
                foreach (string c in parts[t].Split(','))
                {
                    if (!byte.TryParse(c, out byte slot) || slot >= BattlerInfo.FirstMonster) return null;
                    teams[t] |= 1u << slot;
                }
            int local = parts.Length < 3 ? NoTeam : parts[2] == "a" ? TeamA : parts[2] == "b" ? TeamB : NoTeam;
            var duel = new DuelSideSnapshot(teams[0], teams[1], local);
            return duel.HasTeams ? duel : null;
        }

        /// <summary>Tests only: a duel on screen now, whatever the native library says, until its battle is over.</summary>
        internal static void StageForTest(in DuelSideSnapshot duel, DuelResult result = DuelResult.None)
        {
            _staged = duel;
            _on = duel.HasTeams;
            _ended = _resultsSeen = false;
            _result = result;
            Take(duel);
        }

        /// <summary>Tests only: no duel, nothing announced (every test starts so).</summary>
        internal static void ResetForTest()
        {
            _on = _ended = _over = _resultsSeen = _leftBattle = _hasControl = false;
            _a = _b = 0;
            _local = NoTeam;
            _nameA = _nameB = null;
            _result = DuelResult.None;
            _announced = _staged = null;
            _argRead = true;
            Version++;
        }
    }
}
