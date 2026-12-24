using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridBuildCapabilityTests
    {
        private static string Payload(double speed, params GridBuildTask[] tasks)
        {
            var p = new GridBuildPayload { Speed = speed };
            p.Tasks.AddRange(tasks);
            return MegastructureCodec.Encode(p);
        }

        private static GridBuildTask Task(int x, int y, double total, double work = 0)
        {
            return new GridBuildTask { X = x, Y = y, Type = "store", Total = total, Work = work };
        }

        /// <summary>坏 JSON → 拒绝，错误码稳定。</summary>
        [Fact]
        public void ValidateRejectsMalformedPayload()
        {
            var cap = new GridBuildCapability();
            FrameworkResult r = cap.Validate("{oops");
            Assert.False(r.Success);
            Assert.Equal("MalformedPayload", r.Code);
        }

        /// <summary>每 tick 工时必须为正，否则拒绝。</summary>
        [Fact]
        public void ValidateRejectsNonPositiveSpeed()
        {
            var cap = new GridBuildCapability();
            FrameworkResult r = cap.Validate(Payload(0, Task(0, 0, 100)));
            Assert.False(r.Success);
            Assert.Equal("NegativeSpeed", r.Code);
        }

        /// <summary>已完成工时不得超过总量。</summary>
        [Fact]
        public void ValidateRejectsWorkBeyondTotal()
        {
            var cap = new GridBuildCapability();
            FrameworkResult r = cap.Validate(Payload(1, Task(0, 0, 100, 150)));
            Assert.False(r.Success);
            Assert.Equal("WorkExceedsTotal", r.Code);
        }

        /// <summary>足够 tick 后任务完成：从队列移入 Done，工时 == 总量。</summary>
        [Fact]
        public void AdvanceCompletesTaskAndMovesToDone()
        {
            var cap = new GridBuildCapability();
            string start = Payload(1, Task(0, 0, 100));

            string after = cap.Advance(null!, start, 100);

            Assert.True(GridBuildCapability.TryDecode(after, out GridBuildPayload? data, out string? error), error);
            Assert.Empty(data!.Tasks);
            Assert.Single(data.Done);
            Assert.Equal(100.0, data.Done[0].Work);
        }

        /// <summary>批量与增量等价：一次 1000 tick == 四次 250 tick（逐字节相同）。</summary>
        [Fact]
        public void AdvanceIsBatchEquivalent()
        {
            var cap = new GridBuildCapability();
            string start = Payload(1, Task(0, 0, 600), Task(1, 0, 600));

            string once = cap.Advance(null!, start, 1000);

            string incremental = start;
            for (int i = 0; i < 4; i++)
            {
                incremental = cap.Advance(null!, incremental, 250);
            }

            Assert.Equal(once, incremental);
        }

        /// <summary>超额工时不浪费：第一个任务完成后，剩余投入下一个任务。</summary>
        [Fact]
        public void AdvanceCarriesSurplusToNextTask()
        {
            var cap = new GridBuildCapability();
            string start = Payload(1, Task(0, 0, 50), Task(1, 0, 100));

            string after = cap.Advance(null!, start, 120);

            Assert.True(GridBuildCapability.TryDecode(after, out GridBuildPayload? data, out string? error), error);
            Assert.Single(data!.Tasks);
            Assert.Equal(70.0, data.Tasks[0].Work);
            Assert.Single(data.Done);
        }

        /// <summary>没有任务或 0 tick：payload 原样返回（不产生无意义重写）。</summary>
        [Fact]
        public void AdvanceWithoutWorkKeepsPayload()
        {
            var cap = new GridBuildCapability();
            string start = Payload(1, Task(0, 0, 100));

            Assert.Equal(start, cap.Advance(null!, start, 0));
            Assert.Equal(Payload(1), cap.Advance(null!, Payload(1), 10));
        }
    }
}
