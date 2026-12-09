// FFXU (lane B204, mirror-params): per-camera URP shader globals for offscreen passes that draw scene shaders before
// URP's SetupRenderGraphCameraProperties runs (such as WaterRuntime.MirrorPass at RenderPassEvent.BeforeRendering and
// OffscreenStage model stages in beginContextRendering).
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Sets the per-camera URP shader globals (<c>_ScreenParams</c>, <c>_ScaledScreenParams</c>, <c>_ScreenSize</c>,
    /// <c>_ProjectionParams</c>, <c>_ZBufferParams</c>, <c>unity_OrthoParams</c>, <c>_WorldSpaceCameraPos</c>,
    /// <c>_GlobalMipBias</c>, <c>_RTHandleScale</c>, <c>_ScaleBiasRt</c>, <c>_AlphaToMaskAvailable</c>,
    /// <c>SCREEN_COORD_OVERRIDE</c>, camera and inverse camera matrices, frustum planes, and <c>_Time</c> family)
    /// to match URP's <c>ScriptableRenderer.SetupRenderGraphCameraProperties</c> and <c>DrawObjectsPass</c>.
    /// <para>Offscreen passes that execute before <c>SetupRenderGraphCameraProperties</c> (at
    /// <c>RenderPassEvent.BeforeRendering</c> or in <c>beginContextRendering</c>) would otherwise inherit whatever
    /// camera rendered previously — for example <c>_GlobalMipBias = (-1, 0.5)</c> when render scale is 50%, stale
    /// <c>_ScaledScreenParams</c>, stale <c>_ProjectionParams</c> / <c>_ZBufferParams</c>, or stale <c>_Time</c>.
    /// URP's own <c>SetupRenderGraphCameraProperties</c> immediately restores the camera variables, matrices and time
    /// before shadows and prepasses, and <c>DrawObjectsPass</c> restores <c>_ScaleBiasRt</c> and
    /// <c>_AlphaToMaskAvailable</c> before opaques and transparents.</para>
    /// </summary>
    internal static class OffscreenCameraGlobals
    {
        internal static readonly int TimeId = Shader.PropertyToID("_Time");
        internal static readonly int SinTimeId = Shader.PropertyToID("_SinTime");
        internal static readonly int CosTimeId = Shader.PropertyToID("_CosTime");
        internal static readonly int DeltaTimeId = Shader.PropertyToID("unity_DeltaTime");
        internal static readonly int TimeParametersId = Shader.PropertyToID("_TimeParameters");
        internal static readonly int LastTimeParametersId = Shader.PropertyToID("_LastTimeParameters");

        internal static readonly int WorldSpaceCameraPosId = Shader.PropertyToID("_WorldSpaceCameraPos");
        internal static readonly int ScreenParamsId = Shader.PropertyToID("_ScreenParams");
        internal static readonly int ScaledScreenParamsId = Shader.PropertyToID("_ScaledScreenParams");
        internal static readonly int ScreenSizeId = Shader.PropertyToID("_ScreenSize");
        internal static readonly int ScreenSizeOverrideId = Shader.PropertyToID("_ScreenSizeOverride");
        internal static readonly int ScreenCoordScaleBiasId = Shader.PropertyToID("_ScreenCoordScaleBias");
        internal static readonly int RtHandleScaleId = Shader.PropertyToID("_RTHandleScale");
        internal static readonly int GlobalMipBiasId = Shader.PropertyToID("_GlobalMipBias");
        internal static readonly int ProjectionParamsId = Shader.PropertyToID("_ProjectionParams");
        internal static readonly int ZBufferParamsId = Shader.PropertyToID("_ZBufferParams");
        internal static readonly int OrthoParamsId = Shader.PropertyToID("unity_OrthoParams");
        internal static readonly int ScaleBiasRtId = Shader.PropertyToID("_ScaleBiasRt");
        internal static readonly int AlphaToMaskAvailableId = Shader.PropertyToID("_AlphaToMaskAvailable");

        internal static readonly int WorldToCameraMatrixId = Shader.PropertyToID("unity_WorldToCamera");
        internal static readonly int CameraToWorldMatrixId = Shader.PropertyToID("unity_CameraToWorld");
        internal static readonly int InverseViewMatrixId = Shader.PropertyToID("unity_MatrixInvV");
        internal static readonly int InverseProjectionMatrixId = Shader.PropertyToID("unity_MatrixInvP");
        internal static readonly int InverseViewAndProjectionMatrixId = Shader.PropertyToID("unity_MatrixInvVP");
        internal static readonly int CameraWorldClipPlanesId = Shader.PropertyToID("unity_CameraWorldClipPlanes");

        private static readonly GlobalKeyword ScreenCoordOverrideKeyword = GlobalKeyword.Create("SCREEN_COORD_OVERRIDE");
        private static readonly Matrix4x4 FlipZ = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
        private static readonly Vector4 UnscaledMipBias = new Vector4(0f, 1f, 0f, 0f);
        private static readonly Vector4 IdentityCoordScaleBias = new Vector4(1f, 1f, 0f, 0f);

        /// <summary>Inputs for an offscreen camera pass (value type: zero allocation).</summary>
        internal readonly struct Params
        {
            public readonly Matrix4x4 View;
            public readonly Matrix4x4 Projection;
            public readonly Vector3 Eye;
            public readonly float Near;
            public readonly float Far;
            public readonly int Width;
            public readonly int Height;
            public readonly int MsaaSamples;
            public readonly float Time;
            public readonly float DeltaTime;
            public readonly float SmoothDeltaTime;
            public readonly bool Orthographic;
            public readonly float OrthoSize;
            public readonly float Aspect;

            public Params(
                Matrix4x4 view,
                Matrix4x4 projection,
                Vector3 eye,
                float near,
                float far,
                int width,
                int height,
                int msaaSamples,
                float time,
                float deltaTime,
                float smoothDeltaTime,
                bool orthographic = false,
                float orthoSize = 0f,
                float aspect = 1f)
            {
                View = view;
                Projection = projection;
                Eye = eye;
                Near = near;
                Far = far;
                Width = width;
                Height = height;
                MsaaSamples = msaaSamples;
                Time = time;
                DeltaTime = deltaTime;
                SmoothDeltaTime = smoothDeltaTime;
                Orthographic = orthographic;
                OrthoSize = orthoSize;
                Aspect = aspect;
            }
        }

        /// <summary>Computed URP global vectors and matrices for a single pass (value type: zero allocation).</summary>
        internal readonly struct Resolved
        {
            public readonly Vector4 WorldSpaceCameraPos;
            public readonly Vector4 ScreenParams;
            public readonly Vector4 ScreenSize;
            public readonly Vector4 ScreenSizeOverride;
            public readonly Vector4 ProjectionParams;
            public readonly Vector4 ZBufferParams;
            public readonly Vector4 OrthoParams;
            public readonly Vector4 ScaleBiasRt;
            public readonly float AlphaToMaskAvailable;

            public readonly Matrix4x4 View;
            public readonly Matrix4x4 Projection;
            public readonly Matrix4x4 GpuProjection;
            public readonly Matrix4x4 WorldToCamera;
            public readonly Matrix4x4 CameraToWorld;
            public readonly Matrix4x4 InverseView;
            public readonly Matrix4x4 InverseProjection;
            public readonly Matrix4x4 InverseViewProjection;

            public readonly Vector4 Time;
            public readonly Vector4 SinTime;
            public readonly Vector4 CosTime;
            public readonly Vector4 DeltaTime;
            public readonly Vector4 TimeParameters;
            public readonly Vector4 LastTimeParameters;

            public Resolved(in Params p, bool yFlipped, bool reversedZ)
            {
                float w = Mathf.Max(1, p.Width);
                float h = Mathf.Max(1, p.Height);
                WorldSpaceCameraPos = new Vector4(p.Eye.x, p.Eye.y, p.Eye.z, 0f);
                ScreenParams = ScreenParamsOf(w, h);
                ScreenSize = ScreenSizeOf(w, h);
                ScreenSizeOverride = ScreenSize;
                ProjectionParams = ProjectionParamsOf(p.Near, p.Far, yFlipped);
                ZBufferParams = ZBufferParamsOf(p.Near, p.Far, reversedZ);
                OrthoParams = OrthoParamsOf(p.Orthographic, p.OrthoSize, p.Aspect);
                ScaleBiasRt = ScaleBiasRtOf(yFlipped);
                AlphaToMaskAvailable = p.MsaaSamples > 1 ? 1f : 0f;

                View = p.View;
                Projection = p.Projection;
                GpuProjection = GL.GetGPUProjectionMatrix(p.Projection, yFlipped);
                InverseView = Matrix4x4.Inverse(p.View);
                InverseProjection = Matrix4x4.Inverse(GpuProjection);
                InverseViewProjection = InverseView * InverseProjection;
                // URP ScriptableRenderer.SetCameraMatrices: unity_WorldToCamera flips Z relative to unity_MatrixV.
                // Since FlipZ is self-inverse, (FlipZ * View)^-1 == InverseView * FlipZ without a second inversion.
                WorldToCamera = FlipZ * p.View;
                CameraToWorld = InverseView * FlipZ;

                TimeVectorsOf(p.Time, p.DeltaTime, p.SmoothDeltaTime,
                    out Time, out SinTime, out CosTime, out DeltaTime, out TimeParameters, out LastTimeParameters);
            }
        }

        /// <summary>Builds perspective offscreen params using Unity's current shader clock.</summary>
        internal static Params Perspective(
            Matrix4x4 view,
            Matrix4x4 projection,
            Vector3 eye,
            float near,
            float far,
            int width,
            int height,
            int msaaSamples = 1)
        {
#if UNITY_EDITOR
            float time = Application.isPlaying ? UnityEngine.Time.time : UnityEngine.Time.realtimeSinceStartup;
#else
            float time = UnityEngine.Time.time;
#endif
            return new Params(view, projection, eye, near, far, width, height, msaaSamples,
                time, UnityEngine.Time.deltaTime, UnityEngine.Time.smoothDeltaTime);
        }

        /// <summary><c>_ScreenParams</c> / <c>_ScaledScreenParams</c>: <c>(w, h, 1 + 1/w, 1 + 1/h)</c>.</summary>
        internal static Vector4 ScreenParamsOf(float width, float height)
        {
            float w = Mathf.Max(1f, width);
            float h = Mathf.Max(1f, height);
            return new Vector4(w, h, 1f + 1f / w, 1f + 1f / h);
        }

        /// <summary><c>_ScreenSize</c>: <c>(w, h, 1/w, 1/h)</c>.</summary>
        internal static Vector4 ScreenSizeOf(float width, float height)
        {
            float w = Mathf.Max(1f, width);
            float h = Mathf.Max(1f, height);
            return new Vector4(w, h, 1f / w, 1f / h);
        }

        /// <summary><c>_ProjectionParams</c>: <c>(yFlipped ? -1 : 1, near, far, 1/far)</c>.</summary>
        internal static Vector4 ProjectionParamsOf(float near, float far, bool yFlipped)
        {
            float invFar = Mathf.Approximately(far, 0f) ? 0f : 1f / far;
            return new Vector4(yFlipped ? -1f : 1f, near, far, invFar);
        }

        /// <summary><c>_ZBufferParams</c>, matching URP <c>ScriptableRenderer.SetPerCameraShaderVariables</c>.</summary>
        internal static Vector4 ZBufferParamsOf(float near, float far, bool reversedZ)
        {
            float invNear = Mathf.Approximately(near, 0f) ? 0f : 1f / near;
            float invFar = Mathf.Approximately(far, 0f) ? 0f : 1f / far;
            float zc0 = 1f - far * invNear;
            float zc1 = far * invNear;
            var zb = new Vector4(zc0, zc1, zc0 * invFar, zc1 * invFar);
            if (reversedZ)
            {
                zb.y += zb.x;
                zb.x = -zb.x;
                zb.w += zb.z;
                zb.z = -zb.z;
            }
            return zb;
        }

        /// <summary><c>unity_OrthoParams</c>: <c>(orthoSize * aspect, orthoSize, 0, isOrtho ? 1 : 0)</c>.</summary>
        internal static Vector4 OrthoParamsOf(bool orthographic, float orthoSize, float aspect) =>
            orthographic ? new Vector4(orthoSize * aspect, orthoSize, 0f, 1f) : Vector4.zero;

        /// <summary><c>_ScaleBiasRt</c>, matching URP <c>DrawObjectsPass.ExecutePass</c>.</summary>
        internal static Vector4 ScaleBiasRtOf(bool yFlipped) =>
            yFlipped ? new Vector4(-1f, 1f, -1f, 1f) : new Vector4(1f, 0f, 1f, 1f);

        /// <summary>URP shader time vectors, matching <c>ScriptableRenderer.SetShaderTimeValues</c>.</summary>
        internal static void TimeVectorsOf(
            float time,
            float deltaTime,
            float smoothDeltaTime,
            out Vector4 timeVec,
            out Vector4 sinTimeVec,
            out Vector4 cosTimeVec,
            out Vector4 deltaTimeVec,
            out Vector4 timeParamsVec,
            out Vector4 lastTimeParamsVec)
        {
            float t8 = time / 8f;
            float t4 = time / 4f;
            float t2 = time / 2f;
            float lastTime = time - deltaTime;
            float invDt = deltaTime > 0f ? 1f / deltaTime : 0f;
            float invSmooth = smoothDeltaTime > 0f ? 1f / smoothDeltaTime : 0f;

            timeVec = time * new Vector4(1f / 20f, 1f, 2f, 3f);
            sinTimeVec = new Vector4(Mathf.Sin(t8), Mathf.Sin(t4), Mathf.Sin(t2), Mathf.Sin(time));
            cosTimeVec = new Vector4(Mathf.Cos(t8), Mathf.Cos(t4), Mathf.Cos(t2), Mathf.Cos(time));
            deltaTimeVec = new Vector4(deltaTime, invDt, smoothDeltaTime, invSmooth);
            timeParamsVec = new Vector4(time, Mathf.Sin(time), Mathf.Cos(time), 0f);
            lastTimeParamsVec = new Vector4(lastTime, Mathf.Sin(lastTime), Mathf.Cos(lastTime), 0f);
        }

        /// <summary>Computes the 6 frustum planes from the OpenGL-convention projection into caller-owned scratch arrays (zero allocation).</summary>
        internal static void FillFrustumPlanes(in Matrix4x4 projection, in Matrix4x4 view, Plane[] planes, Vector4[] clipPlanes)
        {
            var vp = projection * view;
            GeometryUtility.CalculateFrustumPlanes(vp, planes);
            int n = Mathf.Min(planes.Length, clipPlanes.Length);
            for (int i = 0; i < n; i++)
            {
                var nrm = planes[i].normal;
                clipPlanes[i] = new Vector4(nrm.x, nrm.y, nrm.z, planes[i].distance);
            }
        }

        /// <summary>Applies all per-camera URP shader globals to a RenderGraph <see cref="RasterCommandBuffer"/>.</summary>
        internal static void Apply(
            RasterCommandBuffer cmd,
            in Params p,
            bool yFlipped,
            Plane[]? frustumScratch = null,
            Vector4[]? clipPlanesScratch = null)
        {
            var r = new Resolved(in p, yFlipped, SystemInfo.usesReversedZBuffer);

            cmd.SetGlobalVector(WorldSpaceCameraPosId, r.WorldSpaceCameraPos);
            cmd.SetGlobalVector(ScreenParamsId, r.ScreenParams);
            cmd.SetGlobalVector(ScaledScreenParamsId, r.ScreenParams);
            cmd.SetGlobalVector(ScreenSizeId, r.ScreenSize);
            cmd.SetKeyword(ScreenCoordOverrideKeyword, false);
            cmd.SetGlobalVector(ScreenSizeOverrideId, r.ScreenSizeOverride);
            cmd.SetGlobalVector(ScreenCoordScaleBiasId, IdentityCoordScaleBias);
            cmd.SetGlobalVector(RtHandleScaleId, Vector4.one);
            cmd.SetGlobalVector(GlobalMipBiasId, UnscaledMipBias);
            cmd.SetGlobalVector(ProjectionParamsId, r.ProjectionParams);
            cmd.SetGlobalVector(ZBufferParamsId, r.ZBufferParams);
            cmd.SetGlobalVector(OrthoParamsId, r.OrthoParams);
            cmd.SetGlobalVector(ScaleBiasRtId, r.ScaleBiasRt);
            cmd.SetGlobalFloat(AlphaToMaskAvailableId, r.AlphaToMaskAvailable);

            cmd.SetViewProjectionMatrices(r.View, r.Projection);
            cmd.SetGlobalMatrix(WorldToCameraMatrixId, r.WorldToCamera);
            cmd.SetGlobalMatrix(CameraToWorldMatrixId, r.CameraToWorld);
            cmd.SetGlobalMatrix(InverseViewMatrixId, r.InverseView);
            cmd.SetGlobalMatrix(InverseProjectionMatrixId, r.InverseProjection);
            cmd.SetGlobalMatrix(InverseViewAndProjectionMatrixId, r.InverseViewProjection);

            if (frustumScratch != null && clipPlanesScratch != null && frustumScratch.Length >= 6 && clipPlanesScratch.Length >= 6)
            {
                FillFrustumPlanes(in r.Projection, in r.View, frustumScratch, clipPlanesScratch);
                cmd.SetGlobalVectorArray(CameraWorldClipPlanesId, clipPlanesScratch);
            }

            cmd.SetGlobalVector(TimeId, r.Time);
            cmd.SetGlobalVector(SinTimeId, r.SinTime);
            cmd.SetGlobalVector(CosTimeId, r.CosTime);
            cmd.SetGlobalVector(DeltaTimeId, r.DeltaTime);
            cmd.SetGlobalVector(TimeParametersId, r.TimeParameters);
            cmd.SetGlobalVector(LastTimeParametersId, r.LastTimeParameters);
        }

        /// <summary>Applies all per-camera URP shader globals to a <see cref="CommandBuffer"/> (offscreen stages).</summary>
        internal static void Apply(
            CommandBuffer cmd,
            in Params p,
            bool yFlipped,
            Plane[]? frustumScratch = null,
            Vector4[]? clipPlanesScratch = null)
        {
            var r = new Resolved(in p, yFlipped, SystemInfo.usesReversedZBuffer);

            cmd.SetGlobalVector(WorldSpaceCameraPosId, r.WorldSpaceCameraPos);
            cmd.SetGlobalVector(ScreenParamsId, r.ScreenParams);
            cmd.SetGlobalVector(ScaledScreenParamsId, r.ScreenParams);
            cmd.SetGlobalVector(ScreenSizeId, r.ScreenSize);
            cmd.SetKeyword(ScreenCoordOverrideKeyword, false);
            cmd.SetGlobalVector(ScreenSizeOverrideId, r.ScreenSizeOverride);
            cmd.SetGlobalVector(ScreenCoordScaleBiasId, IdentityCoordScaleBias);
            cmd.SetGlobalVector(RtHandleScaleId, Vector4.one);
            cmd.SetGlobalVector(GlobalMipBiasId, UnscaledMipBias);
            cmd.SetGlobalVector(ProjectionParamsId, r.ProjectionParams);
            cmd.SetGlobalVector(ZBufferParamsId, r.ZBufferParams);
            cmd.SetGlobalVector(OrthoParamsId, r.OrthoParams);
            cmd.SetGlobalVector(ScaleBiasRtId, r.ScaleBiasRt);
            cmd.SetGlobalFloat(AlphaToMaskAvailableId, r.AlphaToMaskAvailable);

            cmd.SetViewProjectionMatrices(r.View, r.Projection);
            cmd.SetGlobalMatrix(WorldToCameraMatrixId, r.WorldToCamera);
            cmd.SetGlobalMatrix(CameraToWorldMatrixId, r.CameraToWorld);
            cmd.SetGlobalMatrix(InverseViewMatrixId, r.InverseView);
            cmd.SetGlobalMatrix(InverseProjectionMatrixId, r.InverseProjection);
            cmd.SetGlobalMatrix(InverseViewAndProjectionMatrixId, r.InverseViewProjection);

            if (frustumScratch != null && clipPlanesScratch != null && frustumScratch.Length >= 6 && clipPlanesScratch.Length >= 6)
            {
                FillFrustumPlanes(in r.Projection, in r.View, frustumScratch, clipPlanesScratch);
                cmd.SetGlobalVectorArray(CameraWorldClipPlanesId, clipPlanesScratch);
            }

            cmd.SetGlobalVector(TimeId, r.Time);
            cmd.SetGlobalVector(SinTimeId, r.SinTime);
            cmd.SetGlobalVector(CosTimeId, r.CosTime);
            cmd.SetGlobalVector(DeltaTimeId, r.DeltaTime);
            cmd.SetGlobalVector(TimeParametersId, r.TimeParameters);
            cmd.SetGlobalVector(LastTimeParametersId, r.LastTimeParameters);
        }
    }
}
