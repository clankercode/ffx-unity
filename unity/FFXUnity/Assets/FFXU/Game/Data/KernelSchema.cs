// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from ffx-rust 0bdfabe4: ffx-kernel/src/schema.rs and ffx-monster/src/lib.rs.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Game.Atel.Text;

namespace FFXU.Game.Data
{
    public sealed class RecordField
    {
        public string Name { get; }
        public int Offset { get; }
        public int Size { get; }
        public string Description { get; }
        internal RecordField(string name, int offset, int size, string description)
            => (Name, Offset, Size, Description) = (name, offset, size, description);
    }

    public sealed class KernelSchema
    {
        public string Name { get; }
        public int RecordSize { get; }
        public bool IsShared { get; }
        public IReadOnlyList<string> StringFields { get; }
        public IReadOnlyList<RecordField> Fields { get; }

        private KernelSchema(string name, int recordSize, string[] strings, RecordField[] fields, bool shared = false)
        {
            (Name, RecordSize, IsShared) = (name, recordSize, shared);
            StringFields = Array.AsReadOnly(strings);
            Fields = Array.AsReadOnly(fields);
        }

        public string ArchivePath(GameLanguage language) => "ffx_ps2/ffx/master/" +
            (IsShared ? "jppc" : $"new_{language.GameCode()}pc") + $"/battle/kernel/{Name}.bin";

        public static KernelSchema? Find(string name) => All.FirstOrDefault(s =>
            s.Name == name || s.Name + ".bin" == name);

        private static readonly RecordField[] COMMAND_FIELDS = {
            new("icon", 0x14, 1, "the icon drawn before an item's name (MsGetRomItem's record byte +0x14, ffx_menu::tk); name from Fahrenheit"),
            new("sub_menu_cat2", 0x17, 1, "the command group the inventory must allow when +0x16 & 0xf8 is 8: 5 an aeon, 6/0x11 an item, 7/0xf a weapon or armour, 0xa a battle-list kind (ffx_battle::ability); name from Fahrenheit"),
            new("flags_target", 0x1a, 1, "bit 1 targets the other side, bits 2-3 0 for a one-target or self command, bit 6 the dead (ffx_battle::action, ffx_battle::actor); name and the other bits from Fahrenheit"),
            new("flags", 0x1c, 4, "bit 0x2: listed for use (MsSetItemWindow 0x007906a0); bit 0x400 selects the second list; bit 0x40000: formula and power come from the user's weapon (0x007898d0, 0x0078e630)"),
            new("crit_flags", 0x20, 1, "bit 0x4: can be a critical hit; bit 0x8: its crit bonus is the user's equipment's (actor +0x5d8) instead of crit_bonus (crit roll 0x00789690)"),
            new("flags_damage_class", 0x23, 1, "what the command hits as DmgCalc keeps it (DmgCalc 0x0078e630 reads it at 0x0078e7e8); name from Fahrenheit"),
            new("mp_cost", 0x25, 1, "MP cost (MsGetCommandMP 0x0078cf70 reads it at 0x0078cf9c, 0 with the user's STAT_USE_MP0 +0x6ce; the menus' MP column); name from Fahrenheit"),
            new("limit_cost", 0x26, 1, "overdrive gauge cost (MsCalcMagic 0x0078abb7 and MsCheckUseCommand 0x0078c6ad read it; ignored with the debug no-cost flag 0x0112a90c); name from Fahrenheit"),
            new("crit_bonus", 0x27, 1, "added to the critical hit chance, in percent (crit roll 0x00789690)"),
            new("formula", 0x28, 1, "damage or healing formula; healing (Cmd_HealAmount 0x008c6920): 6 = power x 50, 7 = (stat + power) / 2 x power, 8 = max HP x power / 16"),
            new("accuracy", 0x29, 1, "hit chance input (DmgCalc_CheckHit 0x0078a890 reads it at 0x0078a8db); name from Fahrenheit"),
            new("power", 0x2a, 1, "formula input (Cmd_HealAmount 0x008c6920, damage setup 0x0078e630); Potion 4 = 200 HP"),
            new("hit_count", 0x2b, 1, "hits (MsMenuLimitSet's hit counts, ffx_battle::limit); name from Fahrenheit"),
            new("shatter_chance", 0x2c, 1, "a roll % 101 below it shatters a petrified target: KO and bit 0x100 (DmgCalc_InflictStatus_Extra 0x0078b4e0); name from Fahrenheit"),
            new("element", 0x2d, 1, "element bits: 0x1 fire, 0x2 ice, 0x4 thunder, 0x8 water, 0x10 holy (MsGetComInfo 0x0078cd30 reads it); name from Fahrenheit"),
            new("flags_status_extra", 0x54, 2, "the second status word it inflicts or removes (+0x616 bits; DmgCalc_InflictStatus_Extra 0x0078b4e0); the 25 status chances at +0x2e and 13 durations at +0x47 are exported as hex (DmgCalc_InflictStatus 0x0078ae00); name from Fahrenheit"),
            new("flags_buffs_stat", 0x56, 2, "cheer, aim, focus, reflex, luck and jinx bits it raises (DmgCalc_ApplyStatUpBuffs 0x0078d730); name from Fahrenheit"),
            new("overdrive_category", 0x58, 1, "the overdrive kind (MsMenuLimitSet 0x007afe00; 1: the menus draw the user's name, MenuDrawChrNameOrCommand); name from Fahrenheit"),
            new("buff_amount", 0x59, 1, "how many levels +0x56 adds, at least 1, to 5 at most (DmgCalc_ApplyStatUpBuffs); name from Fahrenheit"),
            new("ordering_idx", 0x5c, 1, "the battle menu's sort key (ffx_battle::ability); commands and items only (monmagic records end at 0x5c); name from Fahrenheit"),
        };

