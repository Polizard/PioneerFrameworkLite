using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 纯数据网格 → UnityEngine.Mesh 的适配层。
    ///
    /// 为什么单独一层：
    /// - Core 的 <see cref="GridMeshData"/> 不引用 Unity，才能在 Pure.Tests 里跑；
    /// - 这里只做“数组搬运 + 重算法线/包围盒”，不含任何布局逻辑，
    ///   换渲染后端（Waylith / 未来别的）时只需要替换本文件。
    ///
    /// 1.7（Waylith）说明：运行时由 Waylith.UnityCompat 实现这些 UnityEngine API，
    /// 编译期由游戏自带的 UnityStubs.dll 提供签名——两者版本需一致，否则会在运行时报缺失。
    ///
    /// 失败返回 null（不抛异常），由调用方记录日志。
    /// </summary>
    public static class GridMeshAdapter
    {
        /// <summary>单个 Mesh 的安全顶点上限（UInt16 索引，超过则自动切成 UInt32）。</summary>
        private const int UInt16Limit = 65535;

        /// <summary>
        /// 把纯数据网格转成 Unity Mesh。
        /// </summary>
        /// <param name="data">顶点/索引/UV（图层局部坐标）。</param>
        /// <param name="name">Mesh 名，便于调试时在 profiler 里识别。</param>
        public static Mesh? ToMesh(GridMeshData? data, string name)
        {
            if (data == null || data.Vertices.Count == 0 || data.Indices.Count == 0)
            {
                return null;
            }
            int vertexCount = data.Vertices.Count;
            var vertices = new Vector3[vertexCount];
            var uvs = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                DVector3 v = data.Vertices[i];
                vertices[i] = new Vector3((float)v.x, (float)v.y, (float)v.z);
                uvs[i] = new Vector2((float)data.Uvs[i].U, (float)data.Uvs[i].V);
            }
            var indices = new int[data.Indices.Count];
            for (int i = 0; i < indices.Length; i++)
            {
                indices[i] = data.Indices[i];
            }

            var mesh = new Mesh { name = name ?? "PFL.Grid" };
            // 顶点数超过 UInt16 上限时必须显式切到 UInt32，否则 Waylith 侧索引会截断
            if (vertexCount > UInt16Limit)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }
            mesh.SetVertices(new List<Vector3>(vertices));
            mesh.SetUVs(0, new List<Vector2>(uvs));
            mesh.SetTriangles(indices, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 计算网格包围盒（局部坐标）。用于剔除与拾取；失败返回 false。
        /// </summary>
        public static bool TryGetBounds(GridMeshData? data, out Bounds bounds)
        {
            bounds = default;
            if (data == null || data.Vertices.Count == 0)
            {
                return false;
            }
            DVector3 first = data.Vertices[0];
            var min = new Vector3((float)first.x, (float)first.y, (float)first.z);
            var max = min;
            for (int i = 1; i < data.Vertices.Count; i++)
            {
                DVector3 v = data.Vertices[i];
                var p = new Vector3((float)v.x, (float)v.y, (float)v.z);
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.z < min.z) min.z = p.z;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
                if (p.z > max.z) max.z = p.z;
            }
            bounds = new Bounds((min + max) * 0.5f, max - min);
            return true;
        }
    }
}
