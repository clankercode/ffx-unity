// FFXU (lane B160, battle-fixes): offscreen model stages never draw inside another render's inverted culling.
#nullable enable
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rule in <see cref="OffscreenStage"/>: Remastered's water mirror renders first in a frame with culling
    /// inverted, and the results-screen spoils and the encounter-editor preview drew there, inside out (owner reports
    /// cdsp02 and klyt00 on 2026-12-08: equipment "flips faces" between Remastered and Classic).
    /// </summary>
    public sealed class OffscreenStageTests
    {
        [Test]
        public void AStageNeverDrawsInsideAnInvertedRender()
        {
            Assert.IsFalse(OffscreenStage.MayDraw(invertedCulling: true, worldCameraOn: true, worldCameraInRender: true));
            Assert.IsFalse(OffscreenStage.MayDraw(invertedCulling: true, worldCameraOn: false, worldCameraInRender: false));
        }

        [Test]
        public void WhileTheWorldCameraIsOnAStageWaitsForItsRender()
        {
            Assert.IsFalse(OffscreenStage.MayDraw(false, worldCameraOn: true, worldCameraInRender: false), "the mirror's render");
            Assert.IsTrue(OffscreenStage.MayDraw(false, worldCameraOn: true, worldCameraInRender: true), "the world's render");
        }

        [Test]
        public void WhileTheWorldCameraRestsAnyUprightRenderCarriesTheDraw()
        {
            Assert.IsTrue(OffscreenStage.MayDraw(false, worldCameraOn: false, worldCameraInRender: false));
        }

        [Test]
        public void TheLiveCheckReadsTheInvertedCullingFlag()
        {
            bool saved = GL.invertCulling;
            try
            {
                var none = new List<Camera>();
                GL.invertCulling = true;
                Assert.IsFalse(OffscreenStage.MayDrawNow(none), "inverted culling");
                GL.invertCulling = false;
                // in EditMode there is no world camera: any upright render may draw
                if (FFXU.Runtime.StateView3D.ClassicCamera == null) Assert.IsTrue(OffscreenStage.MayDrawNow(none), "upright");
            }
            finally { GL.invertCulling = saved; }
        }

        // review (B160): the class, not the instance: every runtime stage that draws into its own target from
        // beginContextRendering (spoils, encounter preview, portraits, the party picker) takes the rule; a new one
        // that does not fails here
        [Test]
        public void EveryContextRenderingStageTakesTheRule()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var missing = new List<string>();
            int stages = 0;
            foreach (var file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                if (!text.Contains("beginContextRendering +=") || !text.Contains("context.ExecuteCommandBuffer")) continue;
                stages++;
                if (!text.Contains("OffscreenStage.Allow(")) missing.Add(Path.GetFileName(file));
            }
            Assert.That(stages, Is.GreaterThanOrEqualTo(4), "the stages are found (spoils, preview, portraits, picker)");
            Assert.That(missing, Is.Empty, "stages drawing in any render, the water mirror's inverted one included");
        }
    }
}
