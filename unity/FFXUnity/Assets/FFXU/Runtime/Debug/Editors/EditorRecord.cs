// FFXU (lane B138, kernel-text-editor): the record model every in-game editor shares (Enemies,
// Kernel tables): values, the archive's originals, a draft of unsaved edits, the fields that say
// how to edit each key, and the named options for references, parsed from the shared backend's
// record JSON (native editor_mod::record_json).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>One field of a record: how it is shown and edited (<see cref="Kind"/>: int, text, textarea, ref,
    /// choice, elem_mask, hex), its game meaning, and whether an edit waits for a restart.</summary>
    public sealed class EditorField
    {
        public string Key = "";
        public string Label = "";
        public string Doc = "";
        public string Group = "";
        public string Kind = "int";
        /// <summary>For <c>ref</c> fields: the option list in <see cref="EditorRecord.Options"/>.</summary>
        public string Ref = "";
        public long Min;
        public long Max = 255;
        public bool RequiresRestart;
        public bool Advanced;
        public bool ReadOnly;
        /// <summary>For <c>choice</c> fields: (value, label).</summary>
        public List<EditorOption> Choices = new List<EditorOption>();
    }

    /// <summary>A named value for a reference or choice.</summary>
    public sealed class EditorOption
    {
        public long Value;
        public string Label = "";
    }

    /// <summary>The record every editor window shows and edits: current values, the archive's originals, unsaved
    /// edits, fields and options. Pure: no Unity or native calls, so EditMode tests drive it directly.</summary>
    public class EditorRecord
    {
        public bool Modified;
        public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.Ordinal);
        public Dictionary<string, object> Originals = new Dictionary<string, object>(StringComparer.Ordinal);
        public Dictionary<string, object> Draft = new Dictionary<string, object>(StringComparer.Ordinal);
        public List<EditorField> Fields = new List<EditorField>();
        public Dictionary<string, List<EditorOption>> Options = new Dictionary<string, List<EditorOption>>(StringComparer.Ordinal);

        public bool IsDirty => Draft.Count > 0;

        public object GetCurrent(string key)
        {
            if (Draft.TryGetValue(key, out var d)) return d;
            return Values.TryGetValue(key, out var v) ? v : 0L;
        }

        public object GetOriginal(string key) => Originals.TryGetValue(key, out var v) ? v : 0L;
        public long GetLong(string key) => ToLong(GetCurrent(key));
        public long GetOriginalLong(string key) => ToLong(GetOriginal(key));
        public string GetString(string key) => GetCurrent(key)?.ToString() ?? "";
        public string GetOriginalString(string key) => GetOriginal(key)?.ToString() ?? "";
        public bool IsDrafted(string key) => Draft.ContainsKey(key);
        public bool IsChangedFromOriginal(string key) => !ValuesEqual(GetCurrent(key), GetOriginal(key));

        /// <summary>Keeps <paramref name="value"/> as an unsaved edit, or drops the edit when it equals the saved value.</summary>
        public void SetDraft(string key, object value)
        {
            if (Values.TryGetValue(key, out var saved) && ValuesEqual(saved, value)) Draft.Remove(key);
            else Draft[key] = value;
        }

        public void RevertFieldToOriginal(string key)
        {
            if (Originals.TryGetValue(key, out var orig)) SetDraft(key, orig);
        }

        public void DiscardDraft() => Draft.Clear();

        /// <summary>The unsaved edits as the backend's <c>changes</c> object (<c>{key: value}</c>).</summary>
        public string BuildSaveChangesJson()
        {
            var obj = new JObject();
            foreach (var kv in Draft)
                obj[kv.Key] = kv.Value is string s ? new JValue(s) : new JValue(ToLong(kv.Value));
            return obj.ToString(Formatting.None);
        }

        public List<EditorOption> OptionsFor(EditorField f)
        {
            if (f.Kind == "choice") return f.Choices;
            return Options.TryGetValue(f.Ref, out var list) ? list : new List<EditorOption>();
        }

        /// <summary>A value as the window shows it: a reference or choice by name, element bits by element, text
        /// as is, a number in decimal.</summary>
        public string FormatValue(EditorField field, object value)
        {
            if (field.Kind == "text" || field.Kind == "textarea" || field.Kind == "hex") return value?.ToString() ?? "";
            long n = ToLong(value);
            if (field.Kind == "elem_mask") return FormatElementMask((int)n);
            if (field.Kind == "ref" || field.Kind == "choice")
            {
                var list = OptionsFor(field);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Value == n) return list[i].Label;
                return n == 0 ? "(none)" : $"0x{n:x4}";
            }
            return n.ToString(CultureInfo.InvariantCulture);
        }

        public static readonly string[] ElementNames = { "Fire", "Ice", "Lightning", "Water", "Holy" };
        public static readonly int[] ElementBits = { 0x01, 0x02, 0x04, 0x08, 0x10 };

        public static string FormatElementMask(int mask)
        {
            if ((mask & 0x1f) == 0) return "(none)";
            var parts = new List<string>(5);
            for (int i = 0; i < ElementBits.Length; i++)
                if ((mask & ElementBits[i]) != 0) parts.Add(ElementNames[i]);
            return string.Join(", ", parts);
        }

        public static long ToLong(object? value)
        {
            if (value == null) return 0;
            if (value is long l) return l;
            if (value is int i) return i;
            if (value is ulong ul) return unchecked((long)ul);
            if (value is double d) return (long)d;
            return long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        }

        public static bool ValuesEqual(object? a, object? b)
        {
            if (a is string sa && b is string sb) return string.Equals(sa, sb, StringComparison.Ordinal);
            if (a is string || b is string) return string.Equals(a?.ToString(), b?.ToString(), StringComparison.Ordinal);
            return ToLong(a) == ToLong(b);
        }

        /// <summary>Reads the shared part of a record answer (<c>modified</c>, <c>values</c>, <c>originals</c>,
        /// <c>fields</c>, <c>options</c>) into this record; the editor reads its own members after.</summary>
        public void ReadShared(JObject root)
        {
            Modified = root.Value<bool?>("modified") ?? false;
            ReadValueMap(root["values"] as JObject, Values);
            ReadValueMap(root["originals"] as JObject, Originals);
            Draft.Clear();
            Fields.Clear();
            if (root["fields"] is JArray fields)
                foreach (var f in fields)
                    if (f is JObject fo) Fields.Add(ParseField(fo));
            Options.Clear();
            if (root["options"] is JObject opts)
                foreach (var p in opts.Properties())
                    Options[p.Name] = ParseOptions(p.Value as JArray);
        }

        public static EditorField ParseField(JObject fo)
        {
            var f = new EditorField
            {
                Key = fo.Value<string>("key") ?? "",
                Label = fo.Value<string>("label") ?? "",
                Doc = fo.Value<string>("doc") ?? "",
                Group = fo.Value<string>("group") ?? "",
                Kind = fo.Value<string>("kind") ?? "int",
                Ref = fo.Value<string>("ref") ?? "",
                Min = fo.Value<long?>("min") ?? 0,
                Max = fo.Value<long?>("max") ?? 255,
                RequiresRestart = fo.Value<bool?>("requires_restart") ?? false,
                Advanced = fo.Value<bool?>("advanced") ?? false,
                ReadOnly = fo.Value<bool?>("read_only") ?? false,
            };
            if (fo["choices"] is JArray choices)
                foreach (var c in choices)
                    if (c is JArray pair && pair.Count >= 2)
                        f.Choices.Add(new EditorOption { Value = pair[0].Value<long>(), Label = pair[1].Value<string>() ?? "" });
            return f;
        }

        public static List<EditorOption> ParseOptions(JArray? arr)
        {
            var list = new List<EditorOption>();
            if (arr == null) return list;
            foreach (var it in arr)
                if (it is JObject io)
                    list.Add(new EditorOption { Value = io.Value<long?>("value") ?? 0, Label = io.Value<string>("label") ?? "" });
            return list;
        }

        public static void ReadValueMap(JObject? src, Dictionary<string, object> dst)
        {
            dst.Clear();
            if (src == null) return;
            foreach (var prop in src.Properties())
            {
                switch (prop.Value.Type)
                {
                    case JTokenType.String: dst[prop.Name] = prop.Value.Value<string>() ?? ""; break;
                    case JTokenType.Integer: dst[prop.Name] = prop.Value.Value<long>(); break;
                    case JTokenType.Float: dst[prop.Name] = (long)prop.Value.Value<double>(); break;
                    case JTokenType.Boolean: dst[prop.Name] = prop.Value.Value<bool>() ? 1L : 0L; break;
                }
            }
        }
    }
}
