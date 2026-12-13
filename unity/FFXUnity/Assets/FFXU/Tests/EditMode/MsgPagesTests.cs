// FFXU (lane B307, voice-hold-scope): EditMode tests for MsgPagesTest's voiced and unvoiced page judging rule.
#nullable enable
using FFXU.Runtime.SelfTests;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class MsgPagesTests
    {
        [Test]
        public void ShortVoicedLineClosedAtX1DurationPassesAtX1AndX2()
        {
            // "Tidus: Yeah!" (devsave 82 worker 3): 18 updates at 30 Hz = 0.60 s x1 time, below --pages-min-ms 1.0 s.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 0.600, minSeconds: 1.0, voiceX1Seconds: 0.600),
                Is.False, "x1 voiced line closed at its x1 time must not be flagged FAST");
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 0.620, minSeconds: 1.0, voiceX1Seconds: 0.600),
                Is.False, "x2 voiced line held to its x1 time must not be flagged FAST");
            // Within frame-timing tolerance (slightly under x1 due to LateUpdate sampling).
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 0.540, minSeconds: 1.0, voiceX1Seconds: 0.600),
                Is.False, "within frame jitter of x1 time must not be flagged FAST");
        }

        [Test]
        public void UnheldVoicedLineClosingEarlyAtHighSpeedFailsAsFast()
        {
            // Without voice hold at x2, "Tidus: Yeah!" closed in 0.331 s (< 0.600 s - jitter).
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 0.331, minSeconds: 1.0, voiceX1Seconds: 0.600),
                Is.True, "unheld x2 voiced line closing early must still be flagged FAST");
            // Even on the first line of a cutscene (openedByPress: false), closing early without a press is FAST.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: false, presses: 0, shownSeconds: 0.331, minSeconds: 1.0, voiceX1Seconds: 0.600),
                Is.True, "unheld x2 voiced line without prior press must also be flagged FAST");
            // Long voiced line (2.5 s) closing early without a press (e.g. unheld x2 at 1.25 s) is FAST.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 1.250, minSeconds: 1.0, voiceX1Seconds: 2.500),
                Is.True, "long voiced line closing at half its x1 time must be flagged FAST");
        }

        [Test]
        public void ConfirmedVoicedLineAndCappedVoicedLinePass()
        {
            // Confirmed after 1.57 s on a 2.5 s voiced line: Confirm closed it intentionally.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 1, shownSeconds: 1.570, minSeconds: 1.0, voiceX1Seconds: 2.500),
                Is.False, "confirmed voiced line must not be flagged FAST");
            // Very long voiced line capped at 4.0 s voice hold.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 4.020, minSeconds: 1.0, voiceX1Seconds: 4.000),
                Is.False, "voiced line held to the 4 s cap must not be flagged FAST");
        }

        [Test]
        public void UnvoicedPageKeepsMinSecondsRule()
        {
            // B98 regression shape: unvoiced page opened by Confirm, closed in 0.183 s with no press.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 0, shownSeconds: 0.183, minSeconds: 1.0, voiceX1Seconds: 0.0),
                Is.True, "unvoiced page closing in 0.183 s after Confirm must be flagged FAST");
            // Unvoiced page dismissed by our own Confirm after 1.53 s.
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: true, presses: 1, shownSeconds: 1.533, minSeconds: 1.0, voiceX1Seconds: 0.0),
                Is.False, "confirmed unvoiced page must not be flagged FAST");
            // Unvoiced page not opened by our Confirm is untouched (B294 rule).
            Assert.That(MsgPagesTest.IsFastPage(
                openedByPress: false, presses: 0, shownSeconds: 0.500, minSeconds: 1.0, voiceX1Seconds: 0.0),
                Is.False, "unvoiced page not opened by Confirm keeps B294 rule");
        }

        [Test]
        public void ResolveClosedVoiceX1HandlesInactiveMinusOneWithoutReadingStaleVoice()
        {
            // Voiced window that already deactivated before LateUpdate (closed=false returns -1, closed=true returns 600).
            Assert.That(MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: true, nextPage: false, closed => closed ? 600 : -1),
                Is.EqualTo(0.6).Within(1e-6),
                "voiced window whose native slot already deactivated must fall back to closed=true");

            // Unvoiced window closing on a slot whose last_closed still holds an earlier voiced line:
            // must NOT read last_closed when closed=false returns -1 and sawVoice is false.
            bool queriedClosed = false;
            double unvoiced = MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: false, nextPage: false,
                closed => { if (closed) queriedClosed = true; return closed ? 600 : -1; });
            Assert.That(unvoiced, Is.EqualTo(0.0));
            Assert.That(queriedClosed, Is.False, "unvoiced window must not fall back to last_closed");

            // Voiced window still in state-4 close animation (active slot returns 600).
            Assert.That(MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: true, nextPage: false, closed => closed ? 999 : 600),
                Is.EqualTo(0.6).Within(1e-6));

            // Voiced window still playing on active slot (returns 0): must not fall back to last_closed.
            Assert.That(MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: true, nextPage: false, closed => closed ? 999 : 0),
                Is.EqualTo(0.0));

            // Next-page transition reads closed=true directly (and treats -1 as 0.0).
            Assert.That(MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: false, nextPage: true, closed => closed ? 850 : -1),
                Is.EqualTo(0.85).Within(1e-6));
            Assert.That(MsgPagesTest.ResolveClosedVoiceX1Seconds(
                knownSeconds: 0.0, sawVoice: false, nextPage: true, _ => -1),
                Is.EqualTo(0.0));
        }
    }
}
