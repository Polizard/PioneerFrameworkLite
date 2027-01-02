using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework;
using Verse;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **物理动刀一键验收的 headless 自测**（2026-12-11）：先证明按钮背后的状态机/几何判据在
    /// 真实 `AdvancePhysics` 链上能跑出 3/3，避免"按钮能点、结论是错的"。
    ///
    /// 覆盖：C 倾斜粗筛（同步）、B `MovePart`→缓存重建、A 旋转 CCD 停点误差 ≤0.5 m。
    /// 与 `P0ProductionCcdTests` 的区别：这里跑的是**游戏内那条 runner**（含布场/暖步/清理/结论），
    /// 不是手写场景。
    /// </summary>
    public class PhysicsChangeAcceptanceTests
    {
        private readonly ITestOutputHelper _out;
        public PhysicsChangeAcceptanceTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void OneClickRunner_ReportsThreeOfThree()
        {
            PhysicsChangeAcceptanceRunner.ResetLastResult();
            PhysicsChangeAcceptanceRunner.SkipTickSpeedWrite = true;   // headless 宿主没有 Find.GravshipController
            try
            {
                TimeScaleProtocolTests.WithClock((host, _) =>
                {
                    var bodies = host.Game.GetComponent<CelestialBodyManager>();
                    var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                        .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
                    table[0] = table[0] with { gravitationalParameter = 1e-100 };

                    PhysicsChangeAcceptanceRunner.Run();
                    for (int i = 1; i <= 10 && !PhysicsChangeAcceptanceRunner.LastFinished; i++)
                    {
                        TimeScaleProtocolTests.SetTick(100 + i);
                        host.Space.AdvancePhysics(100 + i);
                    }
                }, 100);
            }
            finally
            {
                PhysicsChangeAcceptanceRunner.SkipTickSpeedWrite = false;
            }

            _out.WriteLine(PhysicsChangeAcceptanceRunner.LastDetail);
            Assert.True(PhysicsChangeAcceptanceRunner.LastFinished, "一键验收没有在 10 个物理步内结算");
            Assert.True(PhysicsChangeAcceptanceRunner.LastC, "C 倾斜粗筛 FAIL —— " + PhysicsChangeAcceptanceRunner.LastDetail);
            Assert.True(PhysicsChangeAcceptanceRunner.LastB, "B 缓存失效 FAIL —— " + PhysicsChangeAcceptanceRunner.LastDetail);
            Assert.True(PhysicsChangeAcceptanceRunner.LastA, "A 旋转 CCD FAIL —— " + PhysicsChangeAcceptanceRunner.LastDetail);
        }
    }
}
