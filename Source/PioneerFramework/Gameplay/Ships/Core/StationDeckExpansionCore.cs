using System;
using System.Collections.Generic;
using System.Linq;

namespace PioneerFramework.Ships
{
    /// <summary>站用甲板单格安置结论（T7 首格/整片邻接施工）。</summary>
    public enum StationDeckPlacementAction
    {
        /// <summary>与可达的已完工甲板共边：立刻走原版放蓝图。</summary>
        ReleaseNow = 0,
        /// <summary>与已完工甲板/待建格/在施工蓝图链连通但自身还不共边：入持久化待施工清单。</summary>
        QueuePending = 1,
        /// <summary>已在待施工清单：幂等，不重复记录。</summary>
        AlreadyPending = 2,
        /// <summary>不连通（斜角/隔真空/孤岛）：拒绝，提示需要从现有甲板或通道延伸。</summary>
        Reject = 3
    }

    /// <summary>整片拖出时的规划结果；列表按输入顺序稳定输出，便于逐格回放。</summary>
    public sealed class StationDeckBatchPlan
    {
        public readonly List<(int x, int z)> releaseNow = new();
        public readonly List<(int x, int z)> queue = new();
        public readonly List<(int x, int z)> alreadyPending = new();
        public readonly List<(int x, int z)> rejected = new();

        public bool HasRejections => rejected.Count > 0;
        public int Total => releaseNow.Count + queue.Count + alreadyPending.Count + rejected.Count;
    }

    /// <summary>
    /// 站用甲板邻接施工纯核（T7）。只认四邻（共边），斜角不算连通；没有"不可达"的隐式兜底。
    /// 运行时把地图事实（已完工且可站的甲板/待建格/在施工蓝图框架格）塞进集合，本核只算连通与顺序。
    /// </summary>
    public static class StationDeckExpansionCore
    {
        /// <summary>站用甲板的地形标签：子模组给自定义甲板打此标签即可复用同一邻接规则（PFL 不认具体 Def 名）。</summary>
        public const string StationDeckTag = "PFL_StationDeck";

        /// <summary>无可用工作格/无法从既有甲板延伸时的统一玩家提示。</summary>
        public const string NoWorkCellReason = "需要从现有甲板或通道延伸";

        public static readonly (int dx, int dz)[] EdgeOffsets = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        public static bool IsEdgeAdjacent((int x, int z) a, (int x, int z) b)
            => Math.Abs(a.x - b.x) + Math.Abs(a.z - b.z) == 1;

        public static IEnumerable<(int x, int z)> EdgeNeighbors((int x, int z) cell)
        {
            for (int i = 0; i < EdgeOffsets.Length; i++)
                yield return (cell.x + EdgeOffsets[i].dx, cell.z + EdgeOffsets[i].dz);
        }

        public static bool HasEdgeNeighborIn((int x, int z) cell, IReadOnlySet<(int x, int z)> cells)
        {
            if (cells == null) return false;
            for (int i = 0; i < EdgeOffsets.Length; i++)
                if (cells.Contains((cell.x + EdgeOffsets[i].dx, cell.z + EdgeOffsets[i].dz))) return true;
            return false;
        }

        /// <summary>单格请求（单击或外部 API）：先看是否共边可放，再看待建/在施工链，否则拒绝。</summary>
        public static StationDeckPlacementAction DecideSingle((int x, int z) cell,
            IReadOnlySet<(int x, int z)> anchors,
            IReadOnlySet<(int x, int z)> pending,
            IReadOnlySet<(int x, int z)> inProgress)
        {
            if (HasEdgeNeighborIn(cell, anchors)) return StationDeckPlacementAction.ReleaseNow;
            if (pending != null && pending.Contains(cell)) return StationDeckPlacementAction.AlreadyPending;
            if (HasEdgeNeighborIn(cell, pending) || HasEdgeNeighborIn(cell, inProgress))
                return StationDeckPlacementAction.QueuePending;
            return StationDeckPlacementAction.Reject;
        }

