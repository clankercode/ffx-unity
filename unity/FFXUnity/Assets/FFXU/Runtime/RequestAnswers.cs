// FFXU (lane B545): the one drain of the game's request answers. Lane B456's rule (the answer queue empties
// when read) made shared: callers listen instead of each reading the queue for itself.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The shared drain of the game's request answers (<c>FfxGame.RequestResults</c>). The native queue empties when
    /// read, so a caller that read it for itself took the answers another was waiting for: the <c>--battle-win</c>
    /// shortcut and the developer panel each drained it (and deferred to each other when both were up), as did the
    /// host's own read for a developer save. Here a frame's answers are read once and handed to every listener, each
    /// of which keeps what its own request asked for. Answers carry no request id: a listener knows its own by their
    /// kind. Call <see cref="Pump"/> once a frame while the caller waits for an answer; a caller that asks on its
    /// own schedule (a self-test's coroutine) reads with <see cref="Take"/>, which hands the batch to the listeners
    /// as well as back to it. Nothing else reads the queue: <c>BattleWinSharedAnswersTests</c> reads every source
    /// file for one that does.
    /// <para>Review B545: a refusal ("err ...") carries no request id either. A listener that names its kinds (see
    /// <see cref="ForKind"/>) is handed only its own answers, a refusal included when its text starts with one of
    /// them; one that named none gets the batch whole and classifies it itself.</para>
    /// </summary>
    public static class RequestAnswers
    {
        private sealed class Listener
        {
            public Action<string[]> Call;
            public string[] Kinds;
        }

        private static readonly List<Listener> Listeners = new List<Listener>();
        private static int _frame = int.MinValue;
        private static bool _handing;

        /// <summary>Whether anyone waits for answers: only then is the queue worth reading.</summary>
        public static bool Wanted => Listeners.Count > 0;

        /// <summary>Registers <paramref name="listener"/> for every answer (the host's request log, a debug panel):
        /// it classifies the batch itself. A refusal in it is never routed away from such a listener.</summary>
        public static void Add(Action<string[]> listener) => Add(listener, null);

        /// <summary>
        /// Registers <paramref name="listener"/> for the answers whose line starts with one of
        /// <paramref name="kinds"/> (review B545). A refusal's text after "err " is the request's own reason, so a
        /// listener of one kind takes a refusal only when its text starts with one of its kinds: a refused battle
        /// request is not taken as a failed warp, nor a failed warp as a failed save. The kind's success line and
        /// its refusal share the prefix ("battle win:" / "battle win refused:"; "battle leave:" / "battle leave
        /// refused:"; "map jump queued:" with the gate's own refusal texts).
        /// </summary>
        public static void Add(Action<string[]> listener, string[] kinds)
        {
            // A listener of a destroyed Unity object (an editor play without a domain reload) is dropped.
            Listeners.RemoveAll(
                l => l.Call.Target is UnityEngine.Object u && !u);
            if (Find(listener) >= 0) return;
            Listeners.Add(new Listener { Call = listener, Kinds = kinds });
        }

        private static int Find(Action<string[]> listener)
        {
            for (int i = 0; i < Listeners.Count; i++)
                if (Listeners[i].Call == listener) return i;
            return -1;
        }

        public static void Remove(Action<string[]> listener)
        {
            int at = Find(listener);
            if (at >= 0) Listeners.RemoveAt(at);
        }

        /// <summary>Whether <paramref name="answer"/> is a refusal ("err ...").</summary>
        public static bool IsRefusal(string answer) =>
            answer.StartsWith("err ", StringComparison.Ordinal);

        /// <summary>
        /// The answers of one kind out of a batch (review B545): a success line by its prefix, a refusal when its
        /// text after "err " starts with one of <paramref name="kinds"/>. A listener that named no kinds gets the
        /// batch whole, as before.
        /// </summary>
        public static string[] ForKind(string[] answers, params string[] kinds)
        {
            if (kinds == null || kinds.Length == 0) return answers;
            var own = new List<string>();
            foreach (string answer in answers)
                if (Owns(answer, kinds)) own.Add(answer);
            return own.ToArray();
        }

        private static bool Owns(string answer, string[] kinds)
        {
            string text = IsRefusal(answer) ? answer.Substring(4) : answer;
            foreach (string kind in kinds)
                if (text.StartsWith(kind, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Forgets every listener (a test).</summary>
        public static void Clear()
        {
            Listeners.Clear();
            _frame = int.MinValue;
        }

        /// <summary>
        /// Reads the queue through <paramref name="drain"/> once in the frame <paramref name="frame"/> (the first
        /// caller of a frame reads for all of them) and hands what came, in order, to every listener. Returns the
        /// answers read: none on a later call in the same frame, or with nobody listening. A listener that throws is
        /// logged, and the others still get the batch.
        /// </summary>
        public static string[] Pump(Func<string[]> drain, int frame)
        {
            if (_handing || Listeners.Count == 0 || frame == _frame) return Array.Empty<string>();
            _frame = frame;
            return Hand(drain());
        }

        /// <summary>
        /// Reads the queue now, whatever was read this frame, for a caller that asks on its own schedule and keeps
        /// no listener (a self-test's coroutine, which resumes after a frame's updates; the room graph before it
        /// queues a jump): what came goes to every listener and back to the caller, so nobody's answer is taken
        /// with it. With nobody listening it is the plain read.
        /// </summary>
        public static string[] Take(Func<string[]> drain) => Hand(drain());

        /// <summary>Hands a batch, in order, to every listener still registered and returns it: as it is when the
        /// queue was empty, or a listener asks while a batch is being handed out.</summary>
        private static string[] Hand(string[] answers)
        {
            answers ??= Array.Empty<string>();
            if (answers.Length == 0 || _handing) return answers;
            var listeners = Listeners.ToArray();
            _handing = true;
            try
            {
                foreach (var listener in listeners)
                {
                    if (Find(listener.Call) < 0) continue; // one that left while the batch was handed out
                    string[] batch = listener.Kinds == null ? answers : ForKind(answers, listener.Kinds);
                    if (batch.Length == 0) continue; // another kind's answers: not this listener's to settle on
                    try { listener.Call(batch); }
                    catch (Exception e) { Debug.LogException(e); }
                }
            }
            finally { _handing = false; }
            return answers;
        }
    }
}
