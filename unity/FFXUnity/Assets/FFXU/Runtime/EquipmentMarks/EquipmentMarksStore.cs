// FFXU (lane B391, equip-marks; lane B449, auto-sale-marks): per-save equipment marks (for sale / favourite) and the
// remembered for-sale list, never written into the game's save.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using UnityEngine;

namespace FFXU.Runtime.EquipmentMarks
{
    /// <summary>Player-assigned equipment mark (FFXU-only metadata, never written to game save files).</summary>
    public enum EquipmentMark : byte
    {
        None = 0,
        ForSale = 1,
        Favourite = 2,
    }

    /// <summary>
    /// Who set a mark (lane B449): the player in a menu, the auto-sale watch when remembered gear arrives, or a Lua mod.
    /// </summary>
    public enum EquipmentMarkReason : byte
    {
        Player = 0,
        Auto = 1,
        Mod = 2,
    }

    /// <summary>Display glyphs, names, and cycle order for <see cref="EquipmentMark"/>.</summary>
    public static class EquipmentMarkText
    {
        public const string ForSaleGlyph = "$";
        public const string FavouriteGlyph = "★";

        /// <summary>Cycles none → for sale → favourite → none.</summary>
        public static EquipmentMark Cycle(EquipmentMark mark) => mark switch
        {
            EquipmentMark.None => EquipmentMark.ForSale,
            EquipmentMark.ForSale => EquipmentMark.Favourite,
            _ => EquipmentMark.None,
        };

        public static string Glyph(EquipmentMark mark) => mark switch
        {
            EquipmentMark.ForSale => ForSaleGlyph,
            EquipmentMark.Favourite => FavouriteGlyph,
            _ => "",
        };

        public static string Label(EquipmentMark mark) => mark switch
        {
            EquipmentMark.ForSale => "For Sale",
            EquipmentMark.Favourite => "Favourite",
            _ => "None",
        };

        public static string LuaName(EquipmentMark mark) => mark switch
        {
            EquipmentMark.ForSale => "sale",
            EquipmentMark.Favourite => "favourite",
            _ => "",
        };

        public static EquipmentMarkReason ParseReason(string? reason) => reason switch
        {
            "auto" => EquipmentMarkReason.Auto,
            "mod" => EquipmentMarkReason.Mod,
            _ => EquipmentMarkReason.Player,
        };

        public static string ReasonName(EquipmentMarkReason reason) => reason switch
        {
            EquipmentMarkReason.Auto => "auto",
            EquipmentMarkReason.Mod => "mod",
            _ => "player",
        };
    }

