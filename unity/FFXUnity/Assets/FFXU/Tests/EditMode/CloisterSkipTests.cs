using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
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
        public void TheOpeningPressDoesNotConfirmTheOffer()
        {
            Assert.That(CloisterView.OfferConfirmBlocked(12, 12), Is.True, "the key that opened the offer");
            Assert.That(CloisterView.OfferConfirmBlocked(13, 12), Is.False, "the next frame may confirm");
            Assert.That(CloisterView.OfferConfirmBlocked(12, -1), Is.False, "before the offer has been shown");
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

        [Test]
        public void OfferShowsAfterBattleWithStaleBattleWindowAcrossAllSixCloisters()
        {
            // B301: FFX leaves BTL_WINDOW_OPEN (Menus.BattleWindow) non-zero after a battle ends (e.g. Seymour before
            // Macalania Trials) and even across in-process save loads. On the field (World.Battle == false), stale
            // BattleWindow must NOT block the offer in any cloister; an actual live battle still blocks it.
            var cloisters = new (byte Id, ushort Room, ushort Story, string Level, string Name)[]
            {
                (CloisterState.TrialBesaid, 122, 162, "/map/bsyt/bsyt01/", "Besaid"),
                (CloisterState.TrialKilika, 108, 333, "/map/klyt/klyt10/", "Kilika"),
                (CloisterState.TrialDjose, 214, 995, "/map/djyt/djyt06/", "Djose"),
                (CloisterState.TrialMacalania, 239, 1545, "/map/mcyt/mcyt05/", "Macalania (1545 after Shiva)"),
                (CloisterState.TrialMacalania, 239, 1550, "/map/mcyt/mcyt05/", "Macalania (1550 after bridge shatter)"),
                (CloisterState.TrialBevelle, 306, 2135, "/map/bvyt/bvyt11/", "Bevelle"),
                (CloisterState.TrialZanarkand, 320, 2767, "/map/dome/dome07/", "Zanarkand"),
            };

            uint visit = 1;
            foreach (var c in cloisters)
            {
                var offer = new CloisterOfferState();
                var state = TrialState(trialId: c.Id, room: c.Room, story: c.Story, unfinished: true, visit: visit++);
                var afterBattleSnap = new Snapshot
                {
                    Update = 500,
                    World = new World { Map = c.Room, Story = c.Story, Level = c.Level, Battle = false, PlayerControl = true },
                    Menus = new Menus { BattleWindow = 1 },
                };
                bool sceneReady = CloisterRules.IsSceneReady(false, false, false, c.Room, c.Room, c.Level, c.Level);
                Assert.That(sceneReady, Is.True, c.Name);
                bool blocked = CloisterRules.IsOfferUiBlocked(afterBattleSnap, sceneReady, uiBlocked: false);
                Assert.That(blocked, Is.False, $"{c.Name}: stale BattleWindow=1 on field must not block offer");
                Assert.That(offer.Update(state, settingAsk: true, uiBlocked: blocked, now: 10.0), Is.False, $"{c.Name}: holds 0.5 s");
                Assert.That(offer.Update(state, settingAsk: true, uiBlocked: blocked, now: 10.5), Is.True, $"{c.Name}: offers after battle");

                // A live battle with BattleWindow=1 still blocks.
                var liveBattleSnap = new Snapshot
                {
                    Update = 501,
                    World = new World { Map = c.Room, Story = c.Story, Level = c.Level, Battle = true, PlayerControl = false },
                    Menus = new Menus { BattleWindow = 1 },
                };
                Assert.That(CloisterRules.IsOfferUiBlocked(liveBattleSnap, sceneReady, uiBlocked: false), Is.True,
                    $"{c.Name}: live battle must block offer");
            }
        }

        [Test]
        public void OfferFollowsLiveStateAcrossCutsceneNameEntryMenuAndF7()
        {
            // Entering after Seymour -> Shiva name entry -> cutscene -> F7 look toggle -> field control:
            // offer stays hidden while blocked (name entry, Esc menu, scene reload) and appears once control settles.
            var offer = new CloisterOfferState();
            const ushort room = 239;
            const string level = "/map/mcyt/mcyt05/";

            // 1. Way in (before Seymour, story 1530): native reports unfinished=false -> never offered.
            var wayIn = TrialState(CloisterState.TrialMacalania, room, 1530, unfinished: false, visit: 1);
            var snapField = new Snapshot
            {
                Update = 100,
                World = new World { Map = room, Story = 1530, Level = level, Battle = false, PlayerControl = true },
                Menus = new Menus { BattleWindow = 0 },
            };
            Assert.That(offer.Update(wayIn, true, CloisterRules.IsOfferUiBlocked(snapField, true, false), 1.0), Is.False);
            Assert.That(offer.Update(wayIn, true, CloisterRules.IsOfferUiBlocked(snapField, true, false), 2.0), Is.False);

            // 2. After Seymour (stale BattleWindow=1) & Shiva name entry still open on first frame -> blocked.
            var wayOut = TrialState(CloisterState.TrialMacalania, room, 1545, unfinished: true, visit: 3);
            var snapNameEntry = new Snapshot
            {
                Update = 200,
                World = new World { Map = room, Story = 1545, Level = level, Battle = false, PlayerControl = true },
                Menus = new Menus { MainMask = CutsceneSkip.NameEntryMask, BattleWindow = 1 },
            };
            Assert.That(CloisterRules.IsOfferUiBlocked(snapNameEntry, true, false), Is.True, "name entry blocks");
            Assert.That(offer.Update(wayOut, true, true, 10.0), Is.False);

            // 3. Name entry closes, cutscene still playing (PlayerControl=false) -> waits.
            var snapCutscene = new Snapshot
            {
                Update = 210,
                World = new World { Map = room, Story = 1545, Level = level, Battle = false, PlayerControl = false },
                Menus = new Menus { BattleWindow = 1 },
            };
            var wayOutCutscene = TrialState(CloisterState.TrialMacalania, room, 1545, unfinished: true, playerControl: false, visit: 3);
            Assert.That(offer.Update(wayOutCutscene, true, CloisterRules.IsOfferUiBlocked(snapCutscene, true, false), 11.0), Is.False);

            // 4. Control returns, F7 toggles look (scene stays ready, BattleWindow still 1) -> offer appears after 0.5 s.
            var snapAfterF7 = new Snapshot
            {
                Update = 220,
                World = new World { Map = room, Story = 1550, Level = level, Battle = false, PlayerControl = true },
                Menus = new Menus { BattleWindow = 1 },
            };
            var wayOut1550 = TrialState(CloisterState.TrialMacalania, room, 1550, unfinished: true, playerControl: true, visit: 3);
            bool blocked = CloisterRules.IsOfferUiBlocked(snapAfterF7, true, false);
            Assert.That(blocked, Is.False);
            Assert.That(offer.Update(wayOut1550, true, blocked, 12.0), Is.False);
            Assert.That(offer.Update(wayOut1550, true, blocked, 12.5), Is.True, "offer appears at 1550 after battle + cutscene + F7");
        }

        [Test]
        public void PostSkipTargetRejectsChamberOfTheFaythAndAcceptsBossRoom()
        {
            // B321: Zanarkand skip must land in dome0200 (room 317, story 2775) before Spectral Keeper,
            // never in dome0300 (room 318, story 2785/2790) past the boss.
            Assert.That(CloisterSelfTest.ValidatePostSkipTarget(317, 2775, 317, 2775, 2779, out string err), Is.True, err);
            Assert.That(CloisterSelfTest.ValidatePostSkipTarget(318, 2785, 317, 2775, 2779, out err), Is.False);
            Assert.That(err, Does.Contain("317").And.Contain("318"));
            Assert.That(CloisterSelfTest.ValidatePostSkipTarget(317, 2785, 317, 2775, 2779, out err), Is.False);
            Assert.That(err, Does.Contain("2779").And.Contain("2785"));
            Assert.That(CloisterSelfTest.ValidatePostSkipTarget(317, 2767, 317, 2775, 2779, out err), Is.False);
            Assert.That(err, Does.Contain("2775").And.Contain("2767"));
        }

        [Test]
        public void CheckFlagsRefuseValuesThatWouldOtherwisePassAsNoCheck()
        {
            // B321 review: a mistyped --cloister-expect-room=31x must fail the run, not be read as "no room check".
            Assert.That(CloisterSelfTest.TryReadCheck("cloister-expect-room", null, 1, out int v, out string err), Is.True);
            Assert.That(v, Is.Zero, "an absent flag is no check");
            Assert.That(CloisterSelfTest.TryReadCheck("cloister-expect-room", "317", 1, out v, out err), Is.True);
            Assert.That(v, Is.EqualTo(317));
            Assert.That(CloisterSelfTest.TryReadCheck("cloister-expect-battle", "60", 1, out v, out err), Is.True);
            Assert.That(v, Is.EqualTo(60));
            foreach (string bad in new[] { "31x", "", "0", "-5", "317.0", "99999999999", "sixty", "+ 317" })
            {
                Assert.That(CloisterSelfTest.TryReadCheck("cloister-expect-room", bad, 1, out v, out err), Is.False, $"value '{bad}'");
                Assert.That(v, Is.Zero, $"value '{bad}' leaves no check value behind");
                Assert.That(err, Does.Contain("--cloister-expect-room=" + bad).And.Contain("at least 1"), $"value '{bad}'");
            }
        }

        [Test]
        public void MenuConfirmTapIsDueOnlyWhileAGameMenuOrTheGridIsOpen()
        {
            // B321 review: --cloister-menu-confirm presses Confirm only while a game menu slot or the Sphere Grid is open,
            // and at most once a second.
            Assert.That(CloisterSelfTest.MenuTapDue(0, false, 10, 0), Is.False, "nothing open: nothing to answer");
            Assert.That(CloisterSelfTest.MenuTapDue(0x2, false, 9.99, 10), Is.False, "the last tap was under a second ago");
            Assert.That(CloisterSelfTest.MenuTapDue(0x2, false, 10, 10), Is.True, "a slot is open and the second is over");
            Assert.That(CloisterSelfTest.MenuTapDue(0, true, 10, 10), Is.True, "the grid alone (Zanarkand after the boss)");
            Assert.That(CloisterSelfTest.MenuTapDue(0x400_0002, true, 11, 10), Is.True, "both");
        }
    }
}
