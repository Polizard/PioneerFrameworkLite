using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridBuildQueueTests
    {
        private static GridBuildPayload Empty()
        {
            return new GridBuildPayload { Speed = 1.0 };
        }

        /// <summary>入队后能按位置查到，且工时初值为 0。</summary>
        [Fact]
        public void AddThenFind()
        {
            GridBuildPayload p = Empty();
            Assert.True(GridBuildQueue.TryAdd(p, 2, 3, "store", 100, out GridBuildTask? task, out string? error), error);
            Assert.NotNull(task);
            Assert.Equal(2, task!.X);
            Assert.Equal(3, task.Y);
            Assert.Equal(100.0, task.Total);
            Assert.Equal(0.0, task.Work);
            Assert.Same(task, GridBuildQueue.Find(p, 2, 3));
        }

        /// <summary>同一位置不允许并行两个任务（否则工时归属不清）。</summary>
        [Fact]
        public void DuplicatePositionIsRejected()
        {
            GridBuildPayload p = Empty();
            Assert.True(GridBuildQueue.TryAdd(p, 0, 0, "store", 10, out _, out _));
            Assert.False(GridBuildQueue.TryAdd(p, 0, 0, "hab", 20, out _, out string? error));
            Assert.Equal("DuplicatePosition:0,0", error);
            Assert.Single(p.Tasks);
        }

        /// <summary>总工时必须为正，否则任务永远完不成。</summary>
        [Fact]
        public void InvalidTotalIsRejected()
        {
            GridBuildPayload p = Empty();
            Assert.False(GridBuildQueue.TryAdd(p, 0, 0, "store", 0, out _, out string? error));
            Assert.Equal("InvalidTotal", error);
        }

        /// <summary>类型为空直接拒绝，避免出现“无类型建筑”。</summary>
        [Fact]
        public void EmptyTypeIsRejected()
        {
            GridBuildPayload p = Empty();
            Assert.False(GridBuildQueue.TryAdd(p, 0, 0, "", 10, out _, out string? error));
            Assert.Equal("EmptyType", error);
        }

        /// <summary>取消只移除进行中的任务，已完成列表不受影响。</summary>
        [Fact]
        public void CancelRemovesOnlyPendingTask()
        {
            GridBuildPayload p = Empty();
            p.Done.Add(new GridBuildTask { X = 1, Y = 1, Type = "store", Total = 10, Work = 10 });
            Assert.True(GridBuildQueue.TryAdd(p, 2, 2, "hab", 10, out _, out _));

            Assert.True(GridBuildQueue.TryCancel(p, 2, 2));
            Assert.Empty(p.Tasks);
            Assert.Single(p.Done);
            Assert.False(GridBuildQueue.TryCancel(p, 2, 2));
        }

        /// <summary>占用查询要同时覆盖进行中与已完成。</summary>
        [Fact]
        public void OccupiedCoversBothPendingAndDone()
        {
            GridBuildPayload p = Empty();
            p.Done.Add(new GridBuildTask { X = 5, Y = 5, Type = "store", Total = 10, Work = 10 });
            Assert.True(GridBuildQueue.TryAdd(p, 6, 6, "hab", 10, out _, out _));

            Assert.True(GridBuildQueue.IsOccupied(p, 5, 5));
            Assert.True(GridBuildQueue.IsOccupied(p, 6, 6));
            Assert.False(GridBuildQueue.IsOccupied(p, 7, 7));
        }
    }
}
