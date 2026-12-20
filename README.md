# com.hauntedpsx.render-pipelines.psx
A scriptable render pipeline for emulating Playstation-1-style graphics on contemporary hardware.

Built for, and verified in Unity version 2019.3, 2019.4 LTS, 2020.1, 2020.2, 2020-LTS, 2021.1, 2021.2, 2021-LTS, 2022.1, 2022.2, 2022.3, 6.0, 6.1, 6.2

## Static lighting in Unity 6

Add **Rendering → HPSXRP → Vertex Light Baker** to one parent of static meshes in a saved scene. Use **PSX/PSXLit** for those meshes, **PSX/PSXTerrain** for terrain, and a scene-specific global volume profile with lighting enabled. Assign a sky in the Sky volume or choose Unity Ambient. Set the lights to Baked or Mixed.

- **Bake** writes vertex colours by default. Use dedicated materials because this mode changes shared lighting flags. ProBuilder is optional. Its meshes can use grid-cut render copies for finer shading.
- **Bake Lightmaps** writes a bilinear UV2 lightmap per renderer on a render copy. Set the target texels per metre and bake again. Each sheet is at most 1024 × 1024. Source geometry, UV0 and collision stay intact.
- Both modes bake enabled terrain in the scene to its own texture. Use a separate terrain material for each terrain. **Bake Probes** also stores ambient light and sun visibility for moving receivers.
- **Preview Bake** replaces the current bake at reduced quality. **Clear** removes the scene bake and restores the original renderers.

Inspector bakes run in the background. Follow the current stage in the inspector or Unity's Progress window. Cancel before editing the scene. The previous lighting stays visible until the new data is applied. Mesh unwrapping, Unity object access and the final asset swap still require the editor thread.

Save the scene again after baking. Keep the generated `<scene name>/VertexLighting.asset` alongside the scene. The custom textures are independent of Unity's Lighting window. For a nonblocking editor bake await `VertexLightBakeAssets.BakeAsync(baker)`. For synchronous editor automation call `HauntedPSX.RenderPipelines.PSX.Lighting.Editor.VertexLightBakeAssets.Bake(baker)`. Runtime components and `VertexProbeGrid.Sample` are in `HauntedPSX.RenderPipelines.PSX.Lighting`.

# Installation Guide
https://github.com/pastasfuture/com.hauntedpsx.render-pipelines.psx/wiki/Installation-Guide

# Discord Server
The Haunted PS1 -> Collabs -> hpsxrp
https://discord.com/invite/3Yg3Yhh

# Primary Author Itch.io
https://pastasfuture.itch.io
and
https://future-reality-softworks.itch.io/
