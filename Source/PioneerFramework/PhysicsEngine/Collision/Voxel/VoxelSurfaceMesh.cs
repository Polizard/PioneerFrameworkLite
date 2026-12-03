using System;
using System.Collections.Generic;
using UnityEngine;

namespace PioneerFramework
{
    /// <summary>
    /// **体素表面网格**（2026-11-30，PFView 替换地图浮雕用）。
    ///
    /// 输入 = `MappartVoxel.Grid`（7 层 × 1 m，tag = 地板/墙/屋顶/设备）+ 块原点（件局部，**格**为单位）。
    /// 输出 = 每 tag 一份 `MeshData`（顶点/法线/三角形）+ 地板矩形（给建筑表现定位）。
    ///
    /// 规则：
    ///   · 只画**外露面**：实心格 × 空邻居 → 一个面；相邻同 tag 的面在面内**贪心合并**（整层地板/屋顶合成 1 个 quad）。
    ///   · 顶点坐标 = 格坐标 + 块原点（1 格 = 1 m = 1 视图单位 ⇒ 与浮雕同矩阵口径）。
    ///   · 法线只走 ±轴；绕序按法线实时校正（不靠手写角标）。
    ///   · 无 HP/质量语义，纯表现；网格缓存由调用方按 `MappartVoxel.Version` 判陈旧。
    /// </summary>
    public static class VoxelSurfaceMesh
    {
        /// <summary>tag 0 空 + 1..4 四类；索引 = tag。</summary>
        public const int MaxTag = VoxelGrid.TagEquipment;

        public static VoxelMeshSet Build(VoxelGrid? grid, in DVector3 offsetCells)
        {
            var set = new VoxelMeshSet();
            if (grid == null) return set;

            int[] dims = { grid.Nx, grid.Ny, grid.Nz };
            for (int d = 0; d < 3; d++)
            {
                int u = (d + 1) % 3;
                int v = (d + 2) % 3;
                int du = dims[u], dv = dims[v], dd = dims[d];
                if (du <= 0 || dv <= 0 || dd <= 0) continue;

                var mask = new int[du * dv];
                for (int s = -1; s < dd; s++)
                {
                    for (int dir = 0; dir < 2; dir++)
                    {
                        Array.Clear(mask, 0, mask.Length);
                        bool any = false;
                        for (int j = 0; j < dv; j++)
                        {
                            for (int i = 0; i < du; i++)
                            {
                                int[] pos = { 0, 0, 0 };
                                pos[d] = s; pos[u] = i; pos[v] = j;
                                bool solidCur = InRange(pos, dims) && grid.IsSolid(pos[0], pos[1], pos[2]);
                                pos[d] = s + 1;
                                bool solidNext = InRange(pos, dims) && grid.IsSolid(pos[0], pos[1], pos[2]);

                                // dir=0：+轴面（当前格实、下一格空）；dir=1：−轴面（下一格实、当前格空）。
                                bool face = dir == 0 ? solidCur && !solidNext : solidNext && !solidCur;
                                if (!face) continue;

                                int[] cell = { 0, 0, 0 };
                                cell[d] = dir == 0 ? s : s + 1;
                                cell[u] = i;
                                cell[v] = j;
                                byte tag = grid.TagAt(cell[0], cell[1], cell[2]);
                                if (tag == 0) tag = VoxelGrid.TagFloor;
                                mask[j * du + i] = tag + 1;
                                any = true;
                            }
                        }
                        if (!any) continue;

                        // 面 = 格 s 与 s+1 的**边界**（无论朝 +轴还是 −轴，平面坐标都是 s+1）。
                        int plane = s + 1;
                        EmitGreedy(mask, du, dv, d, u, v, plane, dir, offsetCells, set);
                    }
                }
            }

            BuildFloorRects(grid, set);
            return set;
        }

        private static bool InRange(int[] pos, int[] dims)
            => pos[0] >= 0 && pos[0] < dims[0] && pos[1] >= 0 && pos[1] < dims[1] && pos[2] >= 0 && pos[2] < dims[2];

        private static void EmitGreedy(int[] mask, int du, int dv, int d, int u, int v,
            int plane, int dir, in DVector3 offset, VoxelMeshSet set)
        {
            for (int j = 0; j < dv; j++)
            {
                for (int i = 0; i < du;)
                {
                    int val = mask[j * du + i];
                    if (val == 0) { i++; continue; }

                    int w = 1;
                    while (i + w < du && mask[j * du + i + w] == val) w++;

                    int h = 1;
                    while (j + h < dv)
                    {
                        bool ok = true;
                        for (int k = 0; k < w; k++)
                        {
                            if (mask[(j + h) * du + i + k] != val) { ok = false; break; }
                        }
                        if (!ok) break;
                        h++;
                    }

                    for (int jj = 0; jj < h; jj++)
                        for (int k = 0; k < w; k++)
                            mask[(j + jj) * du + i + k] = 0;

                    EmitQuad(i, j, w, h, val - 1, d, u, v, plane, dir, offset, set);
                    i += w;
                }
            }
        }