    /// <summary>
    /// Slot-independent identity of a piece of gear (<c>g_Equipment</c> record fields that survive list re-ordering:
    /// name id, owner character, armour/weapon kind, slot count, and normalized 4 auto-abilities).
    /// </summary>
    public readonly struct GearFingerprint : IEquatable<GearFingerprint>
    {
        public const ushort EmptyAbility = 0xffff;

        public readonly ushort NameId;
        public readonly byte OwnerChr;
        public readonly bool IsArmor;
        public readonly byte Slots;
        public readonly ushort Ability0;
        public readonly ushort Ability1;
        public readonly ushort Ability2;
        public readonly ushort Ability3;

        public GearFingerprint(
            ushort nameId,
            byte ownerChr,
            bool isArmor,
            byte slots,
            ushort a0,
            ushort a1,
            ushort a2,
            ushort a3)
        {
            NameId = nameId;
            OwnerChr = ownerChr;
            IsArmor = isArmor;
            Slots = slots > 4 ? (byte)4 : slots;
            Ability0 = NormalizeAbility(a0);
            Ability1 = NormalizeAbility(a1);
            Ability2 = NormalizeAbility(a2);
            Ability3 = NormalizeAbility(a3);
        }

        public static ushort NormalizeAbility(int id) =>
            id <= 0 || id == 0xff || id >= 0xffff ? EmptyAbility : (ushort)id;

        public bool Valid => NameId != 0;

        /// <summary>
        /// The piece in one 22-byte <c>g_Equipment</c> record, as the Equipment page and the results list name it
        /// (lane B449): the name at <c>+0</c>, the owner at <c>+4</c>, armour at <c>+5</c>, and as many slots as
        /// the record says or as its last ability lies in (<c>0</c> and <c>0xff</c> are none), at most four.
        /// </summary>
        public static GearFingerprint FromTableRecord(ReadOnlySpan<byte> r)
        {
            if (r.Length < 22) return default;
            ushort a0 = (ushort)(r[0x0e] | r[0x0f] << 8);
            ushort a1 = (ushort)(r[0x10] | r[0x11] << 8);
            ushort a2 = (ushort)(r[0x12] | r[0x13] << 8);
            ushort a3 = (ushort)(r[0x14] | r[0x15] << 8);
            int last = 0;
            if (NormalizeAbility(a0) != EmptyAbility) last = 1;
            if (NormalizeAbility(a1) != EmptyAbility) last = 2;
            if (NormalizeAbility(a2) != EmptyAbility) last = 3;
            if (NormalizeAbility(a3) != EmptyAbility) last = 4;
            int slots = Math.Max(r[0x0b], last);
            if (slots > 4) slots = 4;
            return new GearFingerprint((ushort)(r[0] | r[1] << 8), r[4], r[5] != 0, (byte)slots, a0, a1, a2, a3);
        }

        public ushort Ability(int index) => index switch
        {
            0 => Ability0,
            1 => Ability1,
            2 => Ability2,
            3 => Ability3,
            _ => EmptyAbility,
        };

        public bool Equals(GearFingerprint other) =>
            NameId == other.NameId
            && OwnerChr == other.OwnerChr
            && IsArmor == other.IsArmor
            && Slots == other.Slots
            && Ability0 == other.Ability0
            && Ability1 == other.Ability1
            && Ability2 == other.Ability2
            && Ability3 == other.Ability3;

        public override bool Equals(object? obj) => obj is GearFingerprint other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = NameId;
                h = (h * 397) ^ OwnerChr;
                h = (h * 397) ^ (IsArmor ? 1 : 0);
                h = (h * 397) ^ Slots;
                h = (h * 397) ^ Ability0;
                h = (h * 397) ^ Ability1;
                h = (h * 397) ^ Ability2;
                h = (h * 397) ^ Ability3;
                return h;
            }
        }
    }

    /// <summary>Slot index in <c>g_Equipment</c> (0..199) paired with its <see cref="GearFingerprint"/>.</summary>
    public readonly struct GearIdentity
    {
        public const ushort InvalidSlot = 0xffff;
        public const int MaxSlots = 200;

        public readonly ushort Slot;
        public readonly GearFingerprint Fingerprint;

        public GearIdentity(ushort slot, GearFingerprint fingerprint)
        {
            Slot = NormalizeSlot(slot);
            Fingerprint = fingerprint;
        }

        public bool Valid => Slot < MaxSlots && Fingerprint.Valid;

        public static ushort NormalizeSlot(int rawSlotOrId)
        {
            if (rawSlotOrId < 0) return InvalidSlot;
            int s = rawSlotOrId >= 0x5000 && rawSlotOrId < 0x6000 ? (rawSlotOrId & 0xfff) : rawSlotOrId;
            return s < MaxSlots ? (ushort)s : InvalidSlot;
        }

        public static GearIdentity FromEquipment(in EquipmentGear g)
        {
            if (!g.Valid || g.IsUnequip) return new GearIdentity(InvalidSlot, default);
            ushort nameId = (ushort)(g.GearNameRec & 0xffffu);
            byte slots = (byte)g.EffectiveSlots();
            return new GearIdentity(g.SlotId, new GearFingerprint(
                nameId, g.OwnerChr, g.IsArmor, slots,
                g.Ability0, g.Ability1, g.Ability2, g.Ability3));
        }

        public static GearIdentity FromShopEntry(in ShopEntry e)
        {
            if (e.IsEmpty || !e.IsGear) return new GearIdentity(InvalidSlot, default);
            ushort nameId = (ushort)(e.GearNameRec & 0xffffu);
            byte slots = (byte)EffectiveSlots(e.Slots, e.Ability0, e.Ability1, e.Ability2, e.Ability3);
            return new GearIdentity(e.Id, new GearFingerprint(
                nameId, e.OwnerChr, e.IsArmor, slots,
                e.Ability0, e.Ability1, e.Ability2, e.Ability3));
        }

        public static GearIdentity FromWonGear(in WonGearCard.Record r)
        {
            if (NormalizeSlot(r.Id) >= MaxSlots || r.Name == 0) return new GearIdentity(InvalidSlot, default);
            return new GearIdentity(NormalizeSlot(r.Id), FingerprintOfWonGear(in r));
        }

        /// <summary>
        /// The piece a results-screen record names, whatever its id (lane B449): gear not yet in the inventory
        /// has a <c>0x7000 + i</c> id, which is no slot, so this is the part of <see cref="FromWonGear"/> that
        /// does not need one.
        /// </summary>
        public static GearFingerprint FingerprintOfWonGear(in WonGearCard.Record r) => new GearFingerprint(
            r.Name, r.Character, r.Armor, (byte)WonGearCard.SlotCount(in r),
            GearFingerprint.NormalizeAbility(r.Ability0),
            GearFingerprint.NormalizeAbility(r.Ability1),
            GearFingerprint.NormalizeAbility(r.Ability2),
            GearFingerprint.NormalizeAbility(r.Ability3));

        public static GearIdentity FromExtraMenusGear(in ExtraMenusRow r, in ExtraMenusRowExt e)
        {
            if (!r.IsGear) return new GearIdentity(InvalidSlot, default);
            byte owner = e.OwnerChr != 0xff ? e.OwnerChr : r.GearCharacter;
            return FromExtraMenusPiece(r.Id, r.GearName, r.Kind, owner, in e);
        }

        public static GearIdentity FromExtraMenusPiece(ushort id, ushort nameId, byte kind, byte ownerChr, in ExtraMenusRowExt e)
        {
            ushort slot = NormalizeSlot(id);
            if (slot >= MaxSlots || nameId == 0) return new GearIdentity(InvalidSlot, default);
            byte slots = (byte)EffectiveSlots(e.Slots, e.A0, e.A1, e.A2, e.A3);
            return new GearIdentity(slot, new GearFingerprint(
                nameId, ownerChr, kind != 0, slots,
                e.A0, e.A1, e.A2, e.A3));
        }

        private static int EffectiveSlots(byte slots, ushort a0, ushort a1, ushort a2, ushort a3)
        {
            int last = 0;
            if (GearFingerprint.NormalizeAbility(a0) != GearFingerprint.EmptyAbility) last = 1;
            if (GearFingerprint.NormalizeAbility(a1) != GearFingerprint.EmptyAbility) last = 2;
            if (GearFingerprint.NormalizeAbility(a2) != GearFingerprint.EmptyAbility) last = 3;
            if (GearFingerprint.NormalizeAbility(a3) != GearFingerprint.EmptyAbility) last = 4;
            int s = Math.Max((int)slots, last);
            return s > 4 ? 4 : s;
        }
    }

    /// <summary>One stored equipment mark entry (read-only snapshot for UI and Lua API 22).</summary>
    public readonly struct EquipmentMarkRecord
    {
        public readonly ushort Slot;
        public readonly EquipmentMark Mark;
        public readonly GearFingerprint Fingerprint;

        public EquipmentMarkRecord(ushort slot, EquipmentMark mark, GearFingerprint fingerprint)
        {
            Slot = slot;
            Mark = mark;
            Fingerprint = fingerprint;
        }
    }

    /// <summary>
    /// A mark the store set (lane B449): the slot, its new mark, and who set it. The mod runtime reads these for
    /// the <c>equip_mark_changed</c> event.
    /// </summary>
    public readonly struct EquipmentMarkChange
    {
        public readonly ushort Slot;
        public readonly EquipmentMark Mark;
        public readonly EquipmentMarkReason Reason;

        public EquipmentMarkChange(ushort slot, EquipmentMark mark, EquipmentMarkReason reason)
        {
            Slot = slot;
            Mark = mark;
            Reason = reason;
        }
    }

    /// <summary>
    /// Per-save store of equipment marks (<c>ForSale</c>, <c>Favourite</c>) and of the gear marked for sale to sell
    /// again (lane B449), persisted atomically as JSON under <c>&lt;Paths.Data&gt;/equip-marks/&lt;saveKey&gt;.json</c>.
    /// Reconciles stored slot indices by <see cref="GearFingerprint"/> so marks survive both save/reload and
    /// <c>g_Equipment</c> re-ordering.
    /// </summary>
    public sealed class EquipmentMarksStore
    {
        public const string SubfolderName = "equip-marks";
        private const int FileVersion = 2;

        /// <summary>The most fingerprints the remembered list keeps; the oldest leave first.</summary>
        public const int MaxRemembered = 256;

        /// <summary>The most mark changes kept for the mod runtime before the oldest are dropped.</summary>
        public const int MaxChanges = 64;

        [Serializable]
        private sealed class FileDto
        {
            public int version = FileVersion;
            public string saveKey = "";
            public EntryDto[] entries = Array.Empty<EntryDto>();
            /// <summary>Version 2 (lane B449): the gear marked for sale, to mark again when such gear arrives.</summary>
            public FingerprintDto[] remembered = Array.Empty<FingerprintDto>();
        }

        [Serializable]
        private sealed class FingerprintDto
        {
            public int nameId;
            public int owner;
            public bool armor;
            public int slots;
            public int a0;
            public int a1;
            public int a2;
            public int a3;
        }

        [Serializable]
        private sealed class EntryDto
        {
            public int slot;
            public int mark;
            public int nameId;
            public int owner;
            public bool armor;
            public int slots;
            public int a0;
            public int a1;
            public int a2;
            public int a3;
        }

        private static EquipmentMarksStore? _current;

        /// <summary>Active runtime store backed by <see cref="Paths.Data"/>.</summary>
        public static EquipmentMarksStore Current =>
            _current ??= new EquipmentMarksStore(null) { Borrowed = () => GameHost.Instance?.Game is { SaveBorrowed: true } };

        private readonly string? _explicitDataDir;
        private readonly List<EquipmentMarkRecord> _entries = new List<EquipmentMarkRecord>(32);
        private readonly List<GearIdentity> _reconcileScratch = new List<GearIdentity>(64);
        private readonly List<GearFingerprint> _remembered = new List<GearFingerprint>(16);
        private readonly List<EquipmentMarkChange> _changes = new List<EquipmentMarkChange>(8);
        /// <summary>Changes before this place in the list were taken (<see cref="TakeChange"/>) and only wait to be dropped.</summary>
        private int _changeHead;
        private string _saveKey = "";
        private int _version;
        private int _epoch;
        private int _batch;
        private bool _dirty;

        /// <summary>Game updates after a restore in which a view or the table's copy may still be the other player's.</summary>
        public const int HoldUpdates = 4;

        private int _hold;
        private uint _holdUpdate;

        /// <summary>
        /// Lane B601: whether the live save block, and so the game's gear table, is another player's. The marks are
        /// the player's own and are written to a file at once, so nothing changes them then (<see cref="Held"/>):
        /// the other player's gear would prune and add to them, and no restore gives the file back.
        /// </summary>
        internal Func<bool>? Borrowed { get; set; }

        /// <summary>The marks and the remembered list take no change: the gear on the screen may be another player's.</summary>
        public bool Held
        {
            get
            {
                if (Borrowed != null && Borrowed()) _hold = HoldUpdates;
                return _hold > 0;
            }
        }

        /// <summary>One frame, in the game's <paramref name="update"/>: counts down the hold after a restore, by updates
        /// and not by frames. Returns <see cref="Held"/>.</summary>
        internal bool StepHold(uint update)
        {
            if (_hold > 0 && update != _holdUpdate) _hold--;
            _holdUpdate = update;
            return Held;
        }

        public EquipmentMarksStore(string? dataDir = null)
        {
            _explicitDataDir = string.IsNullOrEmpty(dataDir) ? null : Path.GetFullPath(dataDir);
        }

        public string DataDir => _explicitDataDir ?? Paths.Data;
        public string SaveKey => _saveKey;
        public int Version => _version;
        public int Count => _entries.Count;
        public IReadOnlyList<EquipmentMarkRecord> Entries => _entries;

        /// <summary>
        /// Moves whenever the store reads its marks from disk or forgets them (a load, a new game, the title), not
        /// when a mark changes. The auto-sale watch starts again from a new baseline when it moves, so gear that a
        /// load brought is never taken for gear that arrived.
        /// </summary>
        public int Epoch => _epoch;

        /// <summary>The gear marked for sale whose kind is marked for sale again when such gear arrives (lane B449).</summary>
        public IReadOnlyList<GearFingerprint> Remembered => _remembered;

        /// <summary>How many fingerprints the remembered list holds.</summary>
        public int RememberedCount => _remembered.Count;

        /// <summary>Marks set and not yet taken by <see cref="TakeChange"/> (for Lua API 33), oldest first.</summary>
        public int ChangeCount => _changes.Count - _changeHead;

        public EquipmentMarkChange GetChange(int index) => _changes[_changeHead + index];

        /// <summary>Forgets the marks set so far.</summary>
        public void ClearChanges()
        {
            _changes.Clear();
            _changeHead = 0;
        }

        /// <summary>
        /// Takes the oldest change not yet taken. A change is taken before its handler runs, so a mark the handler
        /// sets is not in the batch being announced: it waits for the next call and is not dropped with the batch.
        /// The taken changes are dropped in one move once they are most of the list.
        /// </summary>
        public bool TakeChange(out EquipmentMarkChange change)
        {
            if (_changeHead >= _changes.Count)
            {
                change = default;
                return false;
            }
            change = _changes[_changeHead++];
            if (_changeHead >= 64 && _changeHead * 2 >= _changes.Count)
            {
                _changes.RemoveRange(0, _changeHead);
                _changeHead = 0;
            }
            return true;
        }

        /// <summary>Returns the canonical save key for a <see cref="SaveEntry"/>.</summary>
        public static string SaveKeyOf(SaveEntry? entry)
        {
            if (entry == null) return "";
            if (entry.Stock)
            {
                string leaf = !string.IsNullOrEmpty(entry.File) ? Path.GetFileName(entry.File) : entry.Id;
                return SanitizeKey((entry.Classic ? "classic-" : "anywhere-") + leaf);
            }
            return SanitizeKey("quick-" + entry.Id);
        }

        /// <summary>Returns the canonical save key for a classic/anywhere numbered slot (0 = autosave).</summary>
        public static string SaveKeyForSlot(bool classic, int slot) =>
            (classic ? "classic-ffx_" : "anywhere-ffx_") + Math.Max(0, slot).ToString("D3", CultureInfo.InvariantCulture);

        /// <summary>Returns the canonical save key for a developer save number.</summary>
        public static string SaveKeyForDevSave(int devSave) =>
            "dev-" + devSave.ToString(CultureInfo.InvariantCulture);

        /// <summary>Returns a collision-free save key for a <c>--loadpack</c> file path.</summary>
        public static string SaveKeyForLoadPack(string packPath)
        {
            string full = string.IsNullOrWhiteSpace(packPath) ? "" : Path.GetFullPath(packPath);
            string stem = SanitizeKey(Path.GetFileNameWithoutExtension(full));
            if (stem.Length > 40) stem = stem.Substring(0, 40);
            uint hash = 2166136261u;
            for (int i = 0; i < full.Length; i++)
                hash = unchecked((hash ^ full[i]) * 16777619u);
            return (stem.Length > 0 ? "pack-" + stem + "-" : "pack-") + hash.ToString("x8", CultureInfo.InvariantCulture);
        }

        /// <summary>Returns the fallback session key when no explicit save slot has been loaded/saved yet.</summary>
        public static string SaveKeyForSession(string? playerName) =>
            string.IsNullOrWhiteSpace(playerName) ? "session-default" : "session-" + SanitizeKey(playerName!);

        public static string SanitizeKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var sb = new StringBuilder(raw!.Length);
            for (int i = 0; i < raw.Length && sb.Length < 64; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                    sb.Append(char.ToLowerInvariant(c));
                else if (c == ' ' || c == '.' || c == '/')
                    sb.Append('_');
            }
            return sb.ToString().Trim('_');
        }

        public string FilePathForKey(string saveKey)
        {
            string clean = SanitizeKey(saveKey);
            if (clean.Length == 0) clean = "session-default";
            return Path.Combine(DataDir, SubfolderName, clean + ".json");
        }

        /// <summary>
        /// Switches the active save identity and loads that save's persisted marks from disk (empty if none exist).
        /// </summary>
        public void SetSaveIdentity(string saveKey, bool forceReload = false)
        {
            string clean = SanitizeKey(saveKey);
            if (!forceReload && string.Equals(_saveKey, clean, StringComparison.Ordinal)) return;
            _saveKey = clean;
            LoadFromDisk();
        }

        /// <summary>
        /// Ensures a fallback save key is set (e.g. New Game before any load/save) without clobbering an explicit key.
        /// </summary>
        public void EnsureDefaultIdentity(string fallbackKey)
        {
            if (_saveKey.Length > 0) return;
            SetSaveIdentity(fallbackKey);
        }

        /// <summary>Reloads the current save key's marks from disk.</summary>
        public void Reload() => LoadFromDisk();

        /// <summary>
        /// Writes a copy of the current marks under <paramref name="targetSaveKey"/> (called when the player writes
        /// a numbered, quick, or autosave), optionally switching the active save identity to that key.
        /// </summary>
        public void SaveCopyTo(string targetSaveKey, bool switchActive = false)
        {
            string clean = SanitizeKey(targetSaveKey);
            if (clean.Length == 0) return;
            if (switchActive) _saveKey = clean;
            WriteToDisk(clean);
            if (switchActive) _version++;
        }

        /// <summary>Clears all in-memory marks without writing to disk.</summary>
        public void ClearMemory()
        {
            _entries.Clear();
            _remembered.Clear();
            _changes.Clear();
            _changeHead = 0;
            _saveKey = "";
            _version++;
            _epoch++;
        }

        /// <summary>Clears all marks for the active save identity and updates disk.</summary>
        public void ClearAll()
        {
            if (_entries.Count == 0 || Held) return;
            _entries.Clear();
            _version++;
            if (_saveKey.Length > 0) WriteToDisk(_saveKey);
        }

        /// <summary>Counts current ForSale and Favourite marks.</summary>
        public void CountMarks(out int forSale, out int favourite)
        {
            forSale = 0;
            favourite = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var m = _entries[i].Mark;
                if (m == EquipmentMark.ForSale) forSale++;
                else if (m == EquipmentMark.Favourite) favourite++;
            }
        }

        /// <summary>
        /// The mark on this piece. Exact slot and fingerprint, or the same slot still holding a customization of that
        /// build (same name and owner, abilities added or removed). Equipment, Customize and <see cref="CycleMark"/>
        /// all use this, so a press cannot treat a hidden favourite as unmarked. A different build that only shares
        /// the slot, name and owner (a piece won or swapped into the slot) is not that piece.
        /// </summary>
        public EquipmentMark GetMark(in GearIdentity gear)
        {
            int i = IndexOfPiece(in gear);
            return i >= 0 ? _entries[i].Mark : EquipmentMark.None;
        }

        /// <summary>
        /// Lookup by reconciled slot + name id + owner (battle weapon/armour lists, whose cells carry slot, name and
        /// owner but not abilities, so they cannot tell a customization from a piece that took the slot).
        /// </summary>
        public EquipmentMark GetMarkBySlotAndName(int rawSlotOrId, ushort nameId, byte ownerChr)
        {
            ushort slot = GearIdentity.NormalizeSlot(rawSlotOrId);
            if (slot >= GearIdentity.MaxSlots || nameId == 0) return EquipmentMark.None;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Slot == slot && e.Fingerprint.NameId == nameId
                    && (ownerChr == 0xff || e.Fingerprint.OwnerChr == ownerChr))
                    return e.Mark;
            }
            return EquipmentMark.None;
        }

        /// <summary>Same name, owner and kind: customization changes abilities and slot count, not these.</summary>
        private static bool SameNameAndOwner(in GearFingerprint stored, in GearFingerprint live) =>
            stored.NameId == live.NameId && stored.OwnerChr == live.OwnerChr && stored.IsArmor == live.IsArmor;

        /// <summary>
        /// A customization of the marked build: same name, owner and kind, and one ability set covers the other
        /// (an ability added or taken off, or only the slot count changed). A piece whose abilities share nothing
        /// with the marked build took the slot; it is not that piece, even when the name and owner match.
        /// </summary>
        private static bool IsCustomization(in GearFingerprint stored, in GearFingerprint live) =>
            SameNameAndOwner(stored, live) && (AbilitiesCover(stored, live) || AbilitiesCover(live, stored));

        /// <summary>Every ability on <paramref name="inner"/> is on <paramref name="outer"/> (empty always is).</summary>
        private static bool AbilitiesCover(in GearFingerprint inner, in GearFingerprint outer) =>
            HasAbility(outer, inner.Ability0) && HasAbility(outer, inner.Ability1)
            && HasAbility(outer, inner.Ability2) && HasAbility(outer, inner.Ability3);

        private static bool HasAbility(in GearFingerprint fingerprint, ushort ability) =>
            ability == GearFingerprint.EmptyAbility
            || fingerprint.Ability0 == ability || fingerprint.Ability1 == ability
            || fingerprint.Ability2 == ability || fingerprint.Ability3 == ability;

        /// <summary>
        /// Exact slot + fingerprint, else the same slot's record when the live build is a customization of it.
        /// -1 if none.
        /// </summary>
        private int IndexOfPiece(in GearIdentity gear)
        {
            if (!gear.Valid) return -1;
            int samePiece = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Slot != gear.Slot) continue;
                if (e.Fingerprint.Equals(gear.Fingerprint)) return i;
                if (samePiece < 0 && IsCustomization(e.Fingerprint, gear.Fingerprint)) samePiece = i;
            }
            return samePiece;
        }

        /// <summary>Lookup by raw slot (0..199) or gear id (0x5000 + slot), for Lua API 22.</summary>
        public EquipmentMark GetMarkBySlot(int rawSlotOrId)
        {
            ushort slot = GearIdentity.NormalizeSlot(rawSlotOrId);
            if (slot >= GearIdentity.MaxSlots) return EquipmentMark.None;
            for (int i = 0; i < _entries.Count; i++)
                if (_entries[i].Slot == slot) return _entries[i].Mark;
            return EquipmentMark.None;
        }

        /// <summary>
        /// Sets the mark for <paramref name="gear"/> and persists atomically to disk.
        /// <list type="bullet">
        /// <item>For sale, set by the player or a mod: the piece's fingerprint goes on the remembered list (lane B449),
        /// so gear like it is marked when it arrives.</item>
        /// <item>Favourite, or none, set by the player or a mod on a piece of a kind that was for sale: the
        /// fingerprint leaves the list, whatever other pieces of it are still marked. One piece unmarked says the
        /// kind is not all for sale, and gear the player unmarked is not marked again.</item>
        /// <item>Set by the auto-sale watch: the list is left as it is.</item>
        /// <item>Any mark set to none leaves the store, a favourite too (lane B475), so Z cycles back to empty.</item>
        /// </list>
        /// Returns the mark the piece has then: while <see cref="Held"/> nothing is set and it is the one it had.
        /// </summary>
        public EquipmentMark SetMark(in GearIdentity gear, EquipmentMark mark, EquipmentMarkReason reason = EquipmentMarkReason.Player)
        {
            if (!gear.Valid) return EquipmentMark.None;
            if (Held) return GetMark(in gear);
            if (mark != EquipmentMark.ForSale && mark != EquipmentMark.Favourite) mark = EquipmentMark.None;
            int existing = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Slot == gear.Slot)
                {
                    existing = i;
                    break;
                }
            }
            if (mark == EquipmentMark.None && existing < 0) return EquipmentMark.None;
            bool wasForSale = existing >= 0 && _entries[existing].Mark == EquipmentMark.ForSale;

            // One file write for the mark and the list together.
            BeginBatch();
            try
            {
                if (reason != EquipmentMarkReason.Auto)
                {
                    if (mark == EquipmentMark.ForSale) Remember(in gear.Fingerprint);
                    else if (mark == EquipmentMark.Favourite || wasForSale) Forget(in gear.Fingerprint);
                }

                // Any mark set to none leaves the store (a favourite too: Z cycles back to empty). Only the
                // remembered for-sale list above depends on what the mark was.
                if (mark == EquipmentMark.None) _entries.RemoveAt(existing);
                else
                {
                    var rec = new EquipmentMarkRecord(gear.Slot, mark, gear.Fingerprint);
                    if (existing >= 0) _entries[existing] = rec;
                    else _entries.Add(rec);
                }

                // At most MaxChanges wait: past it the oldest leave, taken or not.
                if (ChangeCount >= MaxChanges)
                {
                    if (_changeHead > 0) _changeHead++;
                    else _changes.RemoveAt(0);
                }
                _changes.Add(new EquipmentMarkChange(gear.Slot, mark, reason));
                Changed();
            }
            finally
            {
                EndBatch();
            }
            return mark;
        }

        /// <summary>Whether gear like <paramref name="fingerprint"/> is on the remembered list.</summary>
        public bool IsRemembered(in GearFingerprint fingerprint)
        {
            if (!fingerprint.Valid) return false;
            for (int i = 0; i < _remembered.Count; i++)
                if (_remembered[i].Equals(fingerprint)) return true;
            return false;
        }

        /// <summary>
        /// Puts <paramref name="fingerprint"/> on the remembered list (the newest last; the oldest leave past
        /// <see cref="MaxRemembered"/>). Returns whether the list changed.
        /// </summary>
        public bool Remember(in GearFingerprint fingerprint)
        {
            if (!fingerprint.Valid) return false;
            if (IsRemembered(in fingerprint) || Held) return false;
            if (_remembered.Count >= MaxRemembered) _remembered.RemoveAt(0);
            _remembered.Add(fingerprint);
            Changed();
            return true;
        }

        /// <summary>Takes <paramref name="fingerprint"/> off the remembered list. Returns whether the list changed.</summary>
        public bool Forget(in GearFingerprint fingerprint)
        {
            if (!fingerprint.Valid || Held) return false;
            for (int i = 0; i < _remembered.Count; i++)
            {
                if (_remembered[i].Equals(fingerprint))
                {
                    _remembered.RemoveAt(i);
                    Changed();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Holds the file write until the matching <see cref="EndBatch"/>, for several marks set in one frame
        /// (gear that arrived together). Nested calls count.
        /// </summary>
        public void BeginBatch() => _batch++;

        /// <summary>Ends a <see cref="BeginBatch"/>; the last one writes the file when something changed.</summary>
        public void EndBatch()
        {
            if (_batch > 0) _batch--;
            if (_batch == 0 && _dirty)
            {
                _dirty = false;
                if (_saveKey.Length > 0) WriteToDisk(_saveKey);
            }
        }

        /// <summary>One change to the marks or the list: new version, and the file written unless in a batch.</summary>
        private void Changed()
        {
            _version++;
            if (_batch > 0)
            {
                _dirty = true;
            }
            else if (_saveKey.Length > 0)
            {
                WriteToDisk(_saveKey);
            }
        }

        /// <summary>
        /// Cycles <paramref name="gear"/> through none → for sale → favourite → none. Reads the same identity as
        /// <see cref="GetMark"/>, so a customized piece cycles from the mark it still has instead of overwriting a
        /// hidden favourite with For Sale.
        /// </summary>
        public EquipmentMark CycleMark(in GearIdentity gear)
        {
            if (!gear.Valid) return EquipmentMark.None;
            var next = EquipmentMarkText.Cycle(GetMark(in gear));
            return SetMark(in gear, next);
        }

        /// <summary>
        /// Removes the mark for an exact sold piece before <see cref="ReconcileShopSell"/> runs so a duplicate piece
        /// with the same fingerprint never inherits the sold piece's mark. Only matches exact (Slot, Fingerprint) so
        /// selling an unmarked duplicate never deletes a mark on another slot.
        /// </summary>
        public bool RemoveExact(in GearIdentity gear)
        {
            if (!gear.Valid || Held) return false;
            int idx = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Slot == gear.Slot && _entries[i].Fingerprint.Equals(gear.Fingerprint))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return false;
            _entries.RemoveAt(idx);
            Changed();
            return true;
        }

        /// <summary>
        /// Reconciles stored slot indices against a current list of gear records.
        /// Pass 1 preserves exact (slot + fingerprint) matches; a customized piece (same slot, and a build whose
        /// abilities were added to or taken off the marked one, and no other row still has the old fingerprint)
        /// keeps its mark under the live fingerprint; Pass 2 migrates
        /// unmatched marks to the closest unmatched item with the same <see cref="GearFingerprint"/>; Pass 3 prunes
        /// gone marks when <paramref name="fullInventory"/> is true. Zero allocations in the common unchanged fast path.
        /// </summary>
        public bool Reconcile(IReadOnlyList<GearIdentity> current, bool fullInventory, byte filterOwner = 0xff, int filterArmor = -1)
        {
            if (_entries.Count == 0 || current == null || Held) return false;

            // Fast path: check if every candidate entry already has an exact (Slot + Fingerprint) match.
            bool allExact = true;
            int candidateCount = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!MatchesFilter(in e, fullInventory, filterOwner, filterArmor)) continue;
                candidateCount++;
                bool foundExact = false;
                for (int j = 0; j < current.Count; j++)
                {
                    var g = current[j];
                    if (g.Valid && g.Slot == e.Slot && g.Fingerprint.Equals(e.Fingerprint))
                    {
                        foundExact = true;
                        break;
                    }
                }
                if (!foundExact) { allExact = false; break; }
            }
            if (candidateCount == 0 || allExact) return false;

            int nEntries = _entries.Count;
            int nCur = current.Count;
            bool[] entryMatched = new bool[nEntries];
            bool[] curMatched = new bool[nCur];

            // Pass 1: lock exact (Slot + Fingerprint) matches.
            for (int i = 0; i < nEntries; i++)
            {
                var e = _entries[i];
                if (!MatchesFilter(in e, fullInventory, filterOwner, filterArmor)) continue;
                for (int j = 0; j < nCur; j++)
                {
                    if (curMatched[j]) continue;
                    var g = current[j];
                    if (g.Valid && g.Slot == e.Slot && g.Fingerprint.Equals(e.Fingerprint))
                    {
                        entryMatched[i] = true;
                        curMatched[j] = true;
                        break;
                    }
                }
            }

            // Pass 1b: customization. The same slot still holds a build worked from the marked one (abilities added
            // or removed, not a different piece that only shares the name), and no other row still has the old
            // fingerprint (that row would be the piece the mark belongs to). Rewrite the stored fingerprint so the
            // mark follows the live build instead of going stale.
            bool changed = false;
            for (int i = 0; i < nEntries; i++)
            {
                if (entryMatched[i]) continue;
                var e = _entries[i];
                if (!MatchesFilter(in e, fullInventory, filterOwner, filterArmor)) continue;

                int sameSlot = -1;
                bool oldLives = false;
                for (int j = 0; j < nCur; j++)
                {
                    var g = current[j];
                    if (!g.Valid) continue;
                    if (g.Fingerprint.Equals(e.Fingerprint))
                    {
                        oldLives = true;
                        break;
                    }
                    if (sameSlot < 0 && !curMatched[j] && g.Slot == e.Slot
                        && IsCustomization(e.Fingerprint, g.Fingerprint))
                        sameSlot = j;
                }
                if (oldLives || sameSlot < 0) continue;
                entryMatched[i] = true;
                curMatched[sameSlot] = true;
                _entries[i] = new EquipmentMarkRecord(e.Slot, e.Mark, current[sameSlot].Fingerprint);
                changed = true;
            }

            // Pass 2: migrate unmatched marks to closest unmatched item with identical Fingerprint.
            for (int i = 0; i < nEntries; i++)
            {
                if (entryMatched[i]) continue;
                var e = _entries[i];
                if (!MatchesFilter(in e, fullInventory, filterOwner, filterArmor)) continue;

                int bestJ = -1;
                int bestDist = int.MaxValue;
                for (int j = 0; j < nCur; j++)
                {
                    if (curMatched[j]) continue;
                    var g = current[j];
                    if (!g.Valid || !g.Fingerprint.Equals(e.Fingerprint)) continue;
                    int dist = Math.Abs((int)g.Slot - (int)e.Slot);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestJ = j;
                    }
                }

                if (bestJ >= 0)
                {
                    entryMatched[i] = true;
                    curMatched[bestJ] = true;
                    _entries[i] = new EquipmentMarkRecord(current[bestJ].Slot, e.Mark, e.Fingerprint);
                    changed = true;
                }
            }

            // Pass 3: on full-inventory snapshots (Shop sell list, Results held gear), prune pieces no longer owned.
            if (fullInventory)
            {
                for (int i = nEntries - 1; i >= 0; i--)
                {
                    if (!entryMatched[i])
                    {
                        _entries.RemoveAt(i);
                        changed = true;
                    }
                }
            }

            if (changed) Changed();
            return changed;
        }

        /// <summary>Reconciles against Triangle › Equipment's visible character/slot entries (never prunes other characters/kinds).</summary>
        public bool ReconcileEquipment(EquipmentState state)
        {
            if (state == null || !state.Open || state.CurrentPlayer >= 8 || _entries.Count == 0) return false;
            _reconcileScratch.Clear();
            for (int i = 0; i < state.Entries.Count; i++)
            {
                var id = GearIdentity.FromEquipment(state.Entries[i]);
                if (id.Valid) _reconcileScratch.Add(id);
            }
            return Reconcile(_reconcileScratch, fullInventory: false, filterOwner: state.CurrentPlayer, filterArmor: state.AltMode == 1 ? 1 : 0);
        }

        /// <summary>Reconciles against Weapon/Armour Shop's complete owned Sell list (updates shifted slots &amp; prunes sold items).</summary>
        public bool ReconcileShopSell(ShopState state)
        {
            if (state == null || !state.Open || !state.IsWeaponShop || state.Sell.Count == 0 || _entries.Count == 0) return false;
            _reconcileScratch.Clear();
            for (int i = 0; i < state.Sell.Count; i++)
            {
                var id = GearIdentity.FromShopEntry(state.Sell[i]);
                if (id.Valid) _reconcileScratch.Add(id);
            }
            return Reconcile(_reconcileScratch, fullInventory: true);
        }

        /// <summary>Reconciles against Battle Results' complete held-gear records.</summary>
        public bool ReconcileHeldGear(byte[] records, int recordCount)
        {
            if (records == null || recordCount <= 0 || _entries.Count == 0) return false;
            _reconcileScratch.Clear();
            for (int i = 0; i < recordCount; i++)
            {
                var r = WonGearCard.Read(records, i);
                var id = GearIdentity.FromWonGear(in r);
                if (id.Valid) _reconcileScratch.Add(id);
            }
            return Reconcile(_reconcileScratch, fullInventory: true);
        }

        private static bool MatchesFilter(in EquipmentMarkRecord e, bool fullInventory, byte filterOwner, int filterArmor)
        {
            if (fullInventory) return true;
            if (filterOwner != 0xff && e.Fingerprint.OwnerChr != filterOwner) return false;
            if (filterArmor >= 0 && e.Fingerprint.IsArmor != (filterArmor != 0)) return false;
            return true;
        }

        private void LoadFromDisk()
        {
            _entries.Clear();
            _remembered.Clear();
            _changes.Clear();
            _changeHead = 0;
            bool rewrite = false;
            if (_saveKey.Length > 0)
            {
                string path = FilePathForKey(_saveKey);
                try
                {
                    if (File.Exists(path))
                    {
                        string json = File.ReadAllText(path, Encoding.UTF8);
                        var dto = JsonUtility.FromJson<FileDto>(json);
                        // Nothing loads (null, or an exception below): an empty store, and the next write replaces
                        // the file. A file from a newer FFXU loads what it can; its own fields are kept until then.
                        if (dto != null)
                        {
                            if (dto.entries != null)
                            {
                                for (int i = 0; i < dto.entries.Length; i++)
                                {
                                    var e = dto.entries[i];
                                    if (e == null) continue;
                                    var mark = (EquipmentMark)e.mark;
                                    if (mark != EquipmentMark.ForSale && mark != EquipmentMark.Favourite) continue;
                                    ushort slot = GearIdentity.NormalizeSlot(e.slot);
                                    if (slot >= GearIdentity.MaxSlots || e.nameId <= 0) continue;
                                    var fp = new GearFingerprint(
                                        (ushort)e.nameId,
                                        (byte)Math.Clamp(e.owner, 0, 255),
                                        e.armor,
                                        (byte)Math.Clamp(e.slots, 0, 4),
                                        GearFingerprint.NormalizeAbility(e.a0),
                                        GearFingerprint.NormalizeAbility(e.a1),
                                        GearFingerprint.NormalizeAbility(e.a2),
                                        GearFingerprint.NormalizeAbility(e.a3));
                                    _entries.Add(new EquipmentMarkRecord(slot, mark, fp));
                                }
                            }
                            if (dto.remembered != null)
                            {
                                for (int i = 0; i < dto.remembered.Length && _remembered.Count < MaxRemembered; i++)
                                {
                                    var r = dto.remembered[i];
                                    if (r == null || r.nameId <= 0) continue;
                                    var fp = new GearFingerprint(
                                        (ushort)r.nameId,
                                        (byte)Math.Clamp(r.owner, 0, 255),
                                        r.armor,
                                        (byte)Math.Clamp(r.slots, 0, 4),
                                        GearFingerprint.NormalizeAbility(r.a0),
                                        GearFingerprint.NormalizeAbility(r.a1),
                                        GearFingerprint.NormalizeAbility(r.a2),
                                        GearFingerprint.NormalizeAbility(r.a3));
                                    if (fp.Valid && !_remembered.Contains(fp)) _remembered.Add(fp);
                                }
                            }
                            // A file from before the list (version 1) has no remembered kinds. What the player had marked
                            // for sale is the list: marking a piece is what puts its kind on it. Only a version 1 file
                            // is seeded; a version 2 file keeps the list it was written with.
                            if (dto.version < 2 && _remembered.Count < MaxRemembered)
                            {
                                for (int i = 0; i < _entries.Count && _remembered.Count < MaxRemembered; i++)
                                {
                                    var e = _entries[i];
                                    if (e.Mark != EquipmentMark.ForSale) continue;
                                    if (!_remembered.Contains(e.Fingerprint))
                                    {
                                        _remembered.Add(e.Fingerprint);
                                        rewrite = true;
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Debug.LogWarning($"ffx equip-marks: could not read '{Path.GetFileName(path)}' ({ex.GetType().Name})");
                }
                // The step up from version 1 is written at once, so the next load does not seed the list again.
                if (rewrite) WriteToDisk(_saveKey);
            }
            _version++;
            _epoch++;
        }

        private void WriteToDisk(string saveKey)
        {
            string dir = Path.Combine(DataDir, SubfolderName);
#if UNITY_EDITOR
            GuardTestWrite(dir);
#endif
            string path = FilePathForKey(saveKey);
            try
            {
                Directory.CreateDirectory(dir);
                var dto = new FileDto
                {
                    version = FileVersion,
                    saveKey = saveKey,
                    entries = new EntryDto[_entries.Count],
                    remembered = new FingerprintDto[_remembered.Count],
                };
                for (int i = 0; i < _remembered.Count; i++)
                {
                    var f = _remembered[i];
                    dto.remembered[i] = new FingerprintDto
                    {
                        nameId = f.NameId,
                        owner = f.OwnerChr,
                        armor = f.IsArmor,
                        slots = f.Slots,
                        a0 = f.Ability0,
                        a1 = f.Ability1,
                        a2 = f.Ability2,
                        a3 = f.Ability3,
                    };
                }
                for (int i = 0; i < _entries.Count; i++)
                {
                    var e = _entries[i];
                    dto.entries[i] = new EntryDto
                    {
                        slot = e.Slot,
                        mark = (int)e.Mark,
                        nameId = e.Fingerprint.NameId,
                        owner = e.Fingerprint.OwnerChr,
                        armor = e.Fingerprint.IsArmor,
                        slots = e.Fingerprint.Slots,
                        a0 = e.Fingerprint.Ability0,
                        a1 = e.Fingerprint.Ability1,
                        a2 = e.Fingerprint.Ability2,
                        a3 = e.Fingerprint.Ability3,
                    };
                }
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(dto, true));
                try
                {
                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"ffx equip-marks: could not write '{Path.GetFileName(path)}' ({ex.GetType().Name})");
            }
        }

#if UNITY_EDITOR
        private static void GuardTestWrite(string directory)
        {
            if (!UserSettings.RealDataGuard) return;
            if (!Paths.IsTemporary(Paths.Data))
                throw new InvalidOperationException(
                    "ffx: a test tried to save equip-marks while Paths.Data is not a temp folder (" + Paths.Data + ")");
            if (!string.IsNullOrWhiteSpace(directory) && Paths.IsInside(directory, Paths.RealData))
                throw new InvalidOperationException(
                    "ffx: a test tried to write equip-marks inside the machine's real data folder (" + Paths.RealData + ")");
            if (!Paths.IsTemporary(directory))
                throw new InvalidOperationException(
                    "ffx: a test tried to write equip-marks outside a temp folder (" + directory + ")");
        }

        internal static void ResetForTest()
        {
            _current = null;
        }
#endif
    }
}
