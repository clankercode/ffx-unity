// FFXU (lane B374, yojimbo-pay): the battle gil entry (Pay, Bribe, Spare Change) is walked to the amount the player
// set and never confirmed at 0 (the game takes 0 as a dismissal).
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

public sealed class GilEntryTests
{
    private static readonly PropertyInfo GilOpenProp =
        typeof(BattleData).GetProperty("GilOpen", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly PropertyInfo AvailableProp =
        typeof(BattleData).GetProperty("Available", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void SetSharedGil(bool open, in GilEntry entry)
    {
        BattleData.Shared.Gil = open ? entry : default;
        GilOpenProp.SetValue(BattleData.Shared, open);
        AvailableProp.SetValue(BattleData.Shared, open);
        BattleData.Shared.View.InBattle = open;
        BattleData.Shared.View.List.Open = open;
        BattleData.Shared.View.List.Window = open ? entry.Window : 0;
    }

    /// <summary>A Pay window as the game opens it: amount 0, cursor on the ones, <paramref name="places"/> digits.</summary>
    private static GilEntry Pay(int most, int places, int amount = 0, int digit = 0) => new GilEntry
    {
        Window = GilEntry.WindowPay, Command = 0x3122, Places = places, Digit = digit,
        Owned = most, Most = most, Amount = amount, Remaining = most - amount,
    };

    /// <summary>A Bribe or Spare Change window (0x15, command 0x3121): Spare Change caps most at 100,000.</summary>
    private static GilEntry Bribe(int owned, int most, int places, int amount = 0, int digit = 0) => new GilEntry
    {
        Window = GilEntry.WindowBribe, Command = 0x3121, Places = places, Digit = digit,
        Owned = owned, Most = most, Amount = amount, Remaining = owned - amount,
    };

    /// <summary>Taps the planner's keys into the game's own rules until it confirms (or 200 taps pass).</summary>
    private static (GilEntry state, List<int> taps, bool confirmed) Walk(GilEntry e, int target)
    {
        var taps = new List<int>();
        for (int i = 0; i < 200; i++)
        {
            int scan = e.Next(target);
            if (scan == 0) return (e, taps, false);
            taps.Add(scan);
            if (scan == GilEntry.Confirm) return (e, taps, true);
            e = e.Apply(scan);
        }
        return (e, taps, false);
    }

    [TestCase(1)]
    [TestCase(12)]
    [TestCase(52340)]
    [TestCase(98765)]
    [TestCase(123456)]
    public void TheAmountSentIsTheAmountShown(int target)
    {
        var (state, taps, confirmed) = Walk(Pay(123456, 6), target);
        Assert.IsTrue(confirmed, $"no confirm for {target}: {string.Join(",", taps)}");
        // the game takes what it holds when Confirm arrives: that must be what the panel showed as the target
        Assert.AreEqual(target, state.Amount);
    }

    [Test]
    public void OneIsConfirmUpConfirm_NotAZero()
    {
        var (_, taps, _) = Walk(Pay(5000, 4), 1);
        CollectionAssert.AreEqual(new[] { GilEntry.Up, GilEntry.Confirm }, taps);
    }

    [Test]
    public void TwelveWalksTheShorterWayAndFixesTheHighestPlaceFirst()
    {
        var (state, taps, _) = Walk(Pay(5000, 4), 12);
        // tens first (one Left), then back to the ones
        CollectionAssert.AreEqual(new[] { GilEntry.Left, GilEntry.Up, GilEntry.Right, GilEntry.Up, GilEntry.Up, GilEntry.Confirm }, taps);
        Assert.AreEqual(12, state.Amount);
    }

    [Test]
    public void TheMostTheWindowTakesIsReachedAndOverAskIsHeld()
    {
        var (state, _, confirmed) = Walk(Pay(4321, 4), 99999);
        Assert.IsTrue(confirmed);
        Assert.AreEqual(4321, state.Amount);
    }

    [Test]
    public void AStrayConfirmAtZeroIsNotSent()
    {
        var open = Pay(10000, 5);
        Assert.IsFalse(open.Confirmable, "0 gil dismisses Yojimbo");
        Assert.IsTrue(GilEntry.WithholdConfirm(true, open), "a confirm on the open entry at 0 must be held back");
        Assert.AreEqual(0, open.Next(0), "asking for 0 sends nothing");
        // a 1 in the entry: the player's confirm goes through
        var one = open.Apply(GilEntry.Up);
        Assert.AreEqual(1, one.Amount);
        Assert.IsTrue(one.Confirmable);
        Assert.IsFalse(GilEntry.WithholdConfirm(true, one));
        // no entry open: nothing is held
        Assert.IsFalse(GilEntry.WithholdConfirm(false, open));
    }

    [Test]
    public void TheWalkNeverConfirmsWhileTheGameHoldsZero()
    {
        for (int target = 0; target <= 120; target++)
        {
            var e = Pay(100, 3);
            for (int i = 0; i < 60; i++)
            {
                int scan = e.Next(target);
                if (scan == 0) break;
                if (scan == GilEntry.Confirm) { Assert.Greater(e.Amount, 0, $"target {target}"); break; }
                e = e.Apply(scan);
            }
        }
    }

    [Test]
    public void AnUnreadableStateIsHeldAndSendsNothing()
    {
        var bad = Pay(100, 3, digit: 5);
        Assert.IsFalse(bad.Valid);
        Assert.AreEqual(0, bad.Next(50));
        Assert.IsTrue(GilEntry.WithholdConfirm(true, bad));
        Assert.IsFalse(GilEntry.TryRead(new int[3], out _));
        Assert.IsTrue(GilEntry.TryRead(new[] { 0x16, 0x3122, 5, 1, 900, 900, 120, 780 }, out var read));
        Assert.AreEqual(120, read.Amount);
        Assert.AreEqual(5, read.Places);
    }

    [Test]
    public void ArrowsOnADigitStepTheTargetByThatPlace()
    {
        var e = Pay(5000, 4, amount: 120, digit: 1);
        Assert.AreEqual(1120, e.StepTarget(120, 3, +1));
        Assert.AreEqual(20, e.StepTarget(120, 2, -1));
        Assert.AreEqual(20, e.StepTarget(120, 2, -2), "one step whatever the size");
        Assert.AreEqual(5000, e.StepTarget(4500, 3, +1), "held to the most");
        Assert.AreEqual(0, e.StepTarget(5, 1, -1), "held to 0");
    }

    [Test]
    public void TheDigitsShownAreTheGameAmountsHighestFirst()
    {
        var e = Pay(99999, 5, amount: 4021);
        System.Span<int> d = stackalloc int[5];
        e.Digits(d);
        CollectionAssert.AreEqual(new[] { 0, 4, 0, 2, 1 }, d.ToArray());
    }

    [Test]
    public void BribeAndSpareChangeWalkAndConfirmOnlyAboveZero()
    {
        var bribe = Bribe(owned: 464275, most: 464275, places: 6);
        Assert.IsTrue(bribe.Valid);
        Assert.IsFalse(bribe.Confirmable);
        Assert.IsTrue(GilEntry.WithholdConfirm(true, bribe));
        Assert.AreEqual("Bribe", GilPanel.ConfirmName(bribe.Command));

        var (afterBribe, _, bribeConfirmed) = Walk(bribe, 12500);
        Assert.IsTrue(bribeConfirmed);
        Assert.AreEqual(12500, afterBribe.Amount);

        // Spare Change (0x3024) shares window 0x15 / command 0x3121 with Most capped at 100,000.
        var spareChange = Bribe(owned: 464275, most: 100000, places: 6);
        var (afterSpare, _, spareConfirmed) = Walk(spareChange, 999999);
        Assert.IsTrue(spareConfirmed);
        Assert.AreEqual(100000, afterSpare.Amount);
    }

    [Test]
    public void SecondConfirmWhileFirstIsInFlightIsIgnoredUntilReopen()
    {
        var go = new GameObject("GilPanel confirm lock test");
        var root = new VisualElement();
        var panel = new GilPanel(root, () => { });
        try
        {
            var host = go.AddComponent<GameHost>();
            var open = Pay(10000, 5, amount: 250, digit: 0);
            SetSharedGil(true, open);
            panel.Render(open, "Gil");

            int confirmsBefore = GilPanel.Confirms;
            panel.Request(250, confirm: true);
            panel.Walk(host, update: 100, playerPressed: false);
            Assert.AreEqual(confirmsBefore + 1, GilPanel.Confirms, "first Confirm sends once");
            Assert.AreEqual(250, GilPanel.LastConfirmedAmount);

            // Second click on Pay before the game closes the gil window must NOT queue a second Confirm.
            panel.Request(250, confirm: true);
            panel.Walk(host, update: 101, playerPressed: false);
            Assert.AreEqual(confirmsBefore + 1, GilPanel.Confirms,
                "a second Confirm while the first is in flight must be ignored");

            // Closing the window (Back/Confirm completed) and reopening clears the lock for the next turn.
            panel.Hide();
            SetSharedGil(false, default);
            var next = Pay(9750, 4, amount: 100, digit: 0);
            SetSharedGil(true, next);
            panel.Render(next, "Gil");
            // Drain the prior Confirm tap in GameInput so the next turn starts idle.
            host.Input.ClearTap(GilEntry.Confirm);
            panel.Request(100, confirm: true);
            panel.Walk(host, update: 120, playerPressed: false);
            Assert.AreEqual(confirmsBefore + 2, GilPanel.Confirms, "next turn's Confirm works after reopen");
        }
        finally
        {
            panel.Hide();
            SetSharedGil(false, default);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void PanelWalkToAnAmountSoundsOnce()
    {
        // Lane B476 review: one amount asked for is one move of the player's. Of the arrow taps the walk feeds,
        // the first keeps the game's cursor sound and the rest are quiet, as GameInput begins to hold each.
        var go = new GameObject("GilPanel cursor sound test");
        var root = new VisualElement();
        var panel = new GilPanel(root, () => { });
        try
        {
            var host = go.AddComponent<GameHost>();
            var open = Pay(123456, 6, amount: 0, digit: 0);
            SetSharedGil(true, open);
            panel.Render(open, "Gil");

            const int target = 52340;
            int[] arrows = { GilEntry.Up, GilEntry.Down, GilEntry.Left, GilEntry.Right };
            var fed = new List<(int Scan, bool Quiet)>();
            var held = new bool[256];
            uint update = 100;
            panel.Request(target, confirm: false);
            for (int frame = 0; frame < 600 && open.Amount != target; frame++)
            {
                panel.Walk(host, update, playerPressed: false);
                foreach (int scan in arrows)
                {
                    bool down = host.Input.StepPacedTap(scan, update, Time.realtimeSinceStartupAsDouble,
                        focused: true, paused: false, out bool quiet);
                    if (down && !held[scan])
                    {
                        fed.Add((scan, quiet));
                        open = open.Apply(scan); // the game takes the key as it goes down
                        SetSharedGil(true, open);
                    }
                    held[scan] = down;
                }
                update += 2;
            }

            var described = new System.Text.StringBuilder();
            foreach (var tap in fed) described.Append("0x").Append(tap.Scan.ToString("x")).Append(tap.Quiet ? " quiet" : " loud").Append("; ");
            string taps = described.ToString();
            Assert.AreEqual(target, open.Amount, "the walk reached the amount; taps: " + taps);
            Assert.IsTrue(fed.Count >= 3, "a walk of several arrows; taps: " + taps);
            Assert.IsFalse(fed[0].Quiet, "the first arrow tap sounds; taps: " + taps);
            for (int i = 1; i < fed.Count; i++)
                Assert.IsTrue(fed[i].Quiet, "the walk's other arrow taps are quiet; taps: " + taps);
        }
        finally
        {
            panel.Hide();
            SetSharedGil(false, default);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void WalkDoesNotDoubleQueueArrowsWhenUpdatesJumpAtHighSpeed()
    {
        var go = new GameObject("GilPanel speed jump test");
        var root = new VisualElement();
        var panel = new GilPanel(root, () => { });
        try
        {
            var host = go.AddComponent<GameHost>();
            var open = Pay(10000, 5, amount: 0, digit: 0);
            SetSharedGil(true, open);
            panel.Render(open, "Gil");

            int tapsBefore = GilPanel.WalkTaps;
            panel.Request(5, confirm: false);
            panel.Walk(host, update: 100, playerPressed: false);
            Assert.AreEqual(tapsBefore + 1, GilPanel.WalkTaps, "first Up tap queued");
            Assert.IsTrue(host.IsScanTapBusy(GilEntry.Up), "Up tap is still queued/busy in GameInput");

            // Simulate x3/x4 speed or a hitch: update jumps by 4+ before GameInput has drained the Up tap.
            panel.Walk(host, update: 105, playerPressed: false);
            Assert.AreEqual(tapsBefore + 1, GilPanel.WalkTaps,
                "Walk must not queue another Up while the prior Up tap is still busy in GameInput");
        }
        finally
        {
            panel.Hide();
            SetSharedGil(false, default);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void WalkDoesNotConfirmWhileAnArrowTapIsStillBusyInGameInput()
    {
        var go = new GameObject("GilPanel arrow-confirm race test");
        var root = new VisualElement();
        var panel = new GilPanel(root, () => { });
        try
        {
            var host = go.AddComponent<GameHost>();
            // An arrow tap is still busy in GameInput (e.g. a second queued Up or release gap).
            host.TapUpdates(GilEntry.Up, 2);
            Assert.IsTrue(host.IsScanTapBusy(GilEntry.Up));

            var open = Pay(10000, 5, amount: 1, digit: 0);
            SetSharedGil(true, open);
            panel.Render(open, "Gil");

            int confirmsBefore = GilPanel.Confirms;
            panel.Request(1, confirm: true);
            panel.Walk(host, update: 100, playerPressed: false);
            Assert.AreEqual(confirmsBefore, GilPanel.Confirms,
                "Confirm must not be sent while an arrow tap is still busy in GameInput");

            // Once the arrow tap finishes, Confirm is sent cleanly for the exact shown amount.
            host.Input.ClearTap(GilEntry.Up);
            panel.Walk(host, update: 101, playerPressed: false);
            Assert.AreEqual(confirmsBefore + 1, GilPanel.Confirms);
            Assert.AreEqual(1, GilPanel.LastConfirmedAmount);
        }
        finally
        {
            panel.Hide();
            SetSharedGil(false, default);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void GuardGilInputClearsMouseSuppressionWhenWindowClosesOrBattleEnds()
    {
        try
        {
            GameInput.SuppressGameMouse = false;
            var atZero = Pay(10000, 5, amount: 0, digit: 0);
            Assert.IsTrue(BattleMenuView.ApplyGilInputGuard(true, atZero, null, false));
            Assert.IsTrue(GameInput.SuppressGameMouse, "gil entry suppresses game mouse while open");

            // Closing the window / battle ending / fleeing must leave no mouse guard behind.
            Assert.IsFalse(BattleMenuView.ApplyGilInputGuard(false, default, null, false));
            Assert.IsFalse(GameInput.SuppressGameMouse,
                "closing the gil entry or leaving battle must clear SuppressGameMouse");

            // Outside battle when Sphere Grid owns SuppressGameMouse, a closed gil guard must not clobber it.
            GameInput.SuppressGameMouse = true;
            Assert.IsFalse(BattleMenuView.ApplyGilInputGuard(false, default, null, false));
            Assert.IsTrue(GameInput.SuppressGameMouse,
                "gil guard must not clear SuppressGameMouse it did not set");
        }
        finally
        {
            BattleMenuView.ApplyGilInputGuard(false, default, null, false);
            GameInput.SuppressGameMouse = false;
        }
    }

    [Test]
    public void GuardGilInputWithholdsConfirmAtZeroAndWhileConfirmLockedWithoutTrappingPlayer()
    {
        var prevBg = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        var kb = InputSystem.AddDevice<Keyboard>("GilGuardTestKb");
        kb.MakeCurrent();
        var pad = InputSystem.AddDevice<Gamepad>("GilGuardTestPad");
        pad.MakeCurrent();
        var game = new FfxGame(false);
        var input = new GameInput();
        var go = new GameObject("GilGuard lock test");
        var root = new VisualElement();
        var panel = new GilPanel(root, () => { });
        try
        {
            Array.Clear(GameInput.PressesSent, 0, GameInput.PressesSent.Length);
            GameInput.HoldAll = false;
            GameInput.SuppressGameMouse = false;
            GameInput.ResetBindings();

            // Idle frame so InputSystem transitions are armed cleanly.
            InputSystem.Update();
            input.Poll(game, focused: true, captured: false, update: 9);

            var atZero = Pay(10000, 5, amount: 0, digit: 0);

            // Press and hold Enter at 0 gil: withheld, does not reach game.
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atZero, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 10);
            Assert.AreEqual(0, GameInput.PressesSent[GilEntry.Confirm], "Enter at 0 must not reach game");

            // While still holding Enter, Up and Cancel (X) still reach the game: player is never trapped.
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter, Key.UpArrow));
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atZero, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 11);
            Assert.AreEqual(0, GameInput.PressesSent[GilEntry.Confirm], "held Enter stays blocked");
            Assert.AreEqual(1, GameInput.PressesSent[GilEntry.Up], "Up still reaches game while Enter is held");

            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter, Key.X));
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atZero, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 12);
            Assert.AreEqual(1, GameInput.PressesSent[BattleMenuView.CancelKey], "Cancel still reaches game while Enter is held");

            // Release keyboard, test gamepad South (Confirm) at 0 gil is also withheld.
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            InputSystem.QueueStateEvent(pad, new GamepadState { buttons = 1u << (int)GamepadButton.South });
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atZero, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 13);
            Assert.AreEqual(0, input.SentPadButtonsForTest(0) & GameInput.PadConfirmAction,
                "gamepad Confirm at 0 must not reach game");
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
            input.Poll(game, focused: true, captured: false, update: 14);

            // While a mouse Confirm is in flight (ConfirmLocked) or an arrow tap is busy, keyboard Enter is also withheld even at amount > 0.
            var host = go.AddComponent<GameHost>();
            var atHundred = Pay(10000, 5, amount: 100, digit: 0);
            SetSharedGil(true, atHundred);
            panel.Render(atHundred, "Gil");
            panel.Request(100, confirm: true);
            panel.Walk(host, update: 15, playerPressed: false);
            Assert.IsTrue(panel.ConfirmLocked);

            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atHundred, input.IsScanTapBusy, GilPanel.AnyConfirmLocked);
            input.Poll(game, focused: true, captured: false, update: 16);
            Assert.AreEqual(0, GameInput.PressesSent[GilEntry.Confirm],
                "player Confirm while mouse Confirm is in flight must be withheld");

            // After unlocking Confirm and releasing Enter, a deliberate Enter at amount > 0 with idle taps goes through.
            panel.Hide();
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atHundred, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 17);

            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
            InputSystem.Update();
            BattleMenuView.ApplyGilInputGuard(true, atHundred, input.IsScanTapBusy, false);
            input.Poll(game, focused: true, captured: false, update: 18);
            Assert.AreEqual(1, GameInput.PressesSent[GilEntry.Confirm],
                "deliberate Enter at amount > 0 with no walk tap in flight reaches the game");
        }
        finally
        {
            panel.Hide();
            SetSharedGil(false, default);
            BattleMenuView.ApplyGilInputGuard(false, default, null, false);
            input.ReleaseHeld(game);
            input.Dispose();
            game.Dispose();
            UnityEngine.Object.DestroyImmediate(go);
            if (kb.added) InputSystem.RemoveDevice(kb);
            if (pad.added) InputSystem.RemoveDevice(pad);
            InputSystem.settings.backgroundBehavior = prevBg;
            GameInput.SuppressGameMouse = false;
        }
    }

