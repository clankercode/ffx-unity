// FFXU (lane B391, equip-marks): per-save equipment marks (for sale / favourite), never written into the game's save.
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
            ushort slot = NormalizeSlot(r.Id);
            if (slot >= MaxSlots || r.Name == 0) return new GearIdentity(InvalidSlot, default);
            byte slots = (byte)WonGearCard.SlotCount(in r);
            return new GearIdentity(slot, new GearFingerprint(
                r.Name, r.Character, r.Armor, slots,
                GearFingerprint.NormalizeAbility(r.Ability0),
                GearFingerprint.NormalizeAbility(r.Ability1),
                GearFingerprint.NormalizeAbility(r.Ability2),
                GearFingerprint.NormalizeAbility(r.Ability3)));
        }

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
    /// Per-save store of equipment marks (<c>ForSale</c>, <c>Favourite</c>), persisted atomically as JSON under
    /// <c>&lt;Paths.Data&gt;/equip-marks/&lt;saveKey&gt;.json</c>. Reconciles stored slot indices by
    /// <see cref="GearFingerprint"/> so marks survive both save/reload and <c>g_Equipment</c> re-ordering.
    /// </summary>
    public sealed class EquipmentMarksStore
    {
        public const string SubfolderName = "equip-marks";
        private const int FileVersion = 1;

        [Serializable]
        private sealed class FileDto
        {
            public int version = FileVersion;
            public string saveKey = "";
            public EntryDto[] entries = Array.Empty<EntryDto>();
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
        public static EquipmentMarksStore Current => _current ??= new EquipmentMarksStore(null);

        private readonly string? _explicitDataDir;
        private readonly List<EquipmentMarkRecord> _entries = new List<EquipmentMarkRecord>(32);
        private readonly List<GearIdentity> _reconcileScratch = new List<GearIdentity>(64);
        private string _saveKey = "";
        private int _version;

        public EquipmentMarksStore(string? dataDir = null)
        {
            _explicitDataDir = string.IsNullOrEmpty(dataDir) ? null : Path.GetFullPath(dataDir);
        }

        public string DataDir => _explicitDataDir ?? Paths.Data;
        public string SaveKey => _saveKey;
        public int Version => _version;
        public int Count => _entries.Count;
        public IReadOnlyList<EquipmentMarkRecord> Entries => _entries;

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
            _saveKey = "";
            _version++;
        }

        /// <summary>Clears all marks for the active save identity and updates disk.</summary>
        public void ClearAll()
        {
            if (_entries.Count == 0) return;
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

        /// <summary>Exact slot + fingerprint lookup.</summary>
        public EquipmentMark GetMark(in GearIdentity gear)
        {
            if (!gear.Valid) return EquipmentMark.None;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Slot == gear.Slot && e.Fingerprint.Equals(gear.Fingerprint))
                    return e.Mark;
            }
            return EquipmentMark.None;
        }

        /// <summary>
        /// Lookup by reconciled slot + name id + owner (used in battle weapon/armour lists where cells carry slot,
        /// name record, and owner).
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

        /// <summary>Lookup by raw slot (0..199) or gear id (0x5000 + slot), for Lua API 22.</summary>
        public EquipmentMark GetMarkBySlot(int rawSlotOrId)
        {
            ushort slot = GearIdentity.NormalizeSlot(rawSlotOrId);
            if (slot >= GearIdentity.MaxSlots) return EquipmentMark.None;
            for (int i = 0; i < _entries.Count; i++)
                if (_entries[i].Slot == slot) return _entries[i].Mark;
            return EquipmentMark.None;
        }

        /// <summary>Sets the mark for <paramref name="gear"/> and persists atomically to disk.</summary>
        public EquipmentMark SetMark(in GearIdentity gear, EquipmentMark mark)
        {
            if (!gear.Valid) return EquipmentMark.None;
            int existing = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Slot == gear.Slot)
                {
                    existing = i;
                    break;
                }
            }

            if (mark == EquipmentMark.None)
            {
                if (existing < 0) return EquipmentMark.None;
                _entries.RemoveAt(existing);
            }
            else
            {
                var rec = new EquipmentMarkRecord(gear.Slot, mark, gear.Fingerprint);
                if (existing >= 0) _entries[existing] = rec;
                else _entries.Add(rec);
            }

            _version++;
            if (_saveKey.Length > 0) WriteToDisk(_saveKey);
            return mark;
        }

        /// <summary>Cycles <paramref name="gear"/> through none → for sale → favourite → none.</summary>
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
            if (!gear.Valid) return false;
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
            _version++;
            if (_saveKey.Length > 0) WriteToDisk(_saveKey);
            return true;
        }

        /// <summary>
        /// Reconciles stored slot indices against a current list of gear records.
        /// Pass 1 preserves exact (slot + fingerprint) matches; Pass 2 migrates unmatched marks to the closest
        /// unmatched item with the same <see cref="GearFingerprint"/>; Pass 3 prunes gone marks when
        /// <paramref name="fullInventory"/> is true. Zero allocations in the common unchanged fast path.
        /// </summary>
        public bool Reconcile(IReadOnlyList<GearIdentity> current, bool fullInventory, byte filterOwner = 0xff, int filterArmor = -1)
        {
            if (_entries.Count == 0 || current == null) return false;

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

            // Pass 2: migrate unmatched marks to closest unmatched item with identical Fingerprint.
            bool changed = false;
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

            if (changed)
            {
                _version++;
                if (_saveKey.Length > 0) WriteToDisk(_saveKey);
            }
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
            if (_saveKey.Length > 0)
            {
                string path = FilePathForKey(_saveKey);
                try
                {
                    if (File.Exists(path))
                    {
                        string json = File.ReadAllText(path, Encoding.UTF8);
                        var dto = JsonUtility.FromJson<FileDto>(json);
                        if (dto?.entries != null)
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
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Debug.LogWarning($"ffx equip-marks: could not read '{Path.GetFileName(path)}' ({ex.GetType().Name})");
                }
            }
            _version++;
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
                };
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
