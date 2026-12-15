// FFXU (lane B387, close-buttons-doom-chip): EditMode tests for the Doom countdown on the battle status chips, in
// the aiming (target) box and in the target list's rows.
#nullable enable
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
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleStatusChipTests
    {
        private static ulong Mask(params int[] bits)
        {
            ulong m = 0;
            foreach (int bit in bits) m |= 1UL << bit;
            return m;
        }

        private static BattlerInfo Doomed(int count) => new BattlerInfo
        {
            Index = 0,
            HasStatusMask = true,
            StatusMask = Mask(BattleStatuses.BitDoom),
            HasStatusCounters = true,
            DoomCounter = count,
        };

        /// <summary>The texts of a row's visible children that carry <paramref name="className"/>.</summary>
        private static List<string> VisibleTexts(VisualElement row, string className)
        {
            var texts = new List<string>();
            for (int i = 0; i < row.childCount; i++)
            {
                var e = row[i];
                if (e.ClassListContains(className) && e.style.display.value != DisplayStyle.None) texts.Add(((Label)e).text);
            }
            return texts;
        }

        private static SensorState NoSensor()
        {
            var hdr = new byte[SensorState.HeaderBytes];
            BitConverter.GetBytes(SensorState.Magic).CopyTo(hdr, 0);
            BitConverter.GetBytes((ushort)SensorState.SupportedVersion).CopyTo(hdr, 4);
            BitConverter.GetBytes((ushort)SensorState.HeaderBytes).CopyTo(hdr, 6);
            BitConverter.GetBytes(1u).CopyTo(hdr, 8);
            hdr[12] = SensorState.FlagInBattle | SensorState.FlagHelpEnabled;
            hdr[13] = 0xff;
            hdr[29] = 0xff;
            var st = new SensorState();
            Assert.That(st.Parse(hdr, hdr.Length), Is.True);
            return st;
        }

        private static SensorView NewAimingBox(out VisualElement pillRow)
        {
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(new VisualElement(), helpBox, helpLabel, false);
            pillRow = helpBox.Q<VisualElement>("sensor-status-pills")!;
            return view;
        }

        // ---- the chip's text and count -------------------------------------------------------------------------------

        [Test]
        public void DoomChipTextCarriesTheCountAndAllocatesNothing()
        {
            Assert.That(BattleStatuses.FormatDoomChip(6), Is.EqualTo("Doom (6)"));
            Assert.That(BattleStatuses.FormatDoomChip(1), Is.EqualTo("Doom (1)"));
            Assert.That(BattleStatuses.FormatDoomChip(255), Is.EqualTo("Doom (255)"), "a byte's last count");
            Assert.That(BattleStatuses.FormatDoomChip(256), Is.EqualTo("Doom (255)"), "clamped, never out of the table");
            Assert.That(BattleStatuses.FormatDoomChip(-1), Is.EqualTo("Doom (0)"));
            Assert.That(BattleStatuses.FormatDoomChip(6), Is.SameAs(BattleStatuses.FormatDoomChip(6)), "one string per count, made once");

            var doom = new BattleStatusDef(BattleStatuses.BitDoom, "doom", "Doom", "Doom", BattleStatusKind.Debuff);
            var poison = new BattleStatusDef(BattleStatuses.BitPoison, "poison", "Poison", "Psn", BattleStatusKind.Debuff);
            string a = "", b = "", c = "";
            Allocations.None("BattleStatuses.ChipText / FormatDoomChip", () =>
            {
                a = BattleStatuses.ChipText(doom, doom.Label, 6);
                b = BattleStatuses.ChipText(doom, doom.ShortLabel, 6);
                c = BattleStatuses.ChipText(poison, poison.Label, 6);
            });
            Assert.That(a, Is.EqualTo("Doom (6)"), "the aiming box's long chip");
            Assert.That(b, Is.EqualTo("Doom (6)"), "the target list's short chip");
            Assert.That(c, Is.EqualTo("Poison"), "every other status keeps its label");
            Assert.That(BattleStatuses.ChipText(doom, doom.Label, 0), Is.EqualTo("Doom"), "no count known: the plain label");
        }

        [Test]
        public void DoomChipCountIsTheBadgeCountAndNothingWithoutDoomOrCounters()
        {
            var doomed = Doomed(6);
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(6), "the count B375's over-head badge reads");
            doomed.DoomCounter = 0;
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0));
            doomed.DoomCounter = 200;
            doomed.HasStatusCounters = false;
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0), "a view from before the counters (88 bytes): nothing is known");
            doomed.HasStatusCounters = true;
            doomed.StatusMask = Mask(BattleStatuses.BitPoison);
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0), "a stale counter without the Doom bit: nothing");
            Assert.That(BattleStatuses.DoomChipCount(null), Is.EqualTo(0), "no battler");
        }

        // ---- the aiming (target) box -------------------------------------------------------------------------------

        [Test]
        public void AimingBoxDoomPillCarriesTheCountAndFollowsTheTick()
        {
            var view = NewAimingBox(out var pillRow);
            var text = new UiText();
            var sensor = NoSensor();
            var doomed = Doomed(6);

            Assert.That(view.RenderTargetHelp(text, sensor, doomed, battleActive: true, magicId: 0), Is.True);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (6)" }));

            doomed.DoomCounter = 5; // the same status mask: the chip must still follow the count down
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (5)" }));

            doomed.StatusMask |= Mask(BattleStatuses.BitPoison);
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Poison", "Doom (5)" }),
                "the other statuses keep their labels, beside the Doom chip");

            // a view from before the counters: the plain label, as before this lane
            var old = new BattlerInfo { Index = 1, HasStatusMask = true, StatusMask = Mask(BattleStatuses.BitDoom) };
            view.RenderTargetHelp(text, sensor, old, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom" }));
        }

        [Test]
        public void AimingBoxDoomChipAllocatesNothingOnASteadyFrameOrATick()
        {
            var view = NewAimingBox(out var pillRow);
            var text = new UiText();
            var sensor = NoSensor();
            var doomed = Doomed(6);
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Allocations.None("SensorView.RenderTargetHelp with a Doom chip, steady aim frame",
                () => view.RenderTargetHelp(text, sensor, doomed, true, 0));
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (6)" }));

            doomed.DoomCounter = 5;
            Allocations.None("SensorView.RenderTargetHelp, the frame the Doom count ticks",
                () => view.RenderTargetHelp(text, sensor, doomed, true, 0));
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (5)" }));
        }

        // ---- the target list's rows (the party list) ----------------------------------------------------------------

        private sealed class Menu : IDisposable
        {
            private readonly GameObject _go;
            private readonly FfxGame _game;
            private readonly BattleView _view = BattleData.Shared.View;
            internal readonly Snapshot Snap = new Snapshot { Update = 42 };

            internal BattleMenuView MenuView { get; }
            internal UiText Text { get; } = new UiText();
            internal BattlerInfo Battler { get; }

            internal Menu()
            {
                _go = new GameObject("Doom chip target list test");
                _go.SetActive(false);
                MenuView = new BattleMenuView(new VisualElement(), _go.AddComponent<Ui>());
                _game = new FfxGame(false);
                Text.Bind(_game, 1);
                // a target pick over the party (the game's own list for the side), with one battler under the cursor
                Snap.World.Battle = true;
                Snap.Menus.BattleIds = Array.Empty<byte>();
                Snap.Menus.BattleTarget.Open = true;
                Snap.Menus.BattleTarget.Side = 0;
                Snap.Menus.BattleTarget.Character = 0;
                Snap.Menus.BattleTarget.Mask = 1;
                Snap.Menus.BattleTarget.Count = 1;
                Snap.Battlers.Add(new Battler { Index = 0, Exists = true });
                _view.List.Open = false; // no command list of its own: what another test may have left does not count
                _view.HasTargetLists = false; // as with an older native library: the rows come from the snapshot's battlers
                _view.BattleActive = true;
                _view.ActingActor = BattleView.NoActor;
                Battler = _view.Battlers[0];
                Battler.Index = 0;
                Battler.HasStatusMask = true;
                Battler.HasStatusCounters = true;
                Battler.StatusMask = Mask(BattleStatuses.BitDoom);
                Battler.DoomCounter = 6;
                _view.BattlerCount = 1;
            }

            internal List<string> RowTags()
            {
                var strip = MenuView.Targets.RowElement(0)?.Q(className: "target-statuses");
                Assert.That(strip, Is.Not.Null, "the first target row has its status strip");
                return VisibleTexts(strip!, "target-status-tag");
            }

            /// <summary>The row strips' own pass, as <c>Render</c> runs it each frame, through a delegate made once (so
            /// the call itself cannot be what allocates).</summary>
            internal Action StripPass()
            {
                var m = typeof(BattleMenuView).GetMethod("RenderTargetRowStatuses", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(m, Is.Not.Null, "BattleMenuView.RenderTargetRowStatuses");
                return (Action)m.CreateDelegate(typeof(Action), MenuView);
            }

            public void Dispose()
            {
                MenuView.Dispose();
                _game.Dispose();
                _view.BattlerCount = 0;
                _view.BattleActive = false;
                UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        [Test]
        public void TargetListDoomTagCarriesTheCountAndFollowsTheTick()
        {
            using var menu = new Menu();
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.MenuView.Targets.RowElement(0), Is.Not.Null, "the party's row is listed");
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));

            menu.Battler.DoomCounter = 5;
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (5)" }), "the same mask: the tag still follows the count");

            menu.Battler.StatusMask = Mask(BattleStatuses.BitSleep, BattleStatuses.BitDoom);
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Slp", "Doom (5)" }), "other statuses keep their short tags");

            menu.Battler.HasStatusCounters = false; // a view from before the counters
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Slp", "Doom" }), "the plain tag, as before this lane");
        }

        [Test]
        public void TargetListDoomTagAllocatesNothingOnASteadyFrameOrATick()
        {
            using var menu = new Menu();
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));
            var pass = menu.StripPass();
            Allocations.None("target list status strips, steady frame", pass);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));

            menu.Battler.DoomCounter = 4;
            Allocations.None("target list status strips, the frame the Doom count ticks", pass);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (4)" }));
        }
    }
}
