using System;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class BootSelfTest
    {
        private readonly bool _devsave;
        private readonly SelfTestProgress _stall = new("Boot");
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + 30;
        private double _sampleAt;
        private uint _firstUpdate;
        private long _firstAudio;
        private bool _sampling, _done;

        public BootSelfTest(bool devsave) => _devsave = devsave;

        public void Tick(GameHost host)
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _deadline) { Finish(false, _devsave ? "Besaid beach was not reached within 30 s" : "no advancing snapshots within 30 s"); return; }
            if (host.View.Current is not { } snapshot) return;
            string stallStep = _devsave ? "boot devsave" : _sampling ? "boot sampling" : "boot snapshots";
            bool stalled = _devsave
                ? _stall.Check(now, stallStep, snapshot.Update, 30, "developer save 7 on Besaid beach")
                : _stall.Check(now, stallStep, snapshot.Update, "advancing snapshots and audio");
            if (stalled) { Finish(false, _stall.Message); return; }
            if (_devsave)
            {
                string level = snapshot.World.Level;
                if (level.StartsWith("bsil", StringComparison.Ordinal) || level.Contains("/bsil/"))
                    Finish(true, $"developer save 7, map={snapshot.World.Map} level={level}");
                return;
            }
            if (!_sampling)
            {
                _sampling = true;
                _sampleAt = now;
                _firstUpdate = snapshot.Update;
                _firstAudio = host.AudioFrames;
                return;
            }
            if (now - _sampleAt < 5) return;
            double rate = (snapshot.Update - (double)_firstUpdate) / (now - _sampleAt);
            long pulled = host.AudioFrames - _firstAudio;
            Finish(rate >= 25 && rate <= 35 && pulled > 0,
                FormattableString.Invariant($"{rate:F2} updates/s, {pulled} audio frames pulled, update={snapshot.Update}"));
        }

        /// <summary>gd-ffx's verdict line (<c>ffx selftest: PASS (note)</c> or <c>FAIL</c>), which the oracle's and sweep's scripts grep.</summary>
        public void Finish(bool ok, string why)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} ({(_devsave ? "selftest-devsave" : "selftest")}: {why})";
            if (ok) Debug.Log(line);
            else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
