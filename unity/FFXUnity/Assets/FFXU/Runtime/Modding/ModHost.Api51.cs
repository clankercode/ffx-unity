// FFXU (lane B524, auto-run-until): mod API 51 — `ffxu.loop`, a field auto-run circle one mod drives
// (`start([spec])`, `stop()`, `state()`), and the `loop_changed` event. The host owns the single run
// (which mod, which radius) and its gates; the driver (FieldLoopDriver, in FFXU.Modding) does the
// walking. A battle pauses a run, the battle results page included (lane B553: a battle's tail is
// never a cutscene, skipped or waited for alike), and it resumes after; losing player control pauses
// it too and ends it only after ~900 updates without control returning. A scripted scene (messages
// up: talk, a chest dialogue, a cutscene beat), a menu or a room change ends it at once. A pause and
// its resume are reported (loop_changed true,"paused"/"resumed", state().paused): a battle's at
// once, a lost control's once it lasts past 30 updates. Each pause, each change of what holds the
// run, each resume and each end is logged too (`ffx auto-run: paused (…)`, `still paused (…)`,
// `resumed …`, `ended (…)`), and an end the host or the driver decided gets the mod a toast naming
// the reason. Stopping because a Lua-side condition is met (or F4 went off) is the mod's own job,
// via stop() from its event handlers.
using System;
using MoonSharp.Interpreter;
using UnityEngine;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The smallest circle a mod may ask for (world units); smaller asks are raised to it.</summary>
        public const double MinLoopRadius = 20;
        /// <summary>The largest circle a mod may ask for (world units); larger asks are lowered to it.</summary>
        public const double MaxLoopRadius = 120;
        /// <summary>The circle when a mod gives no radius.</summary>
        public const double DefaultLoopRadius = 60;

        private string _loopOwner;
        private double _loopRadius;

        /// <summary>The mod id driving the field loop, or null when no loop runs.</summary>
        public string LoopOwner => _loopOwner;
        /// <summary>Whether some mod's field loop is running (a battle pauses it; it is still running).</summary>
        public bool LoopActive => _loopOwner != null;
        /// <summary>The asked-for radius of the running loop (world units), 0 while none runs.</summary>
        public double LoopRadius => _loopOwner != null ? _loopRadius : 0;
        /// <summary>Whether the running loop is paused (in battle, or control lost past the report debounce).</summary>
        public bool LoopPaused => _loopOwner != null && _loopPausedReported;
        private bool _loopPausedReported;

        private void Api51(Mod m, Table ffxu)
        {
            var loop = new Table(m.Script);
            loop.Set("start", DynValue.NewCallback((c, a) => LoopStart(m, a), "start"));
            loop.Set("stop", DynValue.NewCallback((c, a) => LoopStop(m), "stop"));
            loop.Set("state", DynValue.NewCallback((c, a) => LoopReadState(m), "state"));
            ffxu.Set("loop", ReadOnly(m, loop, "ffxu.loop"));
        }

        private DynValue LoopStart(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            if (_loopOwner != null && !string.Equals(_loopOwner, m.Id, StringComparison.Ordinal))
                return Answer(_loopOwner + " has the loop");
            var s = _state;
            if (s.Battle) return Answer("in battle");
            if (s.Menu || s.Paused || s.Movie) return Answer("a menu or cutscene is open");
            if (s.Results) return Answer("battle results are showing");
            if (s.Scripted) return Answer("in a cutscene");
            if (!s.Control || !s.HasLeader) return Answer("no player control");
            double radius = DefaultLoopRadius;
            if (a.Count > 0 && a[0].Type == DataType.Table)
            {
                var given = a[0].Table.Get("radius");
                if (given.Type == DataType.Number) radius = given.Number;
            }
            if (double.IsNaN(radius) || double.IsInfinity(radius)) radius = DefaultLoopRadius;
            if (radius < MinLoopRadius) radius = MinLoopRadius;
            if (radius > MaxLoopRadius) radius = MaxLoopRadius;
            string previous = _loopOwner;
            _loopOwner = m.Id;
            _loopRadius = radius;
            _loopNoControlSince = -1;
            _loopPausedReported = false;
            ForgetHold();
            if (previous == null) FireLoopChanged(true, "started");
            return DynValue.True;
        }

        private DynValue LoopStop(Mod m)
        {
            m.Budget.Charge(4);
            if (_loopOwner == null) return DynValue.True;
            if (!string.Equals(_loopOwner, m.Id, StringComparison.Ordinal))
                return Answer(_loopOwner + " has the loop");
            EndLoop("stopped");
            return DynValue.True;
        }

        private DynValue LoopReadState(Mod m)
        {
            m.Budget.Charge(2);
            var t = new Table(m.Script);
            t.Set("running", _loopOwner != null ? DynValue.True : DynValue.False);
            t.Set("owner", _loopOwner == null ? DynValue.Nil : DynValue.NewString(_loopOwner));
            t.Set("radius", DynValue.NewNumber(_loopOwner != null ? _loopRadius : 0));
            t.Set("paused", _loopOwner != null && _loopPausedReported ? DynValue.True : DynValue.False);
            return DynValue.NewTable(t);
        }

        /// <summary>The reason the last run ended ("" before any): the host's and the driver's words alike, "stopped"
        /// for a Stop press. For whoever asks after the fact (the self-test).</summary>
        public string LoopLastEnd { get; private set; } = "";

        /// <summary>Ends the run and tells every mod that handles it (only on a real transition).</summary>
        private void EndLoop(string why)
        {
            if (_loopOwner == null) return;
            string owner = _loopOwner;
            _loopOwner = null;
            _loopRadius = 0;
            _loopNoControlSince = -1;
            _loopPausedReported = false;
            ForgetHold();
            LoopLastEnd = why;
            FireLoopChanged(false, why);
            // Lane B553: an end is never silent — the owner's toast names the reason (its status line
            // follows from the loop_changed event). A plain Stop press needs no toast (the status says
            // so); every host- or driver-ended run gets one. Review: the host is every mod's, so the
            // toast is the host's own form (AnswerToast: the mod's name, then what happened, cut to the
            // feed's one row), not one bundled mod's window title. The row is one line, and what is too
            // wide for it is cut (FitToast: what matters more than who), so what it says is as short as
            // it can be and still say it: "auto-run: <why>". "auto-run stopped (<why>)" was wider than
            // the row leaves beside a mod's name for five of the eight reasons, and the reason was what
            // got cut ("auto-run stopped (no…"): an end that did not say why.
            if (!string.Equals(why, "stopped", StringComparison.Ordinal))
            {
                var m = Find(owner);
                if (m != null) AnswerToast(m, true, $"auto-run: {why}", null);
                Debug.Log($"ffx auto-run: ended ({why}) for {owner}");
            }
        }

        // A start/stop called from a mod's own handler is inside that mod's budgeted call; firing the
        // event there would reset its budget (Ask() Begins anew). Transitions are queued and drained
        // from PollLoop (once a frame, outside any mod call) or, in the tests, by the next Fire.
        private bool _loopEventPending;
        private bool _loopEventOn;
        private string _loopEventWhy;

        private void FireLoopChanged(bool on, string why)
        {
            _loopEventPending = true;
            _loopEventOn = on;
            _loopEventWhy = why;
        }

        /// <summary>Fires a queued <c>loop_changed</c>, when one is owed. Called each frame by PollLoop.</summary>
        private void DrainLoopEvent()
        {
            if (!_loopEventPending) return;
            _loopEventPending = false;
            Fire(ModEvent.LoopChanged, _loopEventOn ? DynValue.True : DynValue.False, DynValue.NewString(_loopEventWhy ?? ""), DynValue.Nil, 2);
        }

        /// <summary>
        /// Lane B524, each frame (ModRuntime.Tick, beside PollLeader): a run a menu, a cutscene, lost
        /// player control or a room change has made impossible ends here, whoever's it is. A battle only
        /// pauses it (the driver stops steering; the run resumes after). No-op while nothing runs.
        /// </summary>
        public void PollLoop()
        {
            DrainLoopEvent();
            if (_loopOwner == null) { _loopNoControlSince = -1; _loopPausedReported = false; return; }
            var s = _state;
            if (s.Battle || s.Results)
            {
                // A battle pauses the run (the driver keeps the ring), so it must not arm the
                // lost-control end; nor is a battle a flicker to debounce: report the pause now.
                // Lane B553: the results page is the battle's tail (its pages are message windows, so
                // Scripted is on with it): it pauses the same way and resumes after, never ends as a
                // cutscene — whatever the results-skip setting, skipped or waited-for alike. A battle
                // itself also raises messages on overdrive/level-up beats, so this branch is FIRST.
                _loopNoControlSince = -1;
                Hold(s.Battle ? BattleHold : ResultsHold, s.Update);
                if (!_loopPausedReported) { _loopPausedReported = true; FireLoopChanged(true, "paused"); DrainLoopEvent(); }
                return;
            }
            // A scripted scene is a deliberate beat, not a lost-control flicker: the driver already
            // holds its stick still while messages are up, and the run ends here at once (the brief's
            // rule), so no label can read "Running" through a cutscene.
            if (s.Scripted) { EndLoop("cutscene"); DrainLoopEvent(); return; }
            if (s.Menu || s.Movie) { EndLoop("menu"); DrainLoopEvent(); return; }
            if (!s.Control || !s.HasLeader)
            {
                // Any other loss of control pauses the run (the driver stops steering); it ends the
                // run only once the loss has lasted the grace below. The pause is reported (once)
                // after a short debounce, so a trigger-zone flicker never flaps the label.
                if (_loopNoControlSince < 0 || s.Update < _loopNoControlSince) _loopNoControlSince = s.Update;
                long lost = s.Update - _loopNoControlSince;
                if (lost > NoControlGraceUpdates) { EndLoop("no player control"); DrainLoopEvent(); return; }
                if (lost > PausedReportUpdates && !_loopPausedReported)
                {
                    _loopPausedReported = true; FireLoopChanged(true, "paused"); DrainLoopEvent();
                    Hold(NoControlHold, _loopNoControlSince);
                }
                return;
            }
            _loopNoControlSince = -1;
            if (_loopPausedReported)
            {
                _loopPausedReported = false; FireLoopChanged(true, "resumed"); DrainLoopEvent();
            }
            Release();
        }

        // Lane B553 review: the log of a run's pauses (the brief: "Log each pause/resume/end with its reason").
        // One line when something first holds the run, one when what holds it changes (a battle, then its
        // results page), one when it runs again, naming the first hold and how long the stretch lasted. A loss
        // of control shorter than the report debounce never logs: it pauses the steering silently, as before.
        // The strings are built on those edges only; a poll that changes nothing allocates nothing.
        private const string BattleHold = "battle", ResultsHold = "results", NoControlHold = "no player control";
        private string _loopHold;             // what holds the run this poll ("battle", "results", "no player control"); null while it runs
        private string _loopHoldFirst;        // the first hold of this stretch
        private long _loopHoldFirstSince = -1; // the update it began

        private void Hold(string why, long since)
        {
            if (_loopHoldFirst == null)
            {
                _loopHoldFirst = why;
                _loopHoldFirstSince = since;
                Debug.Log($"ffx auto-run: paused ({why}) update={since}");
            }
            else if (!string.Equals(_loopHold, why, StringComparison.Ordinal))
                Debug.Log($"ffx auto-run: still paused ({why}) update={since}");
            _loopHold = why;
        }

        private void Release()
        {
            if (_loopHoldFirst != null)
                Debug.Log($"ffx auto-run: resumed update={_state.Update} (after {_loopHoldFirst}, {_state.Update - _loopHoldFirstSince} updates)");
            ForgetHold();
        }

        private void ForgetHold()
        {
            _loopHold = null;
            _loopHoldFirst = null;
            _loopHoldFirstSince = -1;
        }

        // Grace on a lost-control end, in game updates (~30 s at 30 updates a second): crossing a
        // trigger zone that pauses the leader for a scripted beat (the game drops player control and
        // the leader itself for a few seconds, then hands both back) must not kill a run — it pauses
        // it, and the run resumes when control returns. A menu or movie is a deliberate open, not a
        // beat, so it still ends the run at once (above).
        private const int NoControlGraceUpdates = 900;
        // A lost-control pause is told to mods (and the window) once it outlasts this many updates:
        // shorter flickers pause the steering silently and resume without a flap.
        private const int PausedReportUpdates = 30;
        private long _loopNoControlSince = -1;

        /// <summary>A room change ends any run (the circle was planned for the old room's walk mesh).</summary>
        public void LoopRoomChanged()
        {
            EndLoop("room change");
        }

        /// <summary>
        /// The field driver (FieldLoopDriver) ends a run it cannot walk: no safe circle here, stuck, or
        /// the player took the stick back. Only the run it is driving, and only once.
        /// </summary>
        public void LoopDriverStopped(string why)
        {
            EndLoop(why);
        }

        /// <summary>
        /// Fires a loop transition owed from a mod's own load chunk (Load() ends with the same drain): a
        /// start/stop during a load queues its loop_changed, which no PollLoop or later Fire may ever come
        /// for if the mod only ran at load. Lane B524's test (a watcher that starts and stops while loading)
        /// needs the event to land before load returns.
        /// </summary>
        public void DrainLoopEventAfterLoad()
        {
            DrainLoopEvent();
        }

        /// <summary>Stops a mod at test time (its handlers and windows go, as on a reload).</summary>
        public void StopModForTest(string id)
        {
            var m = Find(id);
            if (m == null) return;
            Stop(m);
            _mods.Remove(m);
            Version++;
        }

        private void StopApi51(Mod m)
        {
            if (string.Equals(_loopOwner, m.Id, StringComparison.Ordinal))
            {
                _loopOwner = null;
                _loopRadius = 0;
                _loopNoControlSince = -1;
                _loopPausedReported = false;
                ForgetHold();
            }
        }
    }
}
