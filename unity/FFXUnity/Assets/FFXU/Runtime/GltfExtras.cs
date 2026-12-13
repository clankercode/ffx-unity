// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GltfExtras.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: Newtonsoft DOM and glTF-indexed metadata.
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime
{
    public sealed class GltfExtras
    {
        public MaterialExtras[] Materials = Array.Empty<MaterialExtras>();
        public MeshExtras[] Meshes = Array.Empty<MeshExtras>();
        public int[] NodeMeshes = Array.Empty<int>();
        public string?[] NodeIds = Array.Empty<string?>();
        public string?[][] PartIds = Array.Empty<string?[]>();
        /// <summary>Lane B22: each mesh's primitives' game model ids (<c>ffx_model_id</c>; -1 none), by which the game hides parts.</summary>
        public int[][] PrimitiveModelIds = Array.Empty<int[]>();
        internal Effects.ClothView.Surface[][] Cloth = Array.Empty<Effects.ClothView.Surface[]>();
        public string? Model;
        public int[] BaseTextures = Array.Empty<int>();
        public int[] TextureImages = Array.Empty<int>();
        public (int View, string? Uri)[] Images = Array.Empty<(int, string?)>();
        public (int Offset, int Length)[] Views = Array.Empty<(int, int)>();
        private long _binaryStart;

        public static GltfExtras Parse(string json)
        {
            var root = JObject.Parse(json);
            var materials = Items(root["materials"]).ToArray();
            var meshes = Items(root["meshes"]).ToArray();
            var nodes = Items(root["nodes"]).ToArray();
            return new GltfExtras {
                Materials = materials.Select(MaterialExtras.From).ToArray(),
                Meshes = meshes.Select(x => new MeshExtras(Get(x, "extras"))).ToArray(),
                NodeMeshes = nodes.Select(x => Integer(Get(x, "mesh"), -1)).ToArray(),
                NodeIds = nodes.Select(IdOf).ToArray(),
                PartIds = meshes.Select(x => Items(Get(x, "primitives")).Select(IdOf).ToArray()).ToArray(),
                PrimitiveModelIds = meshes.Select(x => Items(Get(x, "primitives")).Select(p => Integer(Get(Get(p, "extras"), "ffx_model_id"), -1)).ToArray()).ToArray(),
                Cloth = meshes.Select(Effects.ClothView.ReadSurfaces).ToArray(),
                Model = Str(Get(Get(root["asset"], "extras"), "ffx_model")),
                BaseTextures = materials.Select(x => Integer(Get(Get(Get(x, "pbrMetallicRoughness"), "baseColorTexture"), "index"), -1)).ToArray(),
                TextureImages = Items(root["textures"]).Select(x => Integer(Get(x, "source"), -1)).ToArray(),
                Images = Items(root["images"]).Select(x => (Integer(Get(x, "bufferView"), -1), Str(Get(x, "uri")))).ToArray(),
                Views = Items(root["bufferViews"]).Select(x => (Integer(Get(x, "byteOffset"), 0), Integer(Get(x, "byteLength"), 0))).ToArray(),
            };
        }

        /// <summary>Reads only the JSON chunk, not the large GLB payload.</summary>
        public static GltfExtras Read(string path)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadUInt32() != 0x46546C67) return Parse(File.ReadAllText(path));
            if (reader.ReadUInt32() != 2) throw new InvalidDataException("Unsupported GLB version");
            long total = reader.ReadUInt32();
            int length = checked((int)reader.ReadUInt32());
            if (reader.ReadUInt32() != 0x4E4F534A || length > total - 20 || total != reader.BaseStream.Length)
                throw new InvalidDataException("Invalid GLB JSON chunk");
            var extras = Parse(Encoding.UTF8.GetString(reader.ReadBytes(length)));
            if (reader.BaseStream.Position + 8 <= total)
            {
                uint size = reader.ReadUInt32();
                if (reader.ReadUInt32() == 0x004E4942 && size <= total - reader.BaseStream.Position)
                    extras._binaryStart = reader.BaseStream.Position;
            }
            return extras;
        }

        internal byte[]? ImageBytes(BinaryReader reader, int index)
        {
            var (view, uri) = Images[index];
            if (view >= 0 && view < Views.Length && _binaryStart != 0)
            {
                var (offset, length) = Views[view];
                long start = _binaryStart + offset;
                if (offset >= 0 && length > 0 && start + length <= reader.BaseStream.Length)
                {
                    reader.BaseStream.Position = start;
                    return reader.ReadBytes(length);
                }
            }
            const string prefix = "data:image/png;base64,";
            return uri?.StartsWith(prefix, StringComparison.Ordinal) == true
                ? Convert.FromBase64String(uri.Substring(prefix.Length)) : null;
        }

        private static string? IdOf(JToken? x) => Str(Get(Get(x, "extras"), "ffx_id"));
        internal static JToken? Get(JToken? x, string key) => (x as JObject)?[key];
        internal static int Integer(JToken? x, int fallback) => Number(x) is double n ? (int)n : fallback;
        internal static double? Number(JToken? x) => x?.Type is JTokenType.Float or JTokenType.Integer ? (double)x : null;
        internal static string? Str(JToken? x) => x?.Type == JTokenType.String ? (string?)x : null;
        internal static IEnumerable<JProperty> Members(JToken? x) => x is JObject obj ? obj.Properties() : Array.Empty<JProperty>();
        internal static IEnumerable<JToken> Items(JToken? x) => x is JArray arr ? arr : Array.Empty<JToken>();
    }

    public sealed class MaterialExtras
    {
        /// <summary><c>alphaMode</c> (null: none).</summary>
        public string? AlphaMode;

        /// <summary><c>extras.ffx_effect</c>: the effect variant (null: none).</summary>
        public string? Effect;

        /// <summary><c>extras.ffx_parameters</c>: each parameter's floats (empty when not an array of numbers).</summary>
        public readonly Dictionary<string, float[]> Parameters = new();

        /// <summary><c>extras.ffx_passes</c> (null: none).</summary>
        public PassStates[]? Passes;

        /// <summary>The names in <c>extras.ffx_switches</c>.</summary>
        public readonly HashSet<string> Switches = new();

        /// <summary><c>extras.ffx_texcoords</c>, <c>ffx_colors</c>: the glTF set each vertex program input reads.</summary>
        public readonly Dictionary<string, int> Texcoords = new(), Colors = new();

        /// <summary><c>extras.ffx_wrap</c>: each sampler's address modes.</summary>
        public readonly Dictionary<string, string[]> Wrap = new();

        /// <summary><c>extras.ffx_textures</c>: each sampler's texture path.</summary>
        public readonly Dictionary<string, string> Textures = new();

        /// <summary>Whether the extras have <c>ffx_textures</c> at all.</summary>
        public bool HasTextures;

        /// <summary><c>extras.ffx_texture_ids</c>: each sampler's texture ID (docs/importer.md, "Stable part IDs").</summary>
        public readonly Dictionary<string, string> TextureIds = new();

        /// <summary><see cref="Parameters"/>' floats of <paramref name="name"/>, or <paramref name="fallback"/> when missing or shorter.</summary>
        public float[] Floats(string name, float[] fallback) =>
            Parameters.TryGetValue(name, out var f) && f.Length >= fallback.Length ? f : fallback;

        internal static MaterialExtras From(JToken m)
        {
            var r = new MaterialExtras();
            if (m is not JObject obj)
                return r;
            if (obj.TryGetValue("alphaMode", out var am))
                r.AlphaMode = GltfExtras.Str(am);
            if (obj["extras"] is not JObject x)
                return r;
            foreach (var p in x.Properties())
                switch (p.Name)
                {
                    case "ffx_effect":
                        r.Effect = GltfExtras.Str(p.Value);
                        break;
                    case "ffx_parameters":
                        foreach (var q in GltfExtras.Members(p.Value))
                        {
                            var f = new List<float>();
                            foreach (var v in GltfExtras.Items(q.Value))
                                f.Add((float)(GltfExtras.Number(v) ?? 0));
                            r.Parameters[q.Name] = f.ToArray();
                        }
                        break;
                    case "ffx_passes":
                        var passes = new List<PassStates>();
                        foreach (var v in GltfExtras.Items(p.Value))
                            passes.Add(PassStates.From(v));
                        r.Passes = passes.ToArray();
                        break;
                    case "ffx_switches":
                        foreach (var q in GltfExtras.Members(p.Value))
                            r.Switches.Add(q.Name);
                        break;
                    case "ffx_texcoords":
                    case "ffx_colors":
                        var sets = p.Name == "ffx_texcoords" ? r.Texcoords : r.Colors;
                        foreach (var q in GltfExtras.Members(p.Value))
                            sets[q.Name] = (int)(GltfExtras.Number(q.Value) ?? 0);
                        break;
                    case "ffx_wrap":
                        foreach (var q in GltfExtras.Members(p.Value))
                        {
                            var modes = new List<string>();
                            foreach (var v in GltfExtras.Items(q.Value))
                                if (GltfExtras.Str(v) is { } s)
                                    modes.Add(s);
                            r.Wrap[q.Name] = modes.ToArray();
                        }
                        break;
                    case "ffx_texture_ids":
                        foreach (var q in GltfExtras.Members(p.Value))
                            if (GltfExtras.Str(q.Value) is { } s)
                                r.TextureIds[q.Name] = s;
                        break;
                    case "ffx_textures":
                        r.HasTextures = true;
                        foreach (var q in GltfExtras.Members(p.Value))
                            if (GltfExtras.Str(q.Value) is { } s)
                                r.Textures[q.Name] = s;
                        break;
                }
            return r;
        }
    }

    /// <summary>A render pass's D3D11 states of an effect variant (one of the import's <c>extras.ffx_passes</c>).</summary>
    public sealed class PassStates
    {
        /// <summary><c>pass</c>: the pass's name (null: none).</summary>
        public string? Name;

        /// <summary><c>cull</c>, <c>depth_func</c> (null: none, or not a string).</summary>
        public string? Cull, DepthFunc;

        /// <summary><c>front_ccw</c>, <c>depth_write</c>, <c>depth_test</c>, <c>alpha_to_coverage</c> (null: none, or not a bool).</summary>
        public bool? FrontCcw, DepthWrite, DepthTest, AlphaToCoverage;

        /// <summary><c>blend</c>: render target 0's factors and operation (null: none or not an object); each null when not a string.</summary>
        public (string? Src, string? Dst, string? Op)? Blend;

        /// <summary><c>ps_reads</c>: the constants the pixel program reads (null: none).</summary>
        public string[]? PsReads;

        internal static PassStates From(JToken e)
        {
            var r = new PassStates();
            static bool? Bool(JToken v) => v.Type == JTokenType.Boolean ? (bool)v : (bool?)null;
            foreach (var p in GltfExtras.Members(e))
                switch (p.Name)
                {
                    case "pass": r.Name = GltfExtras.Str(p.Value); break;
                    case "cull": r.Cull = GltfExtras.Str(p.Value); break;
                    case "depth_func": r.DepthFunc = GltfExtras.Str(p.Value); break;
                    case "front_ccw": r.FrontCcw = Bool(p.Value); break;
                    case "depth_write": r.DepthWrite = Bool(p.Value); break;
                    case "depth_test": r.DepthTest = Bool(p.Value); break;
                    case "alpha_to_coverage": r.AlphaToCoverage = Bool(p.Value); break;
                    case "blend" when p.Value is JObject:
                        string? src = null, dst = null, op = null;
                        foreach (var q in GltfExtras.Members(p.Value))
                            switch (q.Name)
                            {
                                case "src": src = GltfExtras.Str(q.Value); break;
                                case "dst": dst = GltfExtras.Str(q.Value); break;
                                case "op": op = GltfExtras.Str(q.Value); break;
                            }
                        r.Blend = (src, dst, op);
                        break;
                    case "ps_reads":
                        var reads = new List<string>();
                        foreach (var v in GltfExtras.Items(p.Value))
                            if (GltfExtras.Str(v) is { } s)
                                reads.Add(s);
                        r.PsReads = reads.ToArray();
                        break;
                }
            return r;
        }
    }

    /// <summary>Per-mesh metadata, stored by glTF index alongside the instantiated renderers.</summary>
    public readonly struct MeshExtras
    {
        public readonly long? ObjId, Instance, AnimCt, MimeCt, DobjFlag, ModelId, RenderOrder, DobjKind;
        internal MeshExtras(JToken? x)
        {
            long? Read(string key) => GltfExtras.Get(x, key) is JToken v ? (long)(GltfExtras.Number(v) ?? 0) : null;
            ObjId = Read("ffx_obj_id"); Instance = Read("ffx_instance"); AnimCt = Read("ffx_anim_ct");
            MimeCt = Read("ffx_mime_ct"); DobjFlag = Read("ffx_dobj_flag"); ModelId = Read("ffx_model_id");
            RenderOrder = Read("ffx_render_order"); DobjKind = Read("ffx_dobj_kind");
        }
        /// <summary>Lane B252 (tests): a mesh of game model <paramref name="modelId"/>.</summary>
        internal static MeshExtras OfModel(long modelId) => new MeshExtras(new Newtonsoft.Json.Linq.JObject { ["ffx_model_id"] = modelId });
    }
}