        private static void EmitQuad(int u0, int v0, int w, int h, int tag,
            int d, int u, int v, int plane, int dir, in DVector3 offset, VoxelMeshSet set)
        {
            if (tag <= 0) tag = VoxelGrid.TagFloor;
            if (tag > MaxTag) tag = MaxTag;

            DVector3 off = offset;
            Vector3 Corner(int uu, int vv)
            {
                double[] c = { 0, 0, 0 };
                c[d] = plane + OffsetOf(off, d);
                c[u] = uu + OffsetOf(off, u);
                c[v] = vv + OffsetOf(off, v);
                return new Vector3((float)c[0], (float)c[1], (float)c[2]);
            }

            Vector3 a = Corner(u0, v0);
            Vector3 b = Corner(u0 + w, v0);
            Vector3 c2 = Corner(u0 + w, v0 + h);
            Vector3 d2 = Corner(u0, v0 + h);

            Vector3 n = Vector3.zero;
            n[d] = dir == 0 ? 1f : -1f;

            // 绕序按法线校正（Unity 正面 = 顺时针，见 Cross(b−a, c−a) 与 n 同向）。
            if (Vector3.Dot(Vector3.Cross(b - a, c2 - a), n) < 0f)
            {
                (b, d2) = (d2, b);
            }

            set.ByTag[tag].AddQuad(a, b, c2, d2, n);
        }

        private static double OffsetOf(in DVector3 o, int axis)
            => axis == 0 ? o.x : axis == 1 ? o.y : o.z;

        /// <summary>地板矩形（地图格坐标，闭区间）：给建筑表现贴地；整层地板合并成少数矩形。</summary>
        private static void BuildFloorRects(VoxelGrid grid, VoxelMeshSet set)
        {
            if (grid.Ny <= 0) return;
            int w = grid.Nx, h = grid.Nz;
            var mask = new bool[w * h];
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    mask[z * w + x] = grid.IsSolid(x, 0, z);

            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w;)
                {
                    if (!mask[z * w + x]) { x++; continue; }
                    int rw = 1;
                    while (x + rw < w && mask[z * w + x + rw]) rw++;
                    int rh = 1;
                    while (z + rh < h)
                    {
                        bool ok = true;
                        for (int k = 0; k < rw; k++)
                        {
                            if (!mask[(z + rh) * w + x + k]) { ok = false; break; }
                        }
                        if (!ok) break;
                        rh++;
                    }
                    for (int zz = 0; zz < rh; zz++)
                        for (int k = 0; k < rw; k++)
                            mask[(z + zz) * w + x + k] = false;
                    set.FloorRects.Add(new VoxelRect(x, z, x + rw - 1, z + rh - 1));
                    x += rw;
                }
            }
        }
    }

    /// <summary>一个 tag 的网格数据（格坐标 + 块原点）。</summary>
    public sealed class VoxelMeshData
    {
        public readonly List<Vector3> Vertices = new(64);
        public readonly List<Vector3> Normals = new(64);
        public readonly List<int> Triangles = new(96);

        public int QuadCount => Triangles.Count / 6;

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            int i = Vertices.Count;
            Vertices.Add(a); Vertices.Add(b); Vertices.Add(c); Vertices.Add(d);
            Normals.Add(n); Normals.Add(n); Normals.Add(n); Normals.Add(n);
            Triangles.Add(i); Triangles.Add(i + 1); Triangles.Add(i + 2);
            Triangles.Add(i); Triangles.Add(i + 2); Triangles.Add(i + 3);
        }
    }

    /// <summary>一张图的体素表面网格集（索引 = tag；0 空位不用）。</summary>
    public sealed class VoxelMeshSet
    {
        public readonly VoxelMeshData[] ByTag = CreateData();
        public readonly List<VoxelRect> FloorRects = new();

        private static VoxelMeshData[] CreateData()
        {
            var a = new VoxelMeshData[VoxelSurfaceMesh.MaxTag + 1];
            for (int i = 0; i < a.Length; i++) a[i] = new VoxelMeshData();
            return a;
        }
    }

    /// <summary>格坐标闭区间矩形（地图格）。</summary>
    public readonly struct VoxelRect
    {
        public readonly int X0, Z0, X1, Z1;
        public VoxelRect(int x0, int z0, int x1, int z1) { X0 = x0; Z0 = z0; X1 = x1; Z1 = z1; }
    }
}
