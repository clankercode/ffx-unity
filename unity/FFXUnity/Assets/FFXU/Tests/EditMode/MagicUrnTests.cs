// FFXU (lane B516, magic-urn-helper): the rule from the game's own battle scripts (m202/m255 in nagi05_06 / nagi05_50):
// the shared pick (storage1+0x24) marks the guaranteed-Wrong! urn at slot 20+pick; the real urn is slot 20 (m202) and
// the copies are slots 21..24 (m255). The helper marks the right urn over its head, only in an urn battle with a
// targetable urn, and never in Evrae's fights or the field. Also mod API 46: the live read of the pick (ffxu.state.magic_urn)
// and the magic_urn event, behind the mod's API level.
using System;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const int UrnM202 = 0x1000 + 202, UrnM255 = 0x1000 + 255;
        private const uint SceneNagi05_06 = 0x01AE0006u, SceneNagi05_50 = 0x01AE0032u;

        private ModHost LoadMagicUrnHelper(bool run = true)
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "magic-urn-helper")))
                Assert.Ignore("StreamingAssets/mods/magic-urn-helper not present");
            var host = new ModHost(_services, _state, id => id == "magic-urn-helper" ? run : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("magic-urn-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.EqualTo(run), mod.Error);
            return host;
        }

        private void UrnBattle(int pick, uint scene = SceneNagi05_06, bool real = true, bool copies = true)
        {
            _state.Battle = true;
            _state.BattleScene = scene;
            _state.Battlers.Clear();
            if (real)
                _state.Battlers.Add(new ModBattler { Index = 20, Name = "Magic Urn", Enemy = true, MonsterId = UrnM202, Targetable = true, OnScreen = true, X = 0.3f, Y = 0.4f });
            if (copies)
                for (int i = 1; i <= 4; i++)
                    _state.Battlers.Add(new ModBattler { Index = 20 + i, Name = "Magic Urn", Enemy = true, MonsterId = UrnM255, Targetable = true, OnScreen = true, X = 0.3f + 0.1f * i, Y = 0.4f });
            _state.MagicUrnKnown = true;
            _state.MagicUrnScene = scene;
            _state.MagicUrnPick = pick;
            _state.MagicUrnOutcome = 100;
            _state.MagicUrnHitMask = 0;
        }

        /// Puts the game's target cursor on battler <paramref name="slot"/> (none when -1).
        private void Aim(int slot)
        {
            foreach (var b in _state.Battlers.ToArray())
            {
                var x = b;
                x.Targeted = x.Index == slot;
                _state.Battlers.Remove(b);
                _state.Battlers.Add(x);
            }
        }

        [Test]
        public void BundledMagicUrnHelperIsACheatOffByDefault()
        {
            var host = LoadMagicUrnHelper(run: false);
            var mod = host.Find("magic-urn-helper");
            Assert.That(mod.Manifest.Api, Is.EqualTo(46));
            Assert.That(mod.Manifest.Api, Is.LessThanOrEqualTo(ModManifest.CurrentApi), "this FFXU runs the API the helper asks for");
            Assert.That(mod.Manifest.Cheats, Is.True, "a helper that reveals hidden information is a cheat mod");
            Assert.That(mod.Manifest.Enabled, Is.False, "off by default");
            Assert.That(mod.Enabled, Is.False);
            Assert.That(mod.Running, Is.False);
        }

        [Test]
        public void BundledMagicUrnHelperMarksTheRightUrnAndMovesItWhenThePickChanges()
        {
            var host = LoadMagicUrnHelper();
            // pick 2: slot 20 (real m202) is right; trap is 22. Marker over 20 only.
            UrnBattle(2);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(1));
            var b20 = host.Badges.Find("magic-urn-helper", 20, "urn");
            Assert.That(b20, Is.Not.Null, "the real urn at slot 20 is marked");
            Assert.That(b20.Text, Is.EqualTo("RIGHT"));
            Assert.That(b20.Show, Is.EqualTo(ModShow.Battle));
            foreach (int slot in new[] { 21, 22, 23, 24 }) Assert.That(host.Badges.Find("magic-urn-helper", slot, "urn"), Is.Null);

            // pick 0: the real urn itself is the trap; the right urn is copy slot 21.
            _state.MagicUrnPick = 0;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(1));
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Null, "slot 20 is the trap with pick 0");
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn"), Is.Not.Null, "copy slot 21 becomes right");

            // pick 0 with slot 21 gone: the lowest surviving copy (22) is right.
            _state.Battlers.RemoveAll(b => b.Index == 21);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 22, "urn"), Is.Not.Null, "pick 0, slot 21 gone: lowest surviving copy is right");
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(1));

            // pick 4: back to slot 20 (trap 24). Restore the full roster first (slot 21 was removed above).
            UrnBattle(4);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null);
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn"), Is.Null);

            // The right urn already hit this battle: a second hit on it is always Wrong!, so it is spent
            // and the badge moves to the best remaining un-hit non-trap urn (B522: the owner's log lines
            // hit_mask 17/29/31 after hitting slot 20 must still show a right urn). Copies also pay Bingo!
            // on a first hit (m255 e3), so the badge does not clear while a copy remains.
            _state.MagicUrnHitMask = 1;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Null, "slot 20 already hit: badge off the spent urn");
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn"), Is.Not.Null, "slot 20 spent: lowest un-hit copy 21 is right");

            // A copy already hit on pick 0: the next un-hit copy is right.
            _state.MagicUrnPick = 0;
            _state.MagicUrnHitMask = 0b010;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 22, "urn"), Is.Not.Null, "pick 0, slot 21 already hit: slot 22 is right");

            // an out-of-range pick: nothing (never guess).
            _state.MagicUrnPick = 9;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "a pick outside 0..4 shows nothing");

            // nagi05_50 also works (pick 3 -> slot 20 right).
            UrnBattle(3, SceneNagi05_50);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "nagi05_50 is an urn formation too");

            // Pick 1 (trap 21) with every non-trap urn already hit (20,22,23,24): nothing.
            _state.MagicUrnPick = 1;
            _state.MagicUrnHitMask = 0b11101;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "every non-trap urn hit: no marker");

            // The walk reaches the last copies (B522 review). Before the native fix every live battle began with
            // bit 4 of hit_mask set: the latch was read from a worker that owns no private data, whose slice pointer
            // is the end of the storage area. So slot 24 counted as hit from the start and, on 4 picks in 5 (the
            // trap is not 24), the helper said "no right urn" one urn early.
            UrnBattle(3);
            _state.MagicUrnHitMask = 0b00111; // 20, 21, 22 hit; 23 is the trap
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 24, "urn"), Is.Not.Null, "pick 3, 20/21/22 hit: the last copy is right");

            UrnBattle(4);
            _state.MagicUrnHitMask = 0b00111; // 20, 21, 22 hit; 24 is the trap
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn"), Is.Not.Null, "pick 4, 20/21/22 hit: copy 23 is right");

            // A battle that starts clean (the latches live in storage the game clears at battle set-up): pick 4
            // (trap 24), nothing hit -> slot 20. The trap hit first (hit_mask 16) changes nothing: slot 20 is
            // still right.
            UrnBattle(4);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "nothing hit: slot 20");
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(1), "one badge: slot 24 is a good urn when the trap is elsewhere");
            _state.MagicUrnHitMask = 0b10000; // the trap (24) was hit first
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "the trap hit first: slot 20 still");
            _state.MagicUrnHitMask = 17; // slot 20 just hit
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn"), Is.Not.Null, "owner line: pick 4 mask 17 -> slot 21");
            _state.MagicUrnHitMask = 29; // 0x1d: slots 20,22,23,24 hit
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn"), Is.Not.Null, "owner line: pick 4 mask 29 -> slot 21");
            _state.MagicUrnHitMask = 31;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "owner line: pick 4 mask 31 -> nothing left");

            // Which events the mod asks for: the RIGHT badge is event-driven (magic_urn); the TARGET badge polls
            // the cursor's targeted flag on update, but only while an urn battle runs (B522 review: it used to
            // poll on every game update, on the field and in every battle). (Checked last, so on a regression
            // this test fails on a badge, not on this list.) No per-frame work: badges follow the head anchor.
            Assert.That(host.Handles(ModEvent.MagicUrn), Is.True);
            Assert.That(host.Handles(ModEvent.Update), Is.True, "an urn battle: update polls the cursor's targeted flag");
            Assert.That(host.Handles(ModEvent.Frame), Is.False, "no per-frame work");

            // battle end clears the marker and the poll (the host drops the emptied slot on its next update).
            _state.Battle = false;
            host.Fire(ModEvent.BattleEnd, 12.0, "won");
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0));
            host.Fire(ModEvent.Update);
            Assert.That(host.Handles(ModEvent.Update), Is.False, "the fight is over: no update handler");
        }

        [Test]
        public void BundledMagicUrnHelperShowsNothingInEvraeOrOtherBattlesOrTheField()
        {
            var host = LoadMagicUrnHelper();

            // Evrae on the airship (hiku15_00): a different battle scene and its m255 is never targetable.
            _state.Battle = true;
            _state.BattleScene = 0x01A20000u;
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Evrae", Enemy = true, MonsterId = 0x1000 + 119, Targetable = true, OnScreen = true });
            _state.Battlers.Add(new ModBattler { Index = 22, Name = "Magic Urn", Enemy = true, MonsterId = UrnM255, Targetable = false, OnScreen = true });
            _state.MagicUrnKnown = false;
            _state.MagicUrnScene = 0;
            _state.MagicUrnPick = 0;
            _state.MagicUrnOutcome = 0;
            host.Fire(ModEvent.MagicUrn);
            host.Fire(ModEvent.BattleStart);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "Evrae's airship fight: no marker");
            Assert.That(host.Handles(ModEvent.Update), Is.False, "Evrae's airship fight: no update handler");
            Aim(22);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "Evrae's airship fight: no TARGET marker on its m255");

            // Evrae Altana (stbv00_*): targetable m255 copies but no m202 and another scene.
            _state.BattleScene = 0x01B40000u;
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Evrae Altana", Enemy = true, MonsterId = 0x1000 + 120, Targetable = true, OnScreen = true });
            for (int i = 0; i < 3; i++)
                _state.Battlers.Add(new ModBattler { Index = 21 + i, Name = "Magic Urn", Enemy = true, MonsterId = UrnM255, Targetable = true, OnScreen = true });
            _state.MagicUrnKnown = true;
            _state.MagicUrnScene = 0x01B40000u;
            _state.MagicUrnPick = 1;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "aimable m255 outside the urn formations: no marker");
            // The cursor on one of those aimable copies: no TARGET marker either (B522 review: the poll is gated
            // on the urn scenes, not on "an m255 is targeted"), and there is no poll here at all.
            Assert.That(host.Handles(ModEvent.Update), Is.False, "aimable m255 outside the urn formations: no update handler");
            Aim(22);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "aimable m255 outside the urn formations: no TARGET marker");

            // An urn scene with no living urn (e.g. a stale or odd state): no marker. The live `targetable`
            // field stays false until a target pick opens, so the helper must not gate on it (live local-box run).
            UrnBattle(2);
            foreach (var b in _state.Battlers.ToArray())
            {
                var hidden = b;
                hidden.Targetable = false;
                _state.Battlers.Remove(b);
                _state.Battlers.Add(hidden);
            }
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null,
                "targetable is aim-only: living urns are marked even with no target pick open");
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(1));

            UrnBattle(2);
            _state.Battlers.Clear();
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "no living urn at the chosen slot: no marker");

            // An ordinary battle with the right scene but no urns at all.
            UrnBattle(2, real: false, copies: false);
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Dingo", Enemy = true, MonsterId = 0x1000 + 30, Targetable = true, OnScreen = true });
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "no urns: no marker");

            // The field: no marker, and no poll.
            UrnBattle(2);
            _state.Battle = false;
            _state.BattleScene = 0;
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "field: no marker");
            host.Fire(ModEvent.Update);
            Assert.That(host.Handles(ModEvent.Update), Is.False, "field: no update handler");
        }

        [Test]
        public void BundledMagicUrnHelperMarksTheUrnTheCursorIsOn()
        {
            var host = LoadMagicUrnHelper();
            Assert.That(host.Handles(ModEvent.Update), Is.False, "on the field: no update handler");
            UrnBattle(2);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "RIGHT badge on slot 20 first");

            // Cursor on slot 23 (targeted): a TARGET marker follows it on update.
            Aim(23);
            host.Fire(ModEvent.Update);
            var tgt = host.Badges.Find("magic-urn-helper", 23, "urn-target");
            Assert.That(tgt, Is.Not.Null, "the targeted urn gets the TARGET badge");
            Assert.That(tgt.Text, Is.EqualTo("TARGET"));
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "RIGHT badge stays");

            // Cursor moves to slot 21: marker moves, old one clears.
            Aim(21);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn-target"), Is.Null, "old target marker cleared");
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn-target"), Is.Not.Null, "marker follows the cursor");

            // No urn targeted: marker clears.
            Aim(-1);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.Find("magic-urn-helper", 21, "urn-target"), Is.Null, "no targeted urn: marker cleared");

            // Battle end clears both badges while the game's flag is still up on an urn, and nothing comes back
            // on later updates: the poll is gone (the host drops the emptied slot on its next update).
            Aim(23);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn-target"), Is.Not.Null);
            _state.Battle = false;
            host.Fire(ModEvent.BattleEnd, 12.0, "won");
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0));
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.CountForMod("magic-urn-helper"), Is.EqualTo(0), "the fight is over: no stale TARGET badge");
            Assert.That(host.Handles(ModEvent.Update), Is.False, "the fight is over: no update handler");
        }

        /// <summary>
        /// B522 review: the mod switched on (or reloaded) in the middle of a fight shows its badges at once. The host
        /// pushes the state before the mod's chunk runs, so the chunk reads it; before, both badges waited for the
        /// next event, which in this fight may be m202's first turn.
        /// </summary>
        [Test]
        public void BundledMagicUrnHelperSwitchedOnMidFightDrawsBothBadgesAtOnce()
        {
            UrnBattle(4);
            Aim(23);
            var host = LoadMagicUrnHelper();
            Assert.That(host.Badges.Find("magic-urn-helper", 20, "urn"), Is.Not.Null, "RIGHT badge from the load on (no event needed)");
            Assert.That(host.Handles(ModEvent.Update), Is.True, "an urn battle at load: the poll is on");
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn-target"), Is.Null, "the cursor is read on update, not at load");
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn-target"), Is.Not.Null, "TARGET badge on the first update");
        }

        /// <summary>
        /// B522 review: the TARGET poll used to run on every game update while the mod was on, on the field and in
        /// every battle, and cost about 140 GC blocks per update in a fight and 17 elsewhere. Now it exists only
        /// inside an urn battle and is five fixed reads there, about 23 GC blocks per update (the lane's scan
        /// of the enemy list cost 68). A Lua table read makes a few GC blocks in this host, so the poll cannot be free; what it must
        /// not do is run where there is no urn battle. The in-fight numbers are read over an empty `update`
        /// handler: what the host itself spends on a call is not the mod's.
        /// </summary>
        [Test]
        public void BundledMagicUrnHelperTargetPollOnlyRunsInAnUrnBattleAndStaysSmall()
        {
            Write("idle-update", "ffxu.on('update', function() end)", Toml("idle-update", 46));
            var idleHost = Load();
            void Ten(ModHost h)
            {
                for (int i = 0; i < 10; i++) h.Fire(ModEvent.Update);
            }
            Ten(idleHost);
            int baseline = Allocations.Least(() => Ten(idleHost));

            var host = LoadMagicUrnHelper();
            var mod = host.Find("magic-urn-helper");
            // On the field there is no handler to call: nothing to allocate.
            Assert.That(host.Handles(ModEvent.Update), Is.False, "field: no update handler");
            Ten(host);
            int field = Allocations.Least(() => Ten(host));

            // Another battle with an aimable urn copy (Evrae Altana's m255): still none.
            _state.Battle = true;
            _state.BattleScene = 0x01B40000u;
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "Magic Urn", Enemy = true, MonsterId = UrnM255, Targetable = true, Targeted = true, OnScreen = true });
            host.Fire(ModEvent.BattleStart);
            Assert.That(host.Handles(ModEvent.Update), Is.False, "another battle: no update handler");
            Ten(host);
            int other = Allocations.Least(() => Ten(host));

            // An urn battle: the poll runs. No urn aimed at: the common update (five row reads, no badge call).
            UrnBattle(2);
            host.Fire(ModEvent.MagicUrn);
            Assert.That(host.Handles(ModEvent.Update), Is.True, "an urn battle: the poll is on");
            Ten(host);
            int idle = Allocations.Least(() => Ten(host));
            // The cursor on an urn whose badge is already up: the scan finds it and changes nothing.
            Aim(23);
            Ten(host);
            int aimed = Allocations.Least(() => Ten(host));
            Assert.That(host.Badges.Find("magic-urn-helper", 23, "urn-target"), Is.Not.Null);

            // The fight ends: the handler is gone again (the host drops the emptied slot on its next update).
            host.Fire(ModEvent.BattleEnd, 12.0, "won");
            Ten(host);
            int after = Allocations.Least(() => Ten(host));

            TestContext.WriteLine("magic-urn-helper: GC blocks of 10 updates: empty handler " + baseline + ", field " + field
                + ", other battle " + other + ", urn battle idle " + idle + ", aimed " + aimed + ", after the fight " + after);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(host.Handles(ModEvent.Update), Is.False, "after the fight: no update handler");
            Assert.That(field, Is.EqualTo(0), "10 updates on the field");
            Assert.That(other, Is.EqualTo(0), "10 updates in another battle");
            Assert.That(after, Is.EqualTo(0), "10 updates after the fight");
            // Five row reads and the battle flag: under 30 GC blocks of its own per update (measured 23; the
            // enemy-list scan measured 68).
            Assert.That(idle, Is.LessThanOrEqualTo(baseline + 250), "10 updates in an urn battle, no urn targeted");
            Assert.That(aimed, Is.LessThanOrEqualTo(baseline + 250), "10 updates in an urn battle, cursor on an urn");
        }

        [Test]
        public void Api46MagicUrnReadAndEventStayBehindTheModsApiLevel()
        {
            Write("urn46", @"
                local function show(tag)
                  local u = ffxu.state.magic_urn
                  if u == nil then ffxu.log(tag .. ' nil') return end
                  ffxu.log(tag .. ' ' .. tostring(u.known) .. ' ' .. string.format('%.0f %.0f %.0f %.0f', u.scene, u.pick, u.outcome, u.hit_mask))
                end
                ffxu.on('battle_start', function() show('start') end)
                ffxu.on('magic_urn', function() show('change') end)
                local ok, err = pcall(function() ffxu.state.magic_urn.pick = 7 end)
                ffxu.log('ro ' .. tostring(ok) .. ' ' .. tostring(err))
            ", Toml("urn46", 46));
            Write("urn45", @"
                ffxu.log('state ' .. tostring(ffxu.state.magic_urn))
                local ok, err = pcall(function() ffxu.on('magic_urn', function() end) end)
                ffxu.log('on ' .. tostring(ok) .. ' ' .. tostring(err))
            ", Toml("urn45", 45));
            var host = Load();
            var fresh = host.Find("urn46");
            var old = host.Find("urn45");
            Assert.That(fresh.Running, Is.True, fresh.Error);
            Assert.That(old.Running, Is.True, old.Error);

            var logs = _services.Logs("urn46");
            Assert.That(logs[0], Does.Contain("read-only"), "ffxu.state.magic_urn is read-only");

            UrnBattle(0);
            host.Fire(ModEvent.BattleStart);
            logs = _services.Logs("urn46");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("start true 28180486 0 100 0"), "the live read reaches the mod");

            _state.MagicUrnPick = 3;
            host.Fire(ModEvent.MagicUrn);
            logs = _services.Logs("urn46");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("change true 28180486 3 100 0"), "and changes on magic_urn");

            _state.MagicUrnHitMask = 5;
            host.Fire(ModEvent.MagicUrn);
            logs = _services.Logs("urn46");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("change true 28180486 3 100 5"), "a hit-mask change fires magic_urn too");

            var oldLogs = _services.Logs("urn45");
            Assert.That(oldLogs[0], Is.EqualTo("state nil"), "API 45 has no ffxu.state.magic_urn");
            Assert.That(oldLogs[1], Does.Contain("'magic_urn' is mod API 46 (mod.toml says api = 45)"));
        }
    }
}
