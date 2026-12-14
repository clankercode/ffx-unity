// FFXU (lane B315, float-sort-rest): the --fx-verify total is logged once more when the player ends, with the run's
// counts, and the every-120 line is as it was.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class EffectDrawVerifyTests
    {
        private const string AtEnd = " at the end of the run";
        private const string Run = "ffx fx-verify: 37 captures, 12 blended starts, 0 mismatches (last: 3 draws, 240 vertices)";
        private const string Zero = "ffx fx-verify: 0 captures, 0 blended starts, 0 mismatches (last: 0 draws, 0 vertices)";
        private const string HundredAndTwenty = "ffx fx-verify: 120 captures, 0 blended starts, 0 mismatches (last: 2 draws, 64 vertices)";
        private const string HundredAndTwentyOne = "ffx fx-verify: 121 captures, 0 blended starts, 0 mismatches (last: 2 draws, 64 vertices)";

        // The hook adds a handler to Application.quitting. A quit is fired here by calling the hook's own handlers on
        // the event: Application.Quit would close the editor, and the event's other subscribers (a settings file
        // written on quit, caches freed) are not this test's to call.
        private static readonly FieldInfo Quitting = typeof(Application).GetField("quitting", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo LogAtEnd = typeof(EffectDrawView).GetMethod("LogVerifyTotalAtEnd", BindingFlags.Static | BindingFlags.NonPublic);
        private static Delegate Handler => Delegate.CreateDelegate(Quitting.FieldType, LogAtEnd);

        private static int HookedHandlers()
        {
            Assert.That(Quitting, Is.Not.Null, "Application.quitting has a backing field this test can read");
            Delegate on = (Delegate)Quitting.GetValue(null);
            if (on == null) return 0;
            int n = 0;
            foreach (Delegate d in on.GetInvocationList()) if (d.Equals(Handler)) n++;
            return n;
        }

        private static void Unhook()
        {
            Delegate on = (Delegate)Quitting.GetValue(null);
            if (on != null) Quitting.SetValue(null, Delegate.RemoveAll(on, Handler));
        }

        /// <summary>The quit, as the hook sees it: the <c>ffx fx-verify:</c> lines it logged.</summary>
        private static List<string> FireQuit()
        {
            var lines = new List<string>();
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (message.StartsWith("ffx fx-verify:", StringComparison.Ordinal)) lines.Add(message);
            }
            Application.logMessageReceived += OnLog;
            try
            {
                Delegate on = (Delegate)Quitting.GetValue(null);
                Assert.That(on, Is.Not.Null, "the hook put a handler on Application.quitting");
                int fired = 0;
                foreach (Delegate d in on.GetInvocationList())
                    if (d.Equals(Handler)) { fired++; d.DynamicInvoke(); }
                Assert.That(fired, Is.GreaterThan(0), "the hook's handler is on Application.quitting");
                return lines;
            }
            finally { Application.logMessageReceived -= OnLog; }
        }

        [SetUp]
        public void SetUp()
        {
            Unhook(); // a test that died before its own clean-up left nothing behind
            EffectDrawView.ResetVerifyForTest();
        }

        [TearDown]
        public void TearDown()
        {
            Unhook();
            EffectDrawView.ResetVerifyForTest();
        }

        [Test]
        public void TheEndTotalIsLoggedOnceWithTheRunsCounts()
        {
            EffectDrawView.SetVerifyCountsForTest(captures: 37, starts: 12, mismatches: 0, lastDraws: 3, lastVertices: 240);
            EffectDrawView.HookVerifyTotalAtEnd();
            EffectDrawView.HookVerifyTotalAtEnd(); // asked again: still one handler, one line
            Assert.That(HookedHandlers(), Is.EqualTo(1), "the hook adds its handler once");

            LogAssert.Expect(LogType.Log, Run + AtEnd);
            Assert.That(FireQuit(), Is.EqualTo(new[] { Run + AtEnd }), "one line, the run's counts");
        }

        [Test]
        public void TheEndTotalSaysZeroWhenNoCaptureWasVerified()
        {
            EffectDrawView.HookVerifyTotalAtEnd();
            LogAssert.Expect(LogType.Log, Zero + AtEnd);
            Assert.That(FireQuit(), Is.EqualTo(new[] { Zero + AtEnd }));
        }

        [Test]
        public void TheEveryHundredAndTwentiethLineIsAsItWas()
        {
            // a real capture compared: the 120th logs the total as before, and nothing else does; the end line then
            // says what the run counted
            byte[] wire = Wire(update: 7, draws: 2, verticesPerDraw: 32); // 64 vertices
            var view = new EffectDrawView();
            var lines = new List<string>();
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (message.StartsWith("ffx fx-verify:", StringComparison.Ordinal)) lines.Add(message);
            }
            Application.logMessageReceived += OnLog;
            try
            {
                Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                var verifyDecode = typeof(EffectDrawView).GetMethod("VerifyDecode", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(verifyDecode, Is.Not.Null);
                void Compare() => verifyDecode.Invoke(view, new object[] { wire, wire.Length, true });

                foreach (int before in new[] { 116, 117, 118 }) { EffectDrawView.SetVerifyCountsForTest(before, 0, 0); Compare(); }
                Assert.That(lines, Is.Empty, "the 117th, 118th and 119th capture log no line");

                EffectDrawView.HookVerifyTotalAtEnd();
                EffectDrawView.SetVerifyCountsForTest(119, 0, 0);
                LogAssert.Expect(LogType.Log, HundredAndTwenty);
                Compare(); // the 120th: the line
                EffectDrawView.SetVerifyCountsForTest(120, 0, 0);
                Compare(); // the 121st: none again
                Assert.That(lines, Is.EqualTo(new[] { HundredAndTwenty }), "the 120th capture's line, once, and no other");

                LogAssert.Expect(LogType.Log, HundredAndTwentyOne + AtEnd);
                Assert.That(FireQuit(), Is.EqualTo(new[] { HundredAndTwentyOne + AtEnd }));
                Assert.That(EffectDrawView.VerifyMismatches, Is.EqualTo(0));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                view.DisposeForTest();
            }
        }

        // a wire capture as the effects bridge writes it (version 5), as EffectAllocTests builds its own
        private static byte[] Wire(uint update, int draws, int verticesPerDraw)
        {
            int quads = verticesPerDraw / 4;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x52445846u); // "FXDR"
            w.Write((ushort)5);
            w.Write((ushort)0);   // flags
            w.Write(update);
            w.Write(0u);          // reserved
            w.Write(0u);          // events
            w.Write((uint)draws);
            for (int d = 0; d < draws; d++)
            {
                ulong key = 0x10000ul + (ulong)d;
                w.Write(0u);
                w.Write((uint)key);
                w.Write((uint)(key >> 32));
                w.Write(0u);
                w.Write(0u);      // flags: no texture
                w.Write((ushort)0);
                w.Write((byte)0);
                w.Write((byte)0); // PassMain
                w.Write((byte)0); // technique
                w.Write((byte)0); // 0 blends
                w.Write((byte)0); // no sampler block
                w.Write(new byte[48]);
                w.Write((ushort)0); // no texture name
                w.Write((uint)verticesPerDraw);
                w.Write((uint)(quads * 6));
                for (int v = 0; v < verticesPerDraw; v++)
                {
                    w.Write((float)(d + (v & 1)));
                    w.Write((float)((v >> 1) & 1) + update * 0.05f);
                    w.Write(1.0f);
                }
                for (int v = 0; v < verticesPerDraw; v++) { w.Write(1.0f); w.Write(1.0f); w.Write(1.0f); w.Write(0.75f); }
                for (int v = 0; v < verticesPerDraw; v++) { w.Write((float)(v & 1)); w.Write((float)((v >> 1) & 1) + update * 0.02f); }
                for (int q = 0; q < quads; q++)
                {
                    ushort b = (ushort)(q * 4);
                    w.Write(b); w.Write((ushort)(b + 2)); w.Write((ushort)(b + 1));
                    w.Write((ushort)(b + 1)); w.Write((ushort)(b + 2)); w.Write((ushort)(b + 3));
                }
            }
            w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u); // no distortion grid
            return ms.ToArray();
        }
    }
}
