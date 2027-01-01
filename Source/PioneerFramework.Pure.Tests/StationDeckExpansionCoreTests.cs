using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    /// <summary>
    /// T7 失败回归（纯核）：站用甲板首格/整片邻接施工。
    /// 判据：4 邻接才连通，斜角不算；整片拖出时按与已完工甲板共边的顺序释放前缘蓝图，
    /// 其余连通格进入待施工清单；不连通孤岛拒绝；取消/拆除后只剪枝失去连通性的待建格。
    /// </summary>
    public sealed class StationDeckExpansionCoreTests
    {
        private static HashSet<(int x, int z)> Cells(params (int x, int z)[] cells) => new(cells);

        [Fact]
        public void FirstCellMustBeEdgeAdjacentToCompletedDeck_NotDiagonalOrGap()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            var pending = new HashSet<(int x, int z)>();
            var inProgress = new HashSet<(int x, int z)>();

            // 共边四邻格：可从已有甲板出首格蓝图。
            Assert.Equal(StationDeckPlacementAction.ReleaseNow,
                StationDeckExpansionCore.DecideSingle((1, 0), anchors, pending, inProgress));
            Assert.Equal(StationDeckPlacementAction.ReleaseNow,
                StationDeckExpansionCore.DecideSingle((0, 1), anchors, pending, inProgress));

            // 斜角不算连通。
            Assert.Equal(StationDeckPlacementAction.Reject,
                StationDeckExpansionCore.DecideSingle((1, 1), anchors, pending, inProgress));
            // 隔一格真空（跳铺）同样拒绝。
            Assert.Equal(StationDeckPlacementAction.Reject,
                StationDeckExpansionCore.DecideSingle((2, 0), anchors, pending, inProgress));
            Assert.Equal("需要从现有甲板或通道延伸", StationDeckExpansionCore.NoWorkCellReason);
        }

        [Fact]
        public void SingleCellAdjacentToPendingOrInProgressChainIsQueued_NotPlacedAsIsland()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            HashSet<(int x, int z)> pending = Cells((1, 0), (2, 0));
            var inProgress = new HashSet<(int x, int z)>();

            // 相邻待建格：入待施工清单，等前缘完工后按顺序释放。
            Assert.Equal(StationDeckPlacementAction.QueuePending,
                StationDeckExpansionCore.DecideSingle((3, 0), anchors, pending, inProgress));
            // 已在待建清单且不与已完工甲板共边：幂等，不重复记录。
            Assert.Equal(StationDeckPlacementAction.AlreadyPending,
                StationDeckExpansionCore.DecideSingle((2, 0), anchors, pending, inProgress));
            // 与已完工甲板共边的待建格（陈旧态）：按可释放处理。
            Assert.Equal(StationDeckPlacementAction.ReleaseNow,
                StationDeckExpansionCore.DecideSingle((1, 0), anchors, pending, inProgress));
            // 相邻已释放蓝图/框架（未完工）：也先排队，不能跳过未完工格。
            inProgress.Add((1, 0));
            Assert.Equal(StationDeckPlacementAction.QueuePending,
                StationDeckExpansionCore.DecideSingle((2, 0), anchors, new HashSet<(int x, int z)>(), inProgress));
            // 与任何连通链都不共边：拒绝。
            Assert.Equal(StationDeckPlacementAction.Reject,
                StationDeckExpansionCore.DecideSingle((4, 0), anchors, pending, inProgress));
        }

        [Fact]
        public void WholePatchDraggedFromFarCorner_ReleasesFrontAndQueuesConnectedRest()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0), (0, 1));
            var pending = new HashSet<(int x, int z)>();
            var inProgress = new HashSet<(int x, int z)>();
            // 从远端角开始拖：顺序与"从甲板向外"相反，仍须整片识别为连通片。
            var batch = new List<(int x, int z)>
            {
                (3, 1), (3, 0), (2, 1), (2, 0), (1, 1), (1, 0)
            };

            StationDeckBatchPlan plan = StationDeckExpansionCore.PlanBatch(batch, anchors, pending, inProgress);

            Assert.Equal(new HashSet<(int x, int z)> { (1, 0), (1, 1) }, plan.releaseNow.ToHashSet());
            Assert.Equal(new HashSet<(int x, int z)> { (2, 0), (2, 1), (3, 0), (3, 1) }, plan.queue.ToHashSet());
            Assert.Empty(plan.alreadyPending);
            Assert.Empty(plan.rejected);
            Assert.Equal(batch.Count, plan.Total);
        }

        [Fact]
        public void DiagonalOnlyBatchIsRejected()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            var empty = new HashSet<(int x, int z)>();

            StationDeckBatchPlan plan = StationDeckExpansionCore.PlanBatch(
                new List<(int x, int z)> { (1, 1), (2, 2) }, anchors, empty, empty);

            Assert.Empty(plan.releaseNow);
            Assert.Empty(plan.queue);
            Assert.Equal(new HashSet<(int x, int z)> { (1, 1), (2, 2) }, plan.rejected.ToHashSet());
        }

        [Fact]
        public void DisconnectedIslandCellsInBatchAreRejected_WhileConnectedPartProceeds()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            var empty = new HashSet<(int x, int z)>();
            var batch = new List<(int x, int z)> { (1, 0), (2, 0), (5, 0), (6, 0) };

            StationDeckBatchPlan plan = StationDeckExpansionCore.PlanBatch(batch, anchors, empty, empty);

            Assert.Equal(new HashSet<(int x, int z)> { (1, 0) }, plan.releaseNow.ToHashSet());
            Assert.Equal(new HashSet<(int x, int z)> { (2, 0) }, plan.queue.ToHashSet());
            Assert.Equal(new HashSet<(int x, int z)> { (5, 0), (6, 0) }, plan.rejected.ToHashSet());
        }

        [Fact]
        public void BatchCanExtendAnExistingPendingOrInProgressChain_ButCannotJumpGap()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            HashSet<(int x, int z)> pending = Cells((1, 0), (2, 0));
            var inProgress = new HashSet<(int x, int z)>();

            StationDeckBatchPlan chained = StationDeckExpansionCore.PlanBatch(
                new List<(int x, int z)> { (3, 0), (4, 0) }, anchors, pending, inProgress);
            Assert.Empty(chained.releaseNow);
            Assert.Equal(new HashSet<(int x, int z)> { (3, 0), (4, 0) }, chained.queue.ToHashSet());
            Assert.Empty(chained.rejected);

            // 断开一格的孤岛仍拒绝：现有链到 (2,0) 为止，(4,0) 不与链共边。
            StationDeckBatchPlan gap = StationDeckExpansionCore.PlanBatch(
                new List<(int x, int z)> { (4, 0) }, anchors, pending, inProgress);
            Assert.Equal(new HashSet<(int x, int z)> { (4, 0) }, gap.rejected.ToHashSet());
        }

        [Fact]
        public void FindReleasableOnlyIncludesPendingCellsEdgeAdjacentToCompletedDeck()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            // 含斜角 (1,1) 与隔一格 (2,0)：都不得被释放。
            HashSet<(int x, int z)> pending = Cells((1, 0), (0, 1), (1, 1), (2, 0));

            List<(int x, int z)> releasable = StationDeckExpansionCore.FindReleasable(pending, anchors);

            Assert.Equal(new List<(int x, int z)> { (1, 0), (0, 1) }, releasable);
        }

        [Fact]
        public void PruneRemovesOnlyPendingCellsThatLostAllConnectionToCompletedDeck()
        {
            HashSet<(int x, int z)> anchors = Cells((0, 0));
            HashSet<(int x, int z)> pending = Cells((1, 0), (2, 0), (3, 0), (9, 9));
            HashSet<(int x, int z)> inProgress = Cells((0, 1));

            // (1,0) 邻接已完工甲板，(2,0)(3,0) 经 (1,0) 连通；(9,9) 孤立必须剪掉。
            List<(int x, int z)> pruned = StationDeckExpansionCore.PruneDisconnected(pending, anchors, inProgress);
            Assert.Equal(new List<(int x, int z)> { (9, 9) }, pruned);

            // 拆除/取消中间格 (1,0)：其后的 (2,0)(3,0) 失去连通性，必须一并剪掉，不能留成孤岛。
            HashSet<(int x, int z)> pendingAfterCut = Cells((2, 0), (3, 0));
            List<(int x, int z)> prunedAfterCut = StationDeckExpansionCore.PruneDisconnected(
                pendingAfterCut, anchors, new HashSet<(int x, int z)>());
            Assert.Equal(new List<(int x, int z)> { (2, 0), (3, 0) }, prunedAfterCut);

            // 若中间格仍有已释放蓝图/框架（inProgress），则后续待建保持连通，不剪。
            List<(int x, int z)> keptWithBridge = StationDeckExpansionCore.PruneDisconnected(
                pendingAfterCut, anchors, Cells((1, 0)));
            Assert.Empty(keptWithBridge);
        }
    }
}
