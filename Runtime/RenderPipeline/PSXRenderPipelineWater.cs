using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        readonly List<PSXWater> visibleWater = new List<PSXWater>();
        readonly Plane[] waterPlanes = new Plane[6];
        static readonly int RiverMotion = Shader.PropertyToID("_RiverMotion");
        static readonly int RiverPulseCount = Shader.PropertyToID("_RiverPulseCount");
        static readonly int RiverPulses = Shader.PropertyToID("_RiverPulses");
        static readonly int RiverA = Shader.PropertyToID("_RiverA");
        static readonly int RiverB = Shader.PropertyToID("_RiverB");
        static readonly int RiverC = Shader.PropertyToID("_RiverC");
        static readonly int RiverStamp = Shader.PropertyToID("_RiverStamp");
        static readonly int WaterColor = Shader.PropertyToID("_PSXWaterColor");
        static readonly int WaterRefraction = Shader.PropertyToID("_PSXWaterRefraction");
        static readonly int WaterDepth = Shader.PropertyToID("_PSXWaterDepth");
        static readonly int WaterMirror = Shader.PropertyToID("_PSXWaterMirror");
        static readonly int WaterRange = Shader.PropertyToID("_PSXWaterRange");
        static readonly int WaterFrames = Shader.PropertyToID("_PSXWaterFrames");
        static readonly int Sequence = Shader.PropertyToID("_Sequence");
        static readonly int WaterImpacts = Shader.PropertyToID("_PSXWaterImpacts");
        static readonly int ImpactCount = Shader.PropertyToID("_PSXWaterImpactCount");
        static readonly int ImpactHeight = Shader.PropertyToID("_PSXWaterHeight");
        static readonly int TrailData = Shader.PropertyToID("_PSXWaterTrailData");
        static readonly int TrailMap = Shader.PropertyToID("_PSXWaterTrailMap");
        Camera mirrorCamera;
        RTHandle mirrorTarget;
        internal RenderTexture WaterMirrorTexture => mirrorTarget?.rt;

        // Keep the most recently used sizes across unequal viewports and quality settings.
        const int MaxMirrorTargets = 4;
        readonly List<(RTHandle target, int frame)> mirrorTargets = new(MaxMirrorTargets);

        void ReleaseOldestMirror()
        {
            var target = mirrorTargets[0].target;
            if (mirrorCamera && mirrorCamera.targetTexture == target.rt) mirrorCamera.targetTexture = null;
            if (mirrorTarget == target) mirrorTarget = null;
            target.Release();
            mirrorTargets.RemoveAt(0);
        }

        void TrimWaterTargets()
        {
            // A sky-only pool cannot reuse a planar target left by another surface.
            bool keepMirrors = mirrorTargets.Count > 0 && PSXWater.Active.Exists(
                water => water.reflection != PSXWater.Resolution.Environment && !water.UsesDepthBlend);
            while (mirrorTargets.Count > 0 && (!keepMirrors ||
                frameCount - mirrorTargets[0].frame > MaxMirrorTargets))
                ReleaseOldestMirror();
            if (mirrorTargets.Count == 0 && mirrorCamera)
            {
                CoreUtils.Destroy(mirrorCamera.gameObject);
                mirrorCamera = null;
            }
        }

        RTHandle AcquireMirror(int width, int height)
        {
            for (int i = 0; i < mirrorTargets.Count; i++)
            {
                var target = mirrorTargets[i].target;
                if (target.rt.width != width || target.rt.height != height) continue;
                mirrorTargets.RemoveAt(i);
                mirrorTargets.Add((target, frameCount));
                return target;
            }

            if (mirrorTargets.Count == MaxMirrorTargets) ReleaseOldestMirror();
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "PSX Water Mirror",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!texture.Create())
            {
                CoreUtils.Destroy(texture);
                return null;
            }
            var handle = RTHandles.Alloc(texture, transferOwnership: true);
            mirrorTargets.Add((handle, frameCount));
            return handle;
        }

        void DisposeWater()
        {
            while (mirrorTargets.Count > 0) ReleaseOldestMirror();
            if (mirrorCamera) CoreUtils.Destroy(mirrorCamera.gameObject);
        }

        internal static bool SupportsWaterCopies(CopyTextureSupport support, RenderTexture depth)
        {
            // Both copies are RT-to-RT. Metal can load the copied D32 shadow surface
            // even when the general colour-format Sample query reports false.
            return (support & CopyTextureSupport.Basic) != 0 && depth && depth.antiAliasing == 1 &&
                (depth.memorylessMode & RenderTextureMemoryless.Depth) == 0;
        }

        internal static void ConfigureMirror(Camera source, Camera mirror, float height)
        {
            mirror.CopyFrom(source);
            mirror.enabled = false;
            mirror.cameraType = CameraType.Reflection;
            mirror.useOcclusionCulling = false;
            mirror.rect = new Rect(0, 0, 1, 1);
            mirror.aspect = source.aspect;
            var flip = Matrix4x4.Scale(new Vector3(1, -1, 1));
            flip.m13 = 2 * height;
            mirror.transform.position = flip.MultiplyPoint(source.transform.position);
            var view = source.worldToCameraMatrix * flip;
            mirror.worldToCameraMatrix = view;
            mirror.projectionMatrix = source.projectionMatrix;
            var plane = view.inverse.transpose * new Vector4(0, 1, 0, -height);
            mirror.projectionMatrix = mirror.CalculateObliqueMatrix(plane);
            mirror.cullingMatrix = mirror.projectionMatrix * view;
        }

        PSXWater PrepareWater(ScriptableRenderContext context, Camera camera, bool overlay, int width, int height,
            bool quality, CullingOptions options, FogVolume fog, bool fogEnabled, bool needsSun)
        {
            visibleWater.Clear();
            if (overlay || PSXWater.Active.Count == 0 || !EvaluateIsDepthBufferEnabledFromVolume() ||
                (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView))
                return null;

            GeometryUtility.CalculateFrustumPlanes(camera, waterPlanes);
            PSXWater primary = null;
            float nearest = float.PositiveInfinity;
            foreach (var water in PSXWater.Active)
            {
                if (!water.Visible(camera, waterPlanes)) continue;
                visibleWater.Add(water);
                if (water.UsesDepthBlend) continue;
                float distance = water.MirrorDistance(camera);
                if (distance < nearest && distance < water.reflectionDistance)
                {
                    primary = water;
                    nearest = distance;
                }
            }
            if (!primary) return null;

            width = Mathf.Max(1, width / (int)primary.reflection);
            height = Mathf.Max(1, height / (int)primary.reflection);
            if (!mirrorCamera)
            {
                var go = new GameObject("PSX Water Mirror") { hideFlags = HideFlags.HideAndDontSave };
                mirrorCamera = go.AddComponent<Camera>();
                mirrorCamera.enabled = false;
            }
            mirrorTarget = AcquireMirror(width, height);
            if (mirrorTarget == null) return null;
            var mirror = mirrorCamera;
            ConfigureMirror(camera, mirror, primary.Height);
            mirror.targetTexture = mirrorTarget.rt;
            if (!mirror.TryGetCullingParameters(out var parameters)) return null;
            parameters.cullingOptions = options & ~CullingOptions.OcclusionCull;
            var reflected = context.Cull(ref parameters);

            // No nested camera render. The normal camera setup immediately following this pass
            // rebinds the main view, viewport, light indices, fog, sky and raster targets.
            context.SetupCameraProperties(mirror);
            var cmd = CommandBufferPool.Get("PSX Water Reflection");
            try
            {
                // Cookie uploads can change the active target. Bind the mirror after them.
                PushDynamicLightingParameters(mirror, cmd, ref reflected);
                PushEnvironmentParameters(cmd);
                cmd.SetRenderTarget(mirrorTarget.rt);
                cmd.SetViewport(new Rect(0, 0, width, height));
                PushGlobalRasterizationParameters(mirror, cmd, mirrorTarget, width, height, false);
                PushQualityOverrideParameters(mirror, cmd, quality);
                PushPrecisionParameters(mirror, cmd, m_Asset);
                PushFogParameters(cmd, fog, fogEnabled, needsSun ? FogSunDirection(reflected) : Vector3.zero);
                PushLightingParameters(mirror, cmd);
                PushTonemapperParameters(mirror, cmd);
                PushSkyParameters(mirror, cmd, skyMaterial, m_Asset, width, height);
                PushTerrainGrassParameters(mirror, cmd, m_Asset, width, height);
                cmd.SetGlobalInt(OverlayCamera, 0);
                DrawFullScreenQuad(cmd, skyMaterial);
                cmd.SetInvertCulling(true);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                DrawBackgroundOpaque(context, mirror, ref reflected);
                PushPreMainParameters(mirror, cmd);
                context.ExecuteCommandBuffer(cmd);
                DrawMainOpaque(context, mirror, ref reflected, camera.cullingMask);
            }
            finally
            {
                cmd.Clear();
                cmd.SetInvertCulling(false);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
            return primary;
        }

        static readonly int HasWaterDepth = Shader.PropertyToID("_HasWaterDepth");

        // The trail buffer becomes a top-down stamp map when waves are enabled.
        // Sampling it by world XZ keeps even large rings on the displaced triangles.
        static void BindSwell(CommandBuffer cmd, PSXWater pool, bool spray = false)
        {
            float height = pool.Amplitude;
            cmd.SetGlobalVector(RiverMotion, new Vector4(height, pool.WaveTime, pool.impactHeight, 0));
            if (height <= 0) return;
            int count = pool.PreparePulses();
            cmd.SetGlobalInt(RiverPulseCount, count);
            if (count > 0) cmd.SetGlobalVectorArray(RiverPulses, pool.pulses);
            cmd.SetGlobalVector(RiverA, PSXWater.SwellA);
            cmd.SetGlobalVector(RiverB, PSXWater.SwellB);
            cmd.SetGlobalVector(RiverC, PSXWater.SwellC);
            if (spray || pool.TrailCount == 0) return;
            var bounds = new Bounds();
            for (int j = 0; j < pool.TrailCount; j++)
            {
                var line = pool.trails[2 * j];
                var data = pool.trails[2 * j + 1];
                float margin = data.y + 4;
                var lo = new Vector3(Mathf.Min(line.x, line.z) - margin, Mathf.Min(line.y, line.w) - margin, 0);
                var hi = new Vector3(Mathf.Max(line.x, line.z) + margin, Mathf.Max(line.y, line.w) + margin, 0);
                if (j == 0) bounds.SetMinMax(lo, hi);
                else { bounds.Encapsulate(lo); bounds.Encapsulate(hi); }
            }
            cmd.SetGlobalVector(RiverStamp, new Vector4(bounds.min.x, bounds.min.y, 1 / bounds.size.x, 1 / bounds.size.y));
        }

        void DrawWater(ScriptableRenderContext context, PSXWater primary, RTHandle color, RTHandle depth, int width, int height)
        {
            if (depth == null || !depth.rt) return;
            var cmd = CommandBufferPool.Get("PSX Water");
            bool hasDepth = SupportsWaterCopies(SystemInfo.copyTextureSupport, depth.rt);
            bool refract = false;
            foreach (var pool in visibleWater)
                if (!pool.UsesDepthBlend) { refract = hasDepth; break; }
            cmd.SetGlobalFloat(HasWaterDepth, hasDepth ? 1 : 0);
            cmd.SetGlobalFloat(WaterRefraction, refract ? 1 : 0);
            if (refract)
                CopySceneColor(cmd, color, WaterColor, width, height);
            else
                cmd.SetGlobalTexture(WaterColor, Texture2D.blackTexture);
            if (hasDepth)
            {
                // Depth-only copies must include unused RTHandle padding.
                cmd.GetTemporaryRT(WaterDepth, depth.rt.descriptor, FilterMode.Point);
                cmd.CopyTexture(depth.rt, WaterDepth);
            }
            else
            {
                cmd.SetGlobalTexture(WaterDepth, Texture2D.blackTexture);
            }
            BindRasterTarget(cmd, color, depth);
            cmd.SetGlobalTexture(WaterMirror, primary ? (Texture)mirrorTarget.rt : Texture2D.blackTexture);
            bool allocated = false;
            foreach (var water in visibleWater)
            {
                bool planar = primary && Mathf.Abs(primary.Height - water.Height) < 0.001f &&
                    water.reflection != PSXWater.Resolution.Environment;
                cmd.SetGlobalFloat(WaterRange, planar ? water.reflectionDistance : 0);
                var material = water.Target.sharedMaterial;
                var sequence = material.GetTexture(Sequence) as Texture2DArray;
                cmd.SetGlobalFloat(WaterFrames, sequence ? sequence.depth : 0);
                BindSwell(cmd, water);
                cmd.SetGlobalInt(ImpactCount, water.ImpactCount);
                if (water.ImpactCount > 0) cmd.SetGlobalVectorArray(WaterImpacts, water.impacts);
                int trailPass = water.TrailCount > 0 ? material.FindPass("PSXWaterTrail") : -1;
                if (trailPass >= 0)
                {
                    if (!allocated)
                    {
                        cmd.GetTemporaryRT(TrailMap, width, height, 0, FilterMode.Point,
                            RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                        allocated = true;
                    }
                    cmd.SetRenderTarget(TrailMap);
                    cmd.SetViewport(new Rect(0, 0, width, height));
                    cmd.ClearRenderTarget(false, true, Color.clear);
                    cmd.SetGlobalVectorArray(TrailData, water.trails);
                    cmd.SetGlobalFloat(ImpactHeight, water.Height);
                    cmd.DrawProcedural(Matrix4x4.identity, material, trailPass, MeshTopology.Triangles,
                        6 * water.TrailCount);
                    BindRasterTarget(cmd, color, depth);
                    cmd.SetGlobalTexture(TrailMap, new RenderTargetIdentifier(TrailMap));
                }
                else cmd.SetGlobalTexture(TrailMap, Texture2D.blackTexture);
                cmd.DrawRenderer(water.Target, material, 0, material.FindPass("PSXWater"));
            }
            if (allocated) cmd.ReleaseTemporaryRT(TrailMap);
            // Draw spray after every surface has written depth. One batch per active pool.
            foreach (var water in visibleWater)
            {
                if (water.ImpactCount == 0 && water.TrailCount == 0) continue;
                var material = water.Target.sharedMaterial;
                int pass = material.FindPass("PSXWaterSpray");
                if (pass < 0) continue;
                BindSwell(cmd, water, spray: true);
                cmd.SetGlobalInt(ImpactCount, water.ImpactCount);
                if (water.ImpactCount > 0) cmd.SetGlobalVectorArray(WaterImpacts, water.impacts);
                if (water.TrailCount > 0) cmd.SetGlobalVectorArray(TrailData, water.trails);
                cmd.SetGlobalFloat(ImpactHeight, water.Height);
                cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles,
                    6 * (96 * water.ImpactCount + 20 * water.TrailCount));
            }
            cmd.SetGlobalInt(ImpactCount, 0);
            cmd.SetGlobalTexture(WaterMirror, Texture2D.blackTexture);
            if (hasDepth) cmd.ReleaseTemporaryRT(WaterDepth);
            if (refract) cmd.ReleaseTemporaryRT(WaterColor);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
