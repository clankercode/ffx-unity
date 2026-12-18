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
    /// </summary>
    public static class RequestAnswers
    {
        private static readonly List<Action<string[]>> Listeners = new List<Action<string[]>>();
        private static int _frame = int.MinValue;
        private static bool _handing;

        /// <summary>Whether anyone waits for answers: only then is the queue worth reading.</summary>
        public static bool Wanted => Listeners.Count > 0;

        public static void Add(Action<string[]> listener)
        {
            // A listener of a destroyed Unity object (an editor play without a domain reload) is dropped.
            Listeners.RemoveAll(l => l.Target is UnityEngine.Object u && !u);
            if (!Listeners.Contains(listener)) Listeners.Add(listener);
        }

        public static void Remove(Action<string[]> listener) => Listeners.Remove(listener);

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
                    if (!Listeners.Contains(listener)) continue; // one that left while the batch was handed out
                    try { listener(answers); }
                    catch (Exception e) { Debug.LogException(e); }
                }
            }
            finally { _handing = false; }
            return answers;
        }
    }
}
