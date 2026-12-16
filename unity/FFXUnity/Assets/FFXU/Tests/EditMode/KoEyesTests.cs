// FFXU (lane B462, underwater-fixes): a KO'd party member's eyes are shut, on every party model, and open again on
// revive. Owner report (build 206): KO bodies float with their eyes wide open. Two paths, as the models blink:
// high-detail and FFX-2 models shut their lid bones (ProceduralBlink); the game's own c00x models show the closed-eye
// frame of their eye texture animation (the side file's _anim_n1_) in the eye rect the game draws them in.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class KoEyesTests
    {
        private readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made)
                if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
        }

        [Test]
        public void EveryPartyModelWithLidsShutsThem()
        {
            // the HD party (incl. Rikku's c107, which Remastered battle shows for c007) and the FFX-2 HD costumes
            foreach (var m in new[] { "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c121", "x2_c201", "x2_c202" })
                Assert.That(ProceduralBlink.Supported(m), Is.True, m);
        }

        [Test]
        public void AKnockedOutModelShutsItsLidsSmoothlyHoldsThemAndOpensThemOnRevive()
        {
            var root = new GameObject("c107 ko"); _made.Add(root);
            var left = new GameObject("SkeletonNode_145"); left.transform.SetParent(root.transform, false);
            var right = new GameObject("SkeletonNode_146"); right.transform.SetParent(root.transform, false);
            var blink = ProceduralBlink.TryCreate("c107", root.transform, 3, FFXU.Tests.EditMode.RigMapTests.EyelidMap("c107", 145, 146));
            Assert.That(blink, Is.Not.Null, "Rikku's HD model blinks with her lids");
            Assert.That(blink!.LidCount, Is.EqualTo(2));
            blink.SetPhaseForTest(1.0); // between blinks
            const float dt = 1f / 60;
            uint update = 1;
            float last = 0, mostStep = 0;
            float Angle() => Quaternion.Angle(Quaternion.identity, left.transform.localRotation);

            blink.Shut = true;
            for (int f = 0; f < 60; f++)
            {
                if (f % 2 == 0) update++;
                blink.Tick(update, dt);
                mostStep = Mathf.Max(mostStep, Mathf.Abs(Angle() - last)); last = Angle();
            }
            Assert.That(Angle(), Is.GreaterThan(30f), "shut within a second");
            Assert.That(Quaternion.Angle(Quaternion.identity, right.transform.localRotation), Is.GreaterThan(30f), "both lids");
            Assert.That(mostStep, Is.LessThan(5f), "closing smoothly, not in one frame");

            // held for good: through the times it would blink, and while the world is paused
            for (int f = 0; f < 600; f++)
            {
                if (f % 2 == 0) update++;
                blink.Tick(update, dt, paused: f > 500);
                Assert.That(Angle(), Is.GreaterThan(30f), $"still shut at frame {f}");
            }

            // revived: open again, smoothly
            blink.Shut = false;
            mostStep = 0; last = Angle();
            for (int f = 0; f < 60; f++)
            {
                if (f % 2 == 0) update++;
                blink.Tick(update, dt);
                mostStep = Mathf.Max(mostStep, Mathf.Abs(Angle() - last)); last = Angle();
            }
            Assert.That(mostStep, Is.LessThan(5f), "opening smoothly");
            blink.SetPhaseForTest(1.0);
            blink.Tick(++update, dt);
            Assert.That(Angle(), Is.LessThan(.1f), "open again");
        }

        private const string TidusSideFile = @"{
            ""format"": 2,
            ""kind"": ""char"",
            ""textures"": [
                ""ffx_data/gamedata/ps3data/chr/pc/c001/tex/d3d11/c001_anim_n0_p0.dds.phyre"",
                ""ffx_data/gamedata/ps3data/chr/pc/c001/tex/d3d11/c001_anim_n10_p0.dds.phyre"",
                ""ffx_data/gamedata/ps3data/chr/pc/c001/tex/d3d11/c001_anim_n1_p0.dds.phyre""
            ],
            ""targets"": [
                {""mesh"": 0, ""mat"": 4, ""material"": 4, ""uv"": true}
            ]
        }";

        [Test]
        public void AKnockedOutClassicModelShowsTheClosedEyeFrameInTheGamesEyeRect()
        {
            using var cta = new CharacterTextureAnimations();
            var bank = CharacterTextureAnimations.ParseSideFile("c001", TidusSideFile)!;
            bank.Loading = false;
            for (int i = 0; i < 3; i++) { var t = new Texture2D(4, 4) { name = $"t{i}" }; _made.Add(t); bank.Textures[i] = t; }
            cta.RegisterBankForTest(bank);
            Assert.That(CharacterTextureAnimations.ClosedEye(bank), Is.EqualTo(2), "the closed eye is the _anim_n1_ frame, not n10");
            var (inst, mr) = Instance(0, 4);
            var rect = (Tx: .004f, Ty: .535f, Sx: .133f, Sy: .172f);
            var read = new MaterialPropertyBlock();
            ulong hash = 0;

            // the game shows the eye layer (a blink): FFXU learns where Tidus's eye is drawn
            var blinking = Packet(10, (8, 0, 4, CharacterTextureAnimations.FlagUvMode, new[] { ((ushort)0, rect.Tx, rect.Ty, rect.Sx, rect.Sy) }));
            cta.Parse(blinking, blinking.Length);
            cta.Apply(8, "c001", "c001", inst, null, ref hash);

            // eyes open again (the game shows no layer), and the battler is KO'd: the closed frame in that rect
            var open = Packet(11);
            cta.Parse(open, open.Length);
            cta.Apply(8, "c001", "c001", inst, null, ref hash, closed: true);
            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(new Vector4(1, 0, 0, 0)));
            Assert.That(read.GetTexture(CharacterTextureAnimations.TexIds[0]), Is.SameAs(bank.Textures[2]));
            Assert.That(read.GetVector(CharacterTextureAnimations.RectIds[0]), Is.EqualTo(new Vector4(rect.Tx, rect.Ty, rect.Sx, rect.Sy)));
            mr.GetPropertyBlock(read, 0);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero), "the body untouched");

            // whatever expression the game plays meanwhile, a KO'd face keeps its eyes shut
            var other = Packet(12, (8, 0, 4, CharacterTextureAnimations.FlagUvMode, new[] { ((ushort)1, rect.Tx, rect.Ty, rect.Sx, rect.Sy) }));
            cta.Parse(other, other.Length);
            cta.Apply(8, "c001", "c001", inst, null, ref hash, closed: true);
            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetTexture(CharacterTextureAnimations.TexIds[0]), Is.SameAs(bank.Textures[2]));

            // revived: the game's own eyes again (open: no layer)
            cta.Parse(open, open.Length);
            cta.Apply(8, "c001", "c001", inst, null, ref hash, closed: false);
            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero));

            // a model the game never showed an eye layer for: nothing to close (no guessed rect)
            var (inst2, mr2) = Instance(0, 4);
            ulong hash2 = 0;
            cta.Apply(9, "c005", "c005", inst2, null, ref hash2, closed: true);
            Assert.That(mr2.HasPropertyBlock(), Is.False);
            Array.Clear(bank.Textures, 0, bank.Textures.Length);
        }

        [Test]
        public void TheShutSlotsAreThePartyBattlersTheGameCountsOut()
        {
            var s = new Snapshot();
            s.World.Battle = true;
            s.Battlers.Add(new Battler { Index = 0, Exists = true, Dead = true });
            s.Battlers.Add(new Battler { Index = 1, Exists = true });
            s.Battlers.Add(new Battler { Index = 20, Exists = true, Dead = true }); // a fiend
            s.Actors.Add(new Actor { Slot = 5, Kind = 0, Id = 1, Model = "c001" });
            s.Actors.Add(new Actor { Slot = 6, Kind = 0, Id = 2, Model = "c002" });
            s.Actors.Add(new Actor { Slot = 9, Kind = 1, Id = 1, Model = "m001" });
            var slots = new HashSet<ushort>();
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: true); // B462 review: Remastered only
                KoEyes.Slots(s, slots);
                Assert.That(slots, Is.EquivalentTo(new ushort[] { 5 }));
                s.World.Battle = false;
                KoEyes.Slots(s, slots);
                Assert.That(slots, Is.Empty, "out of battle no one is KO'd");
            }
            finally { FFXU.Runtime.Looks.LiveLook.ForgetForTest(); }
        }

        [Test]
        public void TheClassicLookKeepsTheGamesOwnEyes()
        {
            var s = new Snapshot();
            s.World.Battle = true;
            s.Battlers.Add(new Battler { Index = 0, Exists = true, Dead = true });
            s.Actors.Add(new Actor { Slot = 5, Kind = 0, Id = 1, Model = "c001" });
            var slots = new HashSet<ushort>();
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: true);
                KoEyes.Slots(s, slots);
                Assert.That(slots, Is.Empty, "Classic draws the game's eyes, KO'd or not");
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: true);
                KoEyes.Slots(s, slots);
                Assert.That(slots, Is.EquivalentTo(new ushort[] { 5 }), "Remastered shuts them");
            }
            finally { FFXU.Runtime.Looks.LiveLook.ForgetForTest(); }
        }

        private (ClassicLibrary.Instance, MeshRenderer) Instance(params int[] materials)
        {
            var go = new GameObject("ko-eyes"); _made.Add(go);
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, subMeshCount = materials.Length };
            for (int i = 0; i < materials.Length; i++) mesh.SetTriangles(new[] { 0, 1, 2 }, i);
            _made.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mats = new Material[materials.Length];
            for (int i = 0; i < mats.Length; i++) { mats[i] = new Material(Resources.Load<Shader>("ClassicCharacter")); _made.Add(mats[i]); }
            mr.sharedMaterials = mats;
            var inst = new ClassicLibrary.Instance(go);
            inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0, materialIndices: materials));
            return (inst, mr);
        }

        private static byte[] Packet(uint update, params (ushort Slot, ushort Mesh, ushort Mat, byte Flags, (ushort Tex, float Tx, float Ty, float Sx, float Sy)[] Layers)[] targets)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            w.Write(Encoding.ASCII.GetBytes("CTXA")); w.Write(update); w.Write((uint)targets.Length);
            foreach (var t in targets)
            {
                w.Write(t.Slot); w.Write(t.Mesh); w.Write(t.Mat); w.Write(t.Flags); w.Write((byte)t.Layers.Length);
                foreach (var l in t.Layers) { w.Write(l.Tex); w.Write((ushort)0); w.Write(l.Tx); w.Write(l.Ty); w.Write(l.Sx); w.Write(l.Sy); }
            }
            return ms.ToArray();
        }
    }
}
