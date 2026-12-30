using UnityEngine.Scripting.APIUpdating;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>Draws a grid-cut vertex bake or a UV2 lightmap copy. Excluded from subsequent bakes.</summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [MovedFrom(true, "World", "Assembly-CSharp", null)]
    public class VertexLitProxy : MonoBehaviour
    {
        [SerializeField, HideInInspector] Texture2D lightmap;
        [SerializeField, HideInInspector] bool receiveLocalLights = true;
        public Texture2D Lightmap => lightmap;
        public bool ReceivesLocalLights => receiveLocalLights;

        // Property blocks are not serialized. Rebind the scene's texture on load without
        // modifying materials shared with other instances, scenes or vertex bakes.
        void OnEnable()
        {
            if (lightmap != null) SetLightmap(lightmap);
        }

        public void SetLightmap(Texture2D texture, bool localLights)
        {
            receiveLocalLights = localLights;
            SetLightmap(texture);
        }

        public void SetLightmap(Texture2D texture)
        {
            lightmap = texture;
            var renderer = GetComponent<MeshRenderer>();
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetFloat("_ReceiveBakeLights", receiveLocalLights ? 1f : 0f);
            block.SetTexture("_SceneLightmap", texture);
            block.SetFloat("_UseSceneLightmap", 1f);
            renderer.SetPropertyBlock(block);
        }
    }
}