        private static readonly RecordField[] A_ABILITY_FIELDS = {
            new("is_sos", 0x10, 1, "bit 0: the auto-statuses at +0x58 apply only at HP weak levels 1 and 2 (SOS: actor +0x636 instead of +0x630; MsSetRamChrParam 0x0079c5f0 tests it at 0x0079c957); name from Fahrenheit"),
            new("elem_strike", 0x11, 1, "element bits ORed into the wearer: weapon element (actor +0x5d9) (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("elem_absorb", 0x12, 1, "element bits ORed into the wearer: absorbed (actor +0x5da) (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("elem_ignore", 0x13, 1, "element bits ORed into the wearer: nullified (actor +0x5db) (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("elem_resist", 0x14, 1, "element bits ORed into the wearer: halved (actor +0x5dc) (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("elem_weak", 0x15, 1, "element bits ORed into the wearer: weak (actor +0x5dd) (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("stat_inc_amount", 0x55, 1, "percentage added to the values +0x56 names (MsSetSaveParam 0x007860f0); name from Fahrenheit"),
            new("stat_inc_flags", 0x56, 2, "bits 0-7 strength, defence, magic, magic defence, agility, luck, evasion, accuracy; 8 HP, 9 MP; 10-13 four damage rates (MsSetSaveParam 0x007860f0); bit names from Fahrenheit"),
            new("status_auto_permanent", 0x58, 2, "auto-statuses, actor +0x606 bits (MsSetRamChrParam 0x0079c5f0); the 25 inflict chances at +0x16, 13 durations at +0x2f and 25 resistances at +0x3c are exported as hex; name from Fahrenheit"),
            new("status_auto_temporal", 0x5a, 2, "auto-statuses, the 13 counters' bits (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("status_auto_extra", 0x5c, 2, "auto-statuses, actor +0x616 bits (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("status_inflict_extra", 0x5e, 2, "+0x616 bits the wearer's attacks inflict (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("status_resist_extra", 0x60, 2, "+0x616 bits the wearer resists, actor +0x65a (MsSetRamChrParam 0x0079c5f0); name from Fahrenheit"),
            new("auto_ability_effects", 0x62, 2, "the first word of the auto-ability effect bits, actor +0x6bc (MsSetRamChrParam 0x0079c5f0; MsSetSaveParam copies +0x62-+0x67 into ply_save +0x4a); name from Fahrenheit"),
        };

        private static readonly RecordField[] EQUIPMENT_FIELDS = {
            new("name", 0x00, 2, "w_name record, chosen from character, kind and abilities when the equipment is created (0x007a0cf0); 0 in the files"),
            new("in_use", 0x02, 1, "nonzero: the slot holds equipment (0x007abc60)"),
            new("flags", 0x03, 1, "bit 0x2: not counted as owned (0x007abc60) nor matched by the equipment checks of 0x0079bb50"),
            new("character", 0x04, 1, "who wears it, a ply_save record: 0 Tidus, 1 Yuna, 2 Auron, 3 Kimahri, 4 Wakka, 5 Lulu, 6 Rikku, 7 Seymour, 8-17 the aeons; only 0-6 get a name and model from w_name (0x00786b00)"),
            new("armor", 0x05, 1, "0 weapon, 1 armor (0x0079bb50 checks; 0x007a0cf0 names weapons and armor apart)"),
            new("equipped_by", 0x06, 1, "character wearing it, 0xff none; rebuilt from ply_save +0x2d/+0x2e (0x007abca0)"),
            new("formula", 0x08, 1, "weapon: damage formula of commands with flag 0x40000 (actor +0x5c1, MsSetRamChrParam 0x0079c5f0)"),
            new("power", 0x09, 1, "weapon: power of commands with flag 0x40000 (actor +0x5c7)"),
            new("crit_bonus", 0x0a, 1, "weapon and armor values add up into actor +0x5d8, the crit bonus of commands with crit flag 0x8"),
            new("slots", 0x0b, 1, "ability slots"),
            new("model", 0x0c, 2, "w_name +0x38 + 2 x character of the name's record (0x007a0c50)"),
            new("ability_1", 0x0e, 2, "auto-ability, 0x8000 + a_ability ID; 0x00ff empty"),
            new("ability_2", 0x10, 2, "auto-ability, 0x8000 + a_ability ID; 0x00ff empty"),
            new("ability_3", 0x12, 2, "auto-ability, 0x8000 + a_ability ID; 0x00ff empty"),
            new("ability_4", 0x14, 2, "auto-ability, 0x8000 + a_ability ID; 0x00ff empty"),
        };

        private static readonly RecordField[] TAKARA_FIELDS = {
            new("kind", 0, 1, "0 gil (amount x 100), 2 item, 5 equipment (a buki_get record), 10 key item"),
            new("amount", 1, 1, "item count (up to 99), or gil / 100"),
            new("item", 2, 2, "what it gives: item (0x2000 + item ID), buki_get record, or key item (0xa000 + important ID)"),
        };

        private static readonly RecordField[] BUKI_GET_FIELDS = {
            new("flags", 0, 1, "equipment flags (+0x03)"),
            new("character", 1, 1, "equipment character (+0x04), a ply_save record"),
            new("armor", 2, 1, "0 weapon, 1 armor (+0x05)"),
            new("formula", 4, 1, "equipment formula (+0x08)"),
            new("power", 5, 1, "equipment power (+0x09)"),
            new("crit_bonus", 6, 1, "equipment crit bonus (+0x0a)"),
            new("slots", 7, 1, "ability slots (+0x0b); at least the number of abilities"),
            new("ability_1", 8, 2, "auto-ability, 0x8000 + a_ability ID; 0 none"),
            new("ability_2", 10, 2, "auto-ability; 0 none"),
            new("ability_3", 12, 2, "auto-ability; 0 none"),
            new("ability_4", 14, 2, "auto-ability; 0 none"),
        };

        private static readonly RecordField[] MONSTER_FIELDS = {
            new("hp", 0x14, 4, "max HP; actor +0x594/+0x59c"),
            new("mp", 0x18, 4, "max MP; actor +0x598/+0x5a0"),
            new("overkill", 0x1c, 4, "damage needed for an overkill; actor +0x5a4"),
            new("strength", 0x20, 1, "actor +0x5a8; attacker stat of physical damage (MsCalcDamageCommand 0x00789bf0)"),
            new("defense", 0x21, 1, "actor +0x5a9; target stat of physical damage (MsCalcDamageCommand)"),
            new("magic", 0x22, 1, "actor +0x5aa; attacker stat of magic damage (MsCalcDamageCommand)"),
            new("magic_defense", 0x23, 1, "actor +0x5ab; target stat of magic damage (MsCalcDamageCommand)"),
            new("stat_24", 0x24, 1, "actor +0x5ac, clamped 1..255"),
            new("stat_25", 0x25, 1, "actor +0x5ad, clamped 1..255"),
            new("stat_26", 0x26, 1, "actor +0x5ae, clamped 0..255"),
            new("stat_27", 0x27, 1, "actor +0x5af, clamped 1..255"),
        };

        private static readonly RecordField[] SPOILS_FIELDS = {
            new("gil", 0x00, 2, "gil on victory"),
            new("ap", 0x02, 2, "AP on victory"),
            new("ap_overkill", 0x04, 2, "AP on an overkill"),
            new("drop_chance_1", 0x08, 1, "x/255 chance of drop slot 1"),
            new("drop_chance_2", 0x09, 1, "x/255 chance of drop slot 2"),
            new("steal_chance", 0x0a, 1, "x/255; halved after each successful steal"),
            new("equipment_chance", 0x0b, 1, "x/255 chance of an equipment drop (0x00798c10)"),
            new("drop_1", 0x0c, 2, "slot 1 item (0x2000 + item ID)"),
            new("drop_1_rare", 0x0e, 2, "slot 1 rare item (32/256)"),
            new("drop_2", 0x10, 2, "slot 2 item"),
            new("drop_2_rare", 0x12, 2, "slot 2 rare item"),
            new("drop_1_count", 0x14, 1, ""),
            new("drop_1_rare_count", 0x15, 1, ""),
            new("drop_2_count", 0x16, 1, ""),
            new("drop_2_rare_count", 0x17, 1, ""),
            new("overkill_drop_1", 0x18, 2, "slot 1 item on an overkill"),
            new("overkill_drop_1_rare", 0x1a, 2, ""),
            new("overkill_drop_2", 0x1c, 2, ""),
            new("overkill_drop_2_rare", 0x1e, 2, ""),
            new("overkill_drop_1_count", 0x20, 1, ""),
            new("overkill_drop_1_rare_count", 0x21, 1, ""),
            new("overkill_drop_2_count", 0x22, 1, ""),
            new("overkill_drop_2_rare_count", 0x23, 1, ""),
            new("steal", 0x24, 2, "steal item"),
            new("steal_rare", 0x26, 2, "rare steal item (32/256, more with abilities)"),
            new("steal_count", 0x28, 1, ""),
            new("steal_rare_count", 0x29, 1, ""),
            new("bribe", 0x2a, 2, "item a Bribe gives"),
        };

        private static readonly string[] MONSTER_STRINGS = { "name", "text_1", "text_2", "scan", "text_4" };
        private static readonly string[] NAME_HELP = { "name", "text_1", "description", "text_3" };
        private static readonly string[] FOUR = { "text_0", "text_1", "text_2", "text_3" };
        private static readonly string[] TWO = { "text_0", "text_1" };

        public static IReadOnlyList<KernelSchema> All { get; } = Array.AsReadOnly(new KernelSchema[] {
            new("a_ability", 108, NAME_HELP, A_ABILITY_FIELDS),
            new("arms_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("btl_txt", 8, TWO, Array.Empty<RecordField>()),
            new("btlend_txt", 16, TWO, Array.Empty<RecordField>()),
            new("build_txt", 16, TWO, Array.Empty<RecordField>()),
            new("command", 96, NAME_HELP, COMMAND_FIELDS),
            new("config_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("important", 20, NAME_HELP, Array.Empty<RecordField>()),
            new("item", 96, NAME_HELP, COMMAND_FIELDS),
            new("item_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("menu_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("mmain_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("monmagic1", 92, NAME_HELP, Array.Empty<RecordField>()),
            new("monmagic2", 92, NAME_HELP, Array.Empty<RecordField>()),
            new("monster1", 128, MONSTER_STRINGS, MONSTER_FIELDS),
            new("monster2", 128, MONSTER_STRINGS, MONSTER_FIELDS),
            new("monster3", 128, MONSTER_STRINGS, MONSTER_FIELDS),
            new("name_txt", 16, TWO, Array.Empty<RecordField>()),
            new("panel", 24, FOUR, Array.Empty<RecordField>()),
            new("ply_rom", 44, FOUR, Array.Empty<RecordField>()),
            new("ply_save", 148, new[] { "name" }, Array.Empty<RecordField>()),
            new("save_txt", 16, TWO, Array.Empty<RecordField>()),
            new("sphere", 16, TWO, Array.Empty<RecordField>()),
            new("status_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("summon_txt", 16, FOUR, Array.Empty<RecordField>()),
            new("w_name", 72, new[] { "text_0", "text_1", "text_2", "text_3", "text_4", "text_5", "text_6", "text_7", "text_8", "text_9", "text_10", "text_11", "text_12", "text_13", }, Array.Empty<RecordField>()),
            new("buki_get", 16, Array.Empty<string>(), BUKI_GET_FIELDS, true),
            new("shop_arms", 22, Array.Empty<string>(), EQUIPMENT_FIELDS, true),
            new("takara", 4, Array.Empty<string>(), TAKARA_FIELDS, true),
            new("weapon", 22, Array.Empty<string>(), EQUIPMENT_FIELDS, true),
        });

        internal static IReadOnlyList<RecordField> MonsterFields { get; } = Array.AsReadOnly(MONSTER_FIELDS);
        internal static IReadOnlyList<RecordField> SpoilsFields { get; } = Array.AsReadOnly(SPOILS_FIELDS);
    }
}
