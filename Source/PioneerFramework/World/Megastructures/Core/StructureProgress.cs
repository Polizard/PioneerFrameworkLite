// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：f3f1990
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 实例进度数据体（schema §15 的 `prog`）的**纯操作层**：只读写传入的 <see cref="StructureState"/>，
    /// 不碰管理器 / 存档 / 引擎（Core 保持 engine-free，可被 Pure.Tests 直接覆盖）。
    ///
    /// 约定（2026-11-28 用户定，schema §15）：
    /// - 缺实例 / 缺实例数据体 / 缺 key / 缺条目 ⇒ **返回错误码**；不建替代实例、不塞默认值；
    /// - `done/total` = 工作点数（与旧 `FacePlan.workDone/workTotal` 同语义）；
    ///   `total &lt;= 0` = "总量未定"（阶段型进度），推进时只累加 done，不假装完成；
    /// - `at` = 写入时的游戏 tick，由调用方（<see cref="MegastructureManager"/> 的实例进度 API）填；
    /// - 不做玩家/AI 分支（§15.5：归属是标签、进度是数据、完成判定是策略）。
    /// </summary>
    public static class StructureProgress
    {
        public const string ErrorInstanceMissing = "ProgressInstanceMissing";
        public const string ErrorBodyMissing = "ProgressBodyMissing";
        public const string ErrorNodeKeyMissing = "ProgressNodeKeyMissing";
        public const string ErrorNodeMissing = "ProgressNodeMissing";
        public const string ErrorBuildingIdMissing = "ProgressBuildingIdMissing";
        public const string ErrorBuildingMissing = "ProgressBuildingMissing";
        public const string ErrorIdentityMismatch = "ProgressIdentityMismatch";
        public const string ErrorInvalidValue = "InvalidProgress";

        /// <summary>写节点进度（存在即覆盖，不存在即追加）。stage 语义由完成判定方定义。</summary>
        public static FrameworkResult SetNodeProgress(StructureState instance, string nodeKey,
                                                       int stage, double done, double total, int at)
        {
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(nodeKey))
            {
                return FrameworkResult.Reject(ErrorNodeKeyMissing);
            }
            if (!Finite(done) || !Finite(total))
            {
                return FrameworkResult.Reject(ErrorInvalidValue);
            }
            NodeProgressState node;
            if (!state.Progress.Nodes.TryGetValue(nodeKey, out node) || node == null)
            {
                node = new NodeProgressState();
                state.Progress.Nodes[nodeKey] = node;
            }
            node.Stage = stage;
            node.Done = done;
            node.Total = total;
            node.At = at;
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        /// <summary>读节点进度；缺实例/缺 key/缺条目 ⇒ 错误码（out 值不可用）。</summary>
        public static FrameworkResult GetNodeProgress(StructureState instance, string nodeKey,
                                                       out int stage, out double done, out double total)
        {
            stage = 0;
            done = 0;
            total = 0;
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(nodeKey))
            {
                return FrameworkResult.Reject(ErrorNodeKeyMissing);
            }
            NodeProgressState node;
            if (!state.Progress.Nodes.TryGetValue(nodeKey, out node) || node == null)
            {
                return FrameworkResult.Reject(ErrorNodeMissing);
            }
            stage = node.Stage;
            done = node.Done;
            total = node.Total;
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        /// <summary>写建筑进度（放置时初始化 total；存在即覆盖）。</summary>
        public static FrameworkResult SetBuildingProgress(StructureState instance, string buildingId,
                                                           string nodeKey, string def,
                                                           double done, double total, int at)
        {
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(buildingId))
            {
                return FrameworkResult.Reject(ErrorBuildingIdMissing);
            }
            if (string.IsNullOrWhiteSpace(nodeKey))
            {
                return FrameworkResult.Reject(ErrorNodeKeyMissing);
            }
            if (!Finite(done) || !Finite(total) || done < 0 || total < 0)
            {
                return FrameworkResult.Reject(ErrorInvalidValue);
            }
            BuildingProgressState? building = FindBuilding(state, buildingId);
            if (building == null)
            {
                building = new BuildingProgressState { Id = buildingId };
                state.Progress.Blds.Add(building);
            }
            building.Node = nodeKey;
            building.Def = def ?? string.Empty;
            building.Done = done;
            building.Total = total;
            building.At = at;
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        /// <summary>
        /// 推进建筑进度：缺条目 ⇒ 错误码（不就地造一条）；node/def 与记录不一致 ⇒ 身份冲突错误码
        /// （防止调用方把进度写到别的建筑/别的节点上）。`total &gt; 0` 时 clamp 到 total。
        /// </summary>
        public static FrameworkResult AdvanceBuildingProgress(StructureState instance, string buildingId,
                                                               string nodeKey, string def,
                                                               double delta, int at)
        {
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(buildingId))
            {
                return FrameworkResult.Reject(ErrorBuildingIdMissing);
            }
            if (!Finite(delta) || delta < 0)
            {
                return FrameworkResult.Reject(ErrorInvalidValue);
            }
            BuildingProgressState? building = FindBuilding(state, buildingId);
            if (building == null)
            {
                return FrameworkResult.Reject(ErrorBuildingMissing);
            }
            if (!string.Equals(building.Node, nodeKey, StringComparison.Ordinal)
                || !string.Equals(building.Def, def ?? string.Empty, StringComparison.Ordinal))
            {
                return FrameworkResult.Reject(ErrorIdentityMismatch);
            }
            double next = building.Done + delta;
            building.Done = building.Total > 0 ? Math.Min(building.Total, next) : next;
            building.At = at;
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        /// <summary>读建筑进度；缺实例/缺 id/缺条目 ⇒ 错误码（out 值不可用）。</summary>
        public static FrameworkResult GetBuildingProgress(StructureState instance, string buildingId,
                                                           out double done, out double total)
        {
            done = 0;
            total = 0;
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(buildingId))
            {
                return FrameworkResult.Reject(ErrorBuildingIdMissing);
            }
            BuildingProgressState? building = FindBuilding(state, buildingId);
            if (building == null)
            {
                return FrameworkResult.Reject(ErrorBuildingMissing);
            }
            done = building.Done;
            total = building.Total;
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        /// <summary>移除建筑进度（拆除/销毁时）；缺条目 ⇒ 错误码，由调用方决定是否记日志。</summary>
        public static FrameworkResult RemoveBuildingProgress(StructureState instance, string buildingId)
        {
            FrameworkResult usable = CheckInstance(instance, out StructureState state);
            if (!usable.Success)
            {
                return usable;
            }
            if (string.IsNullOrWhiteSpace(buildingId))
            {
                return FrameworkResult.Reject(ErrorBuildingIdMissing);
            }
            BuildingProgressState? building = FindBuilding(state, buildingId);
            if (building == null)
            {
                return FrameworkResult.Reject(ErrorBuildingMissing);
            }
            state.Progress.Blds.Remove(building);
            return FrameworkResult.Ok(state.Id, state.Revision);
        }

        private static FrameworkResult CheckInstance(StructureState instance, out StructureState state)
        {
            state = instance;
            if (instance == null)
            {
                return FrameworkResult.Reject(ErrorInstanceMissing);
            }
            if (instance.Progress == null || instance.Progress.Nodes == null || instance.Progress.Blds == null)
            {
                return FrameworkResult.Reject(ErrorBodyMissing);
            }
            return FrameworkResult.Ok();
        }

        private static BuildingProgressState? FindBuilding(StructureState state, string buildingId)
        {
            List<BuildingProgressState> buildings = state.Progress.Blds;
            for (int i = 0; i < buildings.Count; i++)
            {
                BuildingProgressState building = buildings[i];
                if (building != null && string.Equals(building.Id, buildingId, StringComparison.Ordinal))
                {
                    return building;
                }
            }
            return null;
        }

        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
