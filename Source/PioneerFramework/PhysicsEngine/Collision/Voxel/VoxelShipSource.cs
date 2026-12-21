using System;
using System.Collections.Generic;

namespace PioneerFramework
{
    /// <summary>
    /// 船体 → 1 m 体素网格的**烘焙**（2026-11-28，授权件 `后端变更授权-20261128-体素宿主接线`）。
    ///
    /// 作用：把实体的零件（船体系）并集栅格化成 `VoxelGrid`，供 `VoxelPartRegistry.Attach`
    /// 挂成碰撞宿主。**只在装配/拓扑变化时烘焙**，不进物理步。
    ///
    /// 口径：
    ///   · 坐标系 = **船体系**（与 `SpacePart.positionShip` 同源）；组内实体按 `SpaceEntity.Position`
    ///     平移到组原点。网格原点在船体系的位置由 <paramref name="localOffset"/> 带出
    ///     ⇒ 碰撞位姿 = 组位置 + R_group·localOffset。
    ///   · 1 m 格；格 (i,j,k) 覆盖 [offset+(i,j,k), offset+(i,j,k)+1)。
    ///   · 每件取**保守 AABB**（`rotationShip` 按 |R| 投影放大；圆柱/球按外接盒）⇒ 只会多格、不会漏格。
    ///   · 只读零件字段，不碰 Verse 场景；遍历顺序固定（零件序 → 格序）⇒ 同输入逐位同输出。
    ///
    /// 边界：不含质量/惯量（碰撞分派只用几何）；不做形状精化（孔洞按格如实保留，
    /// 但圆柱的圆角被外接盒填掉——第一版保守，精化另议）。
    /// </summary>
    public static class VoxelShipSource
    {
        /// <summary>单船格数上限（8M 格 ≈ 8 MB 位图 + 8 MB tag）。超限返回 null，由调用方跳过并记数。</summary>
        public const int MaxCells = 8_000_000;

        /// <summary>零件 + 其所属实体的组内偏移。</summary>
        internal readonly struct Piece
        {
            public readonly SpacePart Part;
            public readonly DVector3 Shift;
            public Piece(SpacePart part, DVector3 shift) { Part = part; Shift = shift; }
        }

        /// <summary>组入口：并集该组**全部实体**（`SpaceEntity.Position` 是组内偏移）。</summary>
        public static VoxelGrid Build(SpaceEntityGroup group, SpaceGameComp sg, out DVector3 localOffset)
        {
            localOffset = DVector3.zero;
            if (group == null || sg == null) return null;

            List<Piece>? pieces = null;
            foreach (int eid in group.GetEntityIds())
            {
                var e = sg.GetEntityById(eid);
                if (e == null || !e.IsCollidable || e.Parts == null || e.Parts.Count == 0) continue;
                pieces ??= new List<Piece>(8);
                for (int i = 0; i < e.Parts.Count; i++)
                {
                    var p = e.Parts[i];
                    if (p != null && !p.noCollide) pieces.Add(new Piece(p, e.Position));
                }
            }
            return pieces == null ? null : BuildPieces(pieces, out localOffset);
        }

        /// <summary>单实体入口。</summary>
        public static VoxelGrid Build(SpaceEntity entity, out DVector3 localOffset)
        {
            localOffset = DVector3.zero;
            if (entity == null || !entity.IsCollidable || entity.Parts == null || entity.Parts.Count == 0) return null;
            var pieces = new List<Piece>(entity.Parts.Count);
            for (int i = 0; i < entity.Parts.Count; i++)
                if (entity.Parts[i] != null && !entity.Parts[i].noCollide)
                    pieces.Add(new Piece(entity.Parts[i], DVector3.zero));
            return pieces.Count == 0 ? null : BuildPieces(pieces, out localOffset);
        }

        /// <summary>零件表入口（纯函数；单测直接走这条）。</summary>
        public static VoxelGrid Build(IReadOnlyList<SpacePart> parts, out DVector3 localOffset)
        {
            localOffset = DVector3.zero;
            if (parts == null || parts.Count == 0) return null;
            var pieces = new List<Piece>(parts.Count);
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && !parts[i].noCollide)
                    pieces.Add(new Piece(parts[i], DVector3.zero));
            return pieces.Count == 0 ? null : BuildPieces(pieces, out localOffset);
        }

        private static VoxelGrid BuildPieces(List<Piece> pieces, out DVector3 localOffset)
        {
            localOffset = DVector3.zero;

            // 1) 船体系并集 AABB
            bool any = false;
            double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                PartAabbLocal(pieces[i], out var lo, out var hi);
                if (!any)
                {
                    minX = lo.x; minY = lo.y; minZ = lo.z;
                    maxX = hi.x; maxY = hi.y; maxZ = hi.z;
                    any = true;
                }
                else
                {
                    if (lo.x < minX) minX = lo.x;
                    if (lo.y < minY) minY = lo.y;
                    if (lo.z < minZ) minZ = lo.z;
                    if (hi.x > maxX) maxX = hi.x;
                    if (hi.y > maxY) maxY = hi.y;
                    if (hi.z > maxZ) maxZ = hi.z;
                }
            }
            if (!any) return null;

            // 2) 格框：下界取 floor（负坐标也落格），上界取 ceil
            int x0 = (int)Math.Floor(minX);
            int y0 = (int)Math.Floor(minY);
            int z0 = (int)Math.Floor(minZ);
            int nx = (int)Math.Ceiling(maxX) - x0;
            int ny = (int)Math.Ceiling(maxY) - y0;
            int nz = (int)Math.Ceiling(maxZ) - z0;
            if (nx <= 0) nx = 1;
            if (ny <= 0) ny = 1;
            if (nz <= 0) nz = 1;
            if ((long)nx * ny * nz > MaxCells) return null;   // 退化/病态件：宁可不挂宿主，也不吃爆内存

