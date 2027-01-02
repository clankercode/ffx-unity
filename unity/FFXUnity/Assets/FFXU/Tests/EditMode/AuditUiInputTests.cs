#nullable enable
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.Shop;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Audit UI-1, UI-2, UI-7 and AMF-2: preview dismiss must not spend a move, overlay presses stay in FFXU,
    /// an illegal sphere is not confirmed, and a key already held does not cancel click-to-move.
    /// </summary>
    public sealed class AuditUiInputTests
    {
        private const int ItemPower = 0x2046;

        [Test]
        public void HeldKeyDoesNotCancelWalk_NewPressAndWasdDo()
        {
            Assert.That(GameInput.KeyCancelsWalk(blocked: false, wasPressedThisFrame: false, sawPressEvent: false), Is.False,
                "Shift already held is not a press");
            Assert.That(GameInput.KeyCancelsWalk(blocked: false, wasPressedThisFrame: true, sawPressEvent: false), Is.True,
                "a key that goes down this frame cancels, including WASD and the arrows");
            Assert.That(GameInput.KeyCancelsWalk(blocked: false, wasPressedThisFrame: false, sawPressEvent: true), Is.True,
                "the same-frame press collector still counts");
            Assert.That(GameInput.KeyCancelsWalk(blocked: true, wasPressedThisFrame: true, sawPressEvent: true), Is.False,
                "a key FFXU withheld is not the player's cancel");

            string poll = File.ReadAllText(Path.Combine(RepoRoot(), "unity/FFXUnity/Assets/FFXU/Runtime/GameInput.cs"));
            Assert.That(poll, Does.Contain("KeyCancelsWalk(_blockedKeys[source], key.wasPressedThisFrame, _eventKeySawPress[source])"),
                "the walk-cancel flag is fed from new presses, not from isPressed");
        }

        [Test]
        public void OverlayPressInsideUsesTheFullLayerBounds()
        {
            var layer = new Rect(0f, 0f, 1920f, 1080f);
            var panel = new Rect(400f, 200f, 800f, 600f);
            var margin = new Vector2(20f, 20f);
            var row = new Vector2(500f, 400f);
            var outside = new Vector2(2000f, 20f);

            Assert.That(GameInput.OverlayPressInside(true, layer, margin), Is.True, "margin of the full-screen layer is claimed");
            Assert.That(GameInput.OverlayPressInside(true, layer, row), Is.True, "a row inside the panel is claimed too");
            Assert.That(GameInput.OverlayPressInside(true, panel, margin), Is.False, "the panel alone would miss the margin");
            Assert.That(GameInput.OverlayPressInside(false, layer, row), Is.False, "a closed overlay claims nothing");
            Assert.That(GameInput.OverlayPressInside(true, new Rect(0f, 0f, 0f, 0f), row), Is.False, "an unlaid-out layer claims nothing");
            Assert.That(GameInput.OverlayPressInside(true, layer, outside), Is.False);
        }

        [Test]
        public void MenuOverlayLayersTakePressesIncludingTheMargin()
        {
            var root = new VisualElement();
            var shop = new ShopView(root, null);
            var items = new ItemsPage(root, null);
            using var gear = new EquipmentPage(root, null);
            var abilities = new AbilitiesPage(root, null);
            var arena = new ArenaPage(root, null);
            var formation = new FormationView(root);
            var picker = new PartyPickerView(root);

            AssertLayer(root, "shop-layer");
            AssertLayer(root, "items-layer");
            AssertLayer(root, "equipment-layer");
            AssertLayer(root, "abilities-layer");
            AssertLayer(root, "arena-layer");
            AssertLayer(root, "formation-layer");

            Assert.That(ShopView.ClaimsPress(new Vector2(10f, 10f)), Is.False, "a closed shop does not claim");
            Assert.That(items.ClaimsPress(new Vector2(10f, 10f)), Is.False);
            Assert.That(gear.ClaimsPress(new Vector2(10f, 10f)), Is.False);
            Assert.That(abilities.ClaimsPress(new Vector2(10f, 10f)), Is.False);
            Assert.That(arena.ClaimsPress(new Vector2(10f, 10f)), Is.False);
            Assert.That(formation.ClaimsPress(new Vector2(10f, 10f)), Is.False);
            Assert.That(picker.ClaimsPress(new Vector2(10f, 10f)), Is.False, "the picker claims only while its layer is shown");
            Assert.That(root.Q("picker-layer").pickingMode, Is.EqualTo(PickingMode.Ignore),
                "a hidden picker must not eat field clicks");

            var row = root.Q("shop-tab-0");
            Assert.That(row, Is.Not.Null);
            Assert.That(row.pickingMode, Is.EqualTo(PickingMode.Position), "a shop row still takes its own click");

            string input = File.ReadAllText(Path.Combine(RepoRoot(), "unity/FFXUnity/Assets/FFXU/Runtime/GameInput.cs"));
            Assert.That(input, Does.Contain("FieldMenuView.ClaimsMenuPress(at)"), "MousePoll asks the field overlays");
            Assert.That(input, Does.Contain("ShopView.ClaimsPress(at)"), "MousePoll asks the shop");
            Assert.That(File.ReadAllText(Path.Combine(RepoRoot(),
                "unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerView.cs")),
                Does.Contain("_layer.pickingMode = show ? PickingMode.Position : PickingMode.Ignore"));
        }

        [Test]
        public void ConfirmDuringPreviewDismissDoesNotStartAutoFill()
        {
            Assert.That(SphereGridView.ConfirmStartsAutoFill(true, true, dismissing: false), Is.True,
                "confirm on the preview still starts Auto-fill");
            Assert.That(SphereGridView.ConfirmStartsAutoFill(true, true, dismissing: true), Is.False,
                "a confirm that arrived while the preview was only being dismissed does not start the sweep");
            Assert.That(SphereGridView.ConfirmStartsAutoFill(false, true, dismissing: false), Is.False);
            Assert.That(SphereGridView.ClaimsPreviewPress(), Is.False, "no preview is up");

            string view = File.ReadAllText(Path.Combine(RepoRoot(), "unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGridView.cs"));
            Assert.That(view, Does.Contain("GameInput.WithholdLeftMouse()"), "the dismiss click is withheld from the game");
            Assert.That(view, Does.Contain("if (PreviewingFill)"), "a preview click does not fall through to node selection");
        }

        [Test]
        public void SphereCannotLandOnALockOrAnActivatedNode()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(joinedMask: 0x01);
            board.SetKind(1, bits: 0x8000, glyph: 0x12); // Lv.1 lock
            board.SetKind(2, bits: 0x0001, amount: 4, glyph: 0x02); // Strength +4
            board.SetKind(3, bits: 0, glyph: 0x01); // empty
            board.AddNode(0, 0, 1);
            board.AddNode(30, 0, 2, actMask: 0x01);
            board.AddNode(60, 0, 2);
            board.AddNode(90, 0, 3);
            board.AddSphere((ushort)ItemPower, sphereId: 0, count: 2, behaviour: 1, activates: 0x0103);
            board.SetCharacter(0, node: 0, slvAvail: 4);

            Assert.That(SphereGridPlanner.SphereCanLand(board, 0, ItemPower, 0, out string lockWhy), Is.False);
            Assert.That(lockWhy, Does.Contain("lock"));
            Assert.That(SphereGridPlanner.SphereCanLand(board, 0, ItemPower, 1, out string litWhy), Is.False);
            Assert.That(litWhy, Is.EqualTo("Already activated"));
            Assert.That(SphereGridPlanner.SphereCanLand(board, 0, ItemPower, 2, out _), Is.True,
                "a matching unactivated node is still legal");
            Assert.That(SphereGridPlanner.SphereCanLand(board, 0, ItemPower, 3, out string emptyWhy), Is.False);
            Assert.That(emptyWhy, Does.Contain("empty"));
        }

        [Test]
        public void DriverAnswersUnexpectedConfirmMoveWithNo()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(joinedMask: 0x01);
            board.SetKind(1, bits: 0x0001, amount: 4);
            board.AddNode(0, 0, 1, flags: 0x03);
            board.AddNode(30, 0, 1, flags: 0x03);
            board.SetCharacter(0, node: 0, slvAvail: 4);
            board.CursorNode = 0;

            var panel = new SphereGridPanel
            {
                Open = true,
                Shown = true,
                Panel = SphereGridPanel.ConfirmPanel,
                Handler = SphereGridBoard.HandlerActivate,
                Cursor = 0,
                Columns = 1,
                EntryCount = 2,
                Scroll = 0,
            };
            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(0, 1, confirm: true), Is.True);

            var taps = new List<int>();
            driver.Tick(board, panel, false, false, 1.0, (scan, hold) => taps.Add(scan));

            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanDown }),
                "the stray yes/no is moved to No, not cancelled onto Yes");
        }

        [Test]
        public void DriverCancelsUnexpectedItemTargetInsteadOfConfirmingYes()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(joinedMask: 0x01);
            board.SetKind(1, bits: 0x0001, amount: 4);
            board.AddNode(0, 0, 1, flags: 0x03);
            board.AddNode(30, 0, 1, flags: 0x03);
            board.SetCharacter(0, node: 0, slvAvail: 4);
            board.StateRva = SphereGridBoard.RvaItemTarget;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(0, 1), Is.True);
            var taps = new List<int>();
            driver.Tick(board, null, false, false, 1.0, (scan, hold) => taps.Add(scan));

            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanCancel }));
            Assert.That(driver.Active, Is.True, "the goal backs out before it fails");
        }

        [Test]
        public void DriverDoesNotConfirmAnIllegalSphere()
        {
            var board = IllegalPowerBoard();
            var driver = new SphereGridDriver();
            Assert.That(driver.StartUseSphere(0, ItemPower, 0), Is.True);
            var taps = new List<int>();
            driver.Tick(board, null, false, false, 1.0, (scan, hold) => taps.Add(scan));

            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanCancel }),
                "the confirming tap is Cancel, not Confirm: " + string.Join(",", taps));
        }

        [Test]
        public void DriverStillConfirmsALegalSphere()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(joinedMask: 0x01);
            board.SetKind(2, bits: 0x0001, amount: 4, glyph: 0x02);
            board.AddNode(0, 0, 2, flags: 0x03);
            board.AddSphere((ushort)ItemPower, 0, count: 2, behaviour: 1, activates: 0x0103);
            board.SetCharacter(0, node: 0, slvAvail: 4);
            board.CursorNode = 0;
            board.CamX = 0f;
            board.CamY = 0f;
            board.StateRva = SphereGridBoard.RvaItemTarget;
            board.SelectedSphereItem = ItemPower;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartUseSphere(0, ItemPower, 0), Is.True);
            var taps = new List<int>();
            driver.Tick(board, null, false, false, 1.0, (scan, hold) => taps.Add(scan));
            Assert.That(taps, Has.Member(SphereGridDriver.ScanConfirm), "a matching node is still confirmed");
            Assert.That(taps, Has.No.Member(SphereGridDriver.ScanCancel));
        }

        private static SphereGridBoard IllegalPowerBoard()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(joinedMask: 0x01);
            board.SetKind(1, bits: 0x8000, glyph: 0x12);
            board.AddNode(0, 0, 1, flags: 0x03);
            board.AddSphere((ushort)ItemPower, 0, count: 2, behaviour: 1, activates: 0x0103);
            board.SetCharacter(0, node: 0, slvAvail: 4);
            board.CursorNode = 0;
            board.CamX = 0f;
            board.CamY = 0f;
            board.StateRva = SphereGridBoard.RvaItemTarget;
            board.SelectedSphereItem = ItemPower;
            return board;
        }

        private static void AssertLayer(VisualElement root, string name)
        {
            var layer = root.Q(name);
            Assert.That(layer, Is.Not.Null, name);
            Assert.That(layer.pickingMode, Is.EqualTo(PickingMode.Position), name + " claims margin clicks");
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "tools/unity.sh")))
                dir = dir.Parent;
            Assert.That(dir, Is.Not.Null, "repo root");
            return dir!.FullName;
        }
    }
}
