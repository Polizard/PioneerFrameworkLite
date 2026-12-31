using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace PioneerFramework.Ships.Presentation
{
    /// <summary>外部件轮廓框的反馈类型（只影响线框颜色，不改变物理）。</summary>
    internal enum ShipFrameStyle
    {
        Selected = 0,
        Hover = 1,
        Conflict = 2,
        Working = 3,
        Ghost = 4
    }

    /// <summary>
    /// 地图外绘制的网格/材质。全部是静态共享资源：单位盒按类别/透明度缓存，轮廓框按尺寸缓存；
    /// 不创建 Thing、不扩 Map、不生成可走格，也不持有任何地图/存档引用。
    /// 颜色用顶点色烘焙（沿用原型验证过的 ShaderDatabase.VertexColor + 透明队列），不要求外部贴图齐全。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class ShipExteriorGeometry
    {
        private static Material? baseMaterial;
        private static Material? outlineMaterial;

        private static readonly Dictionary<uint, Mesh> baseMeshes = new();
        private static readonly Dictionary<FrameKey, Mesh> frameMeshes = new();
        private const int MaxFrameCache = 256;

        private readonly struct FrameKey : IEquatable<FrameKey>
        {
            private readonly int x, y, z;
            private readonly int style;

            public FrameKey(Vector3 size, ShipFrameStyle style)
            {
                x = Mathf.RoundToInt(size.x * 100f);
                y = Mathf.RoundToInt(size.y * 100f);
                z = Mathf.RoundToInt(size.z * 100f);
                this.style = (int)style;
            }

            public bool Equals(FrameKey other) => x == other.x && y == other.y && z == other.z && style == other.style;
            public override bool Equals(object? obj) => obj is FrameKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(x, y, z, style);
        }

        private static Material BaseMaterial
        {
            get
            {
                if (baseMaterial == null)
                {
                    // 不透明/淡出基底：队列略低于轮廓框，保证选中框总画在零件之上。
                    baseMaterial = new Material(ShaderDatabase.VertexColor)
                    {
                        color = Color.white,
                        renderQueue = 3000
                    };
                }
                return baseMaterial;
            }
        }

        private static Material OutlineMaterial
        {
            get
            {
                if (outlineMaterial == null)
                {
                    outlineMaterial = new Material(ShaderDatabase.VertexColor)
                    {
                        color = Color.white,
                        renderQueue = 3150
                    };
                }
                return outlineMaterial;
            }
        }

        /// <summary>零件类别 → 基础色（词表来自 ShipPartDef.category；未知类别给中性钢蓝）。</summary>
        public static uint CategoryColor(string? category)
        {
            switch ((category ?? "").Trim().ToLowerInvariant())
            {
                case "thruster":
                case "engine":
                case "propulsion": return 0xB7C2CE;
                case "rcs": return 0x8FC7E8;
                case "tank": return 0xD9A441;
                case "radiator": return 0xC8743C;
                case "weapon": return 0xD05050;
                case "reactor": return 0x6FCF7A;
                case "battery": return 0x5C9BD6;
                case "control":
                case "sensor":
                case "cabin": return 0x62D6E8;
                case "cargo": return 0xB89A6A;
                case "payload-bay": return 0xA48BD0;
                case "hull":
                case "stage": return 0x7F8894;
                case "ghost": return 0x62D6E8;
                case "missing": return 0xC04BD6;
                default: return 0x93A7BB;
            }
        }

        private static uint FrameColor(ShipFrameStyle style) => style switch
        {
            ShipFrameStyle.Selected => 0xFFCF61,
            ShipFrameStyle.Hover => 0x6FE9FF,
            ShipFrameStyle.Conflict => 0xFF5A4A,
            ShipFrameStyle.Working => 0xFFB347,
            _ => 0xFFCF61
        };

        private static Mesh GetBaseMesh(string? category, bool faded)
        {
            uint rgb = CategoryColor(category);
            float alpha = faded ? 0.24f : 1f;
            uint key = (rgb << 8) | (faded ? 1u : 0u);
            if (baseMeshes.TryGetValue(key, out Mesh? cached) && cached != null) return cached;
            Color color = new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
            Mesh mesh = BuildUnitBox(color);
            baseMeshes[key] = mesh;
            return mesh;
        }

        private static Mesh GetFrameMesh(Vector3 size, ShipFrameStyle style)
        {
            var key = new FrameKey(size, style);
            if (frameMeshes.TryGetValue(key, out Mesh? cached) && cached != null) return cached;
            if (frameMeshes.Count >= MaxFrameCache) ClearFrameCache();
            Mesh mesh = BuildFrame(size, FrameColor(style));
            frameMeshes[key] = mesh;
            return mesh;
        }

        private static void ClearFrameCache()
        {
            foreach (KeyValuePair<FrameKey, Mesh> kv in frameMeshes)
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            frameMeshes.Clear();
        }

        /// <summary>绘制一个已安装外部件的基底盒（顶点色类别色；faded = 聚焦别船时的淡化层）。</summary>
        public static void DrawBase(in ShipExteriorPart part, bool faded)
        {
            if (part.size.X <= 0f || part.size.Y <= 0f || part.size.Z <= 0f) return;
            Mesh mesh = GetBaseMesh(part.category, faded);
            Vector3 center = new(part.center.X, part.center.Y, part.center.Z);
            Quaternion rotation = new(part.rotation.X, part.rotation.Y, part.rotation.Z, part.rotation.W);
            Vector3 size = new(part.size.X, part.size.Y, part.size.Z);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center, rotation, size), BaseMaterial, 0);
        }

        /// <summary>绘制轮廓框（选中/悬停/冲突/工作/施工目标）。按实际 OBB 尺寸建边梁，任意旋转下都与拾取边界一致。</summary>
        public static void DrawFrame(in ShipExteriorPart part, ShipFrameStyle style)
        {
            Vector3 size = new(part.size.X, part.size.Y, part.size.Z);
            Mesh mesh = GetFrameMesh(size, style);
            Vector3 center = new(part.center.X, part.center.Y, part.center.Z);
            Quaternion rotation = new(part.rotation.X, part.rotation.Y, part.rotation.Z, part.rotation.W);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center, rotation, Vector3.one), OutlineMaterial, 0);
        }

        // ── 网格构建 ───────────────────────────────────────────────

        private static Mesh BuildUnitBox(Color color)
        {
            var vertices = new List<Vector3>(24);
            var colors = new List<Color>(24);
            var normals = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var indices = new List<int>(36);
            // 六个面各自给一点明暗差，斜置件能看出朝向；顶面最亮。
            AddBoxFaces(vertices, colors, normals, uvs, indices, Vector3.zero, new Vector3(0.5f, 0.5f, 0.5f), color, shaded: true);
            return Bake("SHIP_ExteriorBox", vertices, colors, normals, uvs, indices);
        }

        private static Mesh BuildFrame(Vector3 size, uint rgb)
        {
            float hx = size.x * 0.5f;
            float hy = size.y * 0.5f;
            float hz = size.z * 0.5f;
            float t = Mathf.Clamp(Mathf.Min(hx, Mathf.Min(hy, hz)) * 0.08f, 0.06f, 0.18f);
            var color = new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
            var vertices = new List<Vector3>(12 * 24);
            var colors = new List<Color>(12 * 24);
            var normals = new List<Vector3>(12 * 24);
            var uvs = new List<Vector2>(12 * 24);
            var indices = new List<int>(12 * 36);
            // 12 条棱：沿各轴的边梁；沿轴方向两端各多伸 t/2，让角点闭合且整体略大于零件，形成可见外框。
            for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                float sy = a == 0 ? -1f : 1f;
                float sz = b == 0 ? -1f : 1f;
                Vector3 c = new(0f, sy * (hy + t * 0.5f), sz * (hz + t * 0.5f));
                Vector3 h = new(hx + t, t * 0.5f, t * 0.5f);
                AddBoxFaces(vertices, colors, normals, uvs, indices, c, h, color, shaded: false);
            }
            for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                float sx = a == 0 ? -1f : 1f;
                float sz = b == 0 ? -1f : 1f;
                Vector3 c = new(sx * (hx + t * 0.5f), 0f, sz * (hz + t * 0.5f));
                Vector3 h = new(t * 0.5f, hy + t, t * 0.5f);
                AddBoxFaces(vertices, colors, normals, uvs, indices, c, h, color, shaded: false);
            }
            for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                float sx = a == 0 ? -1f : 1f;
                float sy = b == 0 ? -1f : 1f;
                Vector3 c = new(sx * (hx + t * 0.5f), sy * (hy + t * 0.5f), 0f);
                Vector3 h = new(t * 0.5f, t * 0.5f, hz + t);
                AddBoxFaces(vertices, colors, normals, uvs, indices, c, h, color, shaded: false);
            }
            return Bake("SHIP_ExteriorFrame", vertices, colors, normals, uvs, indices);
        }

        private static void AddBoxFaces(List<Vector3> vertices, List<Color> colors, List<Vector3> normals,
            List<Vector2> uvs, List<int> indices, Vector3 center, Vector3 half, Color color, bool shaded)
        {
            // 面序：+X,-X,+Y,-Y,+Z,-Z；每面 4 顶点 2 三角。unlit 顶点色 shader 也能靠明暗辨认面。
            float[] shade = { 0.82f, 0.70f, 1.00f, 0.55f, 0.88f, 0.74f };
            Vector3[] dirs =
            {
                new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)
            };
            for (int f = 0; f < 6; f++)
            {
                Vector3 n = dirs[f];
                Vector3 u = Mathf.Abs(n.y) > 0.5f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
                Vector3 v = Vector3.Cross(n, u);
                Vector3 fn = n;
                Vector3 fc = center + Vector3.Scale(fn, half);
                Vector3 fu = Vector3.Scale(u, half);
                Vector3 fv = Vector3.Scale(v, half);
                float s = shaded ? shade[f] : 1f;
                Color c = new Color(color.r * s, color.g * s, color.b * s, color.a);
                int start = vertices.Count;
                vertices.Add(fc - fu - fv);
                vertices.Add(fc - fu + fv);
                vertices.Add(fc + fu + fv);
                vertices.Add(fc + fu - fv);
                for (int i = 0; i < 4; i++)
                {
                    colors.Add(c);
                    normals.Add(fn);
                    uvs.Add(Vector2.zero);
                }
                indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
                indices.Add(start); indices.Add(start + 2); indices.Add(start + 3);
            }
        }

        private static Mesh Bake(string name, List<Vector3> vertices, List<Color> colors, List<Vector3> normals,
            List<Vector2> uvs, List<int> indices)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>退出/调试时释放静态网格（材质保留；静态资源跨局复用，不随切图销毁）。</summary>
        public static void ClearAllCaches()
        {
            foreach (KeyValuePair<uint, Mesh> kv in baseMeshes)
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            baseMeshes.Clear();
            ClearFrameCache();
        }
    }
}