        /// <summary>
        /// 整片规划：用 4 邻接在 (批量格 ∪ 待建格 ∪ 在施工格) 图上从"与已完工甲板共边"的节点洪泛。
        /// 拖拽顺序与从甲板向外的顺序无关；连通片内的前缘立即放蓝图，其余排队；不连通片整体拒绝。
        /// </summary>
        public static StationDeckBatchPlan PlanBatch(IReadOnlyList<(int x, int z)> batch,
            IReadOnlySet<(int x, int z)> anchors,
            IReadOnlySet<(int x, int z)> pending,
            IReadOnlySet<(int x, int z)> inProgress)
        {
            var plan = new StationDeckBatchPlan();
            if (batch == null || batch.Count == 0) return plan;
            var batchCells = new List<(int x, int z)>();
            var batchSeen = new HashSet<(int x, int z)>();
            for (int i = 0; i < batch.Count; i++)
                if (batchSeen.Add(batch[i])) batchCells.Add(batch[i]);

            var nodes = new HashSet<(int x, int z)>();
            if (pending != null) foreach (var c in pending) nodes.Add(c);
            if (inProgress != null) foreach (var c in inProgress) nodes.Add(c);
            foreach (var c in batchCells) nodes.Add(c);

            var reached = new HashSet<(int x, int z)>();
            var queue = new Queue<(int x, int z)>();
            foreach (var node in nodes)
            {
                if (HasEdgeNeighborIn(node, anchors) && reached.Add(node)) queue.Enqueue(node);
            }
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                foreach (var nb in EdgeNeighbors(cur))
                    if (nodes.Contains(nb) && reached.Add(nb)) queue.Enqueue(nb);
            }

            for (int i = 0; i < batchCells.Count; i++)
            {
                var c = batchCells[i];
                if (!reached.Contains(c)) { plan.rejected.Add(c); continue; }
                if (HasEdgeNeighborIn(c, anchors)) { plan.releaseNow.Add(c); continue; }
                if (pending != null && pending.Contains(c)) { plan.alreadyPending.Add(c); continue; }
                if (inProgress != null && inProgress.Contains(c)) { plan.alreadyPending.Add(c); continue; }
                plan.queue.Add(c);
            }
            return plan;
        }

        /// <summary>待建清单里当前可释放的格：只认与已完工甲板共边（四邻），按 (z,x) 稳定排序。</summary>
        public static List<(int x, int z)> FindReleasable(IReadOnlySet<(int x, int z)> pending,
            IReadOnlySet<(int x, int z)> anchors)
        {
            var result = new List<(int x, int z)>();
            if (pending == null || anchors == null) return result;
            foreach (var c in pending)
                if (HasEdgeNeighborIn(c, anchors)) result.Add(c);
            result.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            return result;
        }

        /// <summary>
        /// 取消/拆除后剪枝：在 (待建格 ∪ 在施工格) 图上从"与已完工甲板共边"的节点洪泛，
        /// 返回失去连通性的待建格（按 (z,x) 稳定排序）；它们不能留成隔真空孤岛。
        /// </summary>
        public static List<(int x, int z)> PruneDisconnected(IReadOnlySet<(int x, int z)> pending,
            IReadOnlySet<(int x, int z)> anchors,
            IReadOnlySet<(int x, int z)> inProgress)
        {
            var pruned = new List<(int x, int z)>();
            if (pending == null || pending.Count == 0 || anchors == null) return pruned;
            var nodes = new HashSet<(int x, int z)>();
            foreach (var c in pending) nodes.Add(c);
            if (inProgress != null) foreach (var c in inProgress) nodes.Add(c);

            var reached = new HashSet<(int x, int z)>();
            var queue = new Queue<(int x, int z)>();
            foreach (var node in nodes)
            {
                if (HasEdgeNeighborIn(node, anchors) && reached.Add(node)) queue.Enqueue(node);
            }
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                foreach (var nb in EdgeNeighbors(cur))
                    if (nodes.Contains(nb) && reached.Add(nb)) queue.Enqueue(nb);
            }
            foreach (var c in pending)
                if (!reached.Contains(c)) pruned.Add(c);
            pruned.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            return pruned;
        }
    }
}
