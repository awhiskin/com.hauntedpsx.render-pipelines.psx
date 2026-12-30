# HauntedPS1 Render Pipeline (HPSXRP)

A Unity Scriptable Render Pipeline for PS2-style graphics. This fork of [the original HPSXRP](https://github.com/pastasfuture/com.hauntedpsx.render-pipelines.psx) adds PS2-style subpixel precision, static vertex and UV2 lighting, projected decals, camera-wide texture filtering, HDR emission, bloom and colour grading.

**Create PS2 Volume Profile** starts at 640 × 448 with bilinear mipmaps. Cameras without raster overrides still render at native resolution.

## Install in Unity

This fork is developed with Unity 6.4 (6000.4.7f1). Earlier Unity versions supported by the original pipeline haven’t been verified with these changes.

1. In Unity’s Package Manager, choose **Install package from Git URL** and enter the following URL.

   ```text
   https://github.com/awhiskin/com.hauntedpsx.render-pipelines.psx.git#master
   ```

2. Choose **HauntedPS1 → Create HauntedPS1 Render Pipeline Asset** and save the asset in your project.
3. Assign the asset under **Project Settings → Graphics**. Check **Project Settings → Quality** for a pipeline override on the active quality level.
4. Create a material using **PSX/PSXLit** and assign it to a mesh.
5. Choose **HauntedPS1 → Create PS2 Volume Profile**. Assign the saved profile to a global **Volume** and include its layer in the camera’s culling mask.

For a reproducible install, replace `master` in the URL with a commit hash.

## PS2 starting profile

The new profile enables **QualityOverrideVolume → Enable PS2 Rendering**. It uses a 640 × 448 anamorphic raster, preserving the display aspect ratio. The raster is capped at the viewport dimensions. Bilinear mipmaps use 8× anisotropy and +0.5 mip bias. PrecisionVolume uses seven bits per RGB channel, equal channel precision, 0.62 framebuffer dither and a draw distance of 1,000 units. Adjust that distance to your scene scale. Frame limiting, bloom, grading and PS2 Output remain optional.

Existing profiles and the fallback volume stack keep their settings. To try these defaults in an existing scene, use a separate global volume at a lower priority than your existing overrides. Disable that volume to revert. For a native raster with the other effects intact, set **Aspect Ratio Mode** to **Native**.

For a blank profile, add **HauntedPS1 → QualityOverrideVolume** and override **Enable PS2 Rendering** to On. This allows resolution changes, draw distance, frame limiting, distortion, bloom, grading and PS2 Output. Camera texture filtering works independently. In Scene view, enable post-processing to preview the effects.

## Camera resolution and filtering

The checkbox beside each setting enables its override. Other active volumes can still supply values for settings you leave unchecked.

| Goal | CameraVolume settings |
| --- | --- |
| Render at native resolution | Leave **Rasterization Resolution X** and **Y** unchecked across active volumes. To override a lower-priority resolution, set **Aspect Ratio Mode** to **Native**. |
| Render at a lower resolution | Choose a non-native aspect mode and override the target dimensions. Free modes adapt the result to the camera aspect ratio. |
| Use each material’s filter | Leave the **Bilinear Mipmaps** override unchecked. |
| Force nearest-neighbour sampling | Enable the **Bilinear Mipmaps** override and set its value to **Off**. |
| Smooth textures at a distance | Enable the override and set it to **On**. Enable **Generate Mip Maps** on the texture importer to supply the smaller mip levels. |

With **Bilinear Mipmaps** forced on, **Anisotropic Filtering** defaults to **8×** and **Mip Bias** to **+0.5**. Anisotropy helps preserve detail on angled surfaces. Positive bias brings softer mip levels closer to the camera. Negative bias keeps fine detail visible farther away and can increase shimmer. Choose **Off** and **0** respectively for standard bilinear mipmapping.

The filtering override affects PSXLit and terrain material sampling. It does not change texture import settings or smooth the final framebuffer.

## Shared camera outputs

For split screen, assign each camera a normalized **Viewport Rect**. The pipeline applies it to both the display and explicit render textures. When cameras share a render texture, each draws into its rectangle and preserves the other pixels.

For a first-person weapon, render the world first. Use a second game camera with **Depth Only**, the same output and viewport, and a culling mask limited to the weapon. It starts with fresh depth and a transparent background, then composites over the world after optional PS2 output. PSXLit supports opaque, cutout, straight-alpha, premultiplied and additive weapon materials. Keep multiply and subtractive effects on the world camera. They require the destination colour and are skipped on this separate layer. Custom shaders must output premultiplied colour and coverage into the layer. The overlay skips colour grading to preserve transparent black. It has no access to world depth or colour for distortion.

Turning off **Depth Buffer Enabled** uses back-to-front opaque sorting. Projected decals, distortion and emission bloom require depth and are skipped. Ordinary bloom and grading still work.

## PSXLit highlights and reflections

Enable **Specular Highlights** on a material with dynamic lighting for a tinted Phong highlight. Higher **Highlight Power** narrows the highlight. Start with low **Highlight Strength** on bright lights. This adds a per-pixel light loop even on vertex-shaded objects. Custom scene lightmaps skip that loop.

With **PSX Quality** enabled, turn on **Reflection** and assign a material cubemap, or turn on **Use Scene Environment** to sample the camera’s shared map. Switching back restores the stored material map. Existing materials keep their original behaviour.

For a shared map, add **HauntedPS1 → EnvironmentVolume** to a global volume profile on a layer visible to the camera. Override **Cubemap** and assign a cube asset. Override **Strength** to scale the sampled RGB in working colour space. Cubemaps switch discretely, while strength blends across volumes. A missing map or zero strength skips scene reflection even for Multiply. Sky settings are independent. Local reflection probes are unsupported.

The scene cubemap supplies RGB directly in working colour space. Use RGB data that needs no encoded HDR unpacking. Alpha is ignored. Material cubemaps retain their original alpha weighting and colour precision. For runtime switches in a player, include a material with Reflection enabled so the shader feature survives stripping.

The existing **Reflection Map** tints the cubemap. **Reflection Strength** fades the blend, including Multiply, back to the original surface at zero.

**Lerp** replaces the shaded surface with the tinted cubemap in proportion to Reflection Strength × green mask. A zero green channel preserves the surface and full weight shows the reflection alone. Mask out luminous texels to preserve their emission. Decals and fog follow the blend. The same four modes work with material and scene cubemaps.

Both effects use **Gloss Mask (R/G)** with the base texture UVs. Import it with sRGB disabled. Paint red for highlights, green for reflections, yellow for both and black for matte areas. An empty mask gives both effects full coverage. Each effect has its own switch and both start off.

## Dynamic spotlight cookies

Enable dynamic lighting in the Lighting volume and assign a 2D mask to a spot light’s `Light.cookie`. Use a linear greyscale texture with opaque alpha or white RGB with an alpha mask. Red times alpha controls transmission. Clamp wrapping avoids seams when resizing. Clear the cookie for an ordinary beam.

Each camera supports the first eight cookie spots in its packed light list. Additional spots shine unmasked. **Dynamic Lights Max Per Object Count** still limits all lights together, including directional and unmasked lights. It defaults to four. Set it to eight to let eight overlapping spots reach one object. A cookie shapes direct light inside the cone and casts no occlusion shadows.

PSXLit and PSXTerrain evaluate masked beams per pixel even with vertex or object shading. Other lights retain their shading mode. The mask also affects PSXLit dynamic highlights, realtime local lights over custom bakes and lit decals. Baked illumination stays unchanged. Shader model 2 grass, legacy GLES and devices without basic GPU texture copies skip cookies.

The pipeline lazily allocates a 512 × 256 linear RGBA8 atlas (512 KiB). Each mask is resampled to a bilinear 128 × 128 tile. Moving or rotating a light updates its projection without recopying the mask. Shared textures reuse tiles. Changes to `Texture.updateCount`, filtering or U/V wrapping invalidate cached copies. Render textures refresh once per camera using them. Share a render texture between lights when possible. Custom shader passes that call the shared lighting functions need `#pragma multi_compile _ _PSX_SPOT_COOKIES` in both vertex and fragment stages. The cookie shader variant adds one sampler. Cameras without eligible cookie lights use the variant without the sampler or extra fragment lighting loop.

## Water

Add **PSX Water** to a horizontal mesh with its pivot at the waterline. Use a planar preset from `Runtime/Material/Water` or a **HauntedPSX/Classic Water** material. Enable the camera volume’s depth buffer. Perspective and orthographic game cameras and Scene views render water. Overlay cameras skip it.

Attach **PSX Water Interactor** to a moving foot or prop. Assign a surface, or enable **Find Surface** to track the nearest active water plane whose horizontal bounds contain the contact point. Set **Vertical Offset** from the pivot to the sole in world metres. Crossing the surface creates an impact. Moving below it leaves a wake until **Interaction Depth** is reached. Call `ResetContact()` when teleporting to discard the previous position.

For projectiles, pass each resolved travel segment to `PSXWater.TraceSplash(from, to, radius)`, ending at the first solid hit. Each crossing emits a narrow jet, drops and an expanding ring using one trail slot, without adding a collider or consuming the large splash budget.

For missiles that detonate on entry, call `PSXWater.TryFindEntry(from, to, out point)` with the nose path clipped to the nearest solid hit. It returns the first downward crossing without emitting spray. Call `PSXWater.BlastSplash(center, radius, obstructionMask)` once per explosion. The plume scales with the blast radius remaining at the surface. The mask is optional and blocks splashes through solid cover. The return value is the largest fraction of the radius reaching past an exposed water surface (zero for no splash, one at the waterline). These queries use the rectangular footprint of each active water mesh unless its recipe supplies channel banks.

### Classic water

Use a subdivided horizontal grid with bounds that include the vertical displacement. Set **Static sky** to the scene skybox and assign the normal sequence and contact masks from Flowing. The Classic shader blends directly with the opaque scene using a depth copy. It skips mirror rendering and screen refraction. Without depth copies it falls back to fixed transmission before applying the viewing angle, glints and foam.

**Swell Height** sets the maximum combined amplitude of three travelling waves. With swells enabled, **Impact Height** limits additional displacement from splashes and projectile or foot rings. Wakes are projected in world space. `PSXWater.HeightAt(point)` evaluates the continuous surface at world XZ. Narrow crests can fall between mesh vertices. The material's two X spans and deck Z settings control shaded water independently of sky intensity. Leave both spans zero for open water.

#### Rivers and falls

Set **Current** on a Classic material in world metres per second. For example, (0, 0, -1.86, 0) carries the ripples toward negative Z. X and Z both zero retain the two original scrolls. The finer layer travels at 76% of the main speed. Current affects texture motion only. Physics, swell heights and impact origins stay in world space.

For a winding channel running along X, enable **Subtract channel Z** and write the world Z centre of each cross-section to UV3.y. This steers texture motion without curving world-space wakes. For gameplay, assign `PSXWater.channelBanks` with pairs of minimum and maximum local Z at equal intervals from the mesh’s minimum to maximum local X. River Road derives these pairs from its terrain at the waterline.

For optional channel darkening, ramp UV3.z linearly from 0 at each bank to 1 in the centre. Set UV3.w to 1 along the channel and fade it to 0 near a waterfall lip and landing. **Channel darkening from UV3.z** controls strength and defaults to 0. **Channel shade width** sets the fraction of the river receiving at least half the centre shade. River Road uses 0.6 strength and 0.5 width. Adjust either slider without rebuilding the mesh. Foam and glints retain their original brightness.

For a soft shoreline, store signed distance to the nearest bank in metres in UV4.x, positive inside the river and negative on land. **Shore fade (m)** controls the width of the opacity transition. Leave it at 0 on meshes without this data. River Road uses 0.30 m and varies the edge slightly with the existing ripples.

For bank foam, bake a weight into UV3.x (`mesh.SetUVs(2, weights)`) on the horizontal grid and set **Foam from UV3.x** to 1. Use 1 at the shoreline fading to 0 over 1.35 metres into the channel. Sample the actual bank contour when building the grid. Use the maximum of this weight and a second patch around each waterfall landing. Leave several vertices across the fade. This mask uses no camera depth and defaults off. **Bank and pool foam strength** defaults to 0.6 and adjusts the blend without changing the mask or impact spray.

#### Classic waterfalls

Drag `Assets/Prefabs/Water/Gentle Fall.prefab` into a scene for the 1.26 m wide, 0.43 m high fall with a 0.32 m reach. Place it outside the static lighting baker hierarchy, after the level bake. Connect it to a pair of Classic surfaces at the corresponding heights. The prefab contains only the vertical effect.

Build a ribbon with `HauntedPSX.RenderPipelines.PSX.Editor.PSXWaterfall.Build(width, height, reach)` in the scene recipe. Save the mesh with the other generated meshes. Use a MeshFilter and MeshRenderer with a **HauntedPSX/Classic Waterfall** material and the Flowing normal sequence. Keep unit scale, place the origin on the pool directly beneath the lip and rotate local +Z downstream. The sheet lands at (0, 0, reach) in local space. The small stream used widths of 0.81 and 1.26 m, drops of 0.32–0.47 m and a reach of 0.32 m.

Add **PSX Waterfall Settings** on each ribbon to tune it independently while sharing a material. Disable the component to use the material settings. The three sliders range from 0 to 2.

- **Speed** scales sheet motion relative to free fall. The gentle setting is 0.56. Zero freezes the sheet without stopping the spray or river current.
- **Splash** controls the low whitewater bursts. **Mist** controls the slower rising haze. Both default to 1 and can be turned off individually at zero.
- The three-argument builder allocates 24 splash and 12 mist quads per metre, rounded up. The overload with explicit counts keeps the original `drops` argument for splash quads. A zero count omits that effect entirely. Rebuild older meshes to tighten the spray at the landing. Preserve four-component UV0 and the degenerate quads that expand in the shader.

Keep PSX Water on the receiving horizontal grid only. The curtain, splash and mist share a transparent draw and consume no gameplay impact slots. Use `TrySplash` for individual entries as usual.

### Planar water

The nearest eligible plane supplies the planar reflection. Other heights and distant surfaces use the scene environment or the material’s fallback colour. The pipeline retains up to four mirror sizes for split views, releases idle sizes and clears the cache on the next render after the last planar pool is disabled.

Refraction needs basic render texture copies and a stored, single-sample depth buffer. Without these, water still writes depth and shows its deep tint, ripples and reflections. The pipeline skips the scene copies, shoreline fade and contact foam. **PSX Opaque MSAA** is opt-in per camera and resolves before water.

## PS2 framebuffer output

Turn on **Enable PS2 Rendering**, add **HauntedPS1 → PS2 Output** and override **Is Enabled**. The effect runs on the final framebuffer including any HUD drawn into it. The disabled path keeps the original point blit. For a 448-line picture, set CameraVolume to **Anamorphic**, 640 × 448.

- **Interlaced / Field** reads alternating rows of the full buffer. **Frame** reads every row on each field. For Frame, supply a field-height buffer such as 640 × 224. These names follow SMODE2.FFMD in the [GS User’s Manual, chapter 5](https://www.scribd.com/document/784545197/GS-Users-Manual). Frame mode leaves projection jitter and generation of new field images to the application.
- **Merge Circuits** follows [PS2SDK libgraph](https://github.com/ps2dev/ps2sdk/blob/master/ee/graph/src/graph_mode.c#L244-L315). Two reads from the same image start one row apart. **Circuit Alpha** weights the first row by ALP/255 and the next by (255−ALP)/255. The default 112 comes from that library. The shorter second circuit returns black below its image. Turn off Interlaced to inspect the merge on all rows, or turn off Merge Circuits to see individual fields without filtering.
- **Field Timing** samples the [nominal NTSC or PAL clock](https://www.itu.int/dms_pubrec/itu-r/rec/bt/R-REC-BT.470-5-199802-S%21%21PDF-E.pdf#page=2) at Unity frame time. Hold Even or Hold Odd freezes the parity. The shader linearly reconstructs missing lines from the current field (bob) for progressive displays. Unity can only present one field per render. Slow rendering can skip fields or repeatedly show the same parity.
- Host scaling, horizontal softness and colour bleed are optional display effects and default to zero. CameraVolume still controls aspect and resolution. This implementation models active image readout, with no analogue encoding, blanking intervals or independent scanout device.

When updating an older profile, replace the previous Flicker Filter override with Merge Circuits and Circuit Alpha. Clear any previous display-processing overrides to isolate the GS merge.

## Static lighting in Unity 6

Add **Rendering → HPSXRP → Vertex Light Baker** to one parent of static meshes in a saved scene. Use **PSX/PSXLit** for those meshes, **PSX/PSXTerrain** for terrain, and a scene-specific global volume profile with lighting enabled. Assign a sky in the Sky volume or choose Unity Ambient. Set the lights to Baked or Mixed.

- **Bake** writes vertex colours by default. Use dedicated materials because this mode changes shared lighting flags. ProBuilder is optional. Its meshes can use grid-cut render copies for finer shading.
- **Bake Lightmaps** writes a bilinear UV2 lightmap per renderer on a render copy. Set the target texels per metre and bake again. Each sheet is at most 1024 × 1024. Source geometry, UV0 and collision stay intact.
- Both modes bake enabled terrain in the scene to its own texture. Use a separate terrain material for each terrain. **Bake Probes** also stores ambient light and sun visibility for moving receivers.
- **Receive Local Lights** adds realtime point and spot lights per pixel over mesh and terrain bakes. It defaults on. Bake again after changing it or to upgrade existing vertex-colour materials. The Lighting volume controls dynamic intensity and light limits. Directional lights, including the Mixed sun, stay out of this contribution.
- **Preview Bake** replaces the current bake at reduced quality. **Clear** removes the scene bake and restores the original renderers.

Inspector bakes run in the background. Follow the current stage in the inspector or Unity's Progress window. Cancel before editing the scene. The previous lighting stays visible until the new data is applied. Mesh unwrapping, Unity object access and the final asset swap still require the editor thread.

Save the scene again after baking. Keep the generated `<scene name>/VertexLighting.asset` alongside the scene. The custom textures are independent of Unity's Lighting window. For a nonblocking editor bake await `VertexLightBakeAssets.BakeAsync(baker)`. For synchronous editor automation call `HauntedPSX.RenderPipelines.PSX.Lighting.Editor.VertexLightBakeAssets.Bake(baker)`. Runtime components and `VertexProbeGrid.Sample` are in `HauntedPSX.RenderPipelines.PSX.Lighting`.

## Project a decal

Choose **GameObject → HauntedPS1 → PSX Decal Projector**, assign a texture and position the projection box so it intersects an opaque surface. Adjust width, height and projection depth to fit the mark.

- For a scorch mark, try **Multiply** and keep the projection shallow to avoid marking nearby surfaces.
- Use **Angle Fade** to reduce stretching on steep surfaces and **Edge Fade Width** to soften the boundary.
- Enable **Lit** to sample dynamic lights and baked probes. Use **Decal Ignore Layers** on the pipeline asset to exclude receivers.

Decals are composited before fog so distant marks fade with the surfaces beneath them.

## Bloom and colour grading

**Emission Layers** restricts the extra HDR draw to the selected layers. Include all potential emitters, even ones that start with zero bloom and use an animated material or property block. Exclude scenery layers that never emit. Objects on excluded layers still occlude emitters. The default includes every layer for compatibility.

Add these overrides to the volume profile under **HauntedPS1**. Turn on **Is Enabled** for each effect you want to use.

- **PSX Bloom** — Start with threshold and intensity, then tune radius. Use a fixed **Reference Height** for a consistent glow as render resolution changes. Set it to zero to size the bloom buffers from the current render resolution. For glowing PSXLit materials, set an HDR emission colour and increase **Emission Strength** in the bloom override.
- **PSX Colour Grading** — Adjust exposure, contrast, saturation, temperature, tint and lift/gamma/gain. For a lookup table, use a horizontal 2D strip with width equal to height squared, such as 1024 × 32. **LUT Strength** controls its contribution.

## Local distortion

With **Enable PS2 Rendering** on, add **HauntedPS1 → PSX Distortion** to a quad or billboard particle system. Give it a single material using **HauntedPSX/Local Distortion**. Use full 0–1 UVs and vertex alpha for fading.

- **Heat Haze** animates automatically. Adjust speed and frequency for rising air.
- **Shockwave** works on a camera-facing, unrotated billboard. Grow it with Size over Lifetime and fade it with Color over Lifetime. Width controls the band as a fraction of its radius.

Displacement uses raster pixels. All active surfaces share one scene copy per camera after world transparents and before bloom, grading and UI. Opaque depth hides occluded fragments. Overlapping surfaces sample the same image in registration order. Disable the component to opt out. Empty particle systems and surfaces outside the camera frustum do not request a copy.

## Credits and licence

Original pipeline by [Nicholas Brancaccio (pastasfuture)](https://pastasfuture.itch.io/) and the HauntedPS1 community. See the [MIT licence](LICENSE) for attribution and redistribution terms.
