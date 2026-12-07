// FFXU (lane B134, enemy-editor; B138 moved the record onto the shared EditorRecord): pure C# data model, JSON codecs, filtering, diff tracking,
// and save-payload builders for the in-game Enemies & Formations editor.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    public sealed class EnemyBattleRef
    {
        public int Field;
        public int Group;
        public int Formation;
        public int Map;
        public string FieldName = "";
        public string File = "";

        public string Summary => $"{FieldName} ({Field},{Group},{Formation})";
    }

    public sealed class EnemyListRow
    {
        public int Id;
        public string Code = "";
        public string Name = "";
        public string Model = "";
        public ulong Hp;
        public ulong OriginalHp;
        public bool Modified;
        public int BattleCount;
        public List<EnemyBattleRef> Battles = new List<EnemyBattleRef>();
    }

    /// <summary>A monster record: the shared <see cref="EditorRecord"/> (values, originals, draft, fields, options)
    /// plus the monster's code, archive path, model and battles.</summary>
    public sealed class EnemyMonsterRecord : EditorRecord
    {
        public int Id;
        public string Code = "";
        public string ArchivePath = "";
        public string Model = "";
        public List<EnemyBattleRef> Battles = new List<EnemyBattleRef>();

        /// <summary>The item picker's options (drops, steal, bribe).</summary>
        public List<EditorOption> Items => Options.TryGetValue("item", out var l) ? l : new List<EditorOption>();

        public string ItemName(int value)
        {
            var items = Items;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Value == value) return items[i].Label;
            return value == 0 ? "(none)" : $"0x{value:x4}";
        }
    }

    public sealed class EncounterFieldRow
    {
        public int Id;
        public string Name = "";
        public int Map;
        public int Groups;
        public int Formations;
        public bool Random;
        public string SharedWith = "";
        public bool IsCurrentMap;
        public bool Modified;
    }

    public sealed class FormationMonsterSlot
    {
        public int Slot;
        public int? Id;
        public string Name = "(empty)";
        public int? OriginalId;
        public string OriginalName = "(empty)";
    }

    public sealed class FormationEntry
    {
        public int Position;
        public int Id;
        public string File = "";
        public string ArchivePath = "";
        public int Weight;
        public int OriginalWeight;
        public double Chance;
        public int Footsteps;
        public int OriginalFootsteps;
        public bool Underwater;
        public bool OriginalUnderwater;
        public bool Modified;
        public List<FormationMonsterSlot> Monsters = new List<FormationMonsterSlot>();
    }

    public sealed class EncounterGroupDetail
    {
        public int Index;
        public int Rate;
        public int OriginalRate;
        public int BattleMap;
        public int OriginalBattleMap;
        public int WeightTotal;
        public List<FormationEntry> Formations = new List<FormationEntry>();
    }

    public sealed class EncounterFieldDetail
    {
        public int Id;
        public string Name = "";
        public int Map;
        public bool BtlModified;
        public List<string> SharedWith = new List<string>();
        public List<EncounterGroupDetail> Groups = new List<EncounterGroupDetail>();
        public List<EditorOption> MonsterOptions = new List<EditorOption>();
    }

    /// <summary>Pure state and JSON parsers for the Enemies &amp; Formations editor.</summary>
    public sealed class EnemyEditorState
    {
        public static readonly string[] ElementNames = { "Fire", "Ice", "Lightning", "Water", "Holy" };
        public static readonly int[] ElementBits = { 0x01, 0x02, 0x04, 0x08, 0x10 };
        public static readonly string[] FieldGroups = { "All", "Stats", "Elements", "Statuses", "Rewards", "Text" };

        public string ModId = "ffxu-editor";
        public int ModFileCount;
        public List<EnemyListRow> Monsters = new List<EnemyListRow>();
        public string MonsterSearch = "";
        public bool OnlyModifiedMonsters;
        public string ActiveFieldGroup = "All";
        public EnemyMonsterRecord? CurrentMonster;
        public int SelectedBattleIndex;

        public bool BtlModified;
        public int CurrentMap = -1;
        public List<int> CurrentMapFields = new List<int>();
        public List<EncounterFieldRow> Fields = new List<EncounterFieldRow>();
        public string FieldSearch = "";
        public bool OnlyCurrentMap;
        public EncounterFieldDetail? CurrentField;
        public int SelectedGroupIndex;
        public int SelectedFormationIndex;

        public void LoadMonstersListJson(string json)
        {
            Monsters.Clear();
            ModFileCount = 0;
            if (string.IsNullOrEmpty(json)) return;
            var root = JObject.Parse(json);
            ModId = root.Value<string>("mod_id") ?? "ffxu-editor";
            ModFileCount = root.Value<int?>("mod_files") ?? 0;
            if (root["rows"] is not JArray rows) return;
            foreach (var item in rows)
            {
                if (item is not JObject o) continue;
                var row = new EnemyListRow
                {
                    Id = o.Value<int?>("id") ?? 0,
                    Code = o.Value<string>("code") ?? "",
                    Name = o.Value<string>("name") ?? "",
                    Model = o.Value<string>("model") ?? "",
                    Hp = o.Value<ulong?>("hp") ?? 0,
                    OriginalHp = o.Value<ulong?>("original_hp") ?? 0,
                    Modified = o.Value<bool?>("modified") ?? false,
                    BattleCount = o.Value<int?>("battle_count") ?? 0,
                };
                if (o["battles"] is JArray battles)
                {
                    foreach (var b in battles)
                        if (b is JObject bo) row.Battles.Add(ParseBattleRef(bo));
                }
                Monsters.Add(row);
            }
        }

        public EnemyMonsterRecord LoadMonsterRecordJson(string json)
        {
            var root = JObject.Parse(json);
            var rec = new EnemyMonsterRecord
            {
                Id = root.Value<int?>("id") ?? 0,
                Code = root.Value<string>("code") ?? "",
                ArchivePath = root.Value<string>("archive_path") ?? "",
                Model = root.Value<string>("model") ?? "",
            };
            rec.ReadShared(root);
            // B134's shape (top-level "items", kind "item") still reads: as the "item" reference list
            if (root["items"] is JArray items) rec.Options["item"] = EditorRecord.ParseOptions(items);
            foreach (var f in rec.Fields)
                if (f.Kind == "item") { f.Kind = "ref"; f.Ref = "item"; }
            if (root["battles"] is JArray battles)
            {
                foreach (var b in battles)
                    if (b is JObject bo) rec.Battles.Add(ParseBattleRef(bo));
            }
            CurrentMonster = rec;
            SelectedBattleIndex = 0;
            return rec;
        }

        public void LoadFieldsListJson(string json)
        {
            Fields.Clear();
            CurrentMapFields.Clear();
            if (string.IsNullOrEmpty(json)) return;
            var root = JObject.Parse(json);
            BtlModified = root.Value<bool?>("btl_modified") ?? false;
            CurrentMap = root.Value<int?>("current_map") ?? -1;
            if (root["current_fields"] is JArray cf)
                foreach (var v in cf) CurrentMapFields.Add(v.Value<int>());
            if (root["rows"] is not JArray rows) return;
            foreach (var item in rows)
            {
                if (item is not JObject o) continue;
                Fields.Add(new EncounterFieldRow
                {
                    Id = o.Value<int?>("id") ?? 0,
                    Name = o.Value<string>("name") ?? "",
                    Map = o.Value<int?>("map") ?? 0,
                    Groups = o.Value<int?>("groups") ?? 0,
                    Formations = o.Value<int?>("formations") ?? 0,
                    Random = o.Value<bool?>("random") ?? false,
                    SharedWith = o.Value<string>("shared_with") ?? "",
                    IsCurrentMap = o.Value<bool?>("is_current_map") ?? false,
                    Modified = o.Value<bool?>("modified") ?? false,
                });
            }
        }

        public EncounterFieldDetail LoadFieldDetailJson(string json)
        {
            var root = JObject.Parse(json);
            var detail = new EncounterFieldDetail
            {
                Id = root.Value<int?>("id") ?? 0,
                Name = root.Value<string>("name") ?? "",
                Map = root.Value<int?>("map") ?? 0,
                BtlModified = root.Value<bool?>("btl_modified") ?? false,
            };
            if (root["shared_with"] is JArray shared)
                foreach (var s in shared) detail.SharedWith.Add(s.Value<string>() ?? "");
            if (root["groups"] is JArray groups)
            {
                foreach (var g in groups)
                {
                    if (g is not JObject go) continue;
                    var grp = new EncounterGroupDetail
                    {
                        Index = go.Value<int?>("index") ?? 0,
                        Rate = go.Value<int?>("rate") ?? 0,
                        OriginalRate = go.Value<int?>("original_rate") ?? 0,
                        BattleMap = go.Value<int?>("battle_map") ?? 0,
                        OriginalBattleMap = go.Value<int?>("original_battle_map") ?? 0,
                        WeightTotal = go.Value<int?>("weight_total") ?? 0,
                    };
                    if (go["formations"] is JArray forms)
                    {
                        foreach (var f in forms)
                        {
                            if (f is not JObject fo) continue;
                            var fe = new FormationEntry
                            {
                                Position = fo.Value<int?>("position") ?? 0,
                                Id = fo.Value<int?>("id") ?? 0,
                                File = fo.Value<string>("file") ?? "",
                                ArchivePath = fo.Value<string>("archive_path") ?? "",
                                Weight = fo.Value<int?>("weight") ?? 0,
                                OriginalWeight = fo.Value<int?>("original_weight") ?? 0,
                                Chance = fo.Value<double?>("chance") ?? 0,
                                Footsteps = fo.Value<int?>("footsteps") ?? 0,
                                OriginalFootsteps = fo.Value<int?>("original_footsteps") ?? 0,
                                Underwater = fo.Value<bool?>("underwater") ?? false,
                                OriginalUnderwater = fo.Value<bool?>("original_underwater") ?? false,
                                Modified = fo.Value<bool?>("modified") ?? false,
                            };
                            if (fo["monsters"] is JArray mons)
                            {
                                foreach (var m in mons)
                                {
                                    if (m is not JObject mo) continue;
                                    fe.Monsters.Add(new FormationMonsterSlot
                                    {
                                        Slot = mo.Value<int?>("slot") ?? 0,
                                        Id = mo["id"]?.Type == JTokenType.Null ? (int?)null : mo.Value<int?>("id"),
                                        Name = mo.Value<string>("name") ?? "(empty)",
                                        OriginalId = mo["original_id"]?.Type == JTokenType.Null ? (int?)null : mo.Value<int?>("original_id"),
                                        OriginalName = mo.Value<string>("original_name") ?? "(empty)",
                                    });
                                }
                            }
                            grp.Formations.Add(fe);
                        }
                    }
                    detail.Groups.Add(grp);
                }
            }
            if (root["monster_options"] is JArray opts)
            {
                foreach (var o in opts)
                {
                    if (o is not JObject oo) continue;
                    detail.MonsterOptions.Add(new EditorOption
                    {
                        Value = oo.Value<int?>("value") ?? 0,
                        Label = oo.Value<string>("label") ?? "",
                    });
                }
            }
            CurrentField = detail;
            if (SelectedGroupIndex >= detail.Groups.Count) SelectedGroupIndex = 0;
            if (detail.Groups.Count > 0 && SelectedFormationIndex >= detail.Groups[SelectedGroupIndex].Formations.Count)
                SelectedFormationIndex = 0;
            return detail;
        }

        public List<EnemyListRow> FilterMonsters()
        {
            string q = (MonsterSearch ?? "").Trim();
            var result = new List<EnemyListRow>(Monsters.Count);
            for (int i = 0; i < Monsters.Count; i++)
            {
                var r = Monsters[i];
                if (OnlyModifiedMonsters && !r.Modified) continue;
                if (q.Length > 0 && !MatchesMonster(r, q)) continue;
                result.Add(r);
            }
            return result;
        }

        public List<EncounterFieldRow> FilterFields()
        {
            string q = (FieldSearch ?? "").Trim();
            var result = new List<EncounterFieldRow>(Fields.Count);
            for (int i = 0; i < Fields.Count; i++)
            {
                var r = Fields[i];
                if (OnlyCurrentMap && !r.IsCurrentMap) continue;
                if (q.Length > 0
                    && r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && !r.Map.ToString(CultureInfo.InvariantCulture).Contains(q)
                    && !r.Id.ToString(CultureInfo.InvariantCulture).Contains(q))
                    continue;
                result.Add(r);
            }
            return result;
        }

        public static string BuildGroupSaveJson(int field, int group, int rate, int battleMap, IReadOnlyList<int> weights)
        {
            var arr = new JArray();
            for (int i = 0; i < weights.Count; i++) arr.Add(weights[i]);
            var obj = new JObject
            {
                ["field"] = field,
                ["group"] = group,
                ["rate"] = rate,
                ["battle_map"] = battleMap,
                ["weights"] = arr,
            };
            return obj.ToString(Formatting.None);
        }

        public static string BuildFormationSaveJson(string file, IReadOnlyList<int?> monsters, bool underwater, int footsteps)
        {
            var arr = new JArray();
            for (int i = 0; i < monsters.Count; i++)
                arr.Add(monsters[i].HasValue ? new JValue(monsters[i]!.Value) : JValue.CreateNull());
            var obj = new JObject
            {
                ["file"] = file,
                ["monsters"] = arr,
                ["underwater"] = underwater,
                ["footsteps"] = footsteps,
            };
            return obj.ToString(Formatting.None);
        }

        private static bool MatchesMonster(EnemyListRow r, string q)
        {
            if (r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (r.Code.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (r.Id.ToString(CultureInfo.InvariantCulture).Contains(q)) return true;
            for (int i = 0; i < r.Battles.Count; i++)
                if (r.Battles[i].FieldName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static EnemyBattleRef ParseBattleRef(JObject bo) => new EnemyBattleRef
        {
            Field = bo.Value<int?>("field") ?? 0,
            Group = bo.Value<int?>("group") ?? 0,
            Formation = bo.Value<int?>("formation") ?? 0,
            Map = bo.Value<int?>("map") ?? 0,
            FieldName = bo.Value<string>("field_name") ?? "",
            File = bo.Value<string>("file") ?? "",
        };
    }
}
