// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;
using System.Collections;
using System.Collections.Generic;
using RimWorld.Planet;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 世界绘制层的**统一基类**（P0）。子类只实现 <see cref="BuildGeometry"/>；可见性、渲染层、
    /// 材质队列、排序、每帧绘制全部由这里固定，**不许**再各自声明
    /// <c>renderQueue</c> / <c>VisibleInBackground</c> / <c>new Material(</c>（检查脚本拦）。
    ///
    /// 固定下来的四件事：
    /// 1. <see cref="WorldDrawLayerBase.VisibleInBackground"/> = 只有 <see cref="RenderBand.SpaceBackground"/> 为 true
    ///    （E1：壳面层忘了关，整圈壳被画进太空背景 pass，实机"所有方向都在行星后面"）；
    /// 2. <see cref="WorldDrawLayerBase.RenderLayer"/> = <c>WorldCameraManager.WorldLayer</c>；
    /// 3. 材质队列 = <see cref="RenderBands.BaseQueue"/>（带表唯一真值），绘制时再按槽位显式覆盖；
    /// 4. 每帧顺序 = <see cref="RenderSorter"/> 的纯函数结论（带 → 手序 → 距离分桶 → 稳定 id）。
    ///
    /// 装配只在 <c>Regenerate</c> 里跑一次（分区铁律：循环不造实例）；绘制不建任何 Mesh/Material。
    /// </summary>
    public abstract class WorldDrawLayer_Surface : WorldDrawLayer
    {
        private const int MaxVerticesPerPart = 40000;

        private readonly List<SurfaceDrawPart> parts = new();
        private readonly Dictionary<MaterialKey, SurfaceDrawPart> partByKey = new();
        private readonly List<RenderItem> sortItems = new();
        private readonly List<int> sortOrder = new();
        private int[] bandSlots = Array.Empty<int>();
        private int[] bandCounts = Array.Empty<int>();
        private int[] loggedOverflowAt = Array.Empty<int>();
        private RenderMaterialFactory? materials;
        private bool loggedSummary;

        /// <summary>本绘制层属于哪个队列带（子类唯一必须声明的排序信息）。</summary>
        public abstract RenderBand Band { get; }

        /// <summary>
        /// 距离防抖阈值（世界单位）：小于它视为"距离相同"，顺序由稳定 id 定死，跨帧不抖。
        /// 缺省 = 层半径的 2%（一个瓦片量级），足够挡住"绕行星一圈的对称面片互相换序"。
        /// </summary>
        protected virtual float SortHysteresis => planetLayer != null ? planetLayer.Radius * 0.02f : 0f;

        /// <summary>
        /// 天体视图里是否隐藏（默认 **隐藏**）。
        ///
        /// 定案（用户 2026-11-27）：巨构在**任何天体视图**（恒星系 / 地月系）里都没有正确位姿——
        /// `WorldDrawLayerBase.Position` 默认返回零（`WorldDrawLayerBase.cs:48-57），
        /// 而我们的几何是行星层局部坐标 ⇒ 会孤零零挂在屏幕正中。
        /// 与其做半成品位姿（W12 原方案），不如**明显正确**：只要不在原生行星视图，就不显示巨构。
        /// 子类想放行就覆盖成 false（数据化留口子，别写死单个巨构）。
        /// </summary>
        protected virtual bool HideInCelestialView => true;

        /// <summary>
        /// 本层**自身状态**是否允许显示（原版可见性之外的条件）。子类想加条件就覆盖这里。
        ///
        /// 为什么不许覆盖 <see cref="Visible"/>：W12 排查证实——在派生类里写 `base.Visible`
        /// 会被编译成对**原版实现**的非虚调用，覆盖形同虚设（探针一次都没打到）。所以可见性判据
        /// 只留 <see cref="ShouldRenderNow"/> 这一份，子类只往 <see cref="VisibleByOwnState"/> 里加话。
        /// </summary>
        protected virtual bool VisibleByOwnState => true;

        /// <summary>
        /// 本层此刻该不该画 = 原版可见性 ∧ 自身状态 ∧ 不在天体视图（<see cref="HideInCelestialView"/> 时）。
        ///
        /// **非虚方法**：Render 与 Visible 都只认这一份结论，任何虚分派都绕不过去。
        /// </summary>
        protected bool ShouldRenderNow()
        {
            if (!base.Visible)
            {
                return false;
            }
            if (!VisibleByOwnState)
            {
                return false;
            }
            return !(HideInCelestialView && CelestialViewBridge.IsCelestialView);
        }

        /// <summary>本层当前是否可见（引擎/外部查询用；结论与绘制判据完全一致）。</summary>
        public override bool Visible => ShouldRenderNow();

        /// <summary>只有声明为背景带的层才允许进世界背景 pass。</summary>
        public sealed override bool VisibleInBackground => RenderBands.IsBackground(Band);

        /// <summary>世界层固定用世界相机层，子类不许改。</summary>
        protected sealed override int RenderLayer => WorldCameraManager.WorldLayer;

        /// <summary>本层的独占材质工厂（禁止共享材质池）。</summary>
        public RenderMaterialFactory Materials => materials ??= new RenderMaterialFactory(GetType().Name);

        /// <summary>已装配的 draw 行数（自检/日志用）。</summary>
        public int PartCount => parts.Count;

        /// <summary>
        /// 装配入口：清空旧几何 → 调子类的 <see cref="BuildGeometry"/> → 收尾网格。
        /// 子类**只**实现 <see cref="BuildGeometry"/>：旧式"直接写子网格再桥接"的写法已退役，
        /// 所有几何都走 <see cref="SurfaceGeometryBuilder"/>。
        /// </summary>
        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate())
            {
                yield return item;
            }

            parts.Clear();
            partByKey.Clear();
            materials ??= new RenderMaterialFactory(GetType().Name);

            var builder = new SurfaceGeometryBuilder(this, materials, parts, partByKey);
            BuildGeometry(builder);
            builder.End();

            if (parts.Count > 0)
            {
                FinalizeParts();
            }

            RendererDiagnostics.Register(this);

            if (!loggedSummary)
            {
                loggedSummary = true;
                Log.Message($"[PioneerFramework/Render] {GetType().Name}：带={Band} 队列={RenderBands.BaseQueue(Band)}"
                            + $"..{RenderBands.CeilingQueue(Band) - 1} draw={parts.Count} 材质={materials.Count}");
            }
        }

        /// <summary>
        /// 逐行收尾：只有"列表长度 == 顶点数"的通道才写进网格
        /// （只给位置的行不会被写成法线/UV 长度不匹配的坏网格）。
        /// </summary>
        private void FinalizeParts()
        {
            HashSet<LayerSubMesh> done = new HashSet<LayerSubMesh>();
            for (int i = 0; i < parts.Count; i++)
            {
                LayerSubMesh subMesh = parts[i].SubMesh;
                if (!done.Add(subMesh) || subMesh.verts.Count == 0)
                {
                    continue;
                }

                MeshParts flags = MeshParts.Verts | MeshParts.Tris;
                if (subMesh.normals.Count == subMesh.verts.Count)
                {
                    flags |= MeshParts.Normals;
                }
                if (subMesh.uvs.Count == subMesh.verts.Count)
                {
                    flags |= MeshParts.UVs1;
                }
                if (subMesh.colors.Count == subMesh.verts.Count)
                {
                    flags |= MeshParts.Colors;
                }
                EnsureIndexFormat(subMesh);
                subMesh.FinalizeMesh(flags);
            }
        }

        /// <summary>
        /// 顶点数超过 16 位索引上限（65535）时把网格切成 32 位索引。
        ///
        /// 为什么必须做：`Verse.LayerSubMesh.FinalizeMesh` **不会**自己选索引格式
        /// （反编译 Verse_LayerSubMesh.cs:61-96 只 SetVertices/SetTriangles），
        /// 而 `Mesh` 的默认 `indexFormat` 是 UInt16 ⇒ 一行顶点超过 65536 时三角形下标绕回，
        /// 表现是"整块几何看不见/穿成乱三角"。原版靠 `WorldDrawLayerBase.MaxVerticesPerMesh = 40000`
        /// 每次新建子网格兜住；我们的 builder 是"一个材质键一行"，会越过这个上限，
        /// 所以在这里显式兜底（引擎不支持 32 位索引时忽略，靠调用方的分块保证不越界）。
        /// </summary>
        private static void EnsureIndexFormat(LayerSubMesh subMesh)
        {
            if (subMesh.verts.Count <= 65000)
            {
                return;
            }
            try
            {
                if (subMesh.mesh.indexFormat != UnityEngine.Rendering.IndexFormat.UInt32)
                {
                    subMesh.mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                }
            }
            catch (Exception)
            {
                // 引擎不支持 32 位索引：保持 16 位，几何可能绕回但不抛异常。
            }
        }

        /// <summary>子类在这里把几何填进 <paramref name="builder"/>（每层只跑一次）。</summary>
        protected abstract void BuildGeometry(SurfaceGeometryBuilder builder);

        /// <summary>
        /// 每帧入口（**封死**）：先判"该不该画"，再交给 <see cref="RenderNow"/>。
        ///
        /// 为什么封死：RimMegaStructure 的三个层原本各自 `override Render()`，在 `base.Render()` 之后
        /// 又自己 `Graphics.DrawMesh`（面规划网格 / PFL 对齐叠加层），于是"模型消失了、网格还挂着"。
        /// 绘制只留这一个入口，子类只能在**判完可见性之后**加画（<see cref="RenderNow"/>）。
        /// </summary>
        public sealed override void Render()
        {
            if (!ShouldRenderNow())
            {
                return;
            }
            RenderNow();
        }

        /// <summary>子类在这里画自己的东西（可见性已经判完，不用再判）。要画基类几何先调 <c>base.RenderNow()</c>。</summary>
        protected virtual void RenderNow()
        {
            if (ShouldRegenerate)
            {
                RegenerateNow();
            }
            if (parts.Count == 0)
            {
                return;
            }

            Vector3 position = Position;
            Quaternion rotation = Rotation;
            Matrix4x4 matrix = Matrix4x4.TRS(position, rotation, Vector3.one);

            Vector3 camera = ResolveCameraPosition(position);
            float hysteresis = SortHysteresis;

            sortItems.Clear();
            for (int i = 0; i < parts.Count; i++)
            {
                SurfaceDrawPart part = parts[i];
                Vector3 world = position + rotation * part.Centroid;
                float distance = (world - camera).magnitude;
                part.SortBucket = RenderHysteresis.Update(distance, part.SortBucket, hysteresis);
                sortItems.Add(new RenderItem(part.StableId, i, part.Band, part.Priority, distance, part.SortBucket));
            }
            RenderSorter.SortIndices(sortOrder, sortItems);

            if (bandSlots.Length < RenderBands.Count)
            {
                bandSlots = new int[RenderBands.Count];
            }
            if (bandCounts.Length < RenderBands.Count)
            {
                bandCounts = new int[RenderBands.Count];
                loggedOverflowAt = new int[RenderBands.Count];
            }
            Array.Clear(bandSlots, 0, bandSlots.Length);
            Array.Clear(bandCounts, 0, bandCounts.Length);

            // 先数每个带真正要画的笔数：槽位不够时按比例压缩（见 RenderSorter.SlotForRank），
            // 而不是把溢出的几十笔全夹到同一条队列上。
            for (int i = 0; i < parts.Count; i++)
            {
                LayerSubMesh counted = parts[i].SubMesh;
                if (!counted.finalized || counted.disabled || counted.verts.Count == 0)
                {
                    continue;
                }
                bandCounts[(int)parts[i].Band]++;
            }

            float alpha = Alpha;
            MaterialPropertyBlock? block = null;
            for (int rank = 0; rank < sortOrder.Count; rank++)
            {
                SurfaceDrawPart part = parts[sortOrder[rank]];
                LayerSubMesh subMesh = part.SubMesh;
                if (!subMesh.finalized || subMesh.disabled || subMesh.verts.Count == 0)
                {
                    continue;
                }

                // 同带内第 n 个 draw 用第 n 个队列槽位：排序结论直接变成引擎的排序键。
                int bandIndex = (int)part.Band;
                int bandRank = bandSlots[bandIndex]++;
                int slots = RenderBands.SlotCount(part.Band);
                int bandCount = bandCounts[bandIndex];
                NoteBandOverflow(part.Band, bandCount, slots);
                int queue = RenderBands.QueueForSlot(part.Band, RenderSorter.SlotForRank(bandRank, bandCount, slots));
                if (!Mathf.Approximately(alpha, 1f))
                {
                    block ??= MatPropBlock;
                    Color color = subMesh.material.color;
                    block.SetColor(ShaderPropertyIDs.Color, new Color(color.r, color.g, color.b, color.a * alpha));
                    Graphics.DrawMesh(subMesh.mesh, matrix, subMesh.material, RenderLayer, null, 0, block,
                        ShadowCastingMode.Off, false, queue);
                }
                else
                {
                    Graphics.DrawMesh(subMesh.mesh, matrix, subMesh.material, RenderLayer, null, 0, null,
                        ShadowCastingMode.Off, false, queue);
                }
            }
        }

        /// <summary>供装配器取子网格（同一材质在 4 万顶点内会复用同一行）。</summary>
        internal LayerSubMesh AcquireSubMesh(Material material, out int subMeshIndex)
            => GetSubMesh(material, out subMeshIndex);

        /// <summary>
        /// 某个带的 draw 数超过槽位数时提示一次（笔数再变就再提示）：这是"顺序被压缩"的可见信号。
        /// 不透明带靠深度测试兜住，画面看不出；半透明带一旦溢出就是 E4 同类风险的苗头。
        /// </summary>
        private void NoteBandOverflow(RenderBand band, int count, int slots)
        {
            int index = (int)band;
            if (count <= slots || loggedOverflowAt[index] == count)
            {
                return;
            }
            loggedOverflowAt[index] = count;
            Log.Warning($"[PioneerFramework/Render] {GetType().Name} 的带 {band} 溢出：draw={count} 槽={slots}，"
                        + "已按比例压缩到全部槽位（相邻若干笔共享同一队列，先后由引擎的 pipeline/queueOrder 决定）");
        }

        private static Vector3 ResolveCameraPosition(Vector3 fallback)
        {
            try
            {
                WorldCameraDriver? driver = Find.WorldCameraDriver;
                if (driver != null)
                {
                    return driver.CameraPosition;
                }
            }
            catch (Exception)
            {
                // 世界相机还没建好（开局/生成中）：退回层原点，排序仍然确定，只是不用距离。
            }
            return fallback;
        }
    }
}