    [Test]
    public void GilOpenHidesHelpBoxUntilPanelLayoutSettles()
    {
        var go = new GameObject("BattleMenuView gil help layout test");
        go.SetActive(false);
        var ui = go.AddComponent<Ui>();
        var root = new VisualElement();
        var view = new BattleMenuView(root, ui);
        var game = new FfxGame(false);
        try
        {
            var s = new Snapshot { Update = 42 };
            s.World.Battle = true;
            s.Menus.BattleWindow = 1;
            s.Menus.BattleDepth = 1;
            s.Menus.BattleCharacter = -1;
            s.Menus.BattleIds = new byte[] { 0x22, 0x31 };

            var entry = Pay(464275, 6, amount: 0, digit: 0);
            SetSharedGil(true, entry);
            BattleData.Shared.View.BattleActive = true;
            BattleData.Shared.View.ActingActor = BattleView.NoActor;
            BattleData.Shared.View.List.Depth = 1;
            BattleData.Shared.View.List.Count = 1;
            BattleData.Shared.View.List.Cells[0].Id = 0x3122;

            // Prime UiText._help cache for update 42 so BattleHelp(s) returns "How much?" without a live native game.
            var text = new UiText();
            text.Bind(game, 1);
            var helpField = typeof(UiText).GetField("_help", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object boxed = helpField.GetValue(text)!;
            var perUpdate = boxed.GetType();
            perUpdate.GetField("_read", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, true);
            perUpdate.GetField("_update", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, 42u);
            perUpdate.GetField("_glyphs", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, FFXU.Runtime.UI.Text.ButtonGlyphs.Version);
            perUpdate.GetField("_language", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, text.Language);
            perUpdate.GetField("_text", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, "How much?");
            helpField.SetValue(text, boxed);

            // Opening frame: panel has switched to the taller gil layout whose resolvedStyle.height is still stale/NaN.
            // The help box must stay hidden on this opening frame (including same-frame Place) so "How much?" never overlaps the title.
            view.Render(s, text);
            Assert.IsTrue(view.GilOpen);
            Assert.AreEqual(Visibility.Hidden, view.HelpBox.style.visibility.value,
                "help box must stay hidden on the opening frame until panel geometry resolves");
            view.Place();
            Assert.AreEqual(Visibility.Hidden, view.HelpBox.style.visibility.value,
                "same-frame Place must not reveal the help box before layout settles");

            // Once panel geometry resolves, OnPanelGeometryChanged (from GeometryChangedEvent) places and reveals the help box cleanly.
            view.OnPanelGeometryChanged();
            Assert.AreEqual(Visibility.Visible, view.HelpBox.style.visibility.value,
                "help box becomes visible once panel geometry resolves");
        }
        finally
        {
            view.Dispose();
            game.Dispose();
            SetSharedGil(false, default);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