            // 3) 逐件标记（并集 == 实心格）
            var cells = new bool[nx * ny * nz];
            int solid = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                PartAabbLocal(pieces[i], out var lo, out var hi);

                int i0 = Math.Max(0, (int)Math.Floor(lo.x) - x0);
                int i1 = Math.Min(nx - 1, (int)Math.Ceiling(hi.x) - x0 - 1);
                int j0 = Math.Max(0, (int)Math.Floor(lo.y) - y0);
                int j1 = Math.Min(ny - 1, (int)Math.Ceiling(hi.y) - y0 - 1);
                int k0 = Math.Max(0, (int)Math.Floor(lo.z) - z0);
                int k1 = Math.Min(nz - 1, (int)Math.Ceiling(hi.z) - z0 - 1);
                if (i0 > i1 || j0 > j1 || k0 > k1) continue;

                for (int k = k0; k <= k1; k++)
                {
                    int rowBase = (k * ny + j0) * nx;
                    for (int j = j0; j <= j1; j++, rowBase += nx)
                        for (int ii = i0; ii <= i1; ii++)
                        {
                            int idx = rowBase + ii;
                            if (cells[idx]) continue;
                            cells[idx] = true;
                            solid++;
                        }
                }
            }

            if (solid == 0) return null;   // 退化件（零尺寸等）：不挂宿主，免得"空网格接管"
            localOffset = new DVector3(x0, y0, z0);
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        /// <summary>单件的船体系 AABB（含实体偏移）：`shift + positionShip ± half`。</summary>
        internal static void PartAabbLocal(in Piece piece, out DVector3 min, out DVector3 max)
        {
            var part = piece.Part;
            double hx = Math.Abs(part.boundsSizeShip.x) * 0.5;
            double hy = Math.Abs(part.boundsSizeShip.y) * 0.5;
            double hz = Math.Abs(part.boundsSizeShip.z) * 0.5;

            var rot = part.rotationShip;
            if (rot != DQuaternion.identity)
            {
                var ax = DVector3.Rotate(new DVector3(hx, 0, 0), rot);
                var ay = DVector3.Rotate(new DVector3(0, hy, 0), rot);
                var az = DVector3.Rotate(new DVector3(0, 0, hz), rot);
                hx = Math.Abs(ax.x) + Math.Abs(ay.x) + Math.Abs(az.x);
                hy = Math.Abs(ax.y) + Math.Abs(ay.y) + Math.Abs(az.y);
                hz = Math.Abs(ax.z) + Math.Abs(ay.z) + Math.Abs(az.z);
            }

            var half = new DVector3(hx, hy, hz);
            var center = piece.Shift
                + PartGeometry.EnvelopeCenterLocal(part.positionShip, part.boundsCenterShip, part.rotationShip);
            min = center - half;
            max = center + half;
        }

        /// <summary>单件 AABB（无实体偏移；单测用）。</summary>
        internal static void PartAabbLocal(SpacePart part, out DVector3 min, out DVector3 max)
            => PartAabbLocal(new Piece(part, DVector3.zero), out min, out max);

        // ── 2b（2026-11-30）：单 Mappart 船用地图体素块当船-船宿主 ──

        /// <summary>
        /// **单 Mappart 船**：组内恰好 1 实体 × 1 件，且该件是地图载体（`linkedMapId ≥ 0`）。
        /// 口径按用户 ①：多 part 船里的 Mappart 仍走外 box；只有“全船只此一件”的船（空间站/单舱）才精确体素。
        /// </summary>
        public static bool TryGetMapHullPart(SpaceEntityGroup? group, SpaceGameComp? sg,
            out SpaceEntity entity, out SpacePart part)
        {
            entity = null!;
            part = null!;
            if (group == null || sg == null || group.GetEntityIds().Count != 1) return false;
            int eid = 0;
            foreach (int id in group.GetEntityIds()) { eid = id; break; }
            entity = sg.GetEntityById(eid)!;
            if (entity == null || entity.Parts.Count != 1) return false;
            part = entity.Parts[0];
            return part != null && part.linkedMapId >= 0;
        }

        /// <summary>
        /// 单 Mappart 船 + 有体素块 + 件无旋转 ⇒ 直接拿地图块当宿主（**共享**同一个 `VoxelGrid`：
        /// 地图内容变化由 watcher 原地增量，宿主不用重建）。
        /// </summary>
        public static bool TryBuildMapHull(SpaceEntityGroup? group, SpaceGameComp? sg,
            out VoxelGrid? grid, out DVector3 localOffset)
        {
            grid = null;
            localOffset = DVector3.zero;
            if (!TryGetMapHullPart(group, sg, out var entity, out var part)) return false;
            if (!PartGeometry.IsIdentityOrZero(part.rotationShip)) return false;   // v1：只支持无旋转舱盒
            if (!MappartVoxelRegistry.TryGetForPart(part, out var voxel)) return false;

            grid = voxel.Grid;
            localOffset = entity.Position + part.positionShip + voxel.LocalOffset;
            return true;
        }

        /// <summary>派发用：该组是否是“有块的单 Mappart 船”。</summary>
        public static bool IsMapHullGroup(SpaceEntityGroup? group, SpaceGameComp? sg)
            => TryGetMapHullPart(group, sg, out _, out var part)
               && MappartVoxelRegistry.TryGetForPart(part, out _);
    }
}
