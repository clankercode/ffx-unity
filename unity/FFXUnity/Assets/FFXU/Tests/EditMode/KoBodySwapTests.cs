using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>B502: what the director does with a KO'd member's body when a party swap takes the actor's row away
    /// (a summon, an aeon dismissed or KO'd, Change, a reserve swap). Logged at a summon (run 2026-12-17 14:46, devsave
    /// 12, battle 34,0,0): the game hides the body with the party (drawn False, hidden 0x12, alpha 0) while the actor's
    /// row stays or comes back, and the body is on the floor again when the party is back. So a still-KO'd member's rig
    /// is kept dormant through the swap and rebound, never dropped: dropping it is the vanished body the owner reported.</summary>
    public class KoBodySwapTests
    {
        [Test]
        public void AKodMemberKeptThroughABattleKeepsItsBody()
        {
            Assert.That(KoBodySwap.For(battle: true, ko: true), Is.EqualTo(KoBodySwap.Act.KeepDormant),
                "a KO'd member's body survives a swap while the battle goes on");
        }

        [Test]
        public void ARevivedMemberIsReleasedLikeBefore()
        {
            Assert.That(KoBodySwap.For(battle: true, ko: false), Is.EqualTo(KoBodySwap.Act.Release),
                "a member that is up again loses the body as before (the rise owns it)");
        }

        [Test]
        public void TheBattleEndStillClearsTheBody()
        {
            Assert.That(KoBodySwap.For(battle: false, ko: true), Is.EqualTo(KoBodySwap.Act.Release),
                "no battle, no body (the director's Clear)");
            Assert.That(KoBodySwap.For(battle: false, ko: false), Is.EqualTo(KoBodySwap.Act.Release));
        }

        [Test]
        public void AKeptBodyIsNotReboundWhileItsRowIsStillHidden()
        {
            // a summon keeps the KO'd member's row in the snapshot (hidden 0x12, drawn False) for the whole aeon;
            // rebinding on rowBack alone re-Holds every such frame and trades Hold/Unhold with the game's party-hide
            // override until the party is drawn again
            Assert.That(KoBodySwap.Rebind(battle: true, ko: true, rowBack: true, drawn: false), Is.False,
                "a hidden row (the aeon's whole phase) must not take the rebind yet");
            Assert.That(KoBodySwap.Rebind(battle: true, ko: true, rowBack: true, drawn: true), Is.True,
                "the row drawn again is the rebind moment");
            Assert.That(KoBodySwap.Rebind(battle: true, ko: true, rowBack: false, drawn: true), Is.False,
                "no row, nothing to rebind to");
            Assert.That(KoBodySwap.Rebind(battle: true, ko: false, rowBack: true, drawn: true), Is.False,
                "the member is up again: the rise owns the body, not the rebind");
        }
    }
}
