using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using HauntedPSX.RenderPipelines.PSX.Runtime;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [CanEditMultipleObjects]
#if UNITY_2022_1_OR_NEWER
    [CustomEditor(typeof(PrecisionVolume))]
#else
    [VolumeComponentEditor(typeof(PrecisionVolume))]
#endif
    public class PrecisionVolumeEditor : VolumeComponentEditor
    {
        SerializedDataParameter m_Color;
        SerializedDataParameter m_Chroma;
        SerializedDataParameter m_Alpha;
        SerializedDataParameter m_FramebufferDither;
        SerializedDataParameter m_DitherSize;
        SerializedDataParameter m_DrawDistanceFalloffMode;
        SerializedDataParameter m_DrawDistance;

        public override void OnEnable()
        {
            var o = new PropertyFetcher<PrecisionVolume>(serializedObject);
            m_Color = Unpack(o.Find(x => x.color));
            m_Chroma = Unpack(o.Find(x => x.chroma));
            m_Alpha = Unpack(o.Find(x => x.alpha));
            m_FramebufferDither = Unpack(o.Find(x => x.framebufferDither));
            m_DitherSize = Unpack(o.Find(x => x.ditherSize));
            m_DrawDistanceFalloffMode = Unpack(o.Find(x => x.drawDistanceFalloffMode));
            m_DrawDistance = Unpack(o.Find(x => x.drawDistance));
        }

        public override void OnInspectorGUI()
        {
            PropertyField(m_Color, EditorGUIUtility.TrTextContent("Colour Precision", "Selects one to eight bits per channel. The PS2 profile uses seven. Lower precision makes gradient bands more visible."));
            PropertyField(m_Chroma, EditorGUIUtility.TrTextContent("Extra Green Precision", "Zero keeps equal precision across RGB. Increase to give the green channel additional precision, up to eight bits."));
            PropertyField(m_Alpha, EditorGUIUtility.TrTextContent("Alpha Precision", "Lower precision makes opacity steps more visible during fades."));
            PropertyField(m_FramebufferDither, EditorGUIUtility.TrTextContent("Framebuffer Dither", "Blends a screen-space pattern into colour quantisation to soften visible bands. Zero disables it."));
            PropertyField(m_DitherSize, EditorGUIUtility.TrTextContent("Dither Pixel Size", "Width and height of each pattern cell in raster pixels."));
            PropertyField(m_DrawDistanceFalloffMode, EditorGUIUtility.TrTextContent("Draw Distance Falloff Mode", "Controls the shape of the draw distance clipping."));
            PropertyField(m_DrawDistance, EditorGUIUtility.TrTextContent("Draw Distance", "Controls the max distance (in meters) that triangles will render."));
        }
    }
}