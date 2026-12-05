// FFXU (lane B68, atel-view): EditMode tests for Atel script JSON parsing, live worker decoding,
// PC highlighting, follow toggle, search, and UI view wiring.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class AtelViewTests
    {
        // Synthetic JSON matching ffxu_atel_disasm's schema (no game bytes or game dumps).
        private const string SampleDisasmJson = @"{
            ""ready"": true,
            ""battle"": false,
            ""map"": 999,
            ""event"": ""test0000"",
            ""place"": ""Synthetic Beach"",
            ""level"": ""/map/test/test00/"",
            ""source"": ""synthetic/test0000.ebp"",
            ""controller"": 0,
            ""cameraWorker"": 1,
            ""actorCount"": 2,
            ""controllers"": [
                { ""controller"": 0, ""workers"": 3, ""actors"": 2 }
            ],
            ""workers"": [
                {
                    ""index"": 0,
                    ""kind"": 4,
                    ""kindName"": ""Logic"",
                    ""isActor"": true,
                    ""isCamera"": false,
                    ""entries"": [
                        { ""index"": 0, ""offset"": 0 },
                        { ""index"": 1, ""offset"": 9 }
                    ],
                    ""labels"": [
                        { ""index"": 0, ""offset"": 6 }
                    ],
                    ""instructions"": [
                        { ""offset"": 0, ""text"": ""pushc c0        ; 1"" },
                        { ""offset"": 3, ""text"": ""popv v0"" },
                        { ""offset"": 6, ""text"": ""func 0x0064"", ""native"": ""Native_MsgSetText"", ""nativeId"": 100 },
                        { ""offset"": 9, ""text"": ""ret"" }
                    ]
                },
                {
                    ""index"": 1,
                    ""kind"": 1,
                    ""kindName"": ""Actor"",
                    ""isActor"": true,
                    ""isCamera"": true,
                    ""entries"": [
                        { ""index"": 0, ""offset"": 10 }
                    ],
                    ""labels"": [],
                    ""instructions"": [
                        { ""offset"": 10, ""text"": ""func 0x6010"", ""native"": ""Native_CamMove"", ""nativeId"": 24592 },
                        { ""offset"": 13, ""text"": ""ret"" }
                    ]
                },
                {
                    ""index"": 2,
                    ""kind"": 0,
                    ""kindName"": ""Function"",
                    ""isActor"": false,
                    ""isCamera"": false,
                    ""entries"": [
                        { ""index"": 0, ""offset"": 14 }
                    ],
                    ""labels"": [],
                    ""instructions"": [
                        { ""offset"": 14, ""text"": ""nop"" }
                    ]
                }
            ]
        }";

        private static byte[] EncodeAtlw(ulong seq, params AtelLiveWorker[] workers)
        {
            var buf = new byte[AtelWorkersCodec.HeaderBytes + workers.Length * AtelWorkersCodec.RecordBytes];
            buf[0] = (byte)'A'; buf[1] = (byte)'T'; buf[2] = (byte)'L'; buf[3] = (byte)'W';
            WriteU64(buf, 4, seq);
            WriteU32(buf, 12, (uint)workers.Length);
            int at = AtelWorkersCodec.HeaderBytes;
            for (int i = 0; i < workers.Length; i++)
            {
                var w = workers[i];
                buf[at] = w.Controller;
                buf[at + 1] = w.Level;
                buf[at + 2] = w.Wait;
                buf[at + 3] = w.Flags;
                WriteU16(buf, at + 4, w.Index);
                WriteU16(buf, at + 6, w.Entry);
                WriteU32(buf, at + 8, w.Pc);
                WriteU32(buf, at + 12, w.PcOffset);
                buf[at + 16] = w.Opcode;
                buf[at + 17] = 0;
                WriteU16(buf, at + 18, w.Operand);
                WriteU32(buf, at + 20, w.Address);
                at += AtelWorkersCodec.RecordBytes;
            }
            return buf;
        }

        private static void WriteU16(byte[] b, int o, ushort v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        private static void WriteU32(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        private static void WriteU64(byte[] b, int o, ulong v) { WriteU32(b, o, (uint)v); WriteU32(b, o + 4, (uint)(v >> 32)); }

        [Test]
        public void ParsesWorkerListEntriesLabelsAndNativesFromRecordedJson()
        {
            var script = AtelScriptData.ParseJson(SampleDisasmJson);
            Assert.That(script, Is.Not.Null);
            Assert.That(script!.Ready, Is.True);
            Assert.That(script.Map, Is.EqualTo(999));
            Assert.That(script.Event, Is.EqualTo("test0000"));
            Assert.That(script.Place, Is.EqualTo("Synthetic Beach"));
            Assert.That(script.CameraWorker, Is.EqualTo(1));
            Assert.That(script.ActorCount, Is.EqualTo(2));
            Assert.That(script.Workers.Length, Is.EqualTo(3));

            var w0 = script.Workers[0];
            Assert.That(w0.Kind, Is.EqualTo(4));
            Assert.That(w0.KindName, Is.EqualTo("Logic"));
            Assert.That(w0.IsActor, Is.True);
            Assert.That(w0.IsCamera, Is.False);
            Assert.That(w0.Entries.Length, Is.EqualTo(2));
            Assert.That(w0.Labels.Length, Is.EqualTo(1));
            Assert.That(w0.Instructions.Length, Is.EqualTo(4));
            // Lines: e0:, pushc, popv, l0:, func, e1:, ret => 7 lines
            Assert.That(w0.Lines.Length, Is.EqualTo(7));
            Assert.That(w0.Lines[0].Kind, Is.EqualTo(AtelLineKind.EntryHeader));
            Assert.That(w0.Lines[3].Kind, Is.EqualTo(AtelLineKind.LabelHeader));
            Assert.That(w0.Lines[4].NativeName, Is.EqualTo("Native_MsgSetText"));
            Assert.That(w0.FindLineByOffset(6), Is.EqualTo(4));
            Assert.That(w0.FindLineByEntry(1), Is.EqualTo(5));

            var w1 = script.Workers[1];
            Assert.That(w1.IsCamera, Is.True);
            Assert.That(w1.IsActor, Is.True);
            Assert.That(w1.Instructions[0].NativeName, Is.EqualTo("Native_CamMove"));

            var w2 = script.Workers[2];
            Assert.That(w2.IsActor, Is.False);
            Assert.That(w2.KindName, Is.EqualTo("Function"));
        }

        [Test]
        public void DecodesLiveWorkersAndHighlightsPcWithFollowToggle()
        {
            var script = AtelScriptData.ParseJson(SampleDisasmJson)!;
            var state = new AtelViewState();
            state.SetScript(script);

            var raw = EncodeAtlw(
                77,
                new AtelLiveWorker
                {
                    Controller = 0,
                    Index = 0,
                    Entry = 0,
                    Level = 0,
                    Wait = 0,
                    Flags = AtelLiveWorker.FlagHasInstruction | AtelLiveWorker.FlagPcMoved | AtelLiveWorker.FlagIsActor | AtelLiveWorker.FlagHasPcOffset,
                    Pc = 0x0600_0086,
                    PcOffset = 6,
                    Opcode = 0x35,
                    Operand = 0x0064,
                    Address = 0x0500_0000
                },
                new AtelLiveWorker
                {
                    Controller = 0,
                    Index = 1,
                    Entry = 0,
                    Level = 1,
                    Wait = 0,
                    Flags = AtelLiveWorker.FlagHasInstruction | AtelLiveWorker.FlagIsActor | AtelLiveWorker.FlagHasPcOffset | AtelLiveWorker.FlagNativeWait,
                    Pc = 0x0600_008a,
                    PcOffset = 10,
                    Opcode = 0x35,
                    Operand = 0x6010,
                    Address = 0x0500_05b8
                });

            var decoded = new List<AtelLiveWorker>();
            Assert.That(AtelWorkersCodec.Decode(raw, raw.Length, decoded, out ulong seq), Is.True);
            Assert.That(seq, Is.EqualTo(77UL));
            Assert.That(decoded.Count, Is.EqualTo(2));
            Assert.That(decoded[0].PcMoved, Is.True);
            Assert.That(decoded[1].IsWaiting, Is.True);

            Assert.That(state.ApplyLiveWorkers(decoded, seq), Is.True);
            Assert.That(state.ApplyLiveWorkers(decoded, seq), Is.False, "unchanged sample should report false");

            // Worker 0 is selected; PC offset 6 maps to line index 4 (func 0x0064).
            Assert.That(state.CurrentPcLineIndex(0), Is.EqualTo(4));
            Assert.That(state.Follow, Is.True);
            Assert.That(state.FollowTargetLineIndex(), Is.EqualTo(4));

            // Turning Follow off stops auto-scroll target while keeping PC highlight index intact.
            state.SetFollow(false);
            Assert.That(state.FollowTargetLineIndex(), Is.EqualTo(-1));
            Assert.That(state.CurrentPcLineIndex(0), Is.EqualTo(4));

            // Switching to worker 1 resolves its PC offset 10 -> line 1 (after e0:).
            state.SelectWorker(1);
            state.SetFollow(true);
            Assert.That(state.CurrentPcLineIndex(1), Is.EqualTo(1));
            Assert.That(state.FollowTargetLineIndex(), Is.EqualTo(1));
        }

        [Test]
        public void SearchMatchesDisassemblyTextAndNativeNamesAcrossWorkers()
        {
            var script = AtelScriptData.ParseJson(SampleDisasmJson)!;
            var state = new AtelViewState();
            state.SetScript(script);

            // Search by native name (case-insensitive) jumps to worker 1.
            Assert.That(state.SetSearch("cammove"), Is.EqualTo(1));
            Assert.That(state.StepSearchMatch(1, out var match), Is.True);
            Assert.That(match.WorkerIndex, Is.EqualTo(1));
            Assert.That(match.LineIndex, Is.EqualTo(1));
            Assert.That(state.SelectedWorker, Is.EqualTo(1));
            Assert.That(state.IsActiveSearchMatch(1, 1), Is.True);

            // Search by instruction text finds matches across workers 0 and 1.
            Assert.That(state.SetSearch("ret"), Is.EqualTo(2));
            Assert.That(state.StepSearchMatch(1, out var m1), Is.True);
            Assert.That(state.StepSearchMatch(1, out var m2), Is.True);
            Assert.That(m1.WorkerIndex, Is.Not.EqualTo(m2.WorkerIndex));

            // Search by hex offset.
            Assert.That(state.SetSearch("0x0006"), Is.GreaterThanOrEqualTo(1));

            // Clearing search resets matches.
            Assert.That(state.SetSearch(""), Is.EqualTo(0));
            Assert.That(state.Matches.Count, Is.EqualTo(0));
        }

        [Test]
        public void ViewOpensAndClosesInEditModeWithoutLiveHost()
        {
            var hostGo = new GameObject("atel-view-test-host");
            try
            {
                var view = hostGo.AddComponent<AtelView>();
                var root = new VisualElement();
                var script = AtelScriptData.ParseJson(SampleDisasmJson)!;
                view.OpenForTest(root, script);

                Assert.That(view.IsOpen, Is.True);
                Assert.That(root.Q("atel-view-layer"), Is.Not.Null);
                Assert.That(root.Q("atel-view-layer").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(view.SelectedWorker, Is.EqualTo(0));

                view.SelectWorker(1);
                Assert.That(view.SelectedWorker, Is.EqualTo(1));

                view.Close();
                Assert.That(view.IsOpen, Is.False);
                Assert.That(root.Q("atel-view-layer").style.display.value, Is.EqualTo(DisplayStyle.None));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }

        [Test]
        public void OffsetSearchMatchesTheShownHexWithoutBuildingIt()
        {
            static AtelDisasmLine L(uint off) => new AtelDisasmLine(AtelLineKind.Instruction, off, -1, "nop", null, -1);
            // What the view shows: "0x" + offset.ToString("x4"); the in-place compare must agree with it.
            uint[] offsets = { 0x0, 0x6, 0x1a, 0x1234, 0xabcd, 0x1_0000, 0x12_3456 };
            string[] queries = { "0x", "0x0", "0x00", "0x0006", "0x1", "0x12", "0x1234", "0xAB", "0xabcd", "0xabcde",
                "0x10000", "0x123456", "0x2", "0x00006" };
            foreach (uint off in offsets)
            {
                string shown = "0x" + off.ToString("x4");
                foreach (string q in queries)
                {
                    bool expected = shown.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    Assert.AreEqual(expected, AtelViewState.LineMatches(L(off), q), $"offset {shown}, query {q}");
                }
            }
        }

        [Test]
        public void ParsesBreaksSnapshotTracksGutterStateAndFormatsHits()
        {
            const string breaksJson = @"{
                ""generation"": 4,
                ""storyProgress"": 15,
                ""watch"": {
                    ""armed"": true,
                    ""storage0Offset"": 2560,
                    ""addr"": 18011772,
                    ""width"": 2,
                    ""hasTarget"": true,
                    ""target"": 20,
                    ""current"": 15
                },
                ""breakpoints"": [
                    { ""controller"": 0, ""slot"": 0, ""codeOffset"": 6, ""pc"": 100663302, ""origByte"": 181, ""applied"": true },
                    { ""controller"": 0, ""slot"": 1, ""codeOffset"": 10, ""pc"": 100663306, ""origByte"": 181, ""applied"": false }
                ],
                ""hit"": {
                    ""seq"": 3,
                    ""kind"": ""watch"",
                    ""source"": ""store"",
                    ""update"": 412,
                    ""controller"": 0,
                    ""worker"": 0,
                    ""entry"": 0,
                    ""level"": 0,
                    ""pc"": 100663299,
                    ""pcOffset"": 3,
                    ""oldValue"": 15,
                    ""newValue"": 20,
                    ""storage0Offset"": 2560,
                    ""width"": 2,
                    ""nativeId"": -1,
                    ""nativeName"": """"
                }
            }";

            var script = AtelScriptData.ParseJson(SampleDisasmJson)!;
            var snap = AtelBreaksSnapshot.ParseJson(breaksJson);
            Assert.That(snap, Is.Not.Null);
            Assert.That(snap!.Generation, Is.EqualTo(4u));
            Assert.That(snap.StoryProgress, Is.EqualTo(15));
            Assert.That(snap.Watch.Armed, Is.True);
            Assert.That(snap.Watch.IsStoryProgress, Is.True);
            Assert.That(snap.Watch.HasTarget, Is.True);
            Assert.That(snap.Watch.Target, Is.EqualTo(20u));
            Assert.That(snap.Breakpoints.Length, Is.EqualTo(2));
            Assert.That(snap.Hit, Is.Not.Null);

            var state = new AtelViewState();
            state.SetScript(script);
            state.ApplyBreaksState(snap);

            Assert.That(state.BreakpointCountForController(0), Is.EqualTo(2));
            // Worker 0 line 4 is instruction at offset 6 (breakpoint set); line 0 is EntryHeader (never a breakpoint).
            Assert.That(state.HasBreakpointOnLine(0, 4), Is.True);
            Assert.That(state.HasBreakpointOnLine(0, 0), Is.False);
            Assert.That(state.HasBreakpointOnLine(0, 1), Is.False);
            // Worker 1 line 1 is instruction at offset 10 (queued breakpoint).
            Assert.That(state.HasBreakpointOnLine(1, 1), Is.True);

            // Hit location resolves to worker 0, line 2 (popv v0 at offset 3).
            Assert.That(state.TryResolveHitLocation(out int hitWorker, out int hitLine), Is.True);
            Assert.That(hitWorker, Is.EqualTo(0));
            Assert.That(hitLine, Is.EqualTo(2));

            // Cross-worker fallback: searching from worker 0 for offset 10 finds worker 1 line 1.
            Assert.That(state.FindWorkerAndLineForOffset(0, 10, out int cw, out int cl), Is.True);
            Assert.That(cw, Is.EqualTo(1));
            Assert.That(cl, Is.EqualTo(1));

            string summary = snap.Hit!.Value.FormatSummary();
            Assert.That(summary, Does.Contain("Story progress: 15 → 20"));
            Assert.That(summary, Does.Contain("w#0"));
            Assert.That(summary, Does.Contain("0x0003"));
            Assert.That(summary, Does.Contain("update #412"));

            // Script-native, engine-native, arbitrary S0, and breakpoint hit formatting.
            var nativeHit = new AtelBreakHit(4, "watch", "script_native", 500, 0, 1, 0, 0, 0, 10, 1, 2, 0x0a00, 2, 0x0064, "Native_StoryAdvance");
            Assert.That(nativeHit.FormatSummary(), Does.Contain("native Native_StoryAdvance"));

            var engineHit = new AtelBreakHit(5, "watch", "engine_native", 501, 0, -1, -1, 0, 0, -1, 2, 3, 0x0010, 4, -1, "a native function (outside Atel VM)");
            Assert.That(engineHit.FormatSummary(), Does.Contain("S0+0x0010 (u32): 2 → 3"));
            Assert.That(engineHit.FormatSummary(), Does.Contain("a native function"));

            var bpHit = new AtelBreakHit(6, "breakpoint", "breakpoint", 502, 0, 1, 0, 0, 0, 10, 0, 0, 0, 0, -1, "");
            Assert.That(bpHit.FormatSummary(), Does.Contain("BREAKPOINT HIT"));
            Assert.That(bpHit.FormatSummary(), Does.Contain("0x000a"));
        }

        [Test]
        public void ParsesStorage0OffsetsAndTargetValues()
        {
            Assert.That(AtelViewState.ParseStorage0Offset("story", out uint o1), Is.True);
            Assert.That(o1, Is.EqualTo(0x0a00u));
            Assert.That(AtelViewState.ParseStorage0Offset("0x0a00", out uint o2), Is.True);
            Assert.That(o2, Is.EqualTo(0x0a00u));
            Assert.That(AtelViewState.ParseStorage0Offset("16", out uint o3), Is.True);
            Assert.That(o3, Is.EqualTo(16u));
            Assert.That(AtelViewState.ParseStorage0Offset("0x1000", out _), Is.False);

            Assert.That(AtelViewState.ParseTargetValue("", out int t1), Is.True);
            Assert.That(t1, Is.EqualTo(-1));
            Assert.That(AtelViewState.ParseTargetValue("42", out int t2), Is.True);
            Assert.That(t2, Is.EqualTo(42));
            Assert.That(AtelViewState.ParseTargetValue("0x10", out int t3), Is.True);
            Assert.That(t3, Is.EqualTo(16));
            Assert.That(AtelViewState.ParseTargetValue("-5", out _), Is.False);
        }

        [Test]
        public void ViewDisplaysBreakpointPanelAndHitBannerInEditMode()
        {
            var hostGo = new GameObject("atel-breaks-view-test");
            try
            {
                var view = hostGo.AddComponent<AtelView>();
                var root = new VisualElement();
                var script = AtelScriptData.ParseJson(SampleDisasmJson)!;
                view.OpenForTest(root, script);

                Assert.That(view.HitBannerVisible, Is.False);
                Assert.That(view.ActiveBreakpointCount, Is.EqualTo(0));

                var bpSnap = new AtelBreaksSnapshot(
                    generation: 2,
                    storyProgress: 30,
                    watch: new AtelWatchInfo(true, 0x0a00, 0x0112_d67c, 2, false, 0, 30),
                    breakpoints: new[] { new AtelBreakpointEntry(0, 0, 6, 0x0600_0086, 0xb5, true) },
                    hit: new AtelBreakHit(1, "breakpoint", "breakpoint", 77, 0, 0, 0, 0, 0x0600_0086, 6, 0, 0, 0, 0, -1, ""));

                view.ApplyBreaksForTest(bpSnap);

                Assert.That(view.WatchArmed, Is.True);
                Assert.That(view.ActiveBreakpointCount, Is.EqualTo(1));
                Assert.That(view.HitBannerVisible, Is.True);
                Assert.That(view.HitBannerText, Does.Contain("BREAKPOINT HIT"));
                Assert.That(view.HitBannerText, Does.Contain("0x0006"));
                Assert.That(root.Q<Label>("atel-bp-header").text, Is.EqualTo("BREAKPOINTS (1/4)"));
                Assert.That(root.Q<Label>("atel-story-readout").text, Is.EqualTo("Story: 30"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }
    }
}
