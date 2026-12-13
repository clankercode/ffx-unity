// FFXU (lane C1, shadow-harness): a message window's text, decoded by C0, against the text FFXU draws.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Game.Atel.Text;
using FFXU.Runtime.UI;

namespace FFXU.Shadow
{
    /// <summary>
    /// <c>message</c>: each time a message window shows new text, decodes the snapshot's bytes for it (the game's
    /// encoding, macros expanded) with C0's <see cref="Charset.Glyphs"/> in the game's language and compares the result
    /// with what FFXU draws (<c>ffxu_message_text</c> for the same update and window). <c>text</c> folds the opening
    /// double quote FFXU turns by context (U+201C) into the table's own (U+201D); <c>quotes</c> compares them exactly.
    /// The table and index are not in the snapshot (the window holds the expanded bytes): see docs/shadow.md.
    /// </summary>
    public sealed class MessageCheckpoint : IShadowCheckpoint
    {
        public const string Id = "message";
        private readonly Dictionary<byte, int> _seen = new();

        public string Name => Id;

        public bool Observe(ShadowContext c)
        {
            var s = c.Snapshot;
            bool any = false;
            foreach (var m in s.Messages)
            {
                if (m.Text.Length == 0) continue;
                int key = Key(m);
                if (_seen.TryGetValue(m.Window, out int old) && old == key) continue;
                _seen[m.Window] = key;
                any = true;
                c.Report.Ran(Id);
                string code = MessageView.LanguageCode(s.World.Language);
                var at = new ShadowSample(c.Update, Id, $"window {m.Window} lang {code}");
                if (GameLanguages.Parse(code) is not { } language)
                {
                    c.Report.MissingSample(at, "text", "unknown language " + code);
                    continue;
                }
                string? native = c.Native?.MessageText(s.Update, m.Window, code);
                if (native == null)
                {
                    c.Report.MissingSample(at, "text", "no native text for this update and window");
                    continue;
                }
                string cs;
                try { cs = c.Sources.Charset(language).Glyphs(m.Text); }
                catch (Exception e) { cs = e.GetType().Name + ": " + e.Message; }
                Compare(c.Report, at, cs, native);
            }
            return any;
        }

        public void Finish(ShadowContext c) { }

        public static void Compare(ShadowReport r, in ShadowSample at, string csharp, string native)
        {
            // Review of lane B274: the core marks a speaker's line with a code of its own (MessageView.SpeakerMark), which
            // is not in the game's bytes: it is no difference between the two decoders.
            native = native.Replace(MessageView.SpeakerMark, "");
            r.Compare(at, "text", FoldQuotes(csharp), FoldQuotes(native));
            r.Compare(at, "quotes", csharp, native);
        }

        /// <summary>The opening double quote as the table's closing one (FFXU turns U+201D by context, lane B16b).</summary>
        public static string FoldQuotes(string s) => s.Replace('“', '”');

        /// <summary>A window's text identity: its bytes' FNV-1a hash (a window that keeps its text is compared once).</summary>
        public static int Key(FFXU.Api.Message m)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (byte b in m.Text) h = (h ^ b) * 16777619;
                return h;
            }
        }
    }
}
