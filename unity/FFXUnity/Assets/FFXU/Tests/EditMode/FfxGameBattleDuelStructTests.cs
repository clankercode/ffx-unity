// FFXU (lane mp-duel-engine): the duel's structs are the native ones (native/include/ffx_unity_core.h; battle_sync/duel.rs asserts
// the same sizes), and a game without the calls says so.
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using NUnit.Framework;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;

namespace FFXU.Tests
{
    public sealed class FfxGameBattleDuelStructTests
    {
        private static int At<T>(string field) => Marshal.OffsetOf<T>(field).ToInt32();

        [Test]
        public void TheStructsHaveTheNativeSizesAndOffsets()
        {
            Assert.That((Marshal.SizeOf<FfxGame.BattleDuel>(), Marshal.SizeOf<FfxGame.BattleDuelStatus>()), Is.EqualTo((572, 16)));
            Assert.That(new[] { "TeamA", "TeamB", "Given", "Flags", "SharedB", "BagB", "Abilities" }.Select(At<FfxGame.BattleDuel>),
                Is.EqualTo(new[] { 0, 3, 6, 7, 8, 40, 376 }));
            Assert.That(new[] { "Stage", "Result", "Forfeit", "Hidden" }.Select(At<FfxGame.BattleDuelStatus>), Is.EqualTo(new[] { 0, 4, 8, 12 }));
            Assert.That((FfxGame.DuelBagBytes, FfxGame.DuelAbilityBytes * FfxGame.DuelCharacters), Is.EqualTo((PvpBag.Bytes, 196)));
        }

        [Test]
        public void TheTablesPartsLieBehindEachOther() =>
            Assert.That((FfxGame.DuelGearAt, FfxGame.DuelSumsAt, FfxGame.DuelTablesThereAt, FfxGame.DuelTablesBytes),
                Is.EqualTo((256 * 4, 256 * 4 + 256 * 8, 256 * 12 + 196, 256 * 12 + 196 + 4)));

        /// <summary>The bytes that the native side reads, out of a real field.</summary>
        [Test]
        public void ADuelIsMarshalledAsItsTeamsHaveIt()
        {
            var s = DuelSamples.Start();
            var field = PvpApply.Field(s.Save, s.Opponent, out string why);
            Assert.That(field, Is.Not.Null, why);
            var duel = SharedBattle.Native(s.Opponent, field);
            Assert.That(duel.Whole, Is.True);
            var raw = new byte[572];
            var memory = Marshal.AllocHGlobal(raw.Length);
            try
            {
                Marshal.StructureToPtr(duel, memory, false);
                Marshal.Copy(memory, raw, 0, raw.Length);
            }
            finally { Marshal.FreeHGlobal(memory); }
            Assert.That(raw.Take(8), Is.EqualTo(new byte[] { 4, 0, 2, 5, 1, 3, 0x3F, 0 }));
            Assert.That(raw.Skip(8).Take(32), Is.EqualTo(s.Opponent.TeamB.Shared));
            Assert.That(raw.Skip(40).Take(336), Is.EqualTo(s.Opponent.TeamB.Bag.ToBytes()));
            for (byte c = 0; c < 6; c++) Assert.That(raw.Skip(376 + 28 * c).Take(28), Is.EqualTo(field.AbilityTable[c]), "character " + c);
            Assert.That(raw.Skip(376 + 28 * 6), Is.All.Zero, "nobody's");
        }

        /// <summary>The block's flag is the native one, on both games.</summary>
        [Test]
        public void TheAutoLifeFlagReachesTheGame()
        {
            var s = DuelSamples.Start();
            var field = PvpApply.Field(s.Save, s.Opponent, out _);
            Assert.That(SharedBattle.Native(s.Opponent, field).Flags, Is.Zero);
            s.Opponent.Flags = OpponentBlock.AutoLife;
            Assert.That(SharedBattle.Native(s.Opponent, field).Flags, Is.EqualTo(FfxGame.DuelAutoLife).And.EqualTo(1));
        }

        [Test]
        public void ShortTeamsAreFilledWithNobody()
        {
            byte[] live = PvpApplyTests.Save(1);
            var s = DuelSamples.Start(DuelSamples.Agreed(live, new byte[] { 6 }, new byte[] { 0, 3 }), live);
            var duel = SharedBattle.Native(s.Opponent, PvpApply.Field(s.Save, s.Opponent, out _));
            Assert.That(duel.TeamA.Concat(duel.TeamB), Is.EqualTo(new byte[] { 6, 0xFF, 0xFF, 0, 3, 0xFF }));
            Assert.That(duel.Given, Is.EqualTo(0x49));
        }

        /// <summary>A wrong name in an import would only ever look like an older library. So each is called in the installed one,
        /// without a game, with everything it is given marshalled on the way.</summary>
        [Test]
        public void TheImportsFindTheLibrarysExports()
        {
            object Call(string name, params object[] args)
            {
                var import = typeof(FfxGame).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(import, Is.Not.Null, name);
                try { return import.Invoke(null, args); }
                catch (TargetInvocationException e) when (e.InnerException is EntryPointNotFoundException)
                {
                    Assert.Ignore("the installed native library has no " + name + ": tools/native.sh build, install-unity");
                    return null;
                }
            }
            var s = DuelSamples.Start();
            var field = PvpApply.Field(s.Save, s.Opponent, out _);
            var start = new FfxGame.BattleSyncStart { Scene = s.Label, FirstStrike = s.FirstStrike, Rules = s.Rules, Brnd = s.Brnd, Rnd = s.Rnd, Rnd2 = s.Rnd2, RandFixed = s.RandFixed };
            Assert.That(Call("ffxu_battle_sync_drive_duel", IntPtr.Zero, start, SharedBattle.Native(s.Opponent, field), field.Save, (uint)field.Save.Length, 1u),
                Is.EqualTo((int)Refusal.NoGame));
            Assert.That(Call("ffxu_battle_sync_duel", IntPtr.Zero, default(FfxGame.BattleDuelStatus)), Is.Zero);
            Assert.That(Call("ffxu_battle_sync_duel_forfeit", IntPtr.Zero, 0u), Is.Zero);
            byte[] save = new byte[FfxGame.BattleSyncBlock], tables = new byte[FfxGame.DuelTablesBytes];
            Assert.That(Call("ffxu_battle_sync_duel_facts", IntPtr.Zero, save, (uint)save.Length, tables, (uint)tables.Length), Is.Zero);
        }

        [Test]
        public void WithoutAGameEveryCallSaysNo()
        {
            using var game = new FfxGame(false);
            Assert.That(game.DriveDuel(default, default, new byte[FfxGame.BattleSyncBlock]), Is.EqualTo(Refusal.NoGame));
            Assert.That((game.TryDuel(out var state), state.Stage, state.Result), Is.EqualTo((false, FfxGame.DuelStage.None, 0u)));
            Assert.That(game.ForfeitDuel(FfxGame.DuelLeaver.TeamA), Is.False);
            Assert.That(game.ReadDuelFacts(new byte[FfxGame.BattleSyncBlock], new byte[FfxGame.DuelTablesBytes]), Is.False);
            Assert.That(game.DuelState, Is.Null);
        }
    }
}
