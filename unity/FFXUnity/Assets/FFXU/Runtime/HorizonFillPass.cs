// FFXU (lane B120, clear-gaps): below-horizon empty-depth fill pass for FFXU's own cameras (Third, First, Free).
#nullable enable
using System;
using FFXU.Runtime.Cameras;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B120 (<c>clear-gaps</c>): fills empty pixels below the horizon after opaques and before transparents while
    /// an own camera (Third person, First person, Free) is drawn in a 3D room.
    /// <para>
    /// Where <see cref="FarScenerySkirt"/> already extends a room's 360° far scenery downward, opaque skirts write
    /// depth and hardware early-Z skips this pass completely. Where a room has no 360° far shell (partial backdrops
    /// like Macalania Road <c>mcyt00</c> or Djose <c>djyt01</c>, faded-bottom domes like Airship <c>ssbt00</c> or
    /// Luca <c>luca01</c>, or interiors), this pass replaces the camera's clear colour below the horizon with the room's
    /// fog colour (or dark neutral fallback when fog is off), and transparent water/sky fades composite smoothly over it.
    /// </para>
    /// <para>
    /// Removed from <see cref="Looks.LookPasses"/> in <see cref="CameraMode.Game"/>, under <see cref="SkyToggle.Hidden"/>,
    /// in 2D-only rooms, and with <c>--no-clear-gaps</c>: zero overhead and zero pixels changed for the game camera
    /// and the developer-save sweep.
    /// </para>
    /// </summary>
    internal sealed class HorizonFillPass : ScriptableRenderPass, IDisposable
    {
        private static readonly int FwdId = Shader.PropertyToID("_HorizonFwd");
        private static readonly int RightId = Shader.PropertyToID("_HorizonRight");
        private static readonly int UpId = Shader.PropertyToID("_HorizonUp");
        private static readonly int FallbackId = Shader.PropertyToID("_HorizonFallback");

        private readonly Material _material;
        private bool _active, _registered;
        private Color _fallback = FarScenerySkirt.DefaultFallbackColour;
        private Transform? _mapRoot;
        private FarScenerySkirt.OpaqueSeal _seal;

        private HorizonFillPass(Material material)
        {
            _material = material;
            // After opaques (hardware ZTest LEqual at far plane rejects all opaque pixels) and before transparents/water.
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            requiresIntermediateTexture = true;
        }

        internal static HorizonFillPass? Create()
        {
            var shader = Resources.Load<Shader>("HorizonFill");
            if (shader == null)
            {
                Debug.LogWarning("ffxu clear-gaps: HorizonFill shader is missing");
                return null;
            }
            return new HorizonFillPass(CoreUtils.CreateEngineMaterial(shader));
        }

        /// <summary>
        /// Pure decision rule for whether the clear-gap protections (far-scenery skirts and below-horizon fill) are
        /// active this frame. Active in both Classic and Remastered whenever an own camera is drawn in a 3D room, and
        /// off in the game camera (keeping Classic's sweep bit-exact), under <c>--no-sky</c>, or with <c>--no-clear-gaps</c>.
        /// </summary>
        internal static bool ShouldBeActive(CameraMode drawn, bool skyHidden, bool layersOnly, bool hasMap, bool disabled) =>
            !disabled && drawn != CameraMode.Game && !skyHidden && !layersOnly && hasMap;

        /// <summary>
        /// Whether any ray inside the camera frustum reaches down to or below the horizon fade band (<c>ray.y &lt;= 0.004</c>).
        /// When false (camera pitched upward), the entire fill pass can be skipped without scheduling a RenderGraph pass.
        /// </summary>
        internal static bool FrustumSeesBelowHorizon(Vector3 fwd, Vector3 right, Vector3 up, float tanX, float tanY)
        {
            float minCornerY = fwd.y - Mathf.Abs(right.y) - Mathf.Abs(up.y);
            float maxRayLen = Mathf.Sqrt(1f + tanX * tanX + tanY * tanY);
            return minCornerY <= 0.0045f * maxRayLen;
        }

        internal void Sync(bool active, Color fallback, Transform? mapRoot = null, FarScenerySkirt.OpaqueSeal seal = default)
        {
            _fallback = fallback;
            _mapRoot = active ? mapRoot : null;
            _seal = active ? seal : default;
            _active = active;
            if (_active && !_registered) { Looks.LookPasses.Add(this); _registered = true; }
            else if (!_active && _registered) { Looks.LookPasses.Remove(this); _registered = false; }
        }

        public void Dispose()
        {
            Sync(false, FarScenerySkirt.DefaultFallbackColour);
            CoreUtils.Destroy(_material);
        }

        private sealed class PassData
        {
            public Material Material = null!;
            public Vector4 Fwd, Right, Up, Fallback;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            if (!_active || _material == null) return;
            var cameraData = frameData.Get<UniversalCameraData>();
            var cam = cameraData.camera;
            if (cam == null || cam != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            float tanY = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanX = tanY * Mathf.Max(cam.aspect, 0.01f);
            var t = cam.transform;
            var fwd = t.forward;
            var right = t.right * tanX;
            var up = t.up * tanY;
            if (!FrustumSeesBelowHorizon(fwd, right, up, tanX, tanY)) return;
            if (_seal.Valid && _mapRoot != null && _seal.ContainsCamera(_mapRoot.InverseTransformPoint(t.position))) return;

            using (var builder = graph.AddRasterRenderPass<PassData>("FFX horizon fill", out var data))
            {
                data.Material = _material;
                data.Fwd = new Vector4(fwd.x, fwd.y, fwd.z, 0f);
                data.Right = new Vector4(right.x, right.y, right.z, 0f);
                data.Up = new Vector4(up.x, up.y, up.z, 0f);
                data.Fallback = new Vector4(_fallback.r, _fallback.g, _fallback.b, 1f);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalVector(FwdId, d.Fwd);
                    ctx.cmd.SetGlobalVector(RightId, d.Right);
                    ctx.cmd.SetGlobalVector(UpId, d.Up);
                    ctx.cmd.SetGlobalVector(FallbackId, d.Fallback);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1);
                });
            }
        }
    }
}
