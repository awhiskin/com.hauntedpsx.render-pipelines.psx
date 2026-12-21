using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    // Reuse tiles across cameras. A projector can move without changing its mask.
    internal sealed class SpotCookieAtlas : IDisposable
    {
        internal const int Capacity = 8;
        const int TileSize = 128;
        const int Columns = 4;
        static readonly int Scratch = Shader.PropertyToID("_PSXCookieScratch");

        // Keep identity without keeping masks from unloaded scenes alive.
        struct Tile
        {
            public EntityId source;
            public uint version;
            public FilterMode filter;
            public TextureWrapMode wrapU, wrapV;
            public long lastUse;
        }

        readonly Tile[] tiles = new Tile[Capacity];
        long sequence;
        readonly Matrix4x4[] projections = new Matrix4x4[Capacity];
        RenderTexture atlas;
        int used;
        bool copying;

        internal void BeginCamera()
        {
            used = 0;
            copying = false;
        }

        int FindTile(EntityId source)
        {
            int oldest = -1;
            for (int i = 0; i < Capacity; ++i)
            {
                if (tiles[i].source == source) return i;
                // Prefer empty then least recently used tiles across camera switches.
                if ((used & (1 << i)) == 0 && (oldest < 0 || tiles[i].lastUse < tiles[oldest].lastUse))
                    oldest = i;
            }
            return oldest;
        }

        internal bool Add(CommandBuffer cmd, int projector, Texture source, Matrix4x4 projection)
        {
            if (projector >= Capacity || !source || source.dimension != TextureDimension.Tex2D ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return false;

            if (!atlas)
            {
                atlas = new RenderTexture(Columns * TileSize, Capacity / Columns * TileSize, 0,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = "PSX spot cookies", hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
            }
            if (!atlas.IsCreated())
            {
                if (!atlas.Create()) return false;
                Array.Clear(tiles, 0, Capacity);
            }

            EntityId id = source.GetEntityId();
            int tile = FindTile(id);
            if (tile < 0) return false;
            ref Tile entry = ref tiles[tile];
            int x = (tile % Columns) * TileSize;
            int y = (tile / Columns) * TileSize;
            if ((used & (1 << tile)) == 0 &&
                (entry.source != id || source is RenderTexture || entry.version != source.updateCount ||
                 entry.filter != source.filterMode || entry.wrapU != source.wrapModeU || entry.wrapV != source.wrapModeV))
            {
                if (!copying)
                {
                    cmd.GetTemporaryRT(Scratch, TileSize, TileSize, 0, FilterMode.Point,
                        RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    copying = true;
                }
                cmd.Blit(source, Scratch);
                cmd.CopyTexture(Scratch, 0, 0, 0, 0, TileSize, TileSize, atlas, 0, 0, x, y);
                entry.source = id;
                entry.version = source.updateCount;
                entry.filter = source.filterMode;
                entry.wrapU = source.wrapModeU;
                entry.wrapV = source.wrapModeV;
            }
            entry.lastUse = ++sequence;
            used |= 1 << tile;

            // Only xyz are used for projection. Pack tile origin and scale into the spare row.
            projection.SetRow(3, new Vector4((float)x / atlas.width, (float)y / atlas.height,
                (float)TileSize / atlas.width, (float)TileSize / atlas.height));
            projections[projector] = projection;
            return true;
        }

        internal void Bind(CommandBuffer cmd)
        {
            if (copying) cmd.ReleaseTemporaryRT(Scratch);
            if (used == 0) return;
            cmd.SetGlobalTexture(PSXShaderIDs._PSXSpotCookie, atlas);
            cmd.SetGlobalMatrixArray(PSXShaderIDs._PSXWorldToSpot, projections);
            CoreUtils.SetKeyword(cmd, PSXShaderKeywords.k_PSX_SPOT_COOKIES, true);
        }

        public void Dispose()
        {
            CoreUtils.Destroy(atlas);
        }
    }
}
