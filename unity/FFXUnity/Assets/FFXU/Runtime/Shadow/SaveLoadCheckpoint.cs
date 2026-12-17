// FFXU (lane C1, shadow-harness): a developer save's state block, decoded by C0, against the game's after the load.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Game.Saves;

namespace FFXU.Shadow
{
    /// <summary>
    /// <c>saveLoad</c>: when the run loads developer save <c>N</c> (<c>--devsave=N</c>), reads the same save from the
    /// archive with C0 (<see cref="ViewerSave"/>) and compares it with the snapshot of the first update after the native
    /// side answered the request (the state block the game copied, before the room's scripts have had more than an
    /// update), then the room the game settles in with the save's return map and entrance.
    /// </summary>
    public sealed class SaveLoadCheckpoint : IShadowCheckpoint
    {
        public const string Id = "saveLoad";
        /// <summary>Updates the room may take to settle after the answer before its map counts as missing.</summary>
        public const int SettleLimit = 600;
        /// <summary>Play time may run on by this many seconds between the save's block and the sample.</summary>
        public const long PlayTimeSlack = 60;

        private ushort _returnMap, _returnEntrance;
        private bool _loaded, _settled, _failed;

        public string Name => Id;

        public bool Observe(ShadowContext c)
        {
            if (c.DevSave <= 0 || _settled || _failed || c.RequestResultUpdate < 0) return false;
            var at = new ShadowSample(c.Update, Id, ViewerSave.ArchivePath(c.DevSave));
            if (!_loaded)
            {
                if (c.Update <= c.RequestResultUpdate) return false;
                _loaded = true;
                c.Report.Ran(Id);
                if (!c.RequestResult.StartsWith("developer save", StringComparison.Ordinal))
                {
                    _failed = true;
                    c.Report.MissingSample(at, "load", "the native side refused the save: " + c.RequestResult);
                    return true;
                }
                byte[] file;
                try { file = c.Sources.Read(at.Resource); }
                catch (Exception e)
                {
                    _failed = true;
                    c.Report.MissingSample(at, "load", "C0 could not read the save: " + e.Message);
                    return true;
                }
                var state = ViewerSave.Parse(file).State;
                _returnMap = state.ReturnMap;
                _returnEntrance = state.ReturnEntrance;
                c.Report.Note($"saveLoad: block sampled at update {c.Update}, {c.Update - c.RequestResultUpdate} after the answer");
                CompareBlock(c.Report, at, state, c.Snapshot);
                return true;
            }
            // the room the load goes to: the first update after the answer with no map change under way
            var w = c.Snapshot.World;
            if (w.MapChange || w.SceneLoading || w.MapLoading)
            {
                if (c.Update - c.RequestResultUpdate <= SettleLimit) return false;
                _settled = true;
                c.Report.MissingSample(at, "map", $"no settled room within {SettleLimit} updates of the answer");
                return true;
            }
            _settled = true;
            CompareRoom(c.Report, at, _returnMap, _returnEntrance, w);
            return true;
        }

        public void Finish(ShadowContext c)
        {
            if (c.DevSave <= 0 || _settled || _failed) return;
            var at = new ShadowSample(c.Update, Id, ViewerSave.ArchivePath(c.DevSave));
            c.Report.MissingSample(at, _loaded ? "map" : "load",
                c.RequestResultUpdate < 0 ? "the native side never answered the developer save request" : "the run ended first");
        }

        /// <summary>The room after the load: the save's return map and entrance against where the game is.</summary>
        public static void CompareRoom(ShadowReport r, in ShadowSample at, ushort returnMap, ushort returnEntrance, World w)
        {
            r.Compare(at, "map", returnMap, w.Map);
            r.Compare(at, "entrance", returnEntrance, (ushort)w.Entrance);
        }

