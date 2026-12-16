#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B476 (menu-cursor-sound): collects a driver's taps per walk (each request starts one) and checks the rule:
    /// a walk FFXU makes of the game's cursor for one move of the player's has one sounding direction tap at most; its
    /// other direction taps are quiet.
    /// </summary>
    internal sealed class CursorSoundWalkRule
    {
        private int _sounding, _directionTaps, _longWalks, _worst;
        private readonly List<string> _walks = new List<string>();

        /// <summary>The driver was asked for a move: a walk begins.</summary>
        public void Begin()
        {
            Note();
        }

        /// <summary>The driver's next tap, with its quiet flag; returns the scan, to wrap an assertion in.</summary>
        public int Tap(int scan, bool quiet)
        {
            if (scan != 0 && CursorWalk.MovesCursor(scan))
            {
                _directionTaps++;
                if (!quiet) _sounding++;
            }
            return scan;
        }

        private void Note()
        {
            if (_directionTaps == 0) return;
            if (_directionTaps >= 2)
            {
                _longWalks++;
                _worst = System.Math.Max(_worst, _sounding);
            }
            _walks.Add("a walk of " + _directionTaps + " direction taps, " + _sounding + " sounding");
            _sounding = 0;
            _directionTaps = 0;
        }

        /// <summary>Every walk of two or more direction taps sounded at most once; there was one such walk.</summary>
        public void AssertOneCursorSoundPerWalk(string what)
        {
            Note();
            Assert.That(_longWalks, Is.GreaterThan(0), what + ": the scenario must walk several rows for one move");
            Assert.That(_worst, Is.LessThanOrEqualTo(1), what + ": one cursor sound per move, but got: " + string.Join("; ", _walks));
        }
    }
}
