using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using HauntedPSX.RenderPipelines.PSX.Runtime;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [CanEditMultipleObjects]
#if UNITY_2022_1_OR_NEWER
    [CustomEditor(typeof(TerrainGrassVolume))]
#else
    [VolumeComponentEditor(typeof(TerrainGrassVolume))]
#endif
    public class TerrainGrassVolumeEditor : VolumeComponentEditor
    {
        SerializedDataParameter m_TextureFilterMode;

        public override void OnEnable()
        {
            var o = new PropertyFetcher<TerrainGrassVolume>(serializedObject);
            m_TextureFilterMode = Unpack(o.Find(x => x.textureFilterMode));
        }

        public override void OnInspectorGUI()
        {
            PropertyField(m_TextureFilterMode, EditorGUIUtility.TrTextContent("Texture Filter Mode", "Use the texture import settings, force nearest-neighbour sampling or use nearest-neighbour sampling with mipmaps."));
        }
    }
}