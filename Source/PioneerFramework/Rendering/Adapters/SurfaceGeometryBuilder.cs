// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 一条 draw 的装配结果：一个 <see cref="LayerSubMesh"/> + 它的排序身份。
    /// 由 <see cref="WorldDrawLayer_Surface"/> 持有，<see cref="SurfaceGeometryBuilder"/> 填充。
    /// </summary>
    internal sealed class SurfaceDrawPart
    {
        public readonly LayerSubMesh SubMesh;
        public readonly int SubMeshIndex;
        public readonly MaterialKey Key;
        public readonly int StableId;

        /// <summary>该 draw 的队列带（同一层可以同时往不透明带和半透明带贡献几何）。</summary>
        public readonly RenderBand Band;

        /// <summary>带内手序（同一材质被多次 Begin 时取最小值）。</summary>
        public int Priority;

        /// <summary>跨帧保持的距离桶（滞回状态；<see cref="RenderHysteresis.UnknownBucket"/> = 还没算过）。</summary>
        public int SortBucket = RenderHysteresis.UnknownBucket;

        private Vector3 centroidSum;
        private int centroidCount;

        public SurfaceDrawPart(LayerSubMesh subMesh, int subMeshIndex, in MaterialKey key, RenderBand band, int stableId, int priority)
        {
            SubMesh = subMesh;
            SubMeshIndex = subMeshIndex;
            Key = key;
            Band = band;
            StableId = stableId;
            Priority = priority;
        }

        /// <summary>本行顶点的质心（层局部坐标），供距离排序用。</summary>
        public Vector3 Centroid => centroidCount > 0 ? centroidSum / centroidCount : Vector3.zero;

        public void NoteVertex(Vector3 localPosition)
        {
            centroidSum += localPosition;
            centroidCount++;
        }

        public int VertexCount => SubMesh.verts.Count;
    }

    /// <summary>
    /// 几何装配器：子类只调这里的方法把顶点/三角形填进"按材质分行"的子网格。
    ///
    /// 用法：
    /// <code>
    /// Material mat = builder.Begin(key, shader, band: RenderBand.StructureOpaque, configure: m => m.SetVector("_Color", c));
    /// builder.AddVertex(p, n, uv, color);
    /// builder.AddTriangleBothWays(a, b, c);
    /// builder.End();
    /// </code>
    /// 它**不**直接画任何东西：装配只在 <c>Regenerate</c> 里跑一次，绘制是每帧的事。
    ///
    /// 通道规则：位置必有；法线/UV/顶点色是**可选通道**——某一行的三个列表长度都等于顶点数时才算数，
    /// 收尾时按行分别决定（混用不会写出长度不匹配的网格）。
    /// </summary>
    public sealed class SurfaceGeometryBuilder
    {
        private readonly WorldDrawLayer_Surface owner;
        private readonly RenderMaterialFactory materials;
        private readonly List<SurfaceDrawPart> parts;
        private readonly Dictionary<MaterialKey, SurfaceDrawPart> partByKey;
        private SurfaceDrawPart? current;
        private bool warnedOverflow;

        internal SurfaceGeometryBuilder(
            WorldDrawLayer_Surface owner,
            RenderMaterialFactory materials,
            List<SurfaceDrawPart> parts,
            Dictionary<MaterialKey, SurfaceDrawPart> partByKey)
        {
            this.owner = owner;
            this.materials = materials;
            this.parts = parts;
            this.partByKey = partByKey;
        }

        /// <summary>已装配的行数。</summary>
        public int PartCount => parts.Count;

        /// <summary>当前行的顶点数（调试用）。</summary>
        public int CurrentVertexCount => current?.SubMesh.verts.Count ?? 0;

        /// <summary>
        /// 开始（或续接）一段几何，返回该键独占的材质（同一个键永远同一个实例）。
        /// <paramref name="configure"/> 只在该材质**第一次创建**时调用一次。
        /// <paramref name="band"/> 传 null 用层的默认带；同一层可以往不同带贡献几何。
        /// </summary>
        public Material Begin(
            in MaterialKey key,
            Shader shader,
            int priority = 0,
            int stableId = -1,
            RenderBand? band = null,
            Action<Material>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(shader);

            if (!partByKey.TryGetValue(key, out SurfaceDrawPart? part))
            {
                RenderBand partBand = band ?? owner.Band;
                Material material = materials.Get(in key, shader, configure);

                LayerSubMesh subMesh = owner.AcquireSubMesh(material, out int subMeshIndex);
                part = new SurfaceDrawPart(subMesh, subMeshIndex, in key, partBand, stableId >= 0 ? stableId : parts.Count, priority);
                partByKey[key] = part;
                parts.Add(part);
                current = part;
                return material;
            }

            if (priority < part.Priority)
            {
                part.Priority = priority;
            }
            if (band.HasValue && band.Value != part.Band && !warnedOverflow)
            {
                warnedOverflow = true;
                Log.Warning($"[PioneerFramework/Render] {owner.GetType().Name}：材质键 {key} 先后声明了两个带（{part.Band} / {band.Value}），按第一次的算");
            }

            current = part;
            return part.SubMesh.material;
        }

        /// <summary>结束当前段（下一次 Begin 之前都可以继续加顶点，End 只是显式语义）。</summary>
        public void End()
        {
            current = null;
        }

        /// <summary>只给位置（法线/UV/颜色通道不参与）。</summary>
        public void AddVertex(Vector3 localPosition)
        {
            SurfaceDrawPart part = RequireCurrent();
            GuardOverflow(part);
            part.SubMesh.verts.Add(localPosition);
            part.NoteVertex(localPosition);
        }

        /// <summary>给位置 + 法线 + UV + 顶点色（这一行就是"全通道"行）。</summary>
        public void AddVertex(Vector3 localPosition, Vector3 normal, Vector2 uv, Color32 color)
        {
            SurfaceDrawPart part = RequireCurrent();
            GuardOverflow(part);
            part.SubMesh.verts.Add(localPosition);
            part.SubMesh.normals.Add(normal);
            part.SubMesh.uvs.Add(new Vector3(uv.x, uv.y, 0f));
            part.SubMesh.colors.Add(color);
            part.NoteVertex(localPosition);
        }

        public void AddTriangle(int i0, int i1, int i2)
        {
            SurfaceDrawPart part = RequireCurrent();
            part.SubMesh.tris.Add(i0);
            part.SubMesh.tris.Add(i1);
            part.SubMesh.tris.Add(i2);
        }

        /// <summary>正反两面各一次（导出模型绕序与引擎剔除方向不一致时的保命写法）。</summary>
        public void AddTriangleBothWays(int i0, int i1, int i2)
        {
            AddTriangle(i0, i1, i2);
            AddTriangle(i0, i2, i1);
        }

        /// <summary>按外法线纠正绕序后加一个三角形（世界层开背面剔除，绕反了整片看不见）。</summary>
        public void AddTriangleOutward(int i0, int i1, int i2, Vector3 outward)
        {
            SurfaceDrawPart part = RequireCurrent();
            List<Vector3> verts = part.SubMesh.verts;
            Vector3 normal = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]);
            if (Vector3.Dot(normal, outward) < 0f)
            {
                AddTriangle(i0, i2, i1);
            }
            else
            {
                AddTriangle(i0, i1, i2);
            }
        }

        /// <summary>多边形扇形填充：环上的点 + 一个扇心，逐边成三角形。</summary>
        public void AddPolygonFan(Vector3 center, IReadOnlyList<Vector3> ring, Vector3 outward)
        {
            ArgumentNullException.ThrowIfNull(ring);
            if (ring.Count < 3)
            {
                return;
            }

            SurfaceDrawPart part = RequireCurrent();
            int partBase = part.SubMesh.verts.Count;
            for (int i = 0; i < ring.Count; i++)
            {
                AddVertex(ring[i]);
            }
            int centerIndex = part.SubMesh.verts.Count;
            AddVertex(center);

            for (int i = 0; i < ring.Count; i++)
            {
                int next = (i + 1) % ring.Count;
                AddTriangleOutward(centerIndex, partBase + i, partBase + next, outward);
            }
        }

        /// <summary>四边形（按 a→b→c→d 顺序）；自动纠正绕序。</summary>
        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            SurfaceDrawPart part = RequireCurrent();
            int baseIndex = part.SubMesh.verts.Count;
            AddVertex(a);
            AddVertex(b);
            AddVertex(c);
            AddVertex(d);
            AddTriangleOutward(baseIndex, baseIndex + 1, baseIndex + 2, outward);
            AddTriangleOutward(baseIndex, baseIndex + 2, baseIndex + 3, outward);
        }

        private SurfaceDrawPart RequireCurrent()
        {
            if (current == null)
            {
                throw new InvalidOperationException("SurfaceGeometryBuilder：还没有 Begin(key, shader) 就开始加顶点");
            }
            return current;
        }

        private void GuardOverflow(SurfaceDrawPart part)
        {
            if (part.SubMesh.verts.Count >= 40000 && !warnedOverflow)
            {
                warnedOverflow = true;
                Log.Warning($"[PioneerFramework/Render] {owner.GetType().Name} 的材质行超过 40000 顶点，后续顶点仍写在同一行"
                            + $"（顶点数超过 65000 时基类会自动切 32 位索引，见 WorldDrawLayer_Surface.EnsureIndexFormat）");
            }
        }
    }
}
