// FFXU (lane B166, anim-rig-seam): one game model's rig map, read from <cache>/chr/<model>.rig.json (FORMAT 2, written
// by the importer at first run: native/ffx-import/src/rig.rs). Pure C# (MIT OR Apache-2.0); nothing of the game in git.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// A game model's canonical bones, chains and sockets (spec §4.1, §4.5), as the importer wrote them, with the checks
    /// a map must pass before anything uses it. Positions and rotations are game space (y down, +x the character's left);
    /// <see cref="UnityPosition"/> and <see cref="UnityRotation"/> take them to the model's Unity space (mirror-X, then the
    /// half turn about z that <c>StateView3D.GameBone</c> applies).
    /// </summary>
    internal sealed class RigMap
    {
        /// <summary>The map format this build reads (the importer's <c>rig::FORMAT</c>).</summary>
        public const int Format = 3;

        // ---- JsonUtility shapes (IL2CPP-safe: objects and flat arrays only) ----
        [Serializable] internal sealed class AlignmentJson
        {
            public float[] rotation = Array.Empty<float>();
            public bool y_down, mirror_x;
            public float height, feet_y, hips_height;
        }
        [Serializable] internal sealed class BoneJson
        {
            public string name = "";
            public int element = -1;
            public float[] rest_position = Array.Empty<float>(), rest_rotation = Array.Empty<float>();
        }
        [Serializable] internal sealed class JointJson
        {
            public int element = -1;
            public float[] rest_position = Array.Empty<float>(), rest_rotation = Array.Empty<float>();
        }
        [Serializable] internal sealed class ChainJson
        {
            public string name = "";
            public int[] elements = Array.Empty<int>();
            public JointJson[] joints = Array.Empty<JointJson>();
        }
        [Serializable] internal sealed class SocketJson
        {
            public string name = "";
            public int point, kind, element = -1;
            public float[] offset = Array.Empty<float>();
        }
        [Serializable] internal sealed class MapJson
        {
            public int format;
            public string model = "", kind = "", source = "", inherited_from = "";
            public int bone_count;
            public AlignmentJson alignment = new AlignmentJson();
            public BoneJson[] bones = Array.Empty<BoneJson>();
            public ChainJson[] chains = Array.Empty<ChainJson>();
            public SocketJson[] sockets = Array.Empty<SocketJson>();
        }

        internal readonly struct Bone
        {
            public readonly string Name;
            public readonly int Element;
            /// <summary>Game-space global rest position and rotation (scale stripped).</summary>
            public readonly Vector3 RestPosition;
            public readonly Quaternion RestRotation;
            public Bone(string name, int element, Vector3 pos, Quaternion rot) { Name = name; Element = element; RestPosition = pos; RestRotation = rot; }
        }

        internal readonly struct Chain
        {
            public readonly string Name;
            public readonly int[] Elements;
            /// <summary>Game-space global rest positions and rotations per joint (length matches <see cref="Elements"/>).</summary>
            public readonly Vector3[] RestPositions;
            public readonly Quaternion[] RestRotations;
            public Chain(string name, int[] elements, Vector3[]? restPositions = null, Quaternion[]? restRotations = null)
            {
                Name = name;
                Elements = elements;
                RestPositions = restPositions ?? Array.Empty<Vector3>();
                RestRotations = restRotations ?? Array.Empty<Quaternion>();
            }
        }

        internal readonly struct Socket
        {
            public readonly string Name;
            public readonly int Point, Kind, Element;
            /// <summary>Game-space offset in the element's frame (kind 1 points; zero otherwise).</summary>
            public readonly Vector3 Offset;
            public Socket(string name, int point, int kind, int element, Vector3 offset) { Name = name; Point = point; Kind = kind; Element = element; Offset = offset; }
        }

        public readonly string Model;
        public readonly RigKind Kind;
        public readonly string Source;
        public readonly int BoneCount;
        public readonly float Height, FeetY, HipsHeight;
        public readonly Bone[] Bones;
        public readonly Chain[] Chains;
        public readonly Socket[] Sockets;

        private RigMap(MapJson j, RigKind kind, Bone[] bones, Chain[] chains, Socket[] sockets)
            : this(j.model, kind, j.source, j.bone_count, j.alignment.height, j.alignment.feet_y, j.alignment.hips_height, bones, chains, sockets)
        {
        }

        private RigMap(string model, RigKind kind, string source, int boneCount, float height, float feetY, float hipsHeight,
            Bone[] bones, Chain[] chains, Socket[] sockets)
        {
            Model = model; Kind = kind; Source = source; BoneCount = boneCount;
            Height = height; FeetY = feetY; HipsHeight = hipsHeight;
            Bones = bones; Chains = chains; Sockets = sockets;
        }

        /// <summary>
        /// Lane B176: builds and validates a <see cref="RigMap"/> from an in-memory source (e.g.
        /// <see cref="Looks.ModelDetail.ModelRetarget"/> turning its <c>c00x -&gt; c10x</c> matches into a canonical rig
        /// map), running the exact same canonical-name, required-bone, socket and chain checks as <see cref="Parse"/>.
        /// </summary>
        public static RigMap? Create(
            string model,
            RigKind kind,
            string source,
            int boneCount,
            float height,
            float feetY,
            float hipsHeight,
            Bone[] bones,
            Chain[] chains,
            Socket[] sockets,
            out string error)
        {
            var map = new RigMap(model, kind, source, boneCount, height, feetY, hipsHeight, bones, chains, sockets);
            if (!map.CheckTables(out error)) return null;
            return map;
        }

        /// <summary>Parses and checks a map; null with <paramref name="error"/> when it is not a usable FORMAT 2 map.</summary>
        public static RigMap? Parse(string json, out string error)
        {
            MapJson j;
            try { j = JsonUtility.FromJson<MapJson>(json); }
            catch (Exception e) { error = "unreadable JSON: " + e.Message; return null; }
            if (j == null) { error = "empty"; return null; }
            if (j.format != Format) { error = $"format {j.format}, this build reads {Format}"; return null; }
            if (!CanonicalRig.TryParseKind(j.kind, out var kind)) { error = $"unknown kind '{j.kind}'"; return null; }
            j.alignment ??= new AlignmentJson();
            var bones = new Bone[j.bones?.Length ?? 0];
            for (int i = 0; i < bones.Length; i++)
            {
                var b = j.bones![i];
                if (b == null || !Vec3(b.rest_position, out var p) || !Quat(b.rest_rotation, out var q))
                { error = $"bone {i} ({b?.name}) has no rest position or rotation"; return null; }
                bones[i] = new Bone(b.name ?? "", b.element, p, q);
            }
            var chains = new Chain[j.chains?.Length ?? 0];
            for (int i = 0; i < chains.Length; i++)
            {
                var c = j.chains![i];
                if (c == null) { error = $"chain {i} is empty"; return null; }
                var elements = c.elements ?? Array.Empty<int>();
                var joints = c.joints ?? Array.Empty<JointJson>();
                if (joints.Length != elements.Length) { error = $"chain {c.name}: {joints.Length} joints for {elements.Length} elements"; return null; }
                var restPos = new Vector3[joints.Length];
                var restRot = new Quaternion[joints.Length];
                for (int k = 0; k < joints.Length; k++)
                {
                    if (joints[k] == null || joints[k].element != elements[k]
                        || !Vec3(joints[k].rest_position, out restPos[k])
                        || !Quat(joints[k].rest_rotation, out restRot[k]))
                    { error = $"chain {c.name}: joint {k} does not match its element"; return null; }
                }
                chains[i] = new Chain(c.name ?? "", elements, restPos, restRot);
            }
            var sockets = new Socket[j.sockets?.Length ?? 0];
            for (int i = 0; i < sockets.Length; i++)
            {
                var s = j.sockets![i];
                if (s == null || !Vec3(s.offset, out var o)) { error = $"socket {i} ({s?.name}) has no offset"; return null; }
                sockets[i] = new Socket(s.name ?? "", s.point, s.kind, s.element, o);
            }
            var map = new RigMap(j, kind, bones, chains, sockets);
            if (!map.Check(j.alignment, out error)) return null;
            return map;
        }

        /// <summary>
        /// The checks every map must pass (spec §4.1 step 3, as the importer states them in the file): names of the map's
        /// kind, each once; every element inside the skeleton; a person's arms, legs and spine; the alignment the
        /// conversion assumes (mirror-X, half a turn about z).
        /// </summary>
        private bool Check(AlignmentJson a, out string error)
        {
            if (BoneCount <= 0) { error = "no skeleton"; return false; }
            if (!a.mirror_x || a.rotation == null || a.rotation.Length != 4
                || Mathf.Abs(a.rotation[0]) > 1e-4f || Mathf.Abs(a.rotation[1]) > 1e-4f || Mathf.Abs(Mathf.Abs(a.rotation[2]) - 1f) > 1e-4f
                || Mathf.Abs(a.rotation[3]) > 1e-4f)
            { error = "alignment is not mirror-X with half a turn about z"; return false; }
            return CheckTables(out error);
        }

        private bool CheckTables(out string error)
        {
            if (BoneCount <= 0) { error = "no skeleton"; return false; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in Bones)
            {
                if (!CanonicalRig.IsBone(Kind, b.Name)) { error = $"bone '{b.Name}' is not a {Kind} name"; return false; }
                if (!seen.Add(b.Name)) { error = $"bone '{b.Name}' twice"; return false; }
                if (b.Element < 0 || b.Element >= BoneCount) { error = $"bone {b.Name} element {b.Element} outside 0..{BoneCount - 1}"; return false; }
            }
            if (Kind == RigKind.Person)
                foreach (var name in CanonicalRig.PersonRequired)
                    if (!seen.Contains(name)) { error = $"person without {name}"; return false; }
            seen.Clear();
            foreach (var c in Chains)
            {
                if (!CanonicalRig.IsChain(c.Name)) { error = $"chain '{c.Name}' is not a chain name"; return false; }
                if (!seen.Add(c.Name)) { error = $"chain '{c.Name}' twice"; return false; }
                if (c.Elements.Length == 0) { error = $"chain {c.Name} has no elements"; return false; }
                foreach (int e in c.Elements)
                    if (e < 0 || e >= BoneCount) { error = $"chain {c.Name} element {e} outside 0..{BoneCount - 1}"; return false; }
            }
            seen.Clear();
            foreach (var s in Sockets)
            {
                if (!CanonicalRig.IsSocket(s.Name)) { error = $"socket '{s.Name}' is not a socket name"; return false; }
                if (!seen.Add(s.Name)) { error = $"socket '{s.Name}' twice"; return false; }
                if (s.Element < 0 || s.Element >= BoneCount) { error = $"socket {s.Name} element {s.Element} outside 0..{BoneCount - 1}"; return false; }
            }
            error = "";
            return true;
        }

        public bool TryBone(string name, out Bone bone)
        {
            foreach (var b in Bones) if (b.Name == name) { bone = b; return true; }
            bone = default;
            return false;
        }

        public bool TrySocket(string name, out Socket socket)
        {
            foreach (var s in Sockets) if (s.Name == name) { socket = s; return true; }
            socket = default;
            return false;
        }

        /// <summary>The elements of chain <paramref name="name"/>, or empty.</summary>
        public int[] ChainElements(string name)
        {
            foreach (var c in Chains) if (c.Name == name) return c.Elements;
            return Array.Empty<int>();
        }

        /// <summary>Looks up chain <paramref name="name"/> with its rest poses.</summary>
        public bool TryChain(string name, out Chain chain)
        {
            foreach (var c in Chains) if (c.Name == name) { chain = c; return true; }
            chain = default;
            return false;
        }

        /// <summary>
        /// gd-ffx's AttachMap rule, first half: the socket whose point hangs on <paramref name="element"/> (the weapon and
        /// item points first, as the game binds props to them), or empty when none does.
        /// </summary>
        public string SocketOn(int element)
        {
            foreach (var preferred in PropSockets)
                foreach (var s in Sockets)
                    if (s.Name == preferred && s.Element == element) return s.Name;
            foreach (var s in Sockets) if (s.Element == element) return s.Name;
            return "";
        }

        /// <summary>The bone mapped straight onto <paramref name="element"/>, or empty.</summary>
        public string BoneOn(int element)
        {
            foreach (var b in Bones) if (b.Element == element) return b.Name;
            return "";
        }

        private static readonly string[] PropSockets = { CanonicalRig.WeaponR, CanonicalRig.ItemL, CanonicalRig.HandR, CanonicalRig.HandL };

        // ---- game space to the model's Unity space ----

        /// <summary>A game-space point in the model's Unity space: K·S·p with S = diag(-1, 1, 1) and K half a turn about z.</summary>
        public static Vector3 UnityPosition(Vector3 game) => new Vector3(game.x, -game.y, game.z);

        /// <summary>A game-space rotation in the model's Unity space: K·S·R·S (a mirror-X quaternion is (x, -y, -z, w)).</summary>
        public static Quaternion UnityRotation(Quaternion game) => HalfTurnZ * new Quaternion(game.x, -game.y, -game.z, game.w);

        /// <summary>An offset in a game element's frame, in that element's drawn node's local frame (mirror-X only: the
        /// node's own matrix is the game's mirrored, <c>StateView3D.RowMajor</c>).</summary>
        public static Vector3 NodeOffset(Vector3 gameOffset) => new Vector3(-gameOffset.x, gameOffset.y, gameOffset.z);

        private static readonly Quaternion HalfTurnZ = new Quaternion(0f, 0f, 1f, 0f);

        private static bool Vec3(float[]? a, out Vector3 v)
        {
            v = default;
            if (a == null || a.Length != 3 || !float.IsFinite(a[0]) || !float.IsFinite(a[1]) || !float.IsFinite(a[2])) return false;
            v = new Vector3(a[0], a[1], a[2]);
            return true;
        }

        private static bool Quat(float[]? a, out Quaternion q)
        {
            q = Quaternion.identity;
            if (a == null || a.Length != 4) return false;
            float l = a[0] * a[0] + a[1] * a[1] + a[2] * a[2] + a[3] * a[3];
            if (!float.IsFinite(l) || Mathf.Abs(l - 1f) > 1e-2f) return false;
            q = new Quaternion(a[0], a[1], a[2], a[3]);
            return true;
        }
    }

    /// <summary>
    /// The rig maps read this session, one per model, beside the classic model (<c>&lt;cache&gt;/chr/&lt;model&gt;.glb</c> →
    /// <c>.rig.json</c>). Read only when something asks for a map (a replacement, the high-detail blink): never in Classic.
    /// A model with no map, or a failed one, is logged once and keeps its classic path.
    /// </summary>
    internal static class RigMaps
    {
        private static readonly Dictionary<string, RigMap?> Loaded = new Dictionary<string, RigMap?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The map file beside a classic model file.</summary>
        public static string PathBeside(string glbPath) => Path.ChangeExtension(glbPath, ".rig.json");

        /// <summary>The map of <paramref name="model"/> whose classic model is at <paramref name="glbPath"/> (null: no usable map).</summary>
        public static RigMap? For(string model, string? glbPath)
        {
            if (model.Length == 0) return null;
            if (Loaded.TryGetValue(model, out var known)) return known;
            RigMap? map = null;
            string why;
            if (glbPath == null) why = "its classic model is not imported yet";
            else
            {
                string path = PathBeside(glbPath);
                if (!File.Exists(path)) why = $"no {Path.GetFileName(path)} beside its model";
                else
                {
                    try { map = RigMap.Parse(File.ReadAllText(path), out why); }
                    catch (Exception e) { why = e.Message; }
                    if (map != null && !string.Equals(map.Model, model, StringComparison.OrdinalIgnoreCase))
                    { why = $"the file names model {map.Model}"; map = null; }
                }
            }
            if (map == null && glbPath == null) return null; // asked again once the model is there
            Loaded[model] = map;
            if (map == null)
                Debug.LogWarning($"ffx rig: {model} keeps its classic path: {why}. Rebuild the rig maps with "
                    + "`ffx-import --game-dir DIR --out CACHE rig-maps` (ffxu doctor --cache CACHE lists stale ones).");
            return map;
        }

        /// <summary>For the tests: forget what was read.</summary>
        internal static void ResetForTest() => Loaded.Clear();
        /// <summary>For the tests: put a map in as if it had been read.</summary>
        internal static void SetForTest(string model, RigMap? map) => Loaded[model] = map;
    }
}
