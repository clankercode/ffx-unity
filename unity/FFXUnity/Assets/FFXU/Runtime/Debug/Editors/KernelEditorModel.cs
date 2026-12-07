// FFXU (lane B138, kernel-text-editor): the kernel tables window's state: the table list in
// groups, a table's rows with search, and the open record (the shared EditorRecord), parsed from
// the native kernel_editor answers.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    public sealed class KernelTableInfo
    {
        public string Group = "";
        public string Table = "";
        public string Title = "";
        public string About = "";
        public string Path = "";
        public int Records;
        public bool Shared;
        public bool Modified;
    }

    public sealed class KernelRow
    {
        public long Id;
        public string Label = "";
        public string Detail = "";
        public bool Modified;
        /// <summary>Every string of the record, for search.</summary>
        public string Search = "";
    }

    /// <summary>A kernel table record: the shared record plus its table, id and label.</summary>
    public sealed class KernelRecord : EditorRecord
    {
        public string Table = "";
        public long Id;
        public string Label = "";
        public string Path = "";
        public bool RequiresRestart = true;
    }

    public sealed class KernelEditorState
    {
        public string ModId = "ffxu-editor";
        public int ModFileCount;
        public string RestartNote = "";
        public List<KernelTableInfo> Tables = new List<KernelTableInfo>();
        public string CurrentTable = "";
        public List<KernelRow> Rows = new List<KernelRow>();
        public string Search = "";
        public bool OnlyModified;
        public bool Advanced;
        public KernelRecord? Current;

        public void LoadTablesJson(string json)
        {
            Tables.Clear();
            var root = JObject.Parse(json);
            ModId = root.Value<string>("mod_id") ?? "ffxu-editor";
            ModFileCount = root.Value<int?>("mod_files") ?? 0;
            RestartNote = root.Value<string>("restart_note") ?? "";
            if (root["groups"] is not JArray groups) return;
            foreach (var g in groups)
            {
                if (g is not JObject go || go["tables"] is not JArray tables) continue;
                string group = go.Value<string>("group") ?? "";
                foreach (var t in tables)
                {
                    if (t is not JObject to) continue;
                    Tables.Add(new KernelTableInfo
                    {
                        Group = group,
                        Table = to.Value<string>("table") ?? "",
                        Title = to.Value<string>("title") ?? "",
                        About = to.Value<string>("about") ?? "",
                        Path = to.Value<string>("path") ?? "",
                        Records = to.Value<int?>("records") ?? 0,
                        Shared = to.Value<bool?>("shared") ?? false,
                        Modified = to.Value<bool?>("modified") ?? false,
                    });
                }
            }
        }

        public KernelTableInfo? Table(string table)
        {
            for (int i = 0; i < Tables.Count; i++)
                if (Tables[i].Table == table) return Tables[i];
            return null;
        }

        public void LoadRowsJson(string json)
        {
            Rows.Clear();
            var root = JObject.Parse(json);
            CurrentTable = root.Value<string>("table") ?? CurrentTable;
            if (root["rows"] is not JArray rows) return;
            foreach (var r in rows)
            {
                if (r is not JObject ro) continue;
                Rows.Add(new KernelRow
                {
                    Id = ro.Value<long?>("id") ?? 0,
                    Label = ro.Value<string>("label") ?? "",
                    Detail = ro.Value<string>("detail") ?? "",
                    Modified = ro.Value<bool?>("modified") ?? false,
                    Search = ro.Value<string>("search") ?? "",
                });
            }
        }

        public KernelRecord LoadRecordJson(string json)
        {
            var root = JObject.Parse(json);
            var rec = new KernelRecord
            {
                Table = root.Value<string>("table") ?? "",
                Id = root.Value<long?>("id") ?? 0,
                Label = root.Value<string>("label") ?? "",
                Path = root.Value<string>("path") ?? "",
                RequiresRestart = root.Value<bool?>("requires_restart") ?? true,
            };
            rec.ReadShared(root);
            Current = rec;
            return rec;
        }

        /// <summary>Rows matching the search (id, label, detail, or any string of the record) and the edited filter.</summary>
        public List<KernelRow> FilterRows()
        {
            string q = (Search ?? "").Trim();
            var result = new List<KernelRow>(Rows.Count);
            for (int i = 0; i < Rows.Count; i++)
            {
                var r = Rows[i];
                if (OnlyModified && !r.Modified) continue;
                if (q.Length > 0
                    && r.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && r.Detail.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && r.Search.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && r.Id.ToString(CultureInfo.InvariantCulture) != q)
                    continue;
                result.Add(r);
            }
            return result;
        }

        /// <summary>A kernel request (<c>kernel.record</c>, <c>kernel.revert</c>, <c>kernel.values</c> …) for
        /// <paramref name="table"/>'s record <paramref name="id"/> as JSON text; <paramref name="changesJson"/> adds the
        /// save's changes.</summary>
        public static string Request(string op, string table, long? id = null, string? changesJson = null)
        {
            var o = new JObject { ["op"] = op, ["table"] = table };
            if (id.HasValue) o["id"] = id.Value;
            if (changesJson != null) o["changes"] = JObject.Parse(changesJson);
            return o.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>A whole number field of a <c>kernel.values</c> answer.</summary>
        public static long ValueOf(string valuesJson, string key) => JObject.Parse(valuesJson).Value<long?>(key) ?? -1;

        /// <summary>The field groups of the open record, in order ("All" first).</summary>
        public List<string> FieldGroups()
        {
            var list = new List<string> { "All" };
            if (Current == null) return list;
            foreach (var f in Current.Fields)
                if (!list.Contains(f.Group)) list.Add(f.Group);
            return list;
        }
    }
}
