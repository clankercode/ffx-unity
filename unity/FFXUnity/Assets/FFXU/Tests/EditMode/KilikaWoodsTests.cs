#nullable enable
// FFXU (lane R12, kilika-woods): EditMode tests for paving rules, height/joint relief extraction,
// and Path detail settings (extended with Vines and joint plants in subsequent steps).
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class KilikaWoodsTests
    {
        [TearDown] public void TearDown() => LiveLook.ForgetForTest();

        internal static Color32[] MakeSyntheticPavingTexture(int size = 64, bool withMossyEdges = false)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int rowBlock = y / 16;
                int ly = y % 16;
                for (int x = 0; x < size; x++)
                {
                    int xShift = (x + (rowBlock % 2) * 8) % size;
                    int lx = xShift % 16;
                    bool isJoint = lx <= 1 || lx >= 14 || ly <= 1 || ly >= 14;
                    bool isEdgeMoss = withMossyEdges && (x < 8 || x >= size - 8);
                    if (isEdgeMoss)
                        px[y * size + x] = new Color32(45, 92, 34, 255);
                    else if (isJoint)
                        px[y * size + x] = new Color32(28, 30, 26, 255);
                    else
                        px[y * size + x] = new Color32(148, 146, 138, 255);
                }
            }
            return px;
        }

        internal static Color32[] MakeSyntheticWoodPlanks(int size = 64)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = (x % 8 == 0) ? new Color32(48, 32, 18, 255) : new Color32(142, 102, 58, 255);
            return px;
        }

        [Test]
        public void PathReliefShadersCompileWithoutErrors()
        {
            string[] names = { "PathReliefBake", "FloraPathMap" };
            foreach (var name in names)
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, $"Resources/{name}.shader");
                foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                    Assert.That(msg.severity, Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                        $"{name}: {msg.message} ({msg.file}:{msg.line})");
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False, name);
            }
        }

        [Test]
        public void PathClassifierPicksStonePavingAndRejectsWallsWoodAndOffPath()
        {
            var pavingTex = MakeSyntheticPavingTexture(64, withMossyEdges: true);
            var woodTex = MakeSyntheticWoodPlanks(64);
            var pavingPm = PathPavingRules.MeasureTexture(pavingTex, 64);
            var woodPm = PathPavingRules.MeasureTexture(woodTex, 64);

            var levelFloor = new FoliageMeasures { Cut = false, Water = false, UprightShare = .08f, Triangles = 240 };
            var steepWall = new FoliageMeasures { Cut = false, Water = false, UprightShare = .78f, Triangles = 240 };

            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 20f, onWalkShare: .8f),
                Is.EqualTo(PathKind.PavedStone), "overgrown stone paving on walk mesh");
            Assert.That(PathPavingRules.Classify(steepWall, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 40f, onWalkShare: .8f),
                Is.EqualTo(PathKind.None), "vertical stone wall rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, woodPm, opaqueDepth: true, emissive: false, heightWorld: 10f, onWalkShare: .9f),
                Is.EqualTo(PathKind.None), "wooden planks/boardwalk rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 20f, onWalkShare: .02f),
                Is.EqualTo(PathKind.None), "off-path ledge/roof rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 600f, onWalkShare: .8f),
                Is.EqualTo(PathKind.None), "huge sky dome rejected");
        }

        [Test]
        public void PathReliefRaisesStonesAndSinksJointsWithAlignedNormals()
        {
            var px = MakeSyntheticPavingTexture(64, withMossyEdges: false);
            var relief = PathRelief.Analyze(px, 64);

            Vector2 stoneCenter = new Vector2(8.5f / 64f, 8.5f / 64f);
            Vector2 mortarJoint = new Vector2(0.5f / 64f, 8.5f / 64f);
            Assert.That(relief.SampleHeight(stoneCenter), Is.GreaterThan(.65f), "stone centre should be raised");
            Assert.That(relief.SampleHeight(mortarJoint), Is.LessThan(.35f), "mortar joint should be sunk");
            Assert.That(relief.SampleJoint(stoneCenter), Is.LessThan(.05f), "stone top must have near-zero joint mask");
            Assert.That(relief.SampleJoint(mortarJoint), Is.GreaterThan(.60f), "mortar joint must have strong joint mask");

            Vector2 leftBevel = relief.SampleNormalXY(new Vector2(2.5f / 64f, 8.5f / 64f));
            Vector2 rightBevel = relief.SampleNormalXY(new Vector2(13.5f / 64f, 8.5f / 64f));
            Assert.That(leftBevel.x, Is.LessThan(-.15f), "left stone edge normal faces -u");
            Assert.That(rightBevel.x, Is.GreaterThan(.15f), "right stone edge normal faces +u");
        }

        [Test]
        public void PathDetailSettingFollowsLiveLookAndGraphicsRow()
        {
            var prefs = UserSettings.Current;
            bool savedLook = prefs.ClassicLook, savedPath = prefs.PathDetail;
            GameObject? host = null;
            PauseView? view = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                prefs.ClassicLook = false;
                prefs.PathDetail = true;
                Assert.That(FoliageRuntime.PathDetailEffective(prefs), Is.True);

                host = new GameObject("R12 path options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Path detail", out string pOn), Is.True);
                Assert.That(pOn, Does.Contain("On"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Path detail", 1), Is.True);
                Assert.That(prefs.PathDetail, Is.False);

                prefs.PathDetail = true;
                LiveLook.Toggle("test");
                options.LookChanged(true);
                Assert.That(FoliageRuntime.PathDetailEffective(prefs), Is.False);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Path detail", out bool en, out bool grey), Is.True);
                Assert.That(en, Is.False, "Path detail disabled in Classic");
                Assert.That(grey, Is.True, "Path detail greyed in Classic");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Path detail", 1), Is.True);
                Assert.That(prefs.PathDetail, Is.True, "Classic blocks Path detail mutation");
            }
            finally
            {
                prefs.ClassicLook = savedLook;
                prefs.PathDetail = savedPath;
                view?.Dispose();
                if (host != null) Object.DestroyImmediate(host);
            }
        }
    }
}