        /// <summary>Every field the snapshot's <c>Save</c> and <c>World</c> carry that the state block holds.</summary>
        public static void CompareBlock(ShadowReport r, in ShadowSample at, SaveState cs, Snapshot s, bool rebuilt = false)
        {
            var save = s.Save;
            if (!save.Valid)
            {
                r.MissingSample(at, "save", "the snapshot's save block was not readable");
                return;
            }
            r.Compare(at, "story", cs.Scenario, s.World.Story);
            var storage = cs.ScriptStorage;
            r.Compare(at, "storage0.storyProgress",
                (ushort)(storage[SaveFields.StoryProgress] | storage[SaveFields.StoryProgress + 1] << 8), s.World.Story);
            r.Compare(at, "gil", cs.Gil, save.Gil);
            r.CompareWithin(at, "playTime", cs.PlayTime, save.PlayTime, 0, PlayTimeSlack);
            r.Compare(at, "frontline", cs.Frontline.ToArray(), save.Frontline);
            r.Compare(at, "backline", cs.Backline.ToArray(), save.Backline);
            r.Compare(at, "keyItems", cs.KeyItems.ToArray(), save.KeyItems);
            r.Compare(at, "sharedCommands", cs.SharedCommands.ToArray(), save.SharedCommands);
            CompareItems(r, at, cs, save);
            CompareParty(r, at, cs, save, rebuilt);
            r.NotComparable(Id, "previousMap", "the load's own jump rewrites +2 before any snapshot");
            r.NotComparable(Id, "storage0.other", "the snapshot carries no other Atel storage-0 field");
        }

        public static void CompareItems(ShadowReport r, in ShadowSample at, SaveState cs, Save save)
        {
            int used = 0;
            for (int slot = 0; slot < SaveState.ItemSlots; slot++)
                if (cs.ItemCount(slot) > 0) used++;
            r.Compare(at, "items.used", used, save.Items.Count);
            var seen = new bool[SaveState.ItemSlots];
            foreach (var item in save.Items)
            {
                string path = $"items[{item.Slot}]";
                if (item.Slot >= SaveState.ItemSlots)
                {
                    r.Compare(at, "items.slot", "in range", "slot " + item.Slot, path);
                    continue;
                }
                seen[item.Slot] = true;
                r.Compare(at, "items.id", cs.ItemId(item.Slot), item.Id, path + ".id");
                r.Compare(at, "items.count", cs.ItemCount(item.Slot), item.Count, path + ".count");
            }
            for (int slot = 0; slot < SaveState.ItemSlots; slot++)
                if (!seen[slot] && cs.ItemCount(slot) > 0)
                    r.Compare(at, "items.count", cs.ItemCount(slot), (byte)0, $"items[{slot}].count");
        }

        public static void CompareParty(ShadowReport r, in ShadowSample at, SaveState cs, Save save, bool rebuilt = false)
        {
            _ = rebuilt;
            r.Compare(at, "party.members", SaveState.PlyCount, save.Members.Count);
            foreach (var m in save.Members)
            {
                if (m.Index >= SaveState.PlyCount) continue;
                var p = cs.Character(m.Index);
                string path = $"party[{m.Index}]";
                r.Compare(at, "party.name", cs.Name(m.Index).ToArray(), m.Name, path + ".name");
                r.Compare(at, "party.joined", p.Joined, m.Joined, path + ".joined");
                r.Compare(at, "party.hp", p.Hp, m.Hp, path + ".hp");
                r.Compare(at, "party.mp", p.Mp, m.Mp, path + ".mp");
                r.Compare(at, "party.maxHp", p.MaxHp, m.MaxHp, path + ".maxHp");
                r.Compare(at, "party.maxMp", p.MaxMp, m.MaxMp, path + ".maxMp");
                r.Compare(at, "party.stats", p.Stats.ToArray(), m.Stats, path + ".stats");
                r.Compare(at, "party.ap", p.Ap, m.Ap, path + ".ap");
                r.Compare(at, "party.totalAp", p.TotalAp, m.TotalAp, path + ".totalAp");
                r.Compare(at, "party.sphereLevels", p.SphereLevels, m.SphereLevels, path + ".sphereLevels");
                r.Compare(at, "party.limitCharge", p.LimitCharge, m.LimitCharge, path + ".limitCharge");
                r.Compare(at, "party.limitChargeMax", p.LimitChargeMax, m.LimitChargeMax, path + ".limitChargeMax");
                r.Compare(at, "party.weapon", p.Weapon, m.Weapon, path + ".weapon");
                r.Compare(at, "party.armour", p.Armour, m.Armour, path + ".armour");
                r.Compare(at, "party.commands", p.Commands.ToArray(), m.Commands, path + ".commands");
                r.Compare(at, "party.overdriveMode", p.OverdriveMode, m.OverdriveMode, path + ".overdriveMode");
                r.Compare(at, "party.overdriveModes", p.OverdriveModes, m.OverdriveModes, path + ".overdriveModes");
            }
        }
    }
}
