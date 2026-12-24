using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RendererUtils;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        static readonly int BloomOriginal = Shader.PropertyToID("_PSXBloomOriginal");
        static readonly int BloomA = Shader.PropertyToID("_PSXBloomA");
        static readonly int BloomB = Shader.PropertyToID("_PSXBloomB");
        static readonly int BloomSource = Shader.PropertyToID("_PSXBloomSource");
        static readonly int BloomParams = Shader.PropertyToID("_PSXBloomParams");
        static readonly int BloomSize = Shader.PropertyToID("_PSXBloomSize");
        static readonly int BloomTint = Shader.PropertyToID("_PSXBloomTint");
        static readonly int BloomOffset = Shader.PropertyToID("_PSXBloomOffset");

        static readonly int BloomScene = Shader.PropertyToID("_PSXBloomScene");
        static readonly int BloomDiffusion = Shader.PropertyToID("_PSXBloomDiffusion");

        static readonly int BloomSamples = Shader.PropertyToID("_PSXBloomSamples");

        static readonly int BloomGlowA = Shader.PropertyToID("_PSXBloomGlowA");
        static readonly int BloomGlowB = Shader.PropertyToID("_PSXBloomGlowB");
        static readonly int EmissionA = Shader.PropertyToID("_PSXEmissionA");
        static readonly int EmissionB = Shader.PropertyToID("_PSXEmissionB");
        static readonly int BloomHighlights = Shader.PropertyToID("_PSXBloomHighlights");
        static readonly int BloomGlow = Shader.PropertyToID("_PSXBloomGlow");
        static readonly int BloomEmission = Shader.PropertyToID("_PSXBloomEmission");
        static readonly int BloomLayers = Shader.PropertyToID("_PSXBloomLayers");

        // Blurred bloom waiting for the grading pass to composite it.
        // Layers: highlights, protect highlights, emission.
        readonly List<int> deferredBloomTargets = new List<int>(7);
        Vector4 deferredBloomLayers, deferredBloomDiffusion;

        void GetDeferredBloomTarget(CommandBuffer cmd, int id, int w, int h)
        {
            cmd.GetTemporaryRT(id, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            deferredBloomTargets.Add(id);
        }

        bool PushDeferredBloom(CommandBuffer cmd)
        {
            if (deferredBloomTargets.Count == 0) return false;
            cmd.SetGlobalVector(BloomLayers, deferredBloomLayers);
            cmd.SetGlobalVector(BloomDiffusion, deferredBloomDiffusion);
            // The shader skips absent layers, but every texture still needs a binding.
            if (deferredBloomLayers.x == 0f) cmd.SetGlobalTexture(BloomHighlights, Texture2D.blackTexture);
            if (deferredBloomLayers.z == 0f) cmd.SetGlobalTexture(BloomEmission, Texture2D.blackTexture);
            if (deferredBloomDiffusion.x == 0f) cmd.SetGlobalTexture(BloomScene, Texture2D.blackTexture);
            if (deferredBloomDiffusion.y == 0f) cmd.SetGlobalTexture(BloomGlow, Texture2D.blackTexture);
            return true;
        }

        void ReleaseDeferredBloom(CommandBuffer cmd)
        {
            foreach (int id in deferredBloomTargets) cmd.ReleaseTemporaryRT(id);
            deferredBloomTargets.Clear();
        }

        static void ConfigureBloomGrid(CommandBuffer cmd, PSXBloomVolume settings, float aspect,
            int width, int height, out int w, out int h)
        {
            int scale = settings.downsample.value;
            int reference = settings.referenceHeight.value;
            if (reference == 0)
            {
                w = Mathf.Max(1, (width + scale - 1) / scale);
                h = Mathf.Max(1, (height + scale - 1) / scale);
            }
            else
            {
                // One blur texel should span the same fraction of the displayed image,
                // including when anamorphic rendering makes source pixels non-square.
                h = Mathf.Min((reference + scale - 1) / scale, Mathf.Min(height, Mathf.FloorToInt(width / aspect)));
                h = Mathf.Max(1, h);
                w = Mathf.Clamp(Mathf.RoundToInt(h * aspect), 1, width);
            }

            // A bilinear tap covers two texels per axis. Cover the source footprint
            // at high resolutions so thin highlights don't fall between samples.
            int nx = reference == 0 ? 2 : Mathf.Clamp((width + 2 * w - 1) / (2 * w), 1, 8);
            int ny = reference == 0 ? 2 : Mathf.Clamp((height + 2 * h - 1) / (2 * h), 1, 8);
            cmd.SetGlobalVector(BloomSamples, new Vector4(nx, ny, 1f / nx, 1f / ny));
            cmd.SetGlobalVector(BloomSize, new Vector4(1f / w, 1f / h, 1f / width, 1f / height));
        }

        static void BlurBloom(CommandBuffer cmd, Material material, ref int src, ref int dst, int count, float step, int start = 0)
        {
            // Kawase blur with progressively wider diagonal taps.
            for (int i = start; i < count; ++i)
            {
                cmd.SetGlobalFloat(BloomOffset, 0.5f + i * step);
                cmd.SetGlobalTexture(BloomSource, src);
                cmd.SetRenderTarget(dst);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, material, 0, 1);
                (src, dst) = (dst, src);
            }
        }

        static readonly ShaderTagId EmissionPass = new ShaderTagId("PSXEmission");
        static readonly int EmissionBuffer = Shader.PropertyToID("_PSXEmissionBuffer");
        static readonly int EmissionStrength = Shader.PropertyToID("_PSXEmissionStrength");

        readonly List<RendererList> emissionLists = new List<RendererList>(4);

        void PrepareEmissionBloom(ScriptableRenderContext context, Camera camera, CullingResults culling,
            RTHandle depth, bool qualityEnabled)
        {
            emissionLists.Clear();
            if (!qualityEnabled) return;
            var settings = VolumeManager.instance.stack.GetComponent<PSXBloomVolume>();
            const GraphicsFormat format = GraphicsFormat.R16G16B16A16_SFloat;
            if (!bloomMaterial || !settings || !settings.isEnabled.value || settings.emissionStrength.value <= 0f ||
                depth == null || !depth.rt || !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Blend) ||
                !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Linear))
                return;

            // Renderer lists cannot inspect material property blocks. Exclude non-emitting layers
            // before submission, retaining live material and per-renderer animation on candidates.
            int layers = camera.cullingMask & settings.emissionLayers.value;
            if (layers == 0) return;
            int held = PSXFirstPersonLayers.For(camera) & layers;
            void Add(int mask)
            {
                var list = new RendererListDesc(EmissionPass, culling, camera)
                {
                    layerMask = mask,
                    sortingCriteria = SortingCriteria.OptimizeStateChanges,
                    renderQueueRange = PSXRenderQueue.k_RenderQueue_MainAllOpaque
                };
                emissionLists.Add(context.CreateRendererList(list));
                list.renderQueueRange = PSXRenderQueue.k_RenderQueue_MainTransparent;
                emissionLists.Add(context.CreateRendererList(list));
            }
            // World first, then anything held, which has its own depth range.
            Add(layers & ~held);
            if (held != 0) Add(held);
            context.PrepareRendererListsAsync(emissionLists);
        }

        void DrawEmissionBloom(ScriptableRenderContext context, Camera camera,
            CommandBuffer cmd, RTHandle color, RTHandle depth, int width, int height, bool defer)
        {
            if (emissionLists.Count == 0) return;
            // Start preparation before drawing the world. Never discard a list still being prepared.
            bool Any(int first) => first < emissionLists.Count &&
                (context.QueryRendererListStatus(emissionLists[first]) != RendererListStatus.kRendererListEmpty ||
                 context.QueryRendererListStatus(emissionLists[first + 1]) != RendererListStatus.kRendererListEmpty);
            bool world = Any(0), held = Any(2);
            if (!world && !held) return;

            var settings = VolumeManager.instance.stack.GetComponent<PSXBloomVolume>();
            const GraphicsFormat format = GraphicsFormat.R16G16B16A16_SFloat;
            // Match the depth attachment for occlusion. The camera colour stays LDR.
            cmd.BeginSample("PSX Emission Bloom");
            var desc = new RenderTextureDescriptor(color.rt.width, color.rt.height, format, 0);
            cmd.GetTemporaryRT(EmissionBuffer, desc, FilterMode.Bilinear);
            cmd.SetRenderTarget(EmissionBuffer, depth.rt);
            cmd.ClearRenderTarget(false, true, Color.clear);
            SetViewport(cmd, color);
            if (world)
            {
                cmd.DrawRendererList(emissionLists[0]);
                cmd.DrawRendererList(emissionLists[1]);
            }
            if (held)
            {
                BeginFirstPerson(cmd, camera);
                cmd.DrawRendererList(emissionLists[2]);
                cmd.DrawRendererList(emissionLists[3]);
                EndFirstPerson(cmd, camera);
            }

            ConfigureBloomGrid(cmd, settings, camera.aspect, width, height, out int w, out int h);
            desc.width = w;
            desc.height = h;
            // Deferred highlights still occupy the shared targets.
            int src = defer ? EmissionA : BloomA, dst = defer ? EmissionB : BloomB;
            cmd.GetTemporaryRT(src, desc, FilterMode.Bilinear);
            cmd.GetTemporaryRT(dst, desc, FilterMode.Bilinear);
            cmd.SetGlobalVector(BloomParams, new Vector4(0, 0, (float)width / color.rt.width, (float)height / color.rt.height));
            cmd.SetGlobalTexture(BloomSource, EmissionBuffer);
            cmd.SetRenderTarget(src);
            cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, 3);
            cmd.ReleaseTemporaryRT(EmissionBuffer);

            BlurBloom(cmd, bloomMaterial, ref src, ref dst, settings.iterations.value, settings.radius.value * 2f);
            cmd.SetGlobalFloat(EmissionStrength, settings.emissionStrength.value);
            if (defer)
            {
                cmd.SetGlobalTexture(BloomEmission, src);
                deferredBloomLayers.z = 1f;
                deferredBloomTargets.Add(src);
                deferredBloomTargets.Add(dst);
            }
            else
            {
                CompositeBloom(cmd, color, depth, src, 7);
                cmd.ReleaseTemporaryRT(src);
                cmd.ReleaseTemporaryRT(dst);
            }
            cmd.EndSample("PSX Emission Bloom");
        }

        void DrawBloom(CommandBuffer cmd, Camera camera, RTHandle color, RTHandle depth, int width, int height, bool defer)
        {
            deferredBloomTargets.Clear();
            deferredBloomLayers = deferredBloomDiffusion = Vector4.zero;
            var settings = VolumeManager.instance.stack.GetComponent<PSXBloomVolume>();
            if (!bloomMaterial || settings == null || !settings.isEnabled.value)
                return;

            bool highlights = settings.intensity.value > 0f;
            bool diffuse = settings.diffuseGlow.value > 0f;
            bool soften = settings.softFocus.value > 0f;
            if (!highlights && !diffuse && !soften)
                return;

            cmd.BeginSample("PSX Bloom");
            ConfigureBloomGrid(cmd, settings, camera.aspect, width, height, out int w, out int h);
            // RTHandles can be larger than this camera's active viewport.
            cmd.SetGlobalVector(BloomParams, new Vector4(settings.threshold.value, settings.softKnee.value,
                (float)width / color.rt.width, (float)height / color.rt.height));
            if (defer)
            {
                DeferBloom(cmd, color, settings, highlights, diffuse, soften, w, h);
                cmd.EndSample("PSX Bloom");
                return;
            }
            cmd.SetGlobalVector(BloomDiffusion, new Vector4(settings.softFocus.value, settings.diffuseGlow.value, settings.shadowPreservation.value, 0));
            bool preserve = diffuse && settings.shadowPreservation.value > 0f;
            if (preserve)
                CopySceneColor(cmd, color, BloomOriginal, width, height);
            else
                cmd.SetGlobalTexture(BloomOriginal, Texture2D.blackTexture);
            cmd.SetGlobalTexture(BloomSource, color.rt);

            // Capture both inputs before blending anything back into the scene.
            if (highlights || diffuse)
                cmd.GetTemporaryRT(BloomA, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            if (highlights)
            {
                cmd.GetTemporaryRT(BloomB, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                cmd.SetRenderTarget(BloomA);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, 0);
            }
            if (soften || diffuse)
            {
                cmd.GetTemporaryRT(BloomScene, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                cmd.SetRenderTarget(BloomScene);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, 3);
                if (soften)
                    CompositeBloom(cmd, color, depth, BloomScene, 4);
                if (diffuse)
                {
                    int scene = BloomScene, scratch = highlights ? BloomB : BloomA;
                    BlurBloom(cmd, bloomMaterial, ref scene, ref scratch, 6, 1.6f);
                    CompositeBloom(cmd, color, depth, scene, 5);
                }
                cmd.ReleaseTemporaryRT(BloomScene);
            }
            if (highlights)
            {
                int src = BloomA, dst = BloomB;
                BlurBloom(cmd, bloomMaterial, ref src, ref dst, settings.iterations.value, settings.radius.value * 2f);
                cmd.SetGlobalColor(BloomTint, settings.tint.value * settings.intensity.value);
                CompositeBloom(cmd, color, depth, src, settings.protectHighlights.value ? 6 : 2);
                cmd.ReleaseTemporaryRT(BloomB);
            }
            if (highlights || diffuse)
                cmd.ReleaseTemporaryRT(BloomA);
            if (preserve)
                cmd.ReleaseTemporaryRT(BloomOriginal);
            cmd.EndSample("PSX Bloom");
        }

        void DeferBloom(CommandBuffer cmd, RTHandle color, PSXBloomVolume settings,
            bool highlights, bool diffuse, bool soften, int w, int h)
        {
            cmd.SetGlobalTexture(BloomSource, color.rt);
            if (highlights)
            {
                GetDeferredBloomTarget(cmd, BloomA, w, h);
                GetDeferredBloomTarget(cmd, BloomB, w, h);
                cmd.SetRenderTarget(BloomA);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, 0);
            }
            if (soften || diffuse)
            {
                GetDeferredBloomTarget(cmd, BloomScene, w, h);
                cmd.SetRenderTarget(BloomScene);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, 3);
            }
            if (diffuse)
            {
                // Soft focus samples the unblurred scene later, so blur into separate targets.
                GetDeferredBloomTarget(cmd, BloomGlowA, w, h);
                GetDeferredBloomTarget(cmd, BloomGlowB, w, h);
                int scene = BloomScene, src = BloomGlowA, dst = BloomGlowB;
                BlurBloom(cmd, bloomMaterial, ref scene, ref src, 1, 1.6f);
                src = BloomGlowA;
                BlurBloom(cmd, bloomMaterial, ref src, ref dst, 6, 1.6f, 1);
                cmd.SetGlobalTexture(BloomGlow, src);
            }
            if (highlights)
            {
                int src = BloomA, dst = BloomB;
                BlurBloom(cmd, bloomMaterial, ref src, ref dst, settings.iterations.value, settings.radius.value * 2f);
                cmd.SetGlobalTexture(BloomHighlights, src);
                cmd.SetGlobalColor(BloomTint, settings.tint.value * settings.intensity.value);
            }
            deferredBloomLayers = new Vector4(highlights ? 1f : 0f, settings.protectHighlights.value ? 1f : 0f, 0f, 0f);
            deferredBloomDiffusion = new Vector4(settings.softFocus.value, settings.diffuseGlow.value, settings.shadowPreservation.value, 0f);
        }

        void CompositeBloom(CommandBuffer cmd, RTHandle color, RTHandle depth, int source, int pass)
        {
            BindRasterTarget(cmd, color, depth);
            cmd.SetGlobalTexture(BloomSource, source);
            cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, bloomMaterial, 0, pass);
        }
    }
}
