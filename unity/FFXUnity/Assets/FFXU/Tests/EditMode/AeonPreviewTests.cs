using System.Collections.Generic;
using System.Linq;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B189: the aeon preview card's data ("FXAE" from <c>ffxu_battle_aeons</c>): its layout as the header documents
    /// it, bounds (a short or lying buffer reads as no aeons), change detection that ignores the update number, which
    /// cell the card follows, and which lists count as a Summon list. Made-up values only.
    /// </summary>
    public sealed class AeonPreviewTests
    {
        private sealed class Aeon
        {
            public byte Index, Flags, Mode, Gauge, GaugeMax;
            public int Hp, MaxHp, Mp, MaxMp;
            public byte[] Stats = new byte[8];
            public short Slot = -1;
            public ushort Model;
            public ushort[] Commands = new ushort[0], Overdrives = new ushort[0];
        }

        private static byte[] Encode(uint update, IList<byte[]> labels, params Aeon[] aeons)
        {
            var b = new List<byte>();
            void U16(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }
            void U32(uint v) { for (int i = 0; i < 4; i++) b.Add((byte)(v >> (8 * i))); }
            U32(AeonPreviewModel.Magic); U16(1); U16(40); U32(update);
            b.Add((byte)aeons.Length); b.Add((byte)labels.Count); b.Add(0); b.Add(0);
            foreach (var l in labels) { b.Add((byte)l.Length); b.AddRange(l); }
            foreach (var a in aeons)
            {
                b.AddRange(new[] { a.Index, a.Flags, a.Mode, a.Gauge, a.GaugeMax, (byte)a.Commands.Length, (byte)a.Overdrives.Length, (byte)0 });
                foreach (var v in new[] { a.Hp, a.MaxHp, a.Mp, a.MaxMp }) U32((uint)v);
                b.AddRange(a.Stats);
                U16(a.Slot); U16(a.Model); U32(0);
                foreach (var id in a.Commands) U16(id);
                foreach (var id in a.Overdrives) U16(id);
            }
            return b.ToArray();
        }

        // ---- lane B435 (owner report 2026-12-16 04:3 hiku15: "Magus Sisters aeon avatar shows only 1 sister, not all 3") ----

        private static Aeon Sister(byte index, ushort model) => new Aeon
        {
            Index = index, Flags = 1, Mode = 0, Gauge = 10, GaugeMax = 20, Hp = 1300, MaxHp = 1300, Mp = 20, MaxMp = 20, Model = model,
        };

        private static string Rule(string uss, string selector)
        {
            var m = System.Text.RegularExpressions.Regex.Match(uss, @"(?m)^" + System.Text.RegularExpressions.Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            return m.Success ? m.Groups[1].Value : "";
        }

        [Test]
        public void MagusSistersPageShowsThreePicturesAndAsksForTheThreeModels()
        {
            var safe = new VisualElement(); // the card hangs here; the second tree only lends its style sheet
            var pane = new AeonPreviewPane(safe, new VisualElement());
            try
            {
                Assert.That(pane.SisterPicturesShown, Is.Zero, "no sisters before the page");
                Assert.That(safe.Query(className: "ap-sister-avatar").ToList().Count, Is.EqualTo(3), "a picture for each sister in the head");
                var aeons = new AeonPreviewModel();
                byte[] buffer = Encode(1, Labels, Valefor(), Sister(15, 0x1010), Sister(16, 0x1011), Sister(17, 0x1012));
                Assert.That(aeons.Parse(buffer, buffer.Length), Is.True);
                Assert.That(aeons.Find(15), Is.Not.Null, "the buffer lists Cindy");
                Assert.That(aeons.Find(17), Is.Not.Null, "and Mindy");
                Assert.That(AeonPreviewPane.SisterModelsOf(aeons), Is.EqualTo(new[] { 0x1010, 0x1011, 0x1012 }),
                    "each sister asks for her own model, Cindy, Sandy and Mindy in order");
            }
            finally { pane.Dispose(); }
        }

        [Test]
        public void MagusSistersHeadIsARowOfThreeRoundPicturesInTheStyleSheet()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-aeon-preview.uss");
            string row = Rule(uss, ".ap-sisters"), avatar = Rule(uss, ".ap-sister-avatar");
            Assert.That(row, Does.Contain("flex-direction: row"), "the three pictures sit beside each other");
            Assert.That(row, Does.Contain("flex-shrink: 0"), "the head keeps them however long the title");
            Assert.That(avatar, Does.Contain("width: 48px"), "a sister's picture is 48 wide");
            Assert.That(avatar, Does.Contain("height: 48px"), "and 48 tall");
            Assert.That(avatar, Does.Contain("border-radius: 24px"), "round");
            Assert.That(Rule(uss, ".ap-sisters-on .ap-name"), Does.Contain("font-size: 17px"), "the title makes room");
        }

        private static Aeon Valefor() => new Aeon
        {
            Index = 8, Flags = 1, Mode = 0, Gauge = 12, GaugeMax = 20, Hp = 1092, MaxHp = 1092, Mp = 18, MaxMp = 22,
            Stats = new byte[] { 17, 15, 14, 18, 10, 17, 22, 13 }, Model = 0x1004,
            Commands = new ushort[] { 0x3001, 0x3002, 0x3017 }, Overdrives = new ushort[] { 0x3040 },
        };

        private static Aeon Ifrit() => new Aeon
        {
            Index = 9, Flags = 1 | 4, Gauge = 0, GaugeMax = 20, Hp = 400, MaxHp = 1250, Mp = 0, MaxMp = 15,
            Stats = new byte[] { 26, 23, 14, 10, 6, 17, 6, 15 }, Slot = 0, Model = 0x1005,
            Commands = new ushort[] { 0x3004 }, Overdrives = new ushort[] { 0x3041 },
        };

        private static readonly byte[][] Labels =
        {
            new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 }, new byte[] { 4 }, new byte[] { 5 },
            new byte[] { 6 }, new byte[] { 7 }, new byte[] { 8 }, new byte[] { 9, 9 }, new byte[] { 10, 10, 10 },
        };

        [Test]
        public void TheRecordsReadAsTheHeaderDocumentsThem()
        {
            var m = new AeonPreviewModel();
            var bytes = Encode(5, Labels, Valefor(), Ifrit());
            Assert.That(m.Parse(bytes, bytes.Length), Is.True);
            Assert.That(m.Count, Is.EqualTo(2));
            var v = m.Find(8)!;
            Assert.That(AeonPreviewModel.Describe(v), Is.EqualTo(
                "aeon 8 hp 1092/1092 mp 18/22 od 12/20 mode 0 str 17 def 15 mag 14 mdef 18 agi 10 luck 17 eva 22 acc 13 "
                + "cmds 3 ods 1 flags 1 slot -1 model 1004"));
            Assert.That(new[] { v.Commands[0], v.Commands[1], v.Commands[2], v.Overdrives[0] },
                Is.EqualTo(new ushort[] { 0x3001, 0x3002, 0x3017, 0x3040 }));
            var i = m.Find(9)!;
            Assert.That((i.Hp, i.MaxHp, i.Slot, i.InBattle, i.Ko, i.Joined), Is.EqualTo((400, 1250, 0, true, false, true)));
            Assert.That(m.Find(10), Is.Null);
            Assert.That(m.Labels[AeonPreviewModel.CommandsCaption], Is.EqualTo(new byte[] { 9, 9 }));
            Assert.That(m.Labels[AeonPreviewModel.OverdrivesCaption], Is.EqualTo(new byte[] { 10, 10, 10 }));
        }

        [Test]
        public void ANewUpdateWithTheSameValuesIsNoChangeButANewValueIs()
        {
            var m = new AeonPreviewModel();
            var first = Encode(5, Labels, Valefor());
            m.Parse(first, first.Length);
            int version = m.Version;
            var again = Encode(6, Labels, Valefor());
            Assert.That(m.Parse(again, again.Length), Is.True);
            Assert.That(m.Version, Is.EqualTo(version), "only the update number changed");
            var hurt = Valefor(); hurt.Hp = 900;
            var changed = Encode(7, Labels, hurt);
            m.Parse(changed, changed.Length);
            Assert.That(m.Version, Is.Not.EqualTo(version));
            Assert.That(m.Find(8)!.Hp, Is.EqualTo(900));
        }

        [Test]
        public void ShortOrLyingBytesReadAsNoAeons()
        {
            var m = new AeonPreviewModel();
            var good = Encode(1, Labels, Valefor(), Ifrit());
            m.Parse(good, good.Length);
            // cut anywhere inside: never a half-read aeon, never an exception
            for (int cut = 0; cut < good.Length; cut++)
            {
                Assert.That(m.Parse(good, cut), Is.False, $"cut at {cut}");
                Assert.That(m.Count, Is.EqualTo(0));
                m.Parse(good, good.Length);
            }
            var tooMany = (byte[])good.Clone(); tooMany[12] = 11;
            Assert.That(m.Parse(tooMany, tooMany.Length), Is.False);
            var longList = Valefor(); longList.Commands = new ushort[33];
            var overlong = Encode(1, Labels, longList);
            Assert.That(m.Parse(overlong, overlong.Length), Is.False);
            var wrongMagic = (byte[])good.Clone(); wrongMagic[0] ^= 1;
            Assert.That(m.Parse(wrongMagic, wrongMagic.Length), Is.False);
            Assert.That(m.Parse(good, good.Length + 1), Is.False, "a length past the buffer");
        }

        [Test]
        public void NoSummonListReadsAsNoAeons()
        {
            var m = new AeonPreviewModel();
            var empty = Encode(3, new byte[0][]);
            Assert.That(m.Parse(empty, empty.Length), Is.True);
            Assert.That(m.Count, Is.EqualTo(0));
            Assert.That(m.Labels[0], Is.Null);
        }

        private static CommandList List(params int[] ids)
        {
            var l = new CommandList { Open = true, Count = ids.Length };
            for (int i = 0; i < ids.Length; i++) l.Cells[i].Id = ids[i];
            return l;
        }

        [Test]
        public void OnlyAListOfAeonsIsASummonList()
        {
            Assert.That(BattleData.SummonListOpen(List(8, 9, 10)), Is.True);
            Assert.That(BattleData.SummonListOpen(List(8, 9, AeonPreviewPane.MagusSisters)), Is.True, "Summon list with Magus Sisters (0x30ff)");
            Assert.That(BattleData.SummonListOpen(List(ListCell.Empty, 12)), Is.True, "Grand Summon after a blank cell");
            Assert.That(BattleData.SummonListOpen(List(0x3001, 0x3002)), Is.False, "a magic list");
            Assert.That(BattleData.SummonListOpen(List(1, 2)), Is.False, "party members (Change)");
            Assert.That(BattleData.SummonListOpen(List(8, 0x3001)), Is.False, "a mixed list: the native reader reads none");
            Assert.That(BattleData.SummonListOpen(List(AeonPreviewPane.MagusSisters, 0x3001)), Is.False, "Magus Sisters mixed with a normal command");
            Assert.That(BattleData.SummonListOpen(List(ListCell.Empty)), Is.False, "only blank cells");
            Assert.That(BattleData.SummonListOpen(List()), Is.False);
            var shut = List(8); shut.Open = false;
            Assert.That(BattleData.SummonListOpen(shut), Is.False);
        }

        [Test]
        public void MagusSistersCellResolvesToCindyWhenThreeSistersArePresent()
        {
            var m = new AeonPreviewModel();
            var cindy = new Aeon { Index = 15, Flags = 1, Hp = 3000, MaxHp = 3000, Mp = 50, MaxMp = 50, Gauge = 10, GaugeMax = 20 };
            var sandy = new Aeon { Index = 16, Flags = 1, Hp = 2500, MaxHp = 2500, Mp = 80, MaxMp = 80, Gauge = 5, GaugeMax = 20 };
            var mindy = new Aeon { Index = 17, Flags = 1, Hp = 2000, MaxHp = 2000, Mp = 120, MaxMp = 120, Gauge = 20, GaugeMax = 20 };
            var bytes = Encode(2, Labels, Valefor(), cindy, sandy, mindy);
            Assert.That(m.Parse(bytes, bytes.Length), Is.True);
            var list = List(8, AeonPreviewPane.MagusSisters);
            Assert.That(AeonPreviewPane.IsMagusSistersCell(list, 0), Is.False);
            Assert.That(AeonPreviewPane.IsMagusSistersCell(list, 1), Is.True);
            Assert.That(AeonPreviewPane.AeonAt(list, m, 1)!.Index, Is.EqualTo(15));
            Assert.That(m.Find(16)!.Hp, Is.EqualTo(2500));
            Assert.That(m.Find(17)!.Gauge, Is.EqualTo(20));
        }

        [Test]
        public void TheCardFollowsTheHoverWalkThenTheCursor()
        {
            var m = new AeonPreviewModel();
            var bytes = Encode(1, Labels, Valefor(), Ifrit());
            m.Parse(bytes, bytes.Length);
            var list = List(8, 9, ListCell.Empty);
            Assert.That(AeonPreviewPane.CardCell(-1, 0), Is.EqualTo(0));
            Assert.That(AeonPreviewPane.CardCell(1, 0), Is.EqualTo(1), "the mouse is walking the cursor to row 1");
            Assert.That(AeonPreviewPane.AeonAt(list, m, 1)!.Index, Is.EqualTo(9));
            Assert.That(AeonPreviewPane.AeonAt(list, m, 2), Is.Null, "a blank cell");
            Assert.That(AeonPreviewPane.AeonAt(list, m, -1), Is.Null);
            Assert.That(AeonPreviewPane.AeonAt(List(0x3001), m, 0), Is.Null, "not an aeon id");
        }

        [Test]
        public void TheCardsStyleSheetImportsWithoutErrors()
        {
            var sheet = UnityEngine.Resources.Load<UnityEngine.UIElements.StyleSheet>("ffxu-aeon-preview");
            Assert.That(sheet, Is.Not.Null);
            Assert.That(sheet.importedWithErrors, Is.False, "ffxu-aeon-preview.uss has import errors");
            Assert.That(sheet.importedWithWarnings, Is.False, "ffxu-aeon-preview.uss has import warnings");
        }

        [Test]
        public void TheCardFitsBesideTheWindowAt16By9And21By9AndShrinksInASmallWindow()
        {
            // a Summon window at the bottom-left, the party panel to its right, the turn order at the top-left
            var card = new UnityEngine.Vector2(AeonPreviewPane.Width, 400);
            foreach (var (safe, where) in new[]
            {
                (new UnityEngine.Vector2(1920, 1080), "16:9"), (new UnityEngine.Vector2(2520, 1080), "21:9"),
            })
            {
                var window = new UnityEngine.Rect(24, safe.y - 24 - 300, 420, 300);
                var party = new UnityEngine.Rect(safe.x - 24 - 560, safe.y - 24 - 180, 560, 180);
                var ctb = new UnityEngine.Rect(24, 24, 120, 520);
                var fit = GearPlacement.Fit(safe, card, 24, AeonPreviewPane.Gap, window, default, party, ctb);
                Assert.That(fit, Is.Not.Null, where);
                Assert.That(fit!.Value.Scale, Is.EqualTo(1f), where);
                var box = new UnityEngine.Rect(fit.Value.Pos, card * fit.Value.Scale);
                Assert.That(box.Overlaps(window) || box.Overlaps(party) || box.Overlaps(ctb), Is.False, where);
            }
            // 1280 x 720 with the same boxes: it still fits, smaller if it must, and never covers one
            var small = new UnityEngine.Vector2(1280, 720);
            var w = new UnityEngine.Rect(24, small.y - 24 - 300, 420, 300);
            var p = new UnityEngine.Rect(small.x - 24 - 440, small.y - 24 - 180, 440, 180);
            var c = new UnityEngine.Rect(24, 24, 100, 300);
            var f = GearPlacement.Fit(small, card, 24, AeonPreviewPane.Gap, w, default, p, c);
            Assert.That(f, Is.Not.Null);
            var b = new UnityEngine.Rect(f!.Value.Pos, card * f.Value.Scale);
            Assert.That(b.Overlaps(w) || b.Overlaps(p) || b.Overlaps(c), Is.False);
        }

        [Test]
        public void EnemyModelPreviewFallbackTriggersOnlyWhenRenderPipelineIsIdle()
        {
            // First request: never falls back synchronously
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.ShouldUseFallback(-1, -1, -1, 10), Is.False);
            // Requested last frame, URP did not run: fallback runs
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.ShouldUseFallback(-1, 10, -1, 11), Is.True);
            // Already drawn this frame: never runs again
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.ShouldUseFallback(-1, 10, 11, 11), Is.False);
            // URP ran on frame 11 (even though fallback had drawn frame 11): frame 12 uses URP, not fallback
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.ShouldUseFallback(11, 10, 11, 12), Is.False);
        }
    
        /// <summary>
        /// Lane B252: an idling aeon is framed to fill its picture. The fitted view holds every point of the figure
        /// inside the picture (inside its circle for the battle card's round avatar), and the farthest point reaches
        /// the fill share: so a small aeon is not shown small in its picture, nor a large one cut.
        /// </summary>
        [Test]
        public void TheIdleViewFillsThePictureWithTheWholeFigure()
        {
            const float fov = 28f, fill = 0.94f;
            var dir = new UnityEngine.Vector3(0f, 0.22f, -1f).normalized;
            foreach (bool round in new[] { false, true })
            foreach (float scale in new[] { 0.3f, 1f, 6f })
            {
                // a tall figure with spread wings, off the origin
                var pts = new List<UnityEngine.Vector3>();
                for (int k = 0; k < 40; k++)
                {
                    float a = k * 0.7f;
                    pts.Add(new UnityEngine.Vector3(2f + scale * UnityEngine.Mathf.Sin(a) * 1.4f, 5f + scale * (k / 39f) * 2.2f, -3f + scale * UnityEngine.Mathf.Cos(a) * 0.5f));
                }
                Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.FitView(pts, dir, fov, 0f, fill, round, out var centre, out float distance, out float reach), Is.True);
                Assert.That(reach, Is.GreaterThan(0f));
                var eye = centre + dir * distance;
                var view = UnityEngine.Matrix4x4.TRS(eye, UnityEngine.Quaternion.LookRotation(centre - eye, UnityEngine.Vector3.up), UnityEngine.Vector3.one).inverse;
                float tan = UnityEngine.Mathf.Tan(fov * 0.5f * UnityEngine.Mathf.Deg2Rad);
                float most = 0f;
                foreach (var p in pts)
                {
                    var v = view.MultiplyPoint3x4(p);
                    Assert.That(v.z, Is.GreaterThan(0f), "in front of the camera");
                    float x = v.x / (v.z * tan), y = v.y / (v.z * tan);
                    float off = round ? UnityEngine.Mathf.Sqrt(x * x + y * y) : UnityEngine.Mathf.Max(UnityEngine.Mathf.Abs(x), UnityEngine.Mathf.Abs(y));
                    Assert.That(off, Is.LessThanOrEqualTo(fill + 1e-3f), $"round {round} scale {scale}: a point outside the picture");
                    most = UnityEngine.Mathf.Max(most, off);
                }
                Assert.That(most, Is.EqualTo(fill).Within(0.01f), $"round {round} scale {scale}: the figure fills the picture");
            }
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.FitView(new List<UnityEngine.Vector3>(), dir, fov, 0f, fill, false, out _, out _, out _), Is.False);
            Assert.That(FFXU.Runtime.DebugTools.EnemyModelPreview.FitView(new List<UnityEngine.Vector3> { UnityEngine.Vector3.zero }, UnityEngine.Vector3.up, fov, 0f, fill, false, out _, out _, out _), Is.False, "straight down has no up");
        }

        // ---- review of lane B435: the Sisters card's cost ----

        [Test]
        public void TheAeonPreviewSistersPicturesAllocateNothingAnUpdate()
        {
            var safe = new VisualElement();
            var pane = new AeonPreviewPane(safe, new VisualElement());
            try
            {
                var aeons = new AeonPreviewModel();
                byte[] buffer = Encode(1, Labels, Valefor(), Sister(15, 0x1010), Sister(16, 0x1011), Sister(17, 0x1012));
                Assert.That(aeons.Parse(buffer, buffer.Length), Is.True);
                pane.DrawSistersForTest(aeons);
                pane.DrawSistersForTest(aeons); // the pictures and their previews exist now
                int blocks = Allocations.Least(() => { for (int i = 0; i < 20; i++) pane.DrawSistersForTest(aeons); });
                Assert.That(blocks, Is.Zero, "the three pictures' update allocates nothing (it made an int[3] for their model ids)");
            }
            finally { pane.Dispose(); }
        }

        [Test]
        public void TheAeonPreviewDoesNotTurnALiveSistersModel()
        {
            Assert.That(AeonPreviewPane.SistersModelTicks(live: true, shown: true, ready: false), Is.False,
                "a sister on the field shows her portrait: her model is neither made nor shown under it");
            Assert.That(AeonPreviewPane.SistersModelTicks(live: false, shown: true, ready: false), Is.True, "off the field: her model turns");
            Assert.That(AeonPreviewPane.SistersModelTicks(live: false, shown: true, ready: true), Is.True);
            Assert.That(AeonPreviewPane.SistersModelTicks(live: false, shown: false, ready: true), Is.False,
                "a ready model is not rendered while the card is hidden");
            Assert.That(AeonPreviewPane.SistersModelTicks(live: false, shown: false, ready: false), Is.True,
                "one not ready yet still is (the card may open on it)");
        }

    }
}
