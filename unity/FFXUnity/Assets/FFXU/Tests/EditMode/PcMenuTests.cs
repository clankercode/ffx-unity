using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>The PC menu's Escape routing, its bindings model, and its per-frame paths' allocation.</summary>
    public sealed class PcMenuTests
    {
        private static Snapshot Field(ushort map = 70) => new Snapshot { World = new World { Map = map, PlayerControl = true } };

        [Test]
        public void EscapeOpensTheMenuInPlainFieldPlay() =>
            Assert.That(PcMenuRouting.Route(Field(), false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));

        [Test]
        public void EscapeOpensTheMenuInBattleAndCutscenes()
        {
            var battle = Field(); battle.World.Battle = true; battle.World.PlayerControl = false;
            Assert.That(PcMenuRouting.Route(battle, false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));
        }

        [Test]
        public void EscapeOnTheTitleOpensSettings() =>
            Assert.That(PcMenuRouting.Route(Field(PcMenuRouting.TitleMap), false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenSettings));

        [TestCase(0xbu)]
        [TestCase(0xcu)]
        [TestCase(0x11u)]
        public void EscapeOnTheTitleLoadPageGoesBack(uint state)
        {
            var title = Field(PcMenuRouting.TitleMap); title.Menus.SaveState = state;
            Assert.That(PcMenuRouting.Route(title, false), NUnit.Framework.Is.EqualTo(EscapeRoute.GameBack));
        }

        [TestCase(1u)]
        [TestCase(6u)]
        public void EscapeOnTheSaveScreenGoesBack(uint state)
        {
            var s = Field(); s.Menus.SaveState = state;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.GameBack));
        }

        [TestCase(0x2u, TestName = "Field menu")]
        [TestCase(0x1000u, TestName = "Weapon shop")]
        [TestCase(0x2000u, TestName = "Item shop")]
        [TestCase(0x4000u, TestName = "Name entry (slot 0xe)")]
        [TestCase(0x20000u, TestName = "Battle results")]
        public void EscapeOnGameMenusGoesBack(uint mask)
        {
            var s = Field(); s.Menus.MainMask = mask;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.GameBack));
        }

        [Test]
        public void EscapeOnTheSphereGridGoesBack()
        {
            var s = Field(); s.SphereGrid.Open = true;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.GameBack));
        }

        [Test]
        public void AnFfxuScreenHandlesItsOwnBack()
        {
            Assert.That(PcMenuRouting.Route(Field(), true), NUnit.Framework.Is.EqualTo(EscapeRoute.Screen));
            Assert.That(PcMenuRouting.Route(null, false), NUnit.Framework.Is.EqualTo(EscapeRoute.None));
        }

        [Test]
        public void AScreenThatClaimsEscapeKeepsTheMenuShut()
        {
            bool active = true;
            PcMenuRouting.EscapeClaimed = () => active;
            try
            {
                Assert.That(PcMenuRouting.Route(Field(), false), NUnit.Framework.Is.EqualTo(EscapeRoute.Screen));
                Assert.That(PcMenuRouting.Route(Field(PcMenuRouting.TitleMap), false), NUnit.Framework.Is.EqualTo(EscapeRoute.Screen));
                active = false;
                Assert.That(PcMenuRouting.Route(Field(), false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));
            }
            finally { PcMenuRouting.EscapeClaimed = null; }
        }

        [Test]
        public void IdleSaveMachineIsPlay()
        {
            var s = Field(); s.Menus.SaveState = 0xa;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));
        }

        /// <summary>
        /// The Al Bhed compilation sphere's merge ends in save state 0x14 (<c>save_done</c>), which has no screen
        /// (<see cref="SaveLoadView.MachineShowsScreen"/>): back in play, Esc opens FFXU's menu and the cutscene skip
        /// isn't blocked. Before, any state but 0 and 0xa counted as an open save screen here.
        /// </summary>
        [Test]
        public void TheSphereMergesEndStateIsPlay()
        {
            var s = Field(); s.Menus.SaveState = 0x14;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));
            Assert.That(CutsceneSkip.HasBlockingMenu(s), NUnit.Framework.Is.False);
            s.Menus.SaveState = 0x15;
            Assert.That(PcMenuRouting.Route(s, false), NUnit.Framework.Is.EqualTo(EscapeRoute.GameBack));
            Assert.That(CutsceneSkip.HasBlockingMenu(s), NUnit.Framework.Is.True);
        }

        [Test]
        public void PadViewOpensOnlyDuringPlay()
        {
            Assert.That(PcMenuRouting.PadOpens(EscapeRoute.OpenMenu), NUnit.Framework.Is.True);
            Assert.That(PcMenuRouting.PadOpens(EscapeRoute.GameBack), NUnit.Framework.Is.False);
            Assert.That(PcMenuRouting.PadOpens(EscapeRoute.Screen), NUnit.Framework.Is.False);
        }

        // ---- Bindings ----

        private const int Confirm = 0x2e, Cancel = 0x2d, Square = 0x2c;

        [Test]
        public void BindingSwapsWithTheActionThatHeldTheControl()
        {
            var prefs = new UserSettings();
            GameInput.Bind(prefs, Confirm, Cancel, false); // Confirm onto X: Cancel takes C
            Assert.That(GameInput.ControlOf(prefs, Confirm, false), NUnit.Framework.Is.EqualTo(Cancel));
            Assert.That(GameInput.ControlOf(prefs, Cancel, false), NUnit.Framework.Is.EqualTo(Confirm));
            GameInput.Bind(prefs, Cancel, Square, false); // Cancel onto Z: Square takes C; Confirm keeps X
            Assert.That(GameInput.ControlOf(prefs, Confirm, false), NUnit.Framework.Is.EqualTo(Cancel));
            Assert.That(GameInput.ControlOf(prefs, Cancel, false), NUnit.Framework.Is.EqualTo(Square));
            Assert.That(GameInput.ControlOf(prefs, Square, false), NUnit.Framework.Is.EqualTo(Confirm));
            Assert.That(GameInput.ActionOf(prefs, Cancel, false), NUnit.Framework.Is.EqualTo(Confirm));
        }

        [Test]
        public void BindingAnUnusedControlLeavesTheOldOneUnbound()
        {
            var prefs = new UserSettings();
            GameInput.Bind(prefs, Confirm, 0x17, false); // onto I, which sends nothing of the game's
            Assert.That(GameInput.ControlOf(prefs, Confirm, false), NUnit.Framework.Is.EqualTo(0x17));
            Assert.That(GameInput.ActionOf(prefs, 0x17, false), NUnit.Framework.Is.EqualTo(Confirm));
            Assert.That(GameInput.ActionOf(prefs, Confirm, false), NUnit.Framework.Is.EqualTo(0x17));
        }

        /// <summary>
        /// Release 185: a negative action reached the Controls page's binding rows. On a pad row Index shifted -1
        /// right forever (the EditMode run hung for an hour); on a key row ControlOf read table[-1]. Out-of-range
        /// actions and controls now read as unbound and leave the settings untouched.
        /// </summary>
        [Test, Timeout(5000)]
        public void OutOfRangeActionsReadAsUnboundAndNeverHang()
        {
            var prefs = new UserSettings { Keys = new int[256], PadButtons = new int[16] };
            foreach (bool pad in new[] { false, true })
                foreach (int bad in new[] { -1, -0x1000, int.MinValue, pad ? 0x10000 : 256 })
                {
                    Assert.That(GameInput.ControlOf(prefs, bad, pad), NUnit.Framework.Is.EqualTo(0), $"pad {pad} action {bad}");
                    Assert.That(GameInput.ActionOf(prefs, bad, pad), NUnit.Framework.Is.EqualTo(0), $"pad {pad} control {bad}");
                    Assert.That(GameInput.BindingName(prefs, bad, pad), NUnit.Framework.Is.EqualTo("Unbound"), $"pad {pad} name {bad}");
                    GameInput.Bind(prefs, bad, pad ? 0x1000 : Confirm, pad);
                    GameInput.Bind(prefs, pad ? 0x1000 : Confirm, bad, pad);
                }
            Assert.That(prefs.Keys, NUnit.Framework.Is.All.EqualTo(0), "bad binds leave the key table alone");
            Assert.That(prefs.PadButtons, NUnit.Framework.Is.All.EqualTo(0), "bad binds leave the pad table alone");
            Assert.That(GameInput.BindingName(prefs, Confirm, false), NUnit.Framework.Is.Not.EqualTo("Unbound"));
            Assert.That(GameInput.BindingName(prefs, 0x1000, true), NUnit.Framework.Is.EqualTo("South"));
        }

        [Test]
        public void PadBindingsSwapAndResetRestoresDefaults()
        {
            var prefs = new UserSettings();
            GameInput.Bind(prefs, 0x1000, 0x2000, true); // South onto East: East takes South
            Assert.That(GameInput.ActionOf(prefs, 0x2000, true), NUnit.Framework.Is.EqualTo(0x1000));
            Assert.That(GameInput.ActionOf(prefs, 0x1000, true), NUnit.Framework.Is.EqualTo(0x2000));
            Assert.That(GameInput.BindingName(prefs, 0x1000, true), NUnit.Framework.Is.EqualTo("East"));
            Assert.That(GameInput.BindingName(prefs, 0x20, true), NUnit.Framework.Is.EqualTo("Select"));
            prefs.Keys = Array.Empty<int>(); prefs.PadButtons = Array.Empty<int>();
            Assert.That(GameInput.ActionOf(prefs, 0x1000, true), NUnit.Framework.Is.EqualTo(0x1000));
            Assert.That(GameInput.BindingName(prefs, 0x1000, true), NUnit.Framework.Is.EqualTo("South"));
        }

        // ---- Settings ----

        [Test]
        public void AudioFieldsDefaultClampAndPersist()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var fresh = UserSettings.Load(dir);
                Assert.That(fresh.Background, NUnit.Framework.Is.EqualTo(1));
                Assert.That(fresh.Movies, NUnit.Framework.Is.EqualTo(1));
                Assert.That(fresh.MuteMusic, NUnit.Framework.Is.False);
                Assert.That(fresh.RenderScale, NUnit.Framework.Is.EqualTo(1));
                Assert.That(fresh.Upscaler, NUnit.Framework.Is.EqualTo(2));
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "settings.json"),
                    "{\"Background\":4,\"Movies\":-1,\"MuteVoice\":true,\"Voice\":0.4,\"ShowFps\":true}");
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.Background, NUnit.Framework.Is.EqualTo(1));
                Assert.That(loaded.Movies, NUnit.Framework.Is.Zero);
                Assert.That(loaded.MuteVoice, NUnit.Framework.Is.True);
                Assert.That(loaded.Voice, NUnit.Framework.Is.EqualTo(0.4f).Within(1e-6));
                Assert.That(loaded.ShowFps, NUnit.Framework.Is.True);
                loaded.Background = 0.25f; loaded.MuteMusic = true;
                loaded.Save(dir);
                loaded.Save(dir); // replaces the existing file
                var again = UserSettings.Load(dir);
                Assert.That(again.Background, NUnit.Framework.Is.EqualTo(0.25f).Within(1e-6));
                Assert.That(again.MuteMusic, NUnit.Framework.Is.True);
            }
            finally { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
        }

        // ---- Allocation: the menu's per-frame paths, on a standalone tree with no game ----

        private GameObject _host;
        private PauseView _view;
        private Snapshot _snapshot;

        private void Build()
        {
            _host = new GameObject("PC menu test");
            var ui = _host.AddComponent<Ui>(); // Awake does not run in EditMode: only the helpers are used
            var root = new VisualElement();
            _view = new PauseView(root, ui);
            _view.OpenForTest();
            _snapshot = Field();
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        }

        [Test]
        public void WarmUpDrawsTheFallbackGlyphsThenDropsThem()
        {
            // Review of B250: the symbols Lato lacks are drawn once from the fallback font in the hidden warm-up tree.
            _host = new GameObject("PC menu warm test");
            var ui = _host.AddComponent<Ui>();
            var root = new VisualElement();
            _view = new PauseView(root, ui);
            Assert.That(root.Query<Label>().Where(l => l.text == PauseView.FallbackGlyphs).ToList(), Is.Empty);
            _view.WarmUp(null);
            var warming = root.Query<Label>().Where(l => l.text == PauseView.FallbackGlyphs).ToList();
            Assert.That(warming, Has.Count.EqualTo(1));
            Assert.That(warming[0].resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void IdleOpenFrameDoesNotAllocate()
        {
            Build();
            var none = new PauseView.MenuKeys();
            for (int i = 0; i < 3; i++) { _view.HandleOpenInput(none); _view.TickOpen(_snapshot, false); _view.Options.Tick(true, i); }
            Assert.That(Allocations.Least(() =>
            {
                _view.HandleOpenInput(none);
                _view.TickOpen(_snapshot, false);
                _view.Options.Tick(true, 10);
            }), Is.EqualTo(0));
        }

        [Test]
        public void OptionsPanelCategoriesAndRowsDoNotAllocate()
        {
            Build();
            var options = _view.Options;
            options.Show(null, null); // reads every row once: the per-open cost, not navigation's
            void Walk()
            {
                for (int c = 0; c < OptionsPanel.Categories.Length; c++)
                {
                    options.SetCategory(c);
                    options.Navigate(false, false, true, false, false);  // into the rows (Right)
                    options.Navigate(false, true, false, false, false);  // down
                    options.Navigate(false, true, false, false, false);  // down
                    options.Navigate(true, false, false, false, false);  // up
                    options.Back();                                      // out to the categories
                }
                options.Navigate(false, true, false, false, false);      // next category, from the list
                options.Navigate(true, false, false, false, false);      // and back
            }
            Walk(); Walk();
            Assert.That(Allocations.Least(Walk), Is.EqualTo(0));
        }

        [Test]
        public void MovingBetweenRowsAndCategoriesDoesNotAllocate()
        {
            Build();
            var down = new PauseView.MenuKeys { Down = true };
            var up = new PauseView.MenuKeys { Up = true };
            var right = new PauseView.MenuKeys { Right = true };
            var back = new PauseView.MenuKeys { Back = true, Escape = true };
            var confirm = new PauseView.MenuKeys { Confirm = true };
            // Home → Settings, then through every category and into each page's rows once to warm caches.
            _view.HandleOpenInput(down); _view.HandleOpenInput(down); // past Saves (lane B14) to Settings
            Assert.That(_view.Cursor, NUnit.Framework.Is.EqualTo((int)PauseView.HomeRow.Settings));
            _view.HandleOpenInput(confirm); _view.TickOpen(_snapshot, false);
            for (int c = 0; c < OptionsPanel.Categories.Length; c++)
            {
                _view.HandleOpenInput(right); _view.HandleOpenInput(down); _view.HandleOpenInput(up);
                _view.HandleOpenInput(back); _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
            }
            Assert.That(Allocations.Least(() =>
            {
                for (int c = 0; c < OptionsPanel.Categories.Length; c++)
                {
                    _view.HandleOpenInput(right); _view.HandleOpenInput(down); _view.HandleOpenInput(up);
                    _view.HandleOpenInput(back); _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
                }
            }), Is.EqualTo(0));
        }

        /// <summary>Up and down on the Settings rail change the page, and the rail marks the new one (it stayed on
        /// the old category: the owner, 2026-12-04).</summary>
        [Test]
        public void TheCategoryRailFollowsUpAndDown()
        {
            Build();
            var down = new PauseView.MenuKeys { Down = true };
            var up = new PauseView.MenuKeys { Up = true };
            _view.HandleOpenInput(down); _view.HandleOpenInput(down); // past Saves (lane B14) to Settings
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true }); _view.TickOpen(_snapshot, false);
            Assert.That(_view.RailCursorForTest, NUnit.Framework.Is.EqualTo(0));
            _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
            Assert.That(_view.SettingsCategory, NUnit.Framework.Is.EqualTo(1));
            Assert.That(_view.RailCursorForTest, NUnit.Framework.Is.EqualTo(1), "the rail marks the page shown");
            _view.HandleOpenInput(up); _view.HandleOpenInput(up); _view.TickOpen(_snapshot, false);
            int last = OptionsPanel.Categories.Length - 1;
            Assert.That(_view.SettingsCategory, NUnit.Framework.Is.EqualTo(last), "up from the first wraps to the last");
            Assert.That(_view.RailCursorForTest, NUnit.Framework.Is.EqualTo(last));
        }

        [Test]
        public void HomeAndFeaturesPagesDoNotAllocate()
        {
            Build();
            var down = new PauseView.MenuKeys { Down = true };
            var up = new PauseView.MenuKeys { Up = true };
            // Warm: Home rows, then the Features page and back.
            for (int i = 0; i < 5; i++) { _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false); }
            _view.SelectHome(PauseView.HomeRow.Features); _view.TickOpen(_snapshot, false);
            _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
            _view.BackForTest(); _view.TickOpen(_snapshot, false);
            Assert.That(Allocations.Least(() =>
            {
                _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
                _view.HandleOpenInput(up); _view.TickOpen(_snapshot, false);
                _view.SelectHome(PauseView.HomeRow.Features); _view.TickOpen(_snapshot, false);
                _view.HandleOpenInput(down); _view.TickOpen(_snapshot, false);
                _view.BackForTest(); _view.TickOpen(_snapshot, false);
            }), Is.EqualTo(0));
        }

        [Test]
        public void AudioRowStepDoesNotAllocateExceptTheSave()
        {
            var parent = new VisualElement();
            float level = 0.5f; bool muted = false;
            var row = new PcMenuAudioRow(parent, "Music", () => level, () => muted, (v, m) => { level = v; muted = m; });
            row.Step(1); row.Step(-1); row.ToggleMute(); row.ToggleMute();
            Assert.That(Allocations.Least(() => { row.Step(1); row.Step(-1); row.ToggleMute(); row.ToggleMute(); }), Is.EqualTo(0));
            Assert.That(row.ValueText, NUnit.Framework.Is.EqualTo("50%"));
            row.ToggleMute();
            Assert.That(row.ValueText, NUnit.Framework.Is.EqualTo(PcMenuAudioRow.MutedText));
            Assert.That(level, NUnit.Framework.Is.EqualTo(0.5f), "muting keeps the level");
            row.Step(1);
            Assert.That(muted, NUnit.Framework.Is.False, "a step up unmutes");
        }

        /// <summary>Lane B526 (owner 2026-12-17): the wheel over a slider scrolls the Settings page; it must never
        /// change the slider. All three slider rows (audio, interface scale, subtitle size) let the event through
        /// unconsumed, while Left/Right and the pad still step the value.</summary>
        [Test]
        public void TheWheelOverASliderScrollsTheListAndNeverChangesTheValue()
        {
            var page = new VisualElement();

            float level = 0.5f; bool muted = false;
            var audio = new PcMenuAudioRow(page, "Music", () => level, () => muted, (v, m) => { level = v; muted = m; });
            Assert.That(SendWheel(audio.Root), Is.False, "the wheel is not consumed by the audio slider (it goes on to the page)");
            Assert.That(level, Is.EqualTo(0.5f).Within(1e-6f), "wheel up must not raise the level");
            Assert.That(muted, Is.False, "wheel must not unmute");

            float uiScale = 1f;
            var scale = new PcMenuScaleRow(page, "Interface scale", () => uiScale, v => uiScale = v);
            Assert.That(SendWheel(scale.Root), Is.False, "the wheel is not consumed by the scale slider");
            Assert.That(uiScale, Is.EqualTo(1f).Within(1e-6f), "wheel must not change the interface scale");

            float subtitle = SubtitleScale.Default;
            var subs = new PcMenuSubtitleScaleRow(page, "Subtitle size", () => subtitle, () => 1f, v => subtitle = v, pinned: false);
            Assert.That(SendWheel(subs.Root), Is.False, "the wheel is not consumed by the subtitle slider");
            Assert.That(subtitle, Is.EqualTo(SubtitleScale.Default).Within(1e-6f), "wheel must not change the subtitle size");

            // the keys and pad still step every slider
            audio.Step(1);
            Assert.That(level, Is.EqualTo(0.55f).Within(1e-4f), "Right still steps the audio level");
            scale.Step(1);
            Assert.That(uiScale, Is.Not.EqualTo(1f).Within(1e-6f), "Right still steps the interface scale");
            subs.Step(1);
            Assert.That(subtitle, Is.Not.EqualTo(SubtitleScale.Default).Within(1e-6f), "Right still steps the subtitle size");
        }

        private static bool SendWheel(VisualElement target)
        {
            using var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, -3f) });
            wheel.target = target;
            target.SendEvent(wheel);
            return wheel.isPropagationStopped;
        }

        /// <summary>Lane B182 (owner 2026-12-09): Settings opens on the page shown last (the Esc menu and the title share
        /// the panel's settings), and a page that no longer exists falls back to the first.</summary>
        [Test]
        public void SettingsOpensOnThePageShownLast()
        {
            Build();
            var options = _view.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);
            int audio = Array.IndexOf(OptionsPanel.Categories, "Audio");
            Assert.That(audio, Is.GreaterThan(0));
            options.SetCategory(audio);
            Assert.That(UserSettings.Current.SettingsPage, Is.EqualTo(audio));
            options.Hide();
            options.Show(null, null);
            Assert.That(options.Category, Is.EqualTo(audio), "reopened on the last page");
            Assert.That(OptionsPanel.RememberedPage(99, OptionsPanel.Categories.Length), Is.EqualTo(0));
            Assert.That(OptionsPanel.RememberedPage(-1, OptionsPanel.Categories.Length), Is.EqualTo(0));
            var copy = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(UserSettings.Current));
            Assert.That(copy.SettingsPage, Is.EqualTo(audio), "kept in settings.json for the next run");
        }

        /// <summary>
        /// The control: the count must see a known allocation on this Mono, or every "does not allocate" test
        /// above would pass on a counter that always reads 0. (The count is <see cref="Allocations.Least"/>:
        /// Unity's Is.Not.AllocatingGCMemory() also counts other threads' allocations and failed now and then.)
        /// </summary>
        [Test]
        public void TheAllocationCountSeesAKnownAllocation()
        {
            object sink = null;
            Assert.That(Allocations.Least(() => { sink = new byte[64]; }), Is.GreaterThan(0));
            Assert.That(sink, NUnit.Framework.Is.Not.Null);
        }

        [Test]
        public void RoutingDoesNotAllocate()
        {
            var s = Field();
            var route = EscapeRoute.None;
            route = PcMenuRouting.Route(s, false);
            Assert.That(Allocations.Least(() => { route = PcMenuRouting.Route(s, false); }), Is.EqualTo(0));
            Assert.That(route, NUnit.Framework.Is.EqualTo(EscapeRoute.OpenMenu));
        }

        [Test]
        public void InterfacePageHasShowRoomNumberRowThatTogglesPersistedSetting()
        {
            int saved = UserSettings.Current.Minimap.RoomNumber;
            try
            {
                UserSettings.Current.Minimap.RoomNumber = -1;
                Build();
                var options = _view.Options;
                options.Show(null, null);
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: room number", out string before), Is.True);
                Assert.That(before, Does.Contain(BuildFlavor.IsDev ? "On" : "Off"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Minimap: room number", 1), Is.True);
                Assert.That(UserSettings.Current.Minimap.RoomNumber, Is.EqualTo(BuildFlavor.IsDev ? 0 : 1));
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: room number", out string after), Is.True);
                Assert.That(after, Does.Contain(BuildFlavor.IsDev ? "Off" : "On"));
                // Step back so the in-memory setting is left as it started.
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Minimap: room number", 1), Is.True);
            }
            finally
            {
                UserSettings.Current.Minimap.RoomNumber = saved;
            }
        }
    }
}
