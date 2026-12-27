using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 据点 Group 施工单**批 0**（2026-11-25）：捕获源图的静态 submesh，乘 local→display 矩阵，
    /// 重放到 PFView 的 `renderCamera`。
    ///
    /// ## 为什么是"读 submesh"而不是"拦截 Graphics.DrawMesh"
    /// `MapDrawer` 的每个 `Section` 里有一组 `SectionLayer`（`MapDrawLayer` 子类），每层的
    /// `subMeshes` 是 **public** 的 `(mesh, material, renderLayer)` —— 这是"原生 draw commands"
    /// 的最小可读形态。读它 + 自己 `Graphics.DrawMesh` ⇒ 不改引擎、不碰 Harmony、不新建相机/RT。
    ///
    /// ## 批 0 只做静态层
    /// 地形/建筑/物品都在 section submesh 里；pawn/炮塔/弹丸走 `DynamicDrawManager`，本批不画
    /// （批 0 的五条判据不依赖动态物）。动态物留给 R1。
    ///
    /// ## 坐标系
    /// 地图 mesh 顶点 = 地图局部 `(x, y, z)`（1 格 = 1 m，y 向上）。`DisplayMatrix` 是**唯一**做
    /// "地图 → 视图"换算的地方：相机前方 `DisplayDistanceView`、绕相机 X 轴倾 `DisplayTiltDeg`、
    /// 把 `map.Size` 缩放到 `DisplaySizeMeters`。
    ///
    /// ## 已知边界（批 0 明确不做）
    /// - 不按相机剔除（全量画 ⇒ 判据"无剔除空洞"天然成立，代价是全画）；
    /// - 不改地图全局 shader 参数（用原生 material，`shader 还原`只验材质不爆）；
    /// - 不接 `Map.MapUpdate` / `Find.CurrentMap`（读的是已生成的 submesh，不触发整图重画）。
    /// </summary>
    internal static class PFViewMapCapture
    {
        /// <summary>一个可重放的静态 submesh。</summary>
        internal readonly struct CapturedMesh
        {
            public readonly Mesh Mesh;
            public readonly Material Material;
            public readonly int VertexCount;

            public CapturedMesh(Mesh mesh, Material material, int vertexCount)
            {
                Mesh = mesh;
                Material = material;
                VertexCount = vertexCount;
            }
        }

        /// <summary>一次捕获的读数。</summary>
        internal sealed class Capture
        {
            public Map? Map;
            public readonly List<CapturedMesh> Meshes = new();
            public int Sections;
            public int VertexCount;
            public int BuildMs;
            public string? Error;

            public int DrawCalls => Meshes.Count;
        }

        /// <summary>调试开关（由 `Window_PFViewDebug` 控制）。默认关 ⇒ 不进渲染队列。</summary>
        internal static bool Enabled;

        /// <summary>最近一次捕获（调试窗读数用）。</summary>
        internal static Capture? Current { get; private set; }

        /// <summary>批 0 显示宽度：整张图放进 800 m（视图 80 单位）。</summary>
        public const float DisplaySizeMeters = 800f;

        /// <summary>显示平面中心离相机多远（视图单位；1 单位 = 10 m）。</summary>
        public const float DisplayDistanceView = 100f;

        /// <summary>绕相机 X 轴的倾斜角（度）——批 0 的 30° 判据。</summary>
        public const float DisplayTiltDeg = 30f;

        /// <summary>与 `MainTabWindow_PFView.MetersToView` 同值（那边是 private，不能跨 partial 取）。</summary>
        private const float MetersToView = 0.1f;

        /// <summary>PFView 场景层（`MainTabWindow_PFView.SceneLayer` 同值）。</summary>
        private const int SceneLayer = 30;

        private static readonly List<Type> LayerTypes = typeof(SectionLayer).AllSubclassesNonAbstract().ToList();
        private static readonly HashSet<Section> SeenSections = new();

        /// <summary>遍历地图的 section × layer × submesh，收集已 finalize 的静态 mesh。</summary>
        internal static Capture Build(Map map)
        {
            var sw = Stopwatch.StartNew();
            var capture = new Capture { Map = map };
            try
            {
                SeenSections.Clear();
                IntVec3 size = map.Size;
                for (int x = 0; x < size.x; x += Section.Size)
                {
                    for (int z = 0; z < size.z; z += Section.Size)
                    {
                        Section? section = map.mapDrawer.SectionAt(new IntVec3(x, 0, z));
                        if (section == null || !SeenSections.Add(section)) continue;
                        capture.Sections++;

                        for (int i = 0; i < LayerTypes.Count; i++)
                        {
                            SectionLayer? layer = section.GetLayer(LayerTypes[i]);
                            if (layer == null || !layer.Visible) continue;
                            if (layer.Dirty) layer.Regenerate();
                            layer.RefreshSubMeshBounds();

                            List<LayerSubMesh>? subMeshes = layer.subMeshes;
                            if (subMeshes == null) continue;
                            for (int j = 0; j < subMeshes.Count; j++)
                            {
                                LayerSubMesh? sm = subMeshes[j];
                                if (sm == null || !sm.finalized || sm.mesh == null || sm.material == null) continue;
                                int verts = sm.mesh.vertexCount;
                                if (verts == 0) continue;
                                capture.Meshes.Add(new CapturedMesh(sm.mesh, sm.material, verts));
                                capture.VertexCount += verts;
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                capture.Error = e.GetType().Name + ": " + e.Message;
            }
            capture.BuildMs = (int)sw.ElapsedMilliseconds;
            Current = capture;
            return capture;
        }

        /// <summary>显示位姿（纯数据；矩阵构造留给运行时，headless 测试只钉这几个数）。</summary>
        internal readonly struct DisplayPose
        {
            public readonly Vector3 Position;
            public readonly float Scale;
            public readonly Vector3 MapCenter;
            public readonly float TiltDeg;

            public DisplayPose(Vector3 position, float scale, Vector3 mapCenter, float tiltDeg)
            {
                Position = position;
                Scale = scale;
                MapCenter = mapCenter;
                TiltDeg = tiltDeg;
            }
        }

        /// <summary>地图局部 → 视图的位姿（纯函数；测试可钉死它的数值）。</summary>
        internal static DisplayPose ComputePose(Vector3 camPosition, Vector3 camForward, IntVec3 mapSize)
        {
            float maxSide = Mathf.Max(1, Mathf.Max(mapSize.x, mapSize.z));
            float scale = DisplaySizeMeters * MetersToView / maxSide;
            Vector3 center = new Vector3(mapSize.x * 0.5f, 0f, mapSize.z * 0.5f);
            return new DisplayPose(camPosition + camForward * DisplayDistanceView, scale, center, DisplayTiltDeg);
        }

        /// <summary>地图局部 → 视图的显示矩阵（运行时构造；`Matrix4x4.TRS` 是 ECall，headless 不可调）。</summary>
        internal static Matrix4x4 DisplayMatrix(Camera cam, IntVec3 mapSize)
        {
            DisplayPose pose = ComputePose(cam.transform.position, cam.transform.forward, mapSize);
            Quaternion rotation = cam.transform.rotation * Quaternion.Euler(pose.TiltDeg, 0f, 0f);
            return Matrix4x4.TRS(pose.Position, rotation, Vector3.one * pose.Scale)
                 * Matrix4x4.Translate(-pose.MapCenter);
        }

        /// <summary>把一次捕获提交到目标相机（同一帧、同一 renderCamera）。</summary>
        internal static void Draw(Camera cam, Capture capture)
        {
            if (capture.Map == null || capture.Meshes.Count == 0) return;
            Matrix4x4 matrix = DisplayMatrix(cam, capture.Map.Size);
            for (int i = 0; i < capture.Meshes.Count; i++)
            {
                CapturedMesh m = capture.Meshes[i];
                Graphics.DrawMesh(m.Mesh, matrix, m.Material, SceneLayer, cam, 0, null, false, true, false);
            }
        }
    }
}
