using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using HauntedPSX.RenderPipelines.PSX.Runtime;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [CanEditMultipleObjects]
#if UNITY_2022_1_OR_NEWER
    [CustomEditor(typeof(CameraVolume))]
#else
    [VolumeComponentEditor(typeof(CameraVolume))]
#endif
    public class CameraVolumeEditor : VolumeComponentEditor
    {
        SerializedDataParameter m_IsFrameLimitEnabled;
        SerializedDataParameter m_FrameLimit;
        SerializedDataParameter m_BilinearMipmaps;
        SerializedDataParameter m_AnisotropicFiltering;
        SerializedDataParameter m_MipBias;
        SerializedDataParameter m_AspectMode;
        SerializedDataParameter m_TargetRasterizationResolutionWidth;
        SerializedDataParameter m_TargetRasterizationResolutionHeight;
        SerializedDataParameter m_IsDepthBufferEnabled;
        SerializedDataParameter m_IsClearDepthAfterBackgroundEnabled;
        SerializedDataParameter m_IsClearDepthBeforeUIEnabled;

        public override void OnEnable()
        {
            var o = new PropertyFetcher<CameraVolume>(serializedObject);

            m_IsFrameLimitEnabled = Unpack(o.Find(x => x.isFrameLimitEnabled));
            m_FrameLimit = Unpack(o.Find(x => x.frameLimit));
            m_BilinearMipmaps = Unpack(o.Find(x => x.bilinearMipmaps));
            m_AnisotropicFiltering = Unpack(o.Find(x => x.anisotropicFiltering));
            m_MipBias = Unpack(o.Find(x => x.mipBias));
            m_AspectMode = Unpack(o.Find(x => x.aspectMode));
            m_TargetRasterizationResolutionWidth = Unpack(o.Find(x => x.targetRasterizationResolutionWidth));
            m_TargetRasterizationResolutionHeight = Unpack(o.Find(x => x.targetRasterizationResolutionHeight));
            m_IsDepthBufferEnabled = Unpack(o.Find(x => x.isDepthBufferEnabled));
            m_IsClearDepthAfterBackgroundEnabled = Unpack(o.Find(x => x.isClearDepthAfterBackgroundEnabled));
            m_IsClearDepthBeforeUIEnabled = Unpack(o.Find(x => x.isClearDepthBeforeUIEnabled));
        }

        public override void OnInspectorGUI()
        {
            PropertyField(m_IsFrameLimitEnabled, EditorGUIUtility.TrTextContent("Frame Limit Enabled", "Apply the target frame rate and disable VSync while PS2 rendering is enabled. Leave off for display synchronisation."));
            if (m_IsFrameLimitEnabled.value.boolValue)
            {
                PropertyField(m_FrameLimit, EditorGUIUtility.TrTextContent("Frame Limit", "Controls the target frame rate when frame limit is enabled."));
            }


            PropertyField(m_BilinearMipmaps, EditorGUIUtility.TrTextContent("Bilinear Mipmaps", "Leave the override disabled to use material settings. Enable it to force bilinear filtering with available mipmaps (on) or nearest neighbour at full detail (off)."));
            PropertyField(m_AnisotropicFiltering, EditorGUIUtility.TrTextContent("Anisotropic Filtering", "When Bilinear Mipmaps is forced on, retain more texture detail on surfaces viewed at an angle."));
            PropertyField(m_MipBias, EditorGUIUtility.TrTextContent("Mip Bias", "Applies when Bilinear Mipmaps is forced on. Negative values keep finer mip levels visible farther away but can cause shimmer. Positive values soften detail."));
            PropertyField(m_AspectMode, EditorGUIUtility.TrTextContent("Aspect Ratio Mode", "Controls how the aspect ratio of the camera is handled.\nFree Stretch: Naive upscale from rasterization resolution to screen resolution. Results in pixel drop-out and moire interferance patterns when screen resolution is not an even multiple of rasterization resolution. Not reccomended.\nFree Fit Pixel Perfect: Upscale rasterization resolution to screen resolution by the max round multiple of rasterization resolution that can be contained within the screen. Perfectly preserves all pixels and dither patterns. Maintains aspect ratio. Results in black border when screen resolution is not an even multiple of rasterization resolution.\nFree Crop Pixel Perfect: Upscale rasterization resolution to screen resolution by the max round multiple of rasterization resolution that can completely fill the screen. Perfectly preserves all pixels and dither patterns. Maintains aspect ratio. Results in zoomed in image / change of aspect ration when screen resolution is not an even multiple of rasterization resolution.\nFree Bleed Pixel Perfect: Same as Free Fit Pixel Perfect, but the camera field of view is automatically expanded to fill areas that would otherwise require black borders.\nLocked Fit Pixel Perfect: Same as Free Fit Pixel Perfect, but enforces the aspect ratio defined by the rasterization resolution X and Y parameters. Useful for forcing a retro 4:3 aspect ratio on any screen.\nLocked Stretch: enforces the aspect ratio defined by the rasterization resolution X and Y parameters while upscaling in a pixel-imperfect way. Pixel dropping and duplication artifacts can occur.\nNative: Rasterizes at native camera resolution and aspect ratio. No scaling is performed.\nAnamorphic: Use both raster dimensions and preserve the display aspect ratio when stretching to the screen."));
            if ((CameraVolume.CameraAspectMode)m_AspectMode.value.intValue != CameraVolume.CameraAspectMode.Native)
            {
                PropertyField(m_TargetRasterizationResolutionWidth, EditorGUIUtility.TrTextContent("Rasterization Resolution X", "Target width in pixels. The PS2 profile uses 640. Leave both dimensions unchecked for native resolution unless another volume sets them."));
                PropertyField(m_TargetRasterizationResolutionHeight, EditorGUIUtility.TrTextContent("Rasterization Resolution Y", "Target height in pixels. The PS2 profile uses 448. Free aspect modes adjust the raster to match the display."));
            }

            PropertyField(m_IsDepthBufferEnabled, EditorGUIUtility.TrTextContent("Depth Buffer Enabled", "Keep depth testing on for opaque geometry. Disabling the depth buffer uses back-to-front sorting and may cause overlap errors."));
            PropertyField(m_IsClearDepthAfterBackgroundEnabled, EditorGUIUtility.TrTextContent("Clear Depth After Background Rendering", "Controls whether or not the depth buffer is cleared after rendering background category geometry. Clearing the depth buffer after the background is rendered is useful for stopping distant background sets from clipping against main category geometry.\nThis setting will only have an effect if you have materials set to the Background category, and materials set to the Main category."));
            PropertyField(m_IsClearDepthBeforeUIEnabled, EditorGUIUtility.TrTextContent("Clear Depth Before UI Rendering", "Controls whether or not the depth buffer is cleared before rendering world space UI, and materials set to the UIOverlay category. Clearing the depth buffer before rendering world space UI is useful for stopping UI from clipping against world geometry, while still allowing the UI to be rendered at the rasterization resolution.\nThis setting will only have an effect if you have materials set to the Main category, and materials set to the UIOverlay category."));
        }
    }
}