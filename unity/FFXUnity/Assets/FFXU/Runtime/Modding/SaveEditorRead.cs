// FFXU (lane B543, flakes-244): what the save-editor self-tests read, with "not yet" for a read that came back without an answer.
using System;
using System.Collections;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B543: a save-editor section as the self-tests read it. A read can come back without an answer (no game is
    /// loaded yet, the section is unknown, the native reader panicked, its answer kept growing or is not JSON): that is
    /// "not yet", never an empty object. Release 244's live check read <c>abilities:0</c> into an empty object right
    /// after its "forget" edit, walked the object's missing <c>tabs</c> and threw. A wait asks again (a null keeps its
    /// condition false) within its own bound, a direct read goes through <see cref="Reading"/>, and the FAIL line says
    /// what the reader answered through <see cref="Why"/>.
    /// </summary>
    internal static class SaveEditorRead
    {
        /// <summary>No rows: for a walk over a list of a section that is not read yet or has no such list.</summary>
        internal static readonly JArray None = new JArray();

        /// <summary>
        /// Waits until <paramref name="section"/> reads, for at most <paramref name="seconds"/>: the JSON is then handed
        /// to <paramref name="json"/>, which gets null when the read never came back (the FAIL line names it through
        /// <see cref="Why"/>). A direct read of a section goes through this: not yet is asked again, within a bound.
        /// </summary>
        public static IEnumerator Reading(GameHost host, string section, double seconds, Action<JObject> json) =>
            Reading(() => Section(host, section), () => Time.realtimeSinceStartupAsDouble, seconds, json);

        /// <summary>
        /// <see cref="Reading(GameHost, string, double, Action{JObject})"/> on a clock of its own. No Unity call: the
        /// EditMode tests step it directly.
        /// </summary>
        internal static IEnumerator Reading(Func<JObject> section, Func<double> now, double seconds, Action<JObject> json)
        {
            JObject got = section();
            double until = now() + seconds;
            while (got == null && now() < until)
            {
                yield return null;
                got = section();
            }
            json(got);
        }

        /// <summary>The section's JSON, or null while the read comes back without one (the reason is then <see cref="Why"/>).</summary>
        public static JObject Section(GameHost host, string section)
        {
            var game = host != null ? host.Game : null;
            if (game == null || !game.SaveEditorState(section, out string json)) return null;
            JObject parsed = Parsed(section, json, out string why);
            if (why != null) game.NoteStateRead(why);
            return parsed;
        }

        /// <summary>
        /// A section's JSON; null, with <paramref name="why"/> saying what was wrong with it, when there is none or it
        /// is not a JSON object.
        /// </summary>
        internal static JObject Parsed(string section, string json, out string why)
        {
            why = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                why = "save editor '" + section + "': the answer was empty";
                return null;
            }
            try
            {
                JObject parsed = JObject.Parse(json);
                if (parsed != null) return parsed;
                why = "save editor '" + section + "': the answer is JSON null";
            }
            catch (Exception e) when (e is JsonException || e is FormatException)
            {
                string head = json.Length > 80 ? json.Substring(0, 80) + "..." : json;
                why = "save editor '" + section + "': the answer is not JSON (" + e.Message + "): " + head;
            }
            return null;
        }

        /// <summary>
        /// The rows of a list in a section (<c>tabs</c>, <c>abilities</c>...): none while the read is not yet, and none
        /// when the list is missing.
        /// </summary>
        public static IEnumerable<JToken> Rows(JToken parent, string list)
        {
            var rows = parent != null ? parent[list] as JArray : null;
            return rows ?? None;
        }

        /// <summary>
        /// For a FAIL line: what the last read that came back without an answer answered; "" when the last read came
        /// back. A self-test adds it to its FAIL detail.
        /// </summary>
        public static string Why(GameHost host)
        {
            string why = host != null && host.Game != null ? host.Game.LastStateRead : null;
            return string.IsNullOrEmpty(why) ? "" : " [the last read came back without an answer: " + why + "]";
        }
    }
}
