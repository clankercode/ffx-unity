// FFXU (review of lane B523, smart-autobattle-2): what the review found in the mod's revive routine, with the test
// that failed before its fix. A KO'd Zombie is not revived: the game ignores a revive on one, so the routine spent
// Phoenix Downs on it turn after turn. The bundled mod under test is the one in StreamingAssets, on the B464/B523
// harness (Sab2Services, Sab2Seed); statuses are given through the shared state the host reads
// (ModBattler.StatusMask). The status-aware named-fiend rules are in SmartAutobattle2ReviewRulesTests, the default
// profile's turns against the budget in SmartAutobattle2ReviewBudgetTests.
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>Gives the battler <paramref name="index"/> exactly these status bits, as the game reports them
        /// (none: cured). The battlers in the shared state are structs: a copy is changed and written back.</summary>
        private void Sab2Status(int index, params int[] bits)
        {
            ulong mask = 0;
            foreach (int bit in bits) mask |= 1UL << bit;
            var battlers = _state.Battlers;
            for (int i = 0; i < battlers.Count; i++)
            {
                if (battlers[i].Index != index) continue;
                var b = battlers[i];
                b.StatusMask = mask;
                b.HasStatusMask = true;
                battlers[i] = b;
            }
        }

        /// <summary>The battler <paramref name="index"/> KO'd (HP 0), as the game reports a KO.</summary>
        private void Sab2Dead(int index)
        {
            var battlers = _state.Battlers;
            for (int i = 0; i < battlers.Count; i++)
            {
                if (battlers[i].Index != index) continue;
                var b = battlers[i];
                b.Dead = true;
                b.Hp = 0;
                battlers[i] = b;
            }
        }

        private static string Sab2Subs(Sab2Services s) =>
            string.Join(";", s.Subs.Select(x => x.Mode + "/" + x.CmdId + "@" + x.Target));

        // ---- Auto-revive: a KO'd Zombie is passed by -----------------------------------------------------

        [Test]
        public void SmartAutobattle2ReviewRevivePassesAKoZombieBy()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-review-zombie-data"));
            Sab2Seed(true, (20, "Dingo", 150));
            Sab2Enemy(services, 20, "Dingo");
            var down = C(0x2a01, 0x2a00, "Phoenix Down", item: true);
            var life1 = C(0x3041, 0x300d, "Life", mp: 1, heal: true);
            var cmds = new[] { C(0x3000, 0, "Attack", damaging: true), down, life1 };

            // Auron (2) is KO'd and a Zombie: the game ignores a revive on him until the Zombie is cured.
            Sab2Status(2, BattleStatuses.BitZombie);
            services.FullTurn(1, 1, cmds);
            Sab2Turn(host, services, 1, 1);
            Assert.That(services.Subs.Count, Is.EqualTo(1), SabErrors());
            Assert.That(services.Subs[0].CmdId, Is.Not.EqualTo(0x2a01),
                "no Phoenix Down on a Zombie (the game ignores it); subs: " + Sab2Subs(services));
            Assert.That(services.Subs[0].CmdId, Is.Not.EqualTo(0x3041), "no Life on a Zombie; subs: " + Sab2Subs(services));

            // A second member KO'd, no Zombie: the revive goes to that one, turn after turn.
            Sab2Dead(6);
            services.FullTurn(2, 1, cmds);
            Sab2Turn(host, services, 2, 1);
            Assert.That(services.Subs[1].CmdId, Is.EqualTo(0x2a01), "Phoenix Down on the member the game can revive");
            Assert.That(services.Subs[1].Target, Is.EqualTo(6), "Rikku, not the Zombie; subs: " + Sab2Subs(services));

            // The Zombie cured (Holy Water): Auron is revived next.
            Sab2Status(2);
            services.FullTurn(3, 1, cmds);
            Sab2Turn(host, services, 3, 1);
            Assert.That(services.Subs[2].CmdId, Is.EqualTo(0x2a01));
            Assert.That(services.Subs[2].Target, Is.EqualTo(2), "subs: " + Sab2Subs(services));
        }
    }
}
