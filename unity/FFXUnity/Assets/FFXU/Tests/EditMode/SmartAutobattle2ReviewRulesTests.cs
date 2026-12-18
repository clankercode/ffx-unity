// FFXU (review of lane B523, smart-autobattle-2): the default profile's named-fiend rules read what their
// target already has, each with the test that failed before its fix. Provoke went to the first Malboro every
// Tidus turn and Silence Buster to the first Demonolith every turn whatever they had, Hastega was cast again
// on every Yuna turn while three Qactuars were up, and the swap-for-Provoke rule swapped on every turn of a
// party member without it. The rules now carry status terms (enemy_not_status:..., ally_not_status:...) and
// pick the fiend that lacks the status. The bundled mod under test is the one in StreamingAssets, on the
// B464/B523 harness; statuses are given through the shared state the host reads (ModBattler.StatusMask).
using System;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // ---- The default profile's named-fiend rules read what the target already has -------------------

        [Test]
        public void SmartAutobattle2ReviewProvokeGoesToTheMalboroThatIsNotProvokedYet()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-review-provoke-data"));
            Sab2Seed(false, (20, "Malboro", 5000), (21, "Malboro", 5000));
            Sab2Enemy(services, 20, "Malboro");
            Sab2Enemy(services, 21, "Malboro");
            var cmds = new[] { C(0x3000, 0, "Attack", damaging: true), C(0x3050, 0x300f, "Provoke") };

            Sab2Status(20, BattleStatuses.BitProvoke);
            services.FullTurn(1, 0, cmds);
            Sab2Turn(host, services, 1, 0);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3050), SabErrors());
            Assert.That(services.Subs[0].Target, Is.EqualTo(21),
                "the Malboro that is not provoked yet, not the first one again; subs: " + Sab2Subs(services));

            // Both provoked: the turn is not spent on a third.
            Sab2Status(21, BattleStatuses.BitProvoke);
            services.FullTurn(2, 0, cmds);
            Sab2Turn(host, services, 2, 0);
            Assert.That(services.Subs[1].CmdId, Is.Not.EqualTo(0x3050), "subs: " + Sab2Subs(services));
        }

        [Test]
        public void SmartAutobattle2ReviewSilenceBusterGoesToTheDemonolithThatIsNotSilencedYet()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-review-silence-data"));
            Sab2Seed(false, (20, "Demonolith", 4000), (21, "Demonolith", 4000));
            Sab2Enemy(services, 20, "Demonolith");
            Sab2Enemy(services, 21, "Demonolith");
            var cmds = new[] { C(0x3000, 0, "Attack", damaging: true), C(0x3016, 0x300e, "Silence Buster", damaging: true) };

            Sab2Status(20, BattleStatuses.BitSilence);
            services.FullTurn(1, 4, cmds);
            Sab2Turn(host, services, 1, 4);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3016), SabErrors());
            Assert.That(services.Subs[0].Target, Is.EqualTo(21),
                "the Demonolith that is not silenced yet; subs: " + Sab2Subs(services));

            Sab2Status(21, BattleStatuses.BitSilence);
            services.FullTurn(2, 4, cmds);
            Sab2Turn(host, services, 2, 4);
            Assert.That(services.Subs[1].CmdId, Is.Not.EqualTo(0x3016), "subs: " + Sab2Subs(services));
        }

        [Test]
        public void SmartAutobattle2ReviewHastegaIsNotCastAgainWhileThePartyIsHasted()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-review-hastega-data"));
            Sab2Seed(false, (20, "Qactuar", 300), (21, "Qactuar", 300), (22, "Qactuar", 300));
            Sab2Enemy(services, 20, "Qactuar");
            Sab2Enemy(services, 21, "Qactuar");
            Sab2Enemy(services, 22, "Qactuar");
            var cmds = new[] { C(0x3000, 0, "Attack", damaging: true), C(0x3044, 0x300d, "Hastega", mp: 40) };

            services.FullTurn(1, 1, cmds);
            Sab2Turn(host, services, 1, 1);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3044), "Hastega while nobody is hasted; subs: " + Sab2Subs(services));

            // The party is hasted now (what the cast did): Yuna's next turn is not another Hastega.
            foreach (int i in new[] { 0, 1, 2, 6 }) Sab2Status(i, BattleStatuses.BitHaste);
            services.FullTurn(2, 1, cmds);
            Sab2Turn(host, services, 2, 1);
            Assert.That(services.Subs[1].CmdId, Is.Not.EqualTo(0x3044), "subs: " + Sab2Subs(services));
        }

        [Test]
        public void SmartAutobattle2ReviewSwapForProvokeStopsOnceTheMalboroIsProvoked()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-review-swap-data"));
            Sab2Seed(false, (20, "Malboro", 5000));
            Sab2Enemy(services, 20, "Malboro");
            // Auron's own turn teaches the mod he has Provoke (and provokes).
            services.FullTurn(2, 2, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3050, 0x300f, "Provoke"),
            }, swapAllowed: true, reserve: new[] { Res(0) });
            Sab2Turn(host, services, 2, 2);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3050), SabErrors());

            // The Malboro is provoked: Tidus's turn is not another swap.
            Sab2Status(20, BattleStatuses.BitProvoke);
            services.FullTurn(3, 0, new[] { C(0x3000, 0, "Attack", damaging: true) },
                swapAllowed: true, reserve: new[] { Res(2) });
            Sab2Turn(host, services, 3, 0);
            Assert.That(services.Subs[1].Mode, Is.Not.EqualTo(AutoBattleState.ModeSwap),
                "no swap while the Malboro is provoked; subs: " + Sab2Subs(services));

            // Provoke wore off: the swap is worth its turn again.
            Sab2Status(20);
            services.FullTurn(4, 0, new[] { C(0x3000, 0, "Attack", damaging: true) },
                swapAllowed: true, reserve: new[] { Res(2) });
            Sab2Turn(host, services, 4, 0);
            Assert.That(services.Subs[2].Mode, Is.EqualTo(AutoBattleState.ModeSwap), "subs: " + Sab2Subs(services));
        }
    }
}
