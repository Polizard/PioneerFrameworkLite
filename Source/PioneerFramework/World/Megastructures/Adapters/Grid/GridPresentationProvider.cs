// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：bb534dd
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 一个“要被画出来”的网格：拓扑 + 组 + 帧来源 + 视觉参数。
    /// 由建造/建设流程在节点建立后注册；网格变化时重新注册即可。
    ///
    /// 一个节点可以注册多个组（W5-1）：条目按“实例+节点+组”区分，
    /// 因此“一节点多组”与“每组一个节点”两种表达都能落到同一套绘制上。
    /// </summary>
    public sealed class GridPresentationRegistration
    {
        public string InstanceId { get; set; } = "";
        public string NodeId { get; set; } = "";
        public GridTopology? Topology { get; set; }
        public GridGroup? Group { get; set; }
        public IGridFrameSource? Source { get; set; }

        /// <summary>方形格边长（组内局部单位）；只在 CellWidth / CellHeight 未给时生效。</summary>
        public double CellSize { get; set; } = 1.0;

        /// <summary>格宽（组内局部单位）：&gt;0 时优先于 CellSize。面规划的格子是矩形，方形近似会错位。</summary>
        public double CellWidth { get; set; }

        /// <summary>格高（组内局部单位）：&gt;0 时优先于 CellSize。</summary>
        public double CellHeight { get; set; }

        public double Inset { get; set; }
        public Color Color { get; set; } = Color.cyan;
        public string Label { get; set; } = "";

        /// <summary>
        /// 1 个局部单位等于多少米（&gt;0 生效；0 = 旧行为，由几何自测尺寸）。
        ///
        /// 用于“几何已经在节点局部坐标系里、且每格自带朝向”的调用方（显式帧桥接出来的曲面）：
        /// 此时不再叠加组的位姿（否则首格朝向会被旋转两次），也不再按包围盒自测尺寸
        /// （否则每个组的缩放各不相同，拼不到一起）；同一实例的所有组必须传同一个值。
        /// PFView 的绘制是“顶点 × (SizeMeters × 0.1)”，所以这个值就是整片几何的米制刻度。
        /// </summary>
        public double MetersPerUnit { get; set; }

        // 内部缓存：Mesh 只在首次查询时构建；构建失败记录原因，避免每帧刷日志
        internal Mesh? mesh;
        internal bool built;
        internal string? buildError;
    }


    /// <summary>
    /// 把巨构网格交给 PFView 绘制。
    ///
    /// 数据流：
    ///   GridTopology + GridGroup + IGridFrameSource
    ///     → GridMeshBuilder（三角形，纯数据）
    ///     → GridMeshAdapter（Unity Mesh）
    ///     → GridPlacementPlanner（组级位置/朝向/尺寸）
    ///     → 与节点当前位姿合成（GridPoseComposer）
    ///     → StructurePresentation（PFView 直接 DrawMesh）
    ///
    /// 设计约束：
    /// - 每个注册项只出 1 条 presentation（按组），逐格出条目没有收益；
    /// - 节点位姿由 PFL 的 StructureSpatialService 求值，本类不自己算坐标系；
    /// - 求值失败（节点未激活/绑定未就绪）时跳过并打一次日志，不刷屏。
    /// </summary>
    public sealed class GridPresentationProvider : IMegastructurePresentationProvider
    {
        private readonly List<GridPresentationRegistration> entries = new List<GridPresentationRegistration>();
        private readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>所属管理器（用于注册/注销后立刻让呈现缓存失效，否则暂停时会一直画旧状态）。</summary>
        internal MegastructureManager? owner;

        /// <summary>已注册条目数（= 组数，供日志/调试面板显示）。</summary>
        public int Count => entries.Count;

        /// <summary>注册或替换“某实例某节点某组”的网格。同一节点的不同组互不覆盖（W5-1）。</summary>
        public void Register(GridPresentationRegistration registration)
        {
            if (registration == null || string.IsNullOrEmpty(registration.InstanceId)
                || string.IsNullOrEmpty(registration.NodeId))
            {
                GridLog.Warn("网格注册被拒绝：实例或节点为空");
                return;
            }
            for (int i = 0; i < entries.Count; i++)
            {
                if (SameSlot(entries[i], registration))
                {
                    entries[i] = registration;
                    // 装配在这里：注册时就把 Mesh 建好（Query 阶段只读缓存，不建东西）
                    EnsureMesh(registration);
                    Invalidate();
                    return;
                }
            }
            entries.Add(registration);
            EnsureMesh(registration);
            Invalidate();
            GridLog.Info("网格注册：" + registration.InstanceId + "/" + registration.NodeId
                         + "/" + GroupLabel(registration)
                         + "（" + (registration.Group?.Cells.Count ?? 0) + " 格，本节点共 "
                         + CountOf(registration.InstanceId, registration.NodeId) + " 组）");
        }

        /// <summary>移除一个节点的全部网格（该节点的所有组）；成功返回 true。</summary>
        public bool Unregister(string instanceId, string nodeId)
            => UnregisterWhere(instanceId, nodeId, int.MinValue);

        /// <summary>只移除一个节点的一个组；成功返回 true。</summary>
        public bool Unregister(string instanceId, string nodeId, int groupId)
            => UnregisterWhere(instanceId, nodeId, groupId);

        private bool UnregisterWhere(string instanceId, string nodeId, int groupId)
        {
            bool removed = false;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                GridPresentationRegistration entry = entries[i];
                if (entry.InstanceId != instanceId || entry.NodeId != nodeId)
                {
                    continue;
                }
                if (groupId != int.MinValue && (entry.Group?.Id ?? -1) != groupId)
                {
                    continue;
                }
                entries.RemoveAt(i);
                removed = true;
            }
            if (removed)
            {
                Invalidate();
            }
            return removed;
        }

        /// <summary>该节点当前登记了几个组。</summary>
        public int CountOf(string instanceId, string nodeId)
        {
            int n = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].InstanceId == instanceId && entries[i].NodeId == nodeId)
                {
                    n++;
                }
            }
            return n;
        }

        private static bool SameSlot(GridPresentationRegistration a, GridPresentationRegistration b)
            => a.InstanceId == b.InstanceId && a.NodeId == b.NodeId
               && (a.Group?.Id ?? -1) == (b.Group?.Id ?? -1);

        private static string GroupLabel(GridPresentationRegistration r)
            => r.Group != null ? "组" + r.Group.Id : "单组";

        private void Invalidate()
        {
            if (owner != null)
            {
                owner.InvalidatePresentations();
            }
        }

        public IEnumerable<StructurePresentation> Query(MegastructureManager manager, double physicsTick)
        {
            if (manager == null || entries.Count == 0)
            {
                yield break;
            }
            for (int i = 0; i < entries.Count; i++)
            {
                GridPresentationRegistration entry = entries[i];
                if (entry.Topology == null || entry.Group == null || entry.Source == null)
                {
                    continue;
                }
                if (!entry.built || entry.mesh == null)
                {
                    // 装配阶段没建成（或还没装配）：查询阶段不补建，避免每帧里偷偷造 Mesh
                    continue;
                }
                bool absolute = entry.MetersPerUnit > 0;
                NodeAddress address = new NodeAddress(entry.InstanceId, entry.NodeId);
                SpatialEvaluation pose = manager.Spatial.Evaluate(address, physicsTick);
                if (!pose.Success)
                {
                    WarnOnce(entry, "pose", pose.Code);
                    continue;
                }

                DVector3 nodePosition = (DVector3)pose.State.PositionSystem;
                RotationData nodeRotation = pose.State.Rotation;
                DVector3 worldPosition;
                RotationData worldRotation;
                double sizeMeters;
                if (absolute)
                {
                    // 几何已在节点局部坐标系且每格自带朝向：只叠节点位姿，组变换不再叠加
                    GridPoseComposer.Compose(nodePosition, nodeRotation, new DVector3(0, 0, 0),
                                             RotationData.Identity,
                                             out worldPosition, out worldRotation);
                    sizeMeters = entry.MetersPerUnit;
                }
                else
                {
                    if (!GridPlacementPlanner.TryPlan(entry.Topology, entry.Group, entry.Source,
                                                     entry.CellSize, out List<GridPlacementPlan>? plan,
                                                     out string? planError))
                    {
                        WarnOnce(entry, "plan", planError);
                        continue;
                    }
                    GridPlacementPlan placement = plan![0];
                    GridPoseComposer.Compose(nodePosition, nodeRotation,
                                             placement.Position, placement.Rotation,
                                             out worldPosition, out worldRotation);
                    sizeMeters = placement.SizeMeters;
                }
                worldRotation = GridPoseComposer.Normalize(worldRotation);

                var state = new SpatialState(pose.State.FrameId, worldPosition,
                                             new DVector3(0, 0, 0), worldRotation,
                                             new DVector3(0, 0, 0), physicsTick);
                yield return new StructurePresentation(address, state, sizeMeters, entry.Label)
                {
                    Mesh = entry.mesh,
                    Color = entry.Color
                };
            }
        }

        /// <summary>构建并缓存 Mesh；失败只报一次。</summary>
        private bool EnsureMesh(GridPresentationRegistration entry)
        {
            if (entry.built)
            {
                return entry.mesh != null;
            }
            entry.built = true;
            // 逐个取本地引用：字段可空，直接传参会触发 CS8604，也可能在注册不完整时崩
            GridTopology? topology = entry.Topology;
            GridGroup? group = entry.Group;
            IGridFrameSource? source = entry.Source;
            if (topology == null || group == null || source == null)
            {
                entry.buildError = "IncompleteRegistration";
                WarnOnce(entry, "mesh", entry.buildError);
                return false;
            }
            if (!GridMeshBuilder.TryBuild(topology, group, source,
                                         entry.CellWidth > 0 ? entry.CellWidth : entry.CellSize,
                                         entry.CellHeight > 0 ? entry.CellHeight : entry.CellSize,
                                         entry.Inset,
                                         out GridMeshData? data, out string? error))
            {
                entry.buildError = error;
                WarnOnce(entry, "mesh", error);
                return false;
            }
            entry.mesh = GridMeshAdapter.ToMesh(data, "PFL.Grid." + entry.Label);
            if (entry.mesh == null)
            {
                entry.buildError = "ToMeshFailed";
                WarnOnce(entry, "mesh", "ToMeshFailed");
                return false;
            }
            return true;
        }

        private void WarnOnce(GridPresentationRegistration entry, string stage, string? code)
        {
            string key = entry.InstanceId + "/" + entry.NodeId + ":" + stage;
            if (!warned.Add(key))
            {
                return;
            }
            GridLog.Warn("网格 " + key + " 失败：" + (code ?? "Unknown"));
        }
    }

    /// <summary>
    /// 把 provider 挂到管理器上。管理器初始化后调用一次；重复调用无副作用。
    /// </summary>
    public static class GridPresentationBootstrap
    {
        private static readonly ConditionalWeakTable<MegastructureManager, GridPresentationProvider> providers =
            new ConditionalWeakTable<MegastructureManager, GridPresentationProvider>();

        /// <summary>取（必要时创建）管理器对应的 provider。</summary>
        public static GridPresentationProvider Ensure(MegastructureManager manager)
        {
            if (manager == null)
            {
                return new GridPresentationProvider();
            }
            return providers.GetValue(manager, m =>
            {
                var created = new GridPresentationProvider { owner = m };
                m.RegisterPresentationProvider(created);
                GridLog.Info("网格展示 provider 已挂载");
                return created;
            });
        }

        /// <summary>按实例+节点注册网格；管理器为空时静默返回 null。</summary>
        public static GridPresentationProvider? Register(MegastructureManager? manager,
                                                         GridPresentationRegistration registration)
        {
            if (manager == null)
            {
                return null;
            }
            GridPresentationProvider provider = Ensure(manager);
            provider.Register(registration);
            return provider;
        }
    }
}
