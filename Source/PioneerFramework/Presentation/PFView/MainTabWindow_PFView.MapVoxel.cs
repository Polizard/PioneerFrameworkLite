using System.Collections.Generic;
using PioneerFramework.PFView.ShipBuildingVisuals;
using PioneerFramework.ShipSkin;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **PFView 体素模型**（2026-11-30，用户「浮雕可以滚蛋了」）：用 `MappartVoxel.Grid` 的表面网格替代地图浮雕。
    ///
    /// 数据链：`MappartVoxelRegistry`（每图一块，tag = 地板/墙/屋顶/设备）
    ///        → `VoxelSurfaceMesh.Build`（只画外露面 + 面内贪心合并）
    ///        → 每 tag 一个 `Mesh`（本文件，按 `MappartVoxel.Version` 缓存）。
    ///
    /// 与浮雕的区别：
    ///   · 浮雕是 **2.5D 分类盒**（梁/舱/装甲），体素是 **真三维**（7 层、墙/屋顶/地板各自成面）；
    ///   · 无块（老图无壳 / 图未绑定）⇒ 返回 false，调用方回退零件盒体；
    ///   · 网格顶点以**米**为单位、含块原点（`LocalOffset`），矩阵与浮雕同口径（`metersToView × scale`）。
    /// </summary>
    public partial class MainTabWindow_PFView
    {
        private sealed class VoxelMeshCache
        {
            public int Version = -1;
            public VoxelGrid? Grid;
            public readonly Mesh?[] Meshes = new Mesh?[VoxelSurfaceMesh.MaxTag + 1];
            public VisualSurfaceBox[]? Surfaces;
        }

        private readonly Dictionary<int, VoxelMeshCache> voxelMeshes = new();
        private readonly HashSet<int> voxelLoggedMaps = new();
        private readonly List<int> voxelDeadBuf = new();
        private readonly Dictionary<int, VisualSurfaceBox[]> drawnVoxelSurfaces = new();
        private readonly HashSet<int> voxelDrawnPartIds = new();
        private bool voxelWholeEntity;

        /// <summary>
        /// 画本实体的体素模型。返回 true = 已画（调用方跳过 part 盒体）；false = 画不了（调用方回退）。
        /// </summary>
        private bool TryDrawMapVoxel(SpaceEntity entity, Vector3 eVp, Quaternion gRot, float scale)
        {
            voxelDrawnPartIds.Clear();
            voxelWholeEntity = false;
            drawnVoxelSurfaces.Clear();
            CollectVisualMaps(entity, sceneMapContexts);
            if (!debugMapVoxel) return false;

            bool drawn = false;
            foreach (var context in sceneMapContexts)
                drawn |= TryDrawOneMapVoxel(entity, context, eVp, gRot, scale);
            return drawn;
        }

        private bool TryDrawOneMapVoxel(SpaceEntity entity, in MapVisualContext context,
            Vector3 eVp, Quaternion gRot, float scale)
        {
            if (!context.AllowsRelief) return false;          // 封壳/无主件：沿用旧口径，回退盒体
            var part = context.OwnerPart;
            if (part == null) return false;                    // 体素块挂在件上；无主件图回退
            if (!MappartVoxelRegistry.TryGetForPart(part, out var voxel)) return false;

            var cache = GetOrBuildVoxelMeshes(voxel);
            if (cache == null) return false;

            Material? skin = ShipSkinSettings.Enabled ? ShipSkinAssets.Material : null;
            Material mat = skin ?? (ToonMat ?? renderMat);
            if (mat == null) return false;
            Color? tint = skin == null ? (Color?)null : ShipSkinPalette.PartTint(entity.FactionId);

            Vector3 mapPos = eVp + gRot * ((Vector3)part.positionShip * MetersToView * scale);
            Quaternion mapRotation = gRot * part.rotationShip.ToQuaternion();
            ShipModelRenderer.DrawVoxel(cache.Meshes, mapPos, mapRotation, scale, mat, matBlock,
                skin == null && ToonMat != null, MetersToView, SceneLayer, tint);

            drawnVoxelSurfaces[voxel.MapId] = cache.Surfaces ?? System.Array.Empty<VisualSurfaceBox>();
            voxelDrawnPartIds.Add(part.partId);

            if (voxelLoggedMaps.Add(voxel.MapId))
            {
                int quads = 0;
                for (int t = 1; t < cache.Meshes.Length; t++)
                    if (cache.Meshes[t] != null) quads += cache.Meshes[t]!.triangles.Length / 6;
                Log.Message($"[PFView] 体素模型 Map={voxel.MapId}：{voxel.Grid.Nx}×{voxel.Grid.Ny}×{voxel.Grid.Nz} 格，"
                    + $"{quads} 个面，地板矩形 {cache.Surfaces?.Length ?? 0}（tag 面数 地/墙/顶/设 = "
                    + $"{QuadCount(cache, 1)}/{QuadCount(cache, 2)}/{QuadCount(cache, 3)}/{QuadCount(cache, 4)}）");
            }
            return true;
        }

        private static int QuadCount(VoxelMeshCache cache, int tag)
            => cache.Meshes[tag] != null ? cache.Meshes[tag]!.triangles.Length / 6 : 0;

        /// <summary>按 `MappartVoxel.Version` 取（或重建）本图的每 tag 网格 + 地板矩形。</summary>
        private VoxelMeshCache GetOrBuildVoxelMeshes(MappartVoxel voxel)
        {
            if (voxelMeshes.TryGetValue(voxel.MapId, out var cached)
                && cached.Version == voxel.Version && ReferenceEquals(cached.Grid, voxel.Grid))
                return cached;

            var set = VoxelSurfaceMesh.Build(voxel.Grid, voxel.LocalOffset);
            var meshes = new Mesh?[VoxelSurfaceMesh.MaxTag + 1];
            for (int t = 1; t < meshes.Length; t++)
            {
                var data = set.ByTag[t];
                if (data.QuadCount == 0) continue;
                var mesh = new Mesh { name = "PFViewVoxel" + t };
                if (mesh.vertices.Length != data.Vertices.Count) mesh.Clear();
                mesh.SetVertices(data.Vertices);
                mesh.SetNormals(data.Normals);
                mesh.SetTriangles(data.Triangles, 0);
                mesh.RecalculateBounds();
                meshes[t] = mesh;
            }

            var map = SpaceMapGenerator.FindPocketMap(voxel.MapId);
            VisualSurfaceBox[] surfaces = System.Array.Empty<VisualSurfaceBox>();
            if (map != null && set.FloorRects.Count > 0)
            {
                Vector3 center = new(map.Center.x, 0f, map.Center.z);
                surfaces = new VisualSurfaceBox[set.FloorRects.Count];
                for (int i = 0; i < set.FloorRects.Count; i++)
                {
                    var r = set.FloorRects[i];
                    // 与浮雕同口径：格坐标 → 相对地图中心的格坐标；顶层 = 0（地板顶面）。
                    surfaces[i] = new VisualSurfaceBox(
                        r.X0 - center.x - .5f, r.Z0 - center.z - .5f,
                        r.X1 - center.x + .5f, r.Z1 - center.z + .5f, 0f);
                }
            }

            if (cached != null) DestroyVoxelMeshCache(cached);
            PruneVoxelMeshes(voxel.MapId);

            var next = new VoxelMeshCache
            {
                Version = voxel.Version,
                Grid = voxel.Grid,
                Surfaces = surfaces,
            };
            for (int t = 1; t < meshes.Length; t++) next.Meshes[t] = meshes[t];
            voxelMeshes[voxel.MapId] = next;
            return next;
        }

        private void PruneVoxelMeshes(int keepMapId)
        {
            if (voxelMeshes.Count <= 4) return;
            voxelDeadBuf.Clear();
            foreach (var kv in voxelMeshes)
            {
                if (kv.Key == keepMapId) continue;
                if (SpaceMapGenerator.FindPocketMap(kv.Key) == null) voxelDeadBuf.Add(kv.Key);
            }
            for (int i = 0; i < voxelDeadBuf.Count; i++)
            {
                if (voxelMeshes.TryGetValue(voxelDeadBuf[i], out var dead))
                {
                    DestroyVoxelMeshCache(dead);
                    voxelMeshes.Remove(voxelDeadBuf[i]);
                }
            }
        }

        private static void DestroyVoxelMeshCache(VoxelMeshCache cache)
        {
            if (cache?.Meshes == null) return;
            for (int t = 1; t < cache.Meshes.Length; t++)
            {
                if (cache.Meshes[t] != null) Object.Destroy(cache.Meshes[t]);
                cache.Meshes[t] = null;
            }
        }

        private void DestroyAllVoxelMeshes()
        {
            foreach (var kv in voxelMeshes) DestroyVoxelMeshCache(kv.Value);
            voxelMeshes.Clear();
            voxelLoggedMaps.Clear();
            drawnVoxelSurfaces.Clear();
        }
    }
}
