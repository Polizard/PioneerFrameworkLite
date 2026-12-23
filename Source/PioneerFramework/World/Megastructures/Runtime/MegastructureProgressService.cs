// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：f3f1990
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 实例进度 API（schema §15）：Fulfillment 来源（玩家/AI/建造推进代码）通过这里**写**，
    /// UI / 绘制只读；框架不做玩家/AI 分支（§15.5）。
    ///
    /// 为什么不是 <see cref="StructureCommand"/>：进度每 tick 都在推进，命令路径会写
    /// <see cref="OperationReceipt"/> 并触发 <c>Changed</c>（会撑爆存档、把"结构变更"事件搅浑）。
    /// 进度是**数据**不是结构变更 ⇒ 直接改活实例的 <c>prog</c>：不 bump Revision、不发 Changed；
    /// 持久化由 <c>ExposeData</c> 把整个数据体编码进 payload（同一份真相，只写一次）。
    ///
    /// 错误码：缺实例 / 缺数据体 / 缺 key / 缺条目 ⇒ 直接返回错误码（不建替代、不塞默认值）；
    /// 写入另受 <c>SaveInProgress</c> 保护（存档进行中不写）。读不设 SaveInProgress（UI 在自动存档期间也能画）。
    /// </summary>
    public sealed partial class MegastructureManager
    {
        // ── 节点级进度 ──

        public FrameworkResult SetNodeProgress(string instanceId, string nodeKey,
                                               int stage, double done, double total)
        {
            FrameworkResult ready = ProgressWritable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.SetNodeProgress(state, nodeKey, stage, done, total, TickNow());
        }

        public FrameworkResult GetNodeProgress(string instanceId, string nodeKey,
                                               out int stage, out double done, out double total)
        {
            stage = 0;
            done = 0;
            total = 0;
            FrameworkResult ready = ProgressReadable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.GetNodeProgress(state, nodeKey, out stage, out done, out total);
        }

        // ── 建筑级进度 ──

        public FrameworkResult SetBuildingProgress(string instanceId, string buildingId,
                                                   string nodeKey, string def,
                                                   double done, double total)
        {
            FrameworkResult ready = ProgressWritable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.SetBuildingProgress(state, buildingId, nodeKey, def, done, total, TickNow());
        }

        public FrameworkResult AdvanceBuildingProgress(string instanceId, string buildingId,
                                                       string nodeKey, string def, double delta)
        {
            FrameworkResult ready = ProgressWritable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.AdvanceBuildingProgress(state, buildingId, nodeKey, def, delta, TickNow());
        }

        public FrameworkResult GetBuildingProgress(string instanceId, string buildingId,
                                                   out double done, out double total)
        {
            done = 0;
            total = 0;
            FrameworkResult ready = ProgressReadable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.GetBuildingProgress(state, buildingId, out done, out total);
        }

        public FrameworkResult RemoveBuildingProgress(string instanceId, string buildingId)
        {
            FrameworkResult ready = ProgressWritable(instanceId, out StructureState state);
            if (!ready.Success)
            {
                return ready;
            }
            return StructureProgress.RemoveBuildingProgress(state, buildingId);
        }

        // ── 活实例解析（读/写共用；读不拦存档，写另判 SaveInProgress） ──

        private FrameworkResult ProgressReadable(string instanceId, out StructureState state)
        {
            state = null!;
            EnsureInitialized();
            if (!string.IsNullOrEmpty(LoadError))
            {
                return FrameworkResult.Reject(LoadError);
            }
            StructureState? live = string.IsNullOrEmpty(instanceId) ? null : runtime.Find(instanceId);
            if (live == null)
            {
                return FrameworkResult.Reject(StructureProgress.ErrorInstanceMissing);
            }
            state = live;
            return FrameworkResult.Ok();
        }

        private FrameworkResult ProgressWritable(string instanceId, out StructureState state)
        {
            FrameworkResult ready = ProgressReadable(instanceId, out state);
            if (!ready.Success)
            {
                return ready;
            }
            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                return FrameworkResult.Reject("SaveInProgress");
            }
            long now = Find.TickManager != null ? Find.TickManager.TicksGame : runtime.CurrentTick;
            if (now != runtime.CurrentTick)
            {
                runtime.CurrentTick = now;
            }
            return ready;
        }

        private int TickNow()
        {
            long tick = runtime.CurrentTick;
            if (tick > int.MaxValue)
            {
                return int.MaxValue;
            }
            return tick < 0 ? 0 : (int)tick;
        }
    }
}
