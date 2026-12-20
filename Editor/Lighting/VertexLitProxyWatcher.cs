using UnityEditor;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Keeps the baked render copies (<see cref="VertexLitMesh.proxy"/>) honest while editing: when a
    /// source mesh's shape changes, its copy is removed and the mesh shows again, unlit, until the next bake;
    /// when its materials change, the copy takes the new ones.
    /// </summary>
    [InitializeOnLoad]
    static class VertexLitProxyWatcher
    {
        static VertexLitProxyWatcher() => ObjectChangeEvents.changesPublished += OnChanges;

        static void OnChanges(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                Object obj;
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var props);
#if UNITY_6000_4_OR_NEWER
                        obj = EditorUtility.EntityIdToObject(props.entityId);
#else
                        obj = EditorUtility.InstanceIDToObject(props.instanceId);
#endif
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(i, out var structure);
#if UNITY_6000_4_OR_NEWER
                        obj = EditorUtility.EntityIdToObject(structure.entityId);
#else
                        obj = EditorUtility.InstanceIDToObject(structure.instanceId);
#endif
                        break;
                    default:
                        continue;
                }
                var go = obj as GameObject ?? (obj as Component)?.gameObject;
                if (go != null && go.TryGetComponent<VertexLitMesh>(out var lit) && lit.proxy != null) Check(lit);
            }
        }

        static void Check(VertexLitMesh lit)
        {
            var filter = lit.GetComponent<MeshFilter>();
            if (filter == null || VertexLightBakeAssets.MeshHash(filter.sharedMesh) != lit.sourceHash)
            {
                VertexLightBakeAssets.RemoveProxy(lit);
                Object.DestroyImmediate(lit);
                Debug.Log($"[Vertex Lighting] '{filter?.name}' changed shape, so its baked copy was removed; bake again to light it.", filter);
                return;
            }
            if (lit.TryGetComponent<MeshRenderer>(out var renderer) && lit.proxy.TryGetComponent<MeshRenderer>(out var copy))
            {
                var want = renderer.sharedMaterials;
                var have = copy.sharedMaterials;
                bool same = want.Length == have.Length;
                for (int i = 0; same && i < want.Length; i++) same = want[i] == have[i];
                if (!same) copy.sharedMaterials = want;
            }
        }
    }
}
