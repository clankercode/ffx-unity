using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI.Cloister;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class CloisterSkipTests
    {
        private static CloisterState TrialState(
            byte trialId = CloisterState.TrialBesaid,
            ushort room = 122,
            ushort story = 160,
            bool unfinished = true,
            bool hasChest = true,
            bool chestOpen = false,
            bool safeNow = true,
            bool playerControl = true,
            bool anyMsgOpen = false,
            bool choiceOpen = false,
            byte skipState = CloisterState.StateIdle,
            byte stopReason = CloisterState.StopNone,
            bool prizeTaken = false,
            bool chestTimedOut = false,
            uint visit = 1)
        {
            byte flags = 0;
            if (prizeTaken) flags |= CloisterState.FlagPrizeTaken;
            if (chestTimedOut) flags |= CloisterState.FlagChestTimedOut;
            if (playerControl) flags |= CloisterState.FlagPlayerControl;
            if (anyMsgOpen) flags |= CloisterState.FlagAnyMsgOpen;
            if (choiceOpen) flags |= CloisterState.FlagChoiceOpen;
            return new CloisterState
            {
                Update = 100,
                TrialId = trialId,
                Unfinished = unfinished,
                HasChest = hasChest,
                ChestOpen = chestOpen,
                SafeNow = safeNow,
                SkipState = skipState,
                StopReason = stopReason,
                Flags = flags,
                Room = room,
                Map = room,
                Story = story,
                Visit = visit,
            };
        }

        [Test]
        public void PanelShowsAfterHalfSecondOfControlAndOncePerVisit()
        {
            var offer = new CloisterOfferState();
            var s = TrialState(visit: 1);

            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 10.0), Is.False, "not immediately");
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 10.49), Is.False, "before 0.5 s");
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 10.50), Is.True, "shows at 0.5 s");

            // Hiding due to Esc menu / UI block does not dismiss it for this visit.
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: true, now: 11.0), Is.False, "hidden while UI blocked");
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 11.2), Is.True, "returns when UI unblocks");

            // Dismissing ("Play it myself" / Esc / MouseBack) closes it for the rest of this visit.
            offer.Dismiss(s.Visit);
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 12.0), Is.False);
            Assert.That(offer.Update(s, settingAsk: true, uiBlocked: false, now: 20.0), Is.False);

            // Re-entering on a new visit offers it again after 0.5 s.
            var revisit = TrialState(visit: 2);
            Assert.That(offer.Update(revisit, settingAsk: true, uiBlocked: false, now: 25.0), Is.False);
            Assert.That(offer.Update(revisit, settingAsk: true, uiBlocked: false, now: 25.5), Is.True);
        }

        [Test]
        public void AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut()
        {
            // B268, Macalania: the way in (1530) is solved, so native reports it not unfinished and nothing is offered;
            // the way out (1545) is a later visit and offers again even after a choice on an earlier visit.
            // The way-in half takes native's answer as given (unfinished: false); the native tests
            // macalania_way_in_* are the regression tests for that answer. The restart half below fails without
            // CloisterOfferState's dismissed-visit reset.
            var offer = new CloisterOfferState();
            var wayIn = TrialState(trialId: CloisterState.TrialMacalania, room: 239, story: 1530, unfinished: false, visit: 1);
            Assert.That(offer.Update(wayIn, true, false, 1.0), Is.False);
            Assert.That(offer.Update(wayIn, true, false, 2.0), Is.False, "no offer on the solved pass");
            offer.Dismiss(1);
            var wayOut = TrialState(trialId: CloisterState.TrialMacalania, room: 239, story: 1545, visit: 3);
            Assert.That(offer.Update(wayOut, true, false, 10.0), Is.False);
            Assert.That(offer.Update(wayOut, true, false, 10.5), Is.True, "offered on the way out");

            // A game restart starts the native visit count again: a visit dismissed before must not stay hidden.
            offer.Dismiss(3);
            Assert.That(offer.Update(wayOut, true, false, 11.0), Is.False);
            var lobby = TrialState(room: 80, story: 1545, unfinished: false, visit: 1);
            Assert.That(offer.Update(lobby, true, false, 20.0), Is.False, "restarted, outside the trial");
            var lobby2 = TrialState(room: 80, story: 1545, unfinished: false, visit: 2);
            Assert.That(offer.Update(lobby2, true, false, 21.0), Is.False);
            var again = TrialState(trialId: CloisterState.TrialMacalania, room: 239, story: 1545, visit: 3);
            Assert.That(offer.Update(again, true, false, 30.0), Is.False);
            Assert.That(offer.Update(again, true, false, 30.5), Is.True, "visit 3 of the new count is a new visit");
        }

        [Test]
        public void PanelNeverShowsWhenOffFinishedOutsideTrialOrWithoutControl()
        {
            var offer = new CloisterOfferState();

            // Setting Off.
            var s = TrialState(visit: 1);
            Assert.That(offer.Update(s, settingAsk: false, uiBlocked: false, now: 1.0), Is.False);
            Assert.That(offer.Update(s, settingAsk: false, uiBlocked: false, now: 5.0), Is.False);

            // Finished trial (story >= done).
            var finished = TrialState(story: 164, unfinished: false, visit: 2);
            Assert.That(offer.Update(finished, settingAsk: true, uiBlocked: false, now: 10.0), Is.False);
            Assert.That(offer.Update(finished, settingAsk: true, uiBlocked: false, now: 15.0), Is.False);

            // Message box open or no control resets the 0.5 s timer before showing.
            var noCtrl = TrialState(playerControl: false, visit: 3);
            Assert.That(offer.Update(TrialState(visit: 3), true, false, 20.0), Is.False);
            Assert.That(offer.Update(noCtrl, true, false, 20.3), Is.False);
            Assert.That(offer.Update(TrialState(visit: 3), true, false, 20.6), Is.False, "timer reset by loss of control");
            Assert.That(offer.Update(TrialState(visit: 3), true, false, 21.1), Is.True, "shows 0.5 s after control resumed");

            // Active skip hides panel.
            var running = TrialState(skipState: CloisterState.StateStepping, visit: 3);
            Assert.That(offer.Update(running, true, false, 22.0), Is.False);
        }

        [Test]
        public void ChoiceLabelsAreTheOwnersWording()
        {
            Assert.That(CloisterRules.PanelTitle, Is.EqualTo("Cloister of Trials"));
            Assert.That(CloisterRules.Choices, Is.EqualTo(new[] { "Skip it + Destruction Sphere", "Skip it", "Play it myself" }));
        }

        [Test]
        public void Choice1IsGreyedWithReasonWhenPrizeUnavailableOrTimedOut()
        {
            // All six cloisters have chests: choice 1 enabled, initial cursor 0.
            var besaid = TrialState(CloisterState.TrialBesaid, 122, hasChest: true);
            Assert.That(CloisterRules.Choice1Greyed(besaid, out string reason), Is.False);
            Assert.That(reason, Is.Empty);
            Assert.That(CloisterRules.InitialCursor(besaid), Is.EqualTo(0));

            // A trial reporting hasChest=false greys choice 1 with reason and starts cursor on 1 ("Skip it").
            var unavailable = TrialState(CloisterState.TrialKilika, 108, story: 333, hasChest: false);
            Assert.That(CloisterRules.Choice1Greyed(unavailable, out reason), Is.True);
            Assert.That(reason, Is.EqualTo(CloisterRules.PrizeUnavailableReason));
            Assert.That(CloisterRules.InitialCursor(unavailable), Is.EqualTo(1));

            // Timed-out chest in flight: choice 1 greyed with timeout reason.
            var timedOut = TrialState(CloisterState.TrialBesaid, 122, hasChest: true, chestOpen: false, chestTimedOut: true);
            Assert.That(CloisterRules.Choice1Greyed(timedOut, out reason), Is.True);
            Assert.That(reason, Is.EqualTo(CloisterRules.PrizeTimedOutReason));
            Assert.That(CloisterRules.InitialCursor(timedOut), Is.EqualTo(1));

            // Chest already opened (an earlier visit or by hand): choice 1 greyed, the prize is already the player's.
            var opened = TrialState(CloisterState.TrialBesaid, 122, hasChest: true, chestOpen: true);
            Assert.That(CloisterRules.Choice1Greyed(opened, out reason), Is.True);
            Assert.That(reason, Is.EqualTo(CloisterRules.PrizeTakenReason));
            Assert.That(CloisterRules.InitialCursor(opened), Is.EqualTo(1));
        }

        [Test]
        public void ProgressAndResultLinesCoverAllOutcomes()
        {
            Assert.That(CloisterRules.ProgressLine(TrialState(skipState: CloisterState.StateOpeningChest)),
                Is.EqualTo("Opening the Destruction Sphere chest…"));
            Assert.That(CloisterRules.ProgressLine(TrialState(skipState: CloisterState.StateStepping)),
                Is.EqualTo("Skipping the trial…"));
            Assert.That(CloisterRules.ProgressLine(TrialState(skipState: CloisterState.StateFallback)),
                Is.EqualTo("Skipping the trial…"));

            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateDone, prizeTaken: false), null),
                Is.EqualTo("Trial skipped"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateDone, prizeTaken: true), "Rod of Wisdom"),
                Is.EqualTo("Prize taken: Rod of Wisdom · Trial skipped"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateDone, prizeTaken: true), null),
                Is.EqualTo("Trial skipped · Destruction Sphere prize taken"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopChoice), null),
                Is.EqualTo("Skip stopped: a choice opened"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopBattle), null),
                Is.EqualTo("Skip stopped: a battle began"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopChestTimeout), null),
                Is.EqualTo("Skip stopped: chest did not open in time"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopTimeout), null),
                Is.EqualTo("Skip stopped: timed out"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopCancelled), null),
                Is.EqualTo("Skip cancelled"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopUnsafe), null),
                Is.EqualTo("Skip unavailable right now"));
            Assert.That(CloisterRules.ResultLine(TrialState(skipState: CloisterState.StateStopped, stopReason: CloisterState.StopLeft), null),
                Is.EqualTo("Skip stopped: you left the cloister"));
        }

        [Test]
        public void SettingDefaultsToAskAndRespectsCommandLineOverride()
        {
            var settings = new UserSettings();
            Assert.That(settings.CloisterSkipAsk, Is.True);

            var off = settings.WithOverrides(k => k == "cloister-skip" ? "off" : null, _ => false);
            Assert.That(off.CloisterSkipAsk, Is.False);

            settings.CloisterSkipAsk = false;
            var ask = settings.WithOverrides(k => k == "cloister-skip" ? "ask" : null, _ => false);
            Assert.That(ask.CloisterSkipAsk, Is.True);
        }

        [Test]
        public void WireDecoderReadsFixed64ByteRecord()
        {
            var buf = new byte[CloisterState.WireBytes];
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'C'; buf[3] = (byte)'L';
            buf[4] = 1; buf[6] = 64;
            buf[8] = 0x78; buf[9] = 0x56; buf[10] = 0x34; buf[11] = 0x12;
            buf[12] = CloisterState.TrialBesaid;
            buf[13] = 1; buf[14] = 1; buf[15] = 0; buf[16] = 1;
            buf[17] = CloisterState.StateOpeningChest;
            buf[18] = CloisterState.StopNone;
            buf[19] = CloisterState.FlagPlayerControl | CloisterState.FlagPrizeTaken | CloisterState.FlagRoomFlagOpen;
            buf[20] = 122; buf[22] = 122; buf[24] = 160;
            buf[28] = 0; buf[29] = 1; buf[30] = 0x1f;
            buf[32] = 3;

            Assert.That(CloisterState.TryDecode(buf, out var decoded), Is.True);
            Assert.That(decoded.Update, Is.EqualTo(0x12345678u));
            Assert.That(decoded.TrialId, Is.EqualTo(CloisterState.TrialBesaid));
            Assert.That(decoded.TrialName, Is.EqualTo("Besaid"));
            Assert.That(decoded.Unfinished, Is.True);
            Assert.That(decoded.HasChest, Is.True);
            Assert.That(decoded.ChestOpen, Is.False);
            Assert.That(decoded.SafeNow, Is.True);
            Assert.That(decoded.Active, Is.True);
            Assert.That(decoded.PlayerControl, Is.True);
            Assert.That(decoded.PrizeTaken, Is.True);
            Assert.That(decoded.RoomFlagOpen, Is.True);
            Assert.That(decoded.Room, Is.EqualTo(122));
            Assert.That(decoded.Story, Is.EqualTo(160));
            Assert.That(decoded.ChestBits, Is.EqualTo((byte)0x1f));
            Assert.That(decoded.Visit, Is.EqualTo(3u));

            buf[0] = (byte)'X';
            Assert.That(CloisterState.TryDecode(buf, out _), Is.False, "bad magic");
        }

        [Test]
        public void SceneReadyBlocksOfferUntilFieldMapMatchesLoadedScene()
        {
            const string lvl = "/map/bvyt/bvyt11/";
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 306, 306, lvl, lvl), Is.True);
            Assert.That(CloisterRules.IsSceneReady(true, false, false, 306, 306, lvl, lvl), Is.False, "startup pack pending");
            Assert.That(CloisterRules.IsSceneReady(false, true, false, 306, 306, lvl, lvl), Is.False, "map changing");
            Assert.That(CloisterRules.IsSceneReady(false, false, true, 306, 306, lvl, lvl), Is.False, "scene loading");
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 23, 306, lvl, lvl), Is.False, "still on title map");
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 306, 306, "", ""), Is.False, "empty level");
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 306, 306, lvl, "/map/title/"), Is.False, "3D view still on previous map");
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 306, 306, lvl, null), Is.False, "3D view not loaded yet");
            Assert.That(CloisterRules.IsSceneReady(false, false, false, 306, 306, "/btlmap/bvyt00/", "/btlmap/bvyt00/"), Is.False, "non-field level");
        }
    }
}
