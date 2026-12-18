// FFXU (lane B510, voice-line-missing): the voice-cue log.
#nullable enable
using System;
using System.Globalization;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Diagnostics (<c>--voice-log</c>): the voice cues of a run, one line each in the player log, so that a line
    /// which is missing, late or cut can be followed from the script's cue to the sound. Each line has the game's
    /// update, its event frame and the story flag, then one of:
    /// <list type="bullet">
    /// <item><c>read id</c>, <c>start</c>, <c>volume</c>, <c>stop</c>: the voice command the script queued
    /// (<see cref="Observe"/>, from the core's audio events), with the line's id and the line shown then;</item>
    /// <item><c>show</c>: the speech windows' text changed (<see cref="Shown"/>).</item>
    /// </list>
    /// Each line ends with <c>mix=</c>, the RMS of the game's mix as Unity pulled it since the previous line
    /// (<see cref="Level"/>): a line whose cue was started but never reached the mix reads 0.
    /// What the sound side did with a cue is logged by the native notes the same flag switches on
    /// (<see cref="GameSettings.VoiceLogEnv"/>): every queued command, and the FMOD thread's read and start of each
    /// line with the event's state. Off, nothing runs.
    /// </summary>
    internal static class VoiceLog
    {
        private static bool? _on;

        /// <summary>Whether this run logs its voice cues (<c>--voice-log</c>).</summary>
        internal static bool On
        {
            get
            {
                if (_on.HasValue) return _on.Value;
                _on = GameSettings.Flag("voice-log");
                if (_on.Value) GameAudio.Meter = true; // each line says how loud the mix was (Level)
                return _on.Value;
            }
        }

        /// <summary>The audio events' voice kind (<c>media.rs</c> <c>VOICE</c>).</summary>
        internal const int VoiceKind = 2;

        /// <summary>Tests: forget the flag (the next read asks the command line again).</summary>
        internal static void Reset() => _on = null;

        private static string _shown = "";

        /// <summary>
        /// One voice event of the core's audio stream: <paramref name="words"/> holds 8 per event (kind, action,
        /// command, id, three arguments, replaced). Called once per game update with the events since the last one,
        /// at <paramref name="update"/> (the snapshot's update number).
        /// </summary>
        internal static void Observe(int[] words, long update)
        {
            if (!On) return;
            Snapshot? snap = GameHost.Instance?.View.Current;
            for (int i = 0; i + 7 < words.Length; i += 8)
            {
                if (words[i] != VoiceKind) continue;
                string? what = Describe(words, i);
                if (what == null) continue;
                Note(snap, update, what + " | shown: " + Speech(snap));
            }
        }

        /// <summary>
        /// The event at <paramref name="words"/>[<paramref name="i"/>..] as the log names it, null when it is not a
        /// voice event. The commands are FMOD's queue numbers (<c>ffx-sound</c>'s <c>ffxfmod.rs</c>): <c>0x10</c>
        /// reads a line (<c>iVoiceRead</c>), <c>0x0f</c> starts it (<c>iVoiceStart</c>: pan, volume),
        /// <c>0x0e</c>/<c>0x0d</c> set its volume (at once, or over frames), <c>0x0a</c> stops it.
        /// </summary>
        internal static string? Describe(int[] words, int i)
        {
            if (i < 0 || i + 7 >= words.Length || words[i] != VoiceKind) return null;
            int command = words[i + 2];
            string id = Hex(words[i + 3]);
            switch (command)
            {
                case 0x10: return "read id=" + id;
                case 0x0f: return "start id=" + id + " pan=" + words[i + 4].ToString(CultureInfo.InvariantCulture)
                    + " vol=" + words[i + 5].ToString(CultureInfo.InvariantCulture);
                case 0x0e: return "volume id=" + id + " " + words[i + 4].ToString(CultureInfo.InvariantCulture);
                case 0x0d: return "volume id=" + id + " " + words[i + 5].ToString(CultureInfo.InvariantCulture)
                    + " over " + words[i + 4].ToString(CultureInfo.InvariantCulture) + " frames";
                case 0x0a: return "stop id=" + id;
            }
            return "command 0x" + command.ToString("x2", CultureInfo.InvariantCulture) + " id=" + id + " ("
                + words[i + 4].ToString(CultureInfo.InvariantCulture) + ", "
                + words[i + 5].ToString(CultureInfo.InvariantCulture) + ", "
                + words[i + 6].ToString(CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>
        /// Logs the speech shown when it changes: each open window's speaker and line (<see cref="Speech"/>), and the
        /// windows' states (<see cref="States"/>), as the game draws them (<c>""</c> once they are gone).
        /// </summary>
        internal static void Shown(Snapshot? snap)
        {
            if (!On || snap == null) return;
            string speech = Speech(snap) + States(snap);
            if (speech == _shown) return;
            _shown = speech;
            Note(snap, snap.Update, "show: " + speech);
        }

        /// <summary>
        /// The speech windows' text, as <c>window: speaker | line</c> joined by <c> | </c>, for every window the game
        /// has open, empty when none is (<see cref="Line"/>); the game's text markup is removed.
        /// </summary>
        internal static string Speech(Snapshot? snap)
        {
            if (snap == null) return "";
            UI.UiText? text = UI.Ui.Instance?.GameText;
            var lines = new System.Text.StringBuilder();
            foreach (var m in snap.Messages)
            {
                if (m.State == 0) continue; // closed
                if (lines.Length > 0) lines.Append(" | ");
                lines.Append(m.Window).Append(": ").Append(Line(text != null ? text.Message(snap, m) : ""));
            }
            return lines.ToString();
        }

        /// <summary>
        /// One window's text for the log: the speaker named before the game's speaker mark
        /// (<see cref="UI.MessageView.SpeakerMark"/>; without the mark, the first line) and the first page of the
        /// line under it, its line breaks as <c> / </c>, 200 characters at most.
        /// </summary>
        internal static string Line(string decoded)
        {
            const string mark = UI.MessageView.SpeakerMark;
            int at = decoded.IndexOf(mark, StringComparison.Ordinal);
            string head, body;
            if (at >= 0)
            {
                head = decoded.Substring(0, at);
                body = decoded.Substring(at + mark.Length);
            }
            else
            {
                int nl = decoded.IndexOf('\n');
                head = nl >= 0 ? decoded.Substring(0, nl) : "";
                body = nl >= 0 ? decoded.Substring(nl + 1) : decoded;
            }
            // The page break is cut before the other markup goes: MessageView.Clean drops it with the rest.
            int page = body.IndexOf(PageBreak, StringComparison.Ordinal);
            if (page >= 0) body = body.Substring(0, page);
            string name = FirstLine(UI.MessageView.Clean(head));
            string line = UI.MessageView.Clean(body).Replace("\r", "").Replace('\n', ' ');
            line = line.Trim();
            if (line.Length > 200) line = line.Substring(0, 200);
            return name.Length == 0 ? line : name + " | " + line;
        }

        /// <summary>The windows' states as the snapshot has them (<c> st 0=2 1=0</c>), for the "shown" lines.</summary>
        internal static string States(Snapshot? snap)
        {
            if (snap == null) return "";
            var s = new System.Text.StringBuilder(" st");
            foreach (var m in snap.Messages) s.Append(' ').Append(m.Window).Append('=').Append(m.State);
            return s.ToString();
        }

        /// <summary>The game's page break in a window's text (<c>MessageView.PageBreak</c>); a page's text ends with it
        /// when another page follows.</summary>
        private const string PageBreak = "{01}";

        /// <summary>
        /// The first line of a window's text: up to its first line break or page break, without the other markup
        /// codes, 160 characters at most.
        /// </summary>
        internal static string FirstLine(string text)
        {
            int end = text.IndexOfAny(new[] { '\n', '\r' });
            if (end < 0) end = text.Length;
            string line = text.Substring(0, end).Trim();
            int page = line.IndexOf(PageBreak, StringComparison.Ordinal);
            if (page >= 0) line = line.Substring(0, page).TrimEnd();
            return line.Length <= 160 ? line : line.Substring(0, 160);
        }

        /// <summary>The log line's head: the update, the event frame and the story flag.</summary>
        internal static string Head(Snapshot? snap, long update) => "u" + update.ToString(CultureInfo.InvariantCulture)
            + (snap == null ? "" : " ev" + snap.World.EventFrame.ToString(CultureInfo.InvariantCulture)
                + " story" + snap.World.Story.ToString(CultureInfo.InvariantCulture)
                + " t" + snap.GameTime.ToString("F2", CultureInfo.InvariantCulture)
                + " a" + (GameHost.Instance?.AudioFrames ?? 0).ToString(CultureInfo.InvariantCulture));

        internal static string Hex(int id) => "0x" + unchecked((uint)id).ToString("x8", CultureInfo.InvariantCulture);

        /// <summary>
        /// <c>mix=</c> and the RMS of the game's mix as it was pulled (<see cref="GameAudio.MeterRms"/>) since the
        /// previous line, which a cue's closing line makes the level of its whole span; empty without the meter.
        /// </summary>
        internal static string Level()
        {
            if (!GameAudio.Meter) return "";
            return Level(GameAudio.MeterRms, reset: true);
        }

        /// <summary>The <see cref="Level"/> of a reading (<paramref name="reset"/> hands the meter back empty).</summary>
        internal static string Level(float rms, bool reset)
        {
            if (reset) GameAudio.MeterReset();
            return " mix=" + (rms < 0 ? 0 : rms).ToString("F4", CultureInfo.InvariantCulture);
        }

        private static void Note(Snapshot? snap, long update, string what) =>
            Debug.Log("ffx voice: " + Head(snap, update) + " " + what + Level());
    }
}
