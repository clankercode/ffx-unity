// FFXU (lane B138, kernel-text-editor): the text window's state: every message document (scenes,
// battles, menu, macro dictionary, kernel text), the open document's lines with the other
// languages beside them, unsaved line edits, and search hits across documents, parsed from the
// native text_editor answers.
#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    public sealed class TextDocInfo
    {
        public string Id = "";
        public string Kind = "";
        public string Label = "";
        public string Path = "";
        public int Lines;
        public string Preview = "";
        public string Applies = "";
        public bool Live;
        public bool ReadOnly;
        public bool Modified;
    }

    public sealed class TextLine
    {
        public string Key = "";
        /// <summary>Null for a message that falls back to the event's own table (no text of its own).</summary>
        public string? Text;
        public string? Original;
        public bool Modified;
        /// <summary>The other installed languages' text of the line, by language code.</summary>
        public Dictionary<string, string> Others = new Dictionary<string, string>(StringComparer.Ordinal);
        public bool Fallback;
        /// <summary>The readable form does not encode back to the same bytes: an edit changes more than it shows.</summary>
        public bool Lossy;
    }

    public sealed class TextDocument
    {
        public string Id = "";
        public string Kind = "";
        public string Label = "";
        public string Path = "";
        public string Language = "en";
        public List<string> Languages = new List<string>();
        public string Applies = "";
        public bool Live;
        public bool ReadOnly;
        public bool Modified;
        public List<TextLine> Lines = new List<TextLine>();
        /// <summary>Unsaved line edits: key → text.</summary>
        public Dictionary<string, string> Draft = new Dictionary<string, string>(StringComparer.Ordinal);

        public bool IsDirty => Draft.Count > 0;

        public TextLine? Line(string key)
        {
            for (int i = 0; i < Lines.Count; i++)
                if (Lines[i].Key == key) return Lines[i];
            return null;
        }

        public string Current(TextLine l) => Draft.TryGetValue(l.Key, out var d) ? d : l.Text ?? "";

        /// <summary>Keeps an edit, or drops it when it equals the saved text.</summary>
        public void SetDraft(string key, string text)
        {
            var l = Line(key);
            if (l == null || l.Fallback) return;
            if (string.Equals(l.Text ?? "", text, StringComparison.Ordinal)) Draft.Remove(key);
            else Draft[key] = text;
        }

        public void RevertLineToOriginal(string key)
        {
            var l = Line(key);
            if (l?.Original != null) SetDraft(key, l.Original);
        }

        public bool IsChangedFromOriginal(TextLine l) => !string.Equals(Current(l), l.Original ?? "", StringComparison.Ordinal);

        /// <summary>The save request's <c>changes</c>: <c>[{key, text}]</c>.</summary>
        public JArray BuildSaveChanges()
        {
            var arr = new JArray();
            foreach (var kv in Draft) arr.Add(new JObject { ["key"] = kv.Key, ["text"] = kv.Value });
            return arr;
        }

        /// <summary>The whole <c>text.save</c> request for this document's unsaved edits, as JSON text.</summary>
        public string BuildSaveRequestJson() =>
            new JObject { ["op"] = "text.save", ["id"] = Id, ["changes"] = BuildSaveChanges() }.ToString(Formatting.None);
    }

    public sealed class TextSearchHit
    {
        public string Document = "";
        public string Key = "";
        public string Text = "";
    }

    public sealed class TextEditorState
    {
        public static readonly string[] Kinds = { "All", "Scene", "Battle", "Menu", "Macro dictionary", "Kernel text" };

        public string ModId = "ffxu-editor";
        public int ModFileCount;
        public string Language = "en";
        public List<string> Languages = new List<string>();
        public List<TextDocInfo> Documents = new List<TextDocInfo>();
        public string DocFilter = "";
        public string KindFilter = "All";
        public bool OnlyModified;
        public TextDocument? Current;
        public string LineFilter = "";
        public List<TextSearchHit> Hits = new List<TextSearchHit>();
        public bool HitsMore;
        public string HitsQuery = "";

        public void LoadDocumentsJson(string json)
        {
            Documents.Clear();
            Languages.Clear();
            var root = JObject.Parse(json);
            ModId = root.Value<string>("mod_id") ?? "ffxu-editor";
            ModFileCount = root.Value<int?>("mod_files") ?? 0;
            Language = root.Value<string>("language") ?? "en";
            if (root["languages"] is JArray langs)
                foreach (var l in langs) Languages.Add(l.Value<string>() ?? "");
            if (root["documents"] is not JArray docs) return;
            foreach (var d in docs)
            {
                if (d is not JObject o) continue;
                Documents.Add(new TextDocInfo
                {
                    Id = o.Value<string>("id") ?? "",
                    Kind = o.Value<string>("kind") ?? "",
                    Label = o.Value<string>("label") ?? "",
                    Path = o.Value<string>("path") ?? "",
                    Lines = o.Value<int?>("lines") ?? 0,
                    Preview = o.Value<string>("preview") ?? "",
                    Applies = o.Value<string>("applies") ?? "",
                    Live = o.Value<bool?>("live") ?? false,
                    ReadOnly = o.Value<bool?>("read_only") ?? false,
                    Modified = o.Value<bool?>("modified") ?? false,
                });
            }
        }

        public TextDocument LoadDocumentJson(string json)
        {
            var root = JObject.Parse(json);
            var doc = new TextDocument
            {
                Id = root.Value<string>("id") ?? "",
                Kind = root.Value<string>("kind") ?? "",
                Label = root.Value<string>("label") ?? "",
                Path = root.Value<string>("path") ?? "",
                Language = root.Value<string>("language") ?? "en",
                Applies = root.Value<string>("applies") ?? "",
                Live = root.Value<bool?>("live") ?? false,
                ReadOnly = root.Value<bool?>("read_only") ?? false,
                Modified = root.Value<bool?>("modified") ?? false,
            };
            if (root["languages"] is JArray langs)
                foreach (var l in langs) doc.Languages.Add(l.Value<string>() ?? "");
            if (root["lines"] is JArray lines)
            {
                foreach (var t in lines)
                {
                    if (t is not JObject lo) continue;
                    var line = new TextLine
                    {
                        Key = lo.Value<string>("key") ?? "",
                        Text = lo["text"]?.Type == JTokenType.String ? lo.Value<string>("text") : null,
                        Original = lo["original"]?.Type == JTokenType.String ? lo.Value<string>("original") : null,
                        Modified = lo.Value<bool?>("modified") ?? false,
                        Fallback = lo.Value<bool?>("fallback") ?? false,
                        Lossy = lo.Value<bool?>("lossy") ?? false,
                    };
                    if (lo["others"] is JObject others)
                        foreach (var p in others.Properties())
                            line.Others[p.Name] = p.Value.Value<string>() ?? "";
                    doc.Lines.Add(line);
                }
            }
            Current = doc;
            return doc;
        }

        public void LoadSearchJson(string json)
        {
            Hits.Clear();
            var root = JObject.Parse(json);
            HitsQuery = root.Value<string>("query") ?? "";
            HitsMore = root.Value<bool?>("more") ?? false;
            if (root["hits"] is not JArray hits) return;
            foreach (var h in hits)
                if (h is JObject ho)
                    Hits.Add(new TextSearchHit
                    {
                        Document = ho.Value<string>("document") ?? "",
                        Key = ho.Value<string>("key") ?? "",
                        Text = ho.Value<string>("text") ?? "",
                    });
        }

        public List<TextDocInfo> FilterDocuments()
        {
            string q = (DocFilter ?? "").Trim();
            var result = new List<TextDocInfo>(Documents.Count);
            for (int i = 0; i < Documents.Count; i++)
            {
                var d = Documents[i];
                if (OnlyModified && !d.Modified) continue;
                if (KindFilter != "All" && d.Kind != KindFilter) continue;
                if (q.Length > 0
                    && d.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && d.Preview.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                result.Add(d);
            }
            return result;
        }

        /// <summary>The open document's lines matching the line filter (in any shown language), without fallback lines.</summary>
        public List<TextLine> FilterLines()
        {
            var result = new List<TextLine>();
            if (Current == null) return result;
            string q = (LineFilter ?? "").Trim();
            foreach (var l in Current.Lines)
            {
                if (l.Fallback) continue;
                if (q.Length > 0 && !LineMatches(Current, l, q)) continue;
                result.Add(l);
            }
            return result;
        }

        private static bool LineMatches(TextDocument doc, TextLine l, string q)
        {
            if (l.Key == q) return true;
            if (doc.Current(l).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var o in l.Others.Values)
                if (o.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static string SearchRequest(string query, int limit) =>
            new JObject { ["op"] = "text.search", ["query"] = query, ["limit"] = limit }.ToString(Formatting.None);

        /// <summary>A request with an <c>op</c> and string arguments (<c>id</c>, <c>key</c> …), as JSON text.</summary>
        public static string Request(string op, params (string Name, string Value)[] args)
        {
            var o = new JObject { ["op"] = op };
            foreach (var (name, value) in args) o[name] = value;
            return o.ToString(Formatting.None);
        }

        /// <summary>The <c>text</c> of a <c>text.line</c> answer (null when the line has none).</summary>
        public static string? LineText(string json) =>
            JObject.Parse(json)["text"] is { Type: JTokenType.String } t ? t.Value<string>() : null;
    }
}
