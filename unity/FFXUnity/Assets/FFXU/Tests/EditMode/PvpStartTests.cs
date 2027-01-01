// FFXU (lane mp-duel-records): duels, the Start and the rules around it: seats, whose word counts, the check against what was
// agreed, dropping out, and who may challenge whom.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class PvpStartTests
    {
        private const uint Sam = PvpSamples.Sam, Mira = PvpSamples.Mira;

        private static (DuelAgreement Agreed, BattleStart Start, OpponentBlock Block, byte[] Live) Honest(byte[] a = null, byte[] b = null)
        {
            a ??= new byte[] { 4, 0, 2 };
            b ??= new byte[] { 5, 1, 3 };
            byte[] live = PvpApplyTests.Save(1);
            for (int slot = 100; slot < 130; slot++) PvpApplyTests.Put(live, slot, PvpSamples.Piece(4, PvpSave.KindWeapon, slot)); // more than a record carries
            var agreed = new DuelAgreement { DuelId = PvpSamples.Duel, Challenger = Sam, Accepter = Mira, Bracket = 50, PicksA = a, PicksB = b,
                RecordsA = PvpApplyTests.Team(live, a), RecordsB = PvpApplyTests.Team(PvpApplyTests.Save(2), b) };
            var s = new BattleStart { Battle = 3, Label = PvpStart.StageLabel, Flags = PvpStart.Flags, Rules = PvpRules.For(0x46, 0x46, true),
                Save = PvpStart.SaveFor(live, agreed.RecordsA), A = PvpStart.EncounterA, B = PvpStart.EncounterB };
            PvpStart.Seats(a, Sam, b, Mira).CopyTo(s.Seats, 0);
            // as the accepter's game reads it
            var block = OpponentBlock.Read(PvpSamples.Written(PvpStart.Block(agreed)), out string why);
            Assert.That(block, Is.Not.Null, why);
            return (agreed, s, block, live);
        }

        [Test]
        public void OnlyThePickedCharactersHaveASeat()
        {
            uint[] seats = PvpStart.Seats(new byte[] { 5, 0 }, Sam, new byte[] { 3 }, Mira);
            Assert.That(seats, Is.EqualTo(Enumerable.Range(0, 31).Select(i => i == 5 || i == 0 ? Sam : i == 3 ? Mira : 0u)));
            Assert.Throws<ArgumentException>(() => PvpStart.Seats(new byte[] { 5 }, Sam, new byte[] { 5 }, Mira));
        }

        [Test]
        public void AnHonestStartIsTheDuelAgreedTo()
        {
            foreach (var (a, b) in new[] { (new byte[] { 4, 0, 2 }, new byte[] { 5, 1, 3 }), (new byte[] { 4 }, new byte[] { 6, 0 }) })
            {
                var (agreed, s, block, live) = Honest(a, b);
                Assert.That(PvpStart.Problem(s, block, agreed), Is.Null);
                Assert.That(PvpStart.Changed(live, agreed.RecordsA), Is.Null);
                Assert.That(PvpApply.Field(s.Save, block, out string why), Is.Not.Null, why);
            }
        }

        [Test]
        public void AStartThatIsAnotherThanAgreedIsRefused()
        {
            void Not(Action<BattleStart, OpponentBlock> change, string says)
            {
                var (agreed, s, block, _) = Honest();
                change(s, block);
                Assert.That(PvpStart.Problem(s, block, agreed), Does.Contain(says));
            }
            Not((s, b) => s.Label++, "not a duel's");
            Not((s, b) => s.A = 1, "encounter");
            Not((s, b) => s.B = 1, "encounter");
            Not((s, b) => s.Flags |= BattleStart.TakeTurns, "flags");
            Not((s, b) => b.Flags = OpponentBlock.AutoLife, "the block's flags");
            Not((s, b) => s.Rules = BattleStart.ParityV1, "rules");
            Not((s, b) => s.Rules = BattleStart.Pvp, "ParityV1");
            Not((s, b) => s.Rules |= BattleStart.FullParty, "Full party");
            Not((s, b) => s.Save = new byte[PvpSave.Size + 1], "length");
            Not((s, b) => s.Seats[6] = Sam, "seat 6");
            Not((s, b) => s.Seats[1] = Sam, "seat 1");
            Not((s, b) => b.DuelId++, "another duel's");
            Not((s, b) => b.Bracket = 70, "bracket");
            Not((s, b) => Array.Reverse(b.TeamA), "team A");
            Not((s, b) => b.TeamB.Records.Reverse(), "team B");
            Not((s, b) => b.TeamB.Records[0].Name[0]++, "team B");
            Not((s, b) => b.SumsA[1].Stats[0]++, "sums");
            Not((s, b) => s.Save[PvpSave.PlyAt(4) + PvpSave.StatsNow]++, "character 4");
            Not((s, b) => s.Save[PvpSave.GearAt(4) + 10]++, "weapon");
            Not((s, b) => s.Save[PvpSave.GearAt(14) + 10]++, "armour");
            Not((s, b) => s.Save[PvpSave.GearAt(24) + 10]++, "weapons");
            Not((s, b) => s.Save[PvpSave.GearAt(129) + PvpSave.Model] = 0, "slot 129");
            Not((s, b) => s.Save[PvpSave.GearAt(129) + PvpSave.Kind] = 9, "of no kind");
            Not((s, b) => PvpApplyTests.Put(s.Save, 50, PvpSamples.Piece(0, PvpSave.KindArmour)), "armours");
            Not((s, b) => s.Save[PvpSave.NameAt(0)]++, "name");
            Not((s, b) => s.Save[PvpSave.ItemCounts + 5]++, "bag");
            Not((s, b) => s.Save[PvpSave.SharedCommands]++, "shared");
            var none = Honest();
            Assert.That(PvpStart.Problem(none.Start, null, none.Agreed), Does.Contain("no opponent block"));
        }

        [Test]
        public void ASaveThatChangedBehindThePreviewIsNoticed()
        {
            void Notices(Action<byte[]> change, string says)
            {
                var (agreed, _, _, live) = Honest();
                change(live);
                Assert.That(PvpStart.Changed(live, agreed.RecordsA), Does.Contain(says));
            }
            Notices(s => s[PvpSave.ItemCounts]--, "bag");
            Notices(s => s[PvpSave.PlyAt(0) + PvpSave.WeaponWorn] = 20, "another weapon");
            Notices(s => s[PvpSave.PlyAt(0) + PvpSave.ArmourWorn] = PvpSave.NoGear, "another armour");
            Notices(s => s[PvpSave.GearAt(0) + PvpSave.GearAbilities]++, "another weapon");
            Notices(s => s[PvpSave.NameAt(2)]++, "name");
            var (same, _, _, own) = Honest();
            own[0x10]++;                       // the clock
            own[PvpSave.PlyAt(6) + 0x1C]++;    // one who does not fight
            Assert.That(PvpStart.Changed(own, same.RecordsA), Is.Null);
        }

        [Test]
        public void ADuelsWordIsTheChallengersHostOrNot()
        {
            Assert.That((PvpStart.Authority(true, Sam, 1), PvpStart.Authority(false, Sam, 1)), Is.EqualTo((Sam, 1u)));
            var armed = Honest().Agreed;
            const byte duel = BattleStart.Pvp | BattleStart.ParityV1;
            Assert.That(PvpStart.TakesStart(Sam, Mira, 1, duel, armed.DuelId, armed), Is.True, "neither of them is the host");
            Assert.That(PvpStart.TakesStart(1, Mira, 1, duel, armed.DuelId, armed), Is.False, "the host is not in it");
            Assert.That(PvpStart.TakesStart(Sam, Sam, 1, duel, armed.DuelId, armed), Is.False);
            Assert.That(PvpStart.TakesStart(Sam, 5, 1, duel, armed.DuelId, armed), Is.False);
            Assert.That(PvpStart.TakesStart(Sam, Mira, 1, duel, armed.DuelId + 1, armed), Is.False);
            Assert.That(PvpStart.TakesStart(Sam, Mira, Sam, duel, armed.DuelId, null), Is.False, "never without both players' yes");
            Assert.That(PvpStart.TakesStart(1, Mira, 1, BattleStart.ParityV1, 0, armed), Is.True);
            Assert.That(PvpStart.TakesStart(Sam, Mira, 1, BattleStart.ParityV1, 0, armed), Is.False);
        }

        [Test]
        public void TheChallengersStartIsMadeFromWhatWasAgreed()
        {
            var (agreed, _, _, live) = Honest();
            byte[] before = (byte[])live.Clone();
            BattleStart Made(byte rules, uint battle, out string why) => PvpStart.Make(agreed, live, battle, rules, b => { for (int i = 0; i < b.Length; i++) b[i] = (byte)(i + 1); }, out why);
            byte rules = PvpRules.For(0x46, 0x46, true);
            var s = Made(rules, 3, out string why);
            Assert.That(s, Is.Not.Null, why);
            Assert.That(PvpStart.Problem(s, s.Opponent, agreed), Is.Null);
            Assert.That((s.Battle, s.Rules, s.FirstStrike, s.A, s.B), Is.EqualTo((3u, rules, -1, (byte)0, (byte)0)));
            Assert.That((s.Brnd[0], s.Brnd[67], s.Rnd, s.Rnd2, s.RandFixed), Is.EqualTo((0x04030201u, 0x100F0E0Du, 0x14131211u, 0x18171615u, (ushort)0x1A19)), "every byte of the seed is a new one");
            Assert.That(live, Is.EqualTo(before));
            Assert.That((Made(rules, 0, out why), why), Is.EqualTo(((BattleStart)null, "the battle needs a number")));
            Assert.That(Made(BattleStart.Pvp, 3, out why), Is.Null);
            Assert.That(why, Does.Contain("ParityV1"));
            live[PvpSave.ItemCounts]++;
            Assert.That(Made(rules, 3, out why), Is.Null, "the save has changed since the preview");
            Assert.That(why, Does.Contain("bag"));
        }

        [Test]
        public void ADuelsBattleIsAskedForOnlyWhenNothingIsInTheWay()
        {
            Assert.That(PvpStart.MayStart(true, true, true, true, true), Is.True);
            for (int no = 0; no < 5; no++) Assert.That(PvpStart.MayStart(no != 0, no != 1, no != 2, no != 3, no != 4), Is.False, no.ToString());
        }

        [Test]
        public void AStartThatComesToNothingIsNoticed()
        {
            Assert.That(PvpStart.StartLost(true, true, 0), Is.Null, "it is on its way");
            Assert.That(PvpStart.StartLost(true, false, 5), Is.Null, "it loads: the game took the request");
            Assert.That(PvpStart.StartLost(true, false, 0), Does.Contain("dropped"));
            Assert.That(PvpStart.StartLost(false, true, 0), Does.Contain("called off"));
        }

        // ---- dropping out --------------------------------------------------------------------------------------------

        private static (bool Off, PvpTeam Lost) Of(DuelVerdict v) => (v.CalledOff, v.Forfeit);
        private static readonly (bool, PvpTeam) Nothing = (false, PvpTeam.None), Off = (true, PvpTeam.None);

        [TestCase(1u)]
        [TestCase(5u)]
        [TestCase(DuelDrops.Refused)]
        public void WhoDropsOutLosesAfterGoAndNobodyBefore(uint reason)
        {
            foreach (var (player, team) in new[] { (Sam, PvpTeam.A), (Mira, PvpTeam.B) })
            {
                Assert.That(Of(new DuelDrops(Sam, Mira).Dropped(player, reason, false)), Is.EqualTo(Off));
                Assert.That(Of(new DuelDrops(Sam, Mira).Dropped(player, reason, true)), Is.EqualTo((false, team)));
                Assert.That(Of(new DuelDrops(Sam, Mira).Left(player, false)), Is.EqualTo(Off));
                Assert.That(Of(new DuelDrops(Sam, Mira).Left(player, true)), Is.EqualTo((false, team)));
            }
            var others = new DuelDrops(Sam, Mira);
            Assert.That((Of(others.Dropped(5, reason, true)), Of(others.Left(5, true)), others.Verdict.Over), Is.EqualTo((Nothing, Nothing, false)), "a watcher is not in it");
        }

        [Test]
        public void ASilenceIsTheOthersForfeitAndTheFirstWordDecides()
        {
            // both report each other: both games read Mira's first
            var d = new DuelDrops(Sam, Mira);
            Assert.That((d.ReportSilence(false), d.ReportSilence(true), d.ReportSilence(true)), Is.EqualTo((false, true, false)), "reported once");
            Assert.That(d.Verdict.Over, Is.False, "a report decides nothing until it comes back");
            Assert.That(Of(d.Dropped(Mira, DuelDrops.Silent, true)), Is.EqualTo((false, PvpTeam.A)));
            Assert.That(Of(d.Dropped(Sam, DuelDrops.Silent, true)), Is.EqualTo(Nothing));
            Assert.That(Of(d.Verdict), Is.EqualTo((false, PvpTeam.A)));
            var later = new DuelDrops(Sam, Mira);
            later.Dropped(Sam, DuelDrops.Silent, true);
            Assert.That((Of(later.Verdict), later.ReportSilence(true)), Is.EqualTo(((false, PvpTeam.B), false)));
            var early = new DuelDrops(Sam, Mira);
            Assert.That(Of(early.Dropped(Mira, DuelDrops.Silent, false)), Is.EqualTo(Nothing), "no honest game says so before Go");
            Assert.That(Of(early.Dropped(5, DuelDrops.Silent, true)), Is.EqualTo(Nothing), "nor may a stranger");
        }

        [Test]
        public void AProposedTimeoutIsVoidBehindAGo()
        {
            var d = new DuelDrops(Sam, Mira);
            Assert.That(Of(d.Dropped(Mira, DuelDrops.Proposed, true)), Is.EqualTo(Nothing));
            Assert.That(Of(d.Dropped(Mira, 1, true)), Is.EqualTo((false, PvpTeam.B)), "and does not use up her word");
            Assert.That(Of(new DuelDrops(Sam, Mira).Dropped(Mira, DuelDrops.Proposed, false)), Is.EqualTo(Off));
        }

        [Test]
        public void SilenceIsTwiceATurnWithinLimits() =>
            Assert.That(new[] { 0, 5, 10, 30, 120 }.Select(DuelDrops.SilenceMs), Is.EqualTo(new[] { 90000, 20000, 20000, 60000, 240000 }));

        // ---- who may challenge whom ----------------------------------------------------------------------------------

        private static ChallengeFacts Free(RoomMode mode) => new ChallengeFacts { InRoom = true, Mode = mode, Me = Sam, Them = Mira, Host = 1,
            TheirCapabilities = PvpRules.CapDuels | PvpRules.CapParity, SameArea = true, MeFree = true, ThemFree = true };

        private delegate void Change(ref ChallengeFacts f);
        private static ChallengeBlock With(RoomMode mode, Change change) { var f = Free(mode); change(ref f); return PvpGate.Check(f); }

        [Test]
        public void TheRoomDecidesWhoMayDuel()
        {
            Assert.That(PvpGate.Check(Free(RoomMode.Wander)), Is.EqualTo(ChallengeBlock.None));
            Assert.That(PvpGate.Check(Free(RoomMode.FiendMaster)), Is.EqualTo(ChallengeBlock.None));
            Assert.That(With(RoomMode.FiendMaster, (ref ChallengeFacts f) => f.SharedBattle = true), Is.EqualTo(ChallengeBlock.FiendBattle));
            Assert.That(PvpGate.Check(Free(RoomMode.Coop)), Is.EqualTo(ChallengeBlock.CoopGuests));
            Assert.That(With(RoomMode.Coop, (ref ChallengeFacts f) => f.Host = Sam), Is.EqualTo(ChallengeBlock.None));
            Assert.That(With(RoomMode.Coop, (ref ChallengeFacts f) => f.Host = Mira), Is.EqualTo(ChallengeBlock.None));
            Assert.That(PvpGate.Check(Free(RoomMode.Hunt)), Is.EqualTo(ChallengeBlock.HuntMode));
        }

        [Test]
        public void EveryThingInTheWayHasItsReason()
        {
            const RoomMode w = RoomMode.Wander;
            Assert.That(With(w, (ref ChallengeFacts f) => f.InRoom = false), Is.EqualTo(ChallengeBlock.NoRoom));
            Assert.That(With(w, (ref ChallengeFacts f) => f.Them = Sam), Is.EqualTo(ChallengeBlock.Self));
            Assert.That(With(w, (ref ChallengeFacts f) => f.MeSpectator = true), Is.EqualTo(ChallengeBlock.Spectator));
            Assert.That(With(w, (ref ChallengeFacts f) => f.ThemSpectator = true), Is.EqualTo(ChallengeBlock.Spectator));
            Assert.That(With(w, (ref ChallengeFacts f) => f.MeSharedSave = true), Is.EqualTo(ChallengeBlock.SharedSave));
            Assert.That(With(w, (ref ChallengeFacts f) => f.TheirCapabilities = PvpRules.CapDuels), Is.EqualTo(ChallengeBlock.NotSupported), "no parity rules, no duel");
            Assert.That(With(w, (ref ChallengeFacts f) => f.TheirCapabilities = PvpRules.CapParity), Is.EqualTo(ChallengeBlock.NotSupported));
            Assert.That(With(w, (ref ChallengeFacts f) => f.TheirCapabilities |= PvpRules.CapDuelsOff), Is.EqualTo(ChallengeBlock.DuelsOff));
            Assert.That(With(w, (ref ChallengeFacts f) => f.MeInBattle = true), Is.EqualTo(ChallengeBlock.InBattle));
            Assert.That(With(w, (ref ChallengeFacts f) => f.ThemInBattle = true), Is.EqualTo(ChallengeBlock.ThemInBattle));
            Assert.That(With(w, (ref ChallengeFacts f) => f.SameArea = false), Is.EqualTo(ChallengeBlock.NotHere));
            Assert.That(With(w, (ref ChallengeFacts f) => f.MeBusy = true), Is.EqualTo(ChallengeBlock.Busy));
            Assert.That(With(w, (ref ChallengeFacts f) => f.MeFree = false), Is.EqualTo(ChallengeBlock.NotFree));
            Assert.That(With(w, (ref ChallengeFacts f) => f.ThemFree = false), Is.EqualTo(ChallengeBlock.ThemNotFree));
        }

        [Test]
        public void TheRoomsRuleIsAskedOfAStrangersChallengeToo()
        {
            foreach (RoomMode mode in Enum.GetValues(typeof(RoomMode)))
                Assert.That(PvpGate.RoomAllows(mode, Mira, Sam, 1, false, true), Is.EqualTo(mode == RoomMode.Wander || mode == RoomMode.FiendMaster), mode.ToString());
            Assert.That(PvpGate.RoomAllows(RoomMode.Coop, Mira, Sam, Sam, false, true), Is.True);
            Assert.That(PvpGate.RoomAllows(RoomMode.Coop, Mira, Sam, Mira, false, true), Is.True);
            Assert.That(PvpGate.RoomAllows(RoomMode.Wander, Mira, Sam, 1, true, true), Is.False);
            Assert.That(PvpGate.RoomAllows(RoomMode.Wander, Mira, Sam, 1, false, false), Is.False);
        }
    }
}
